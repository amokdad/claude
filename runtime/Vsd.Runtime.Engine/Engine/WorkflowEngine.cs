using System;
using System.Collections.Generic;
using System.Linq;
using Vsd.Runtime.Engine.Calendar;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Ports;
using Vsd.Runtime.Engine.Rules;
using Vsd.Runtime.Engine.State;

namespace Vsd.Runtime.Engine.Engine
{
    /// <summary>Host services the engine calls out to.</summary>
    public sealed class EngineServices
    {
        public IWorkloadProvider Workload;
        public IActionGateway Actions;
        public IClock Clock = new SystemClock();
    }

    /// <summary>
    /// Executes one command against one case: token-based interpreter of the journey graph.
    /// Create one instance per command (it captures the acting user and "now").
    /// Semantics are documented in runtime/docs/semantics.md and mirror the designer simulator.
    /// </summary>
    public sealed partial class WorkflowEngine
    {
        private const int MaxStepsPerCommand = 500;

        private readonly EngineServices _services;
        private readonly string _actingUserId;
        private int _stepBudget = MaxStepsPerCommand;

        public WorkflowEngine(ServiceModel model, CaseState state, EngineServices services, string actingUserId)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            State = state ?? throw new ArgumentNullException(nameof(state));
            _services = services ?? throw new ArgumentNullException(nameof(services));
            _actingUserId = actingUserId;
            Now = services.Clock.UtcNow;
        }

        public ServiceModel Model { get; private set; }
        public CaseState State { get; }
        public DateTime Now { get; }

        /// <summary>When set, the next step entry switches the case to this model (migrateAtNextStep).</summary>
        public ServiceModel PendingMigration { get; set; }

        internal CaseRuleContext Rules => new CaseRuleContext(State, Model, _actingUserId, Now);

        // ====================================================================================
        // Commands
        // ====================================================================================

        /// <summary>Starts the case at the definition's start step. If startOutcomeId is given the start step completes at once (submission).</summary>
        public void Start(string startOutcomeId)
        {
            if (State.Tokens.Count > 0) throw new WorkflowException("Case " + State.CaseId + " has already started.");
            State.ServiceId = Model.ServiceId;
            State.Version = Model.Version;
            State.StartedOn = Now;
            Audit(AuditEvents.CaseStarted, null, "version " + Model.Version);
            if (!string.IsNullOrEmpty(Model.ServiceSlaPolicyId)) StartSla(Model.ServiceSlaPolicyId, null, null, null);
            var token = NewToken(null, null);
            EnterStep(token, Model.StartStepId, null);
            if (startOutcomeId != null && token.State == TokenStates.Active && token.StepId == Model.StartStepId)
                CompleteToken(token, startOutcomeId, _actingUserId, null);
            AfterCommand();
        }

        /// <summary>Completes the active step (task, payment, sub-process, start, async automated) with an outcome.</summary>
        public void CompleteStep(string stepId, string outcomeId, string comment)
        {
            EnsureOpen();
            var token = State.ActiveTokens.FirstOrDefault(t => t.StepId == stepId)
                        ?? throw new WorkflowException("Step '" + stepId + "' is not active on case " + State.CaseId + ".");
            var step = Model.Step(stepId);
            if (step.Type == StepTypes.Approval)
                throw new WorkflowException("Approval steps complete through approval decisions, not CompleteStep.");
            var item = State.WorkItems.FirstOrDefault(w => w.TokenId == token.Id && w.State == WorkItemStates.Open);
            if (item != null && item.ClaimRequired && item.AssigneeUserId == null && _actingUserId != null)
                Claim(item.Id);
            CompleteToken(token, outcomeId, _actingUserId, comment);
            AfterCommand();
        }

        /// <summary>Takes ownership of a queue item (claimMode = claim).</summary>
        public void Claim(string workItemId)
        {
            EnsureOpen();
            var item = OpenWorkItem(workItemId);
            item.AssigneeUserId = _actingUserId;
            item.ClaimRequired = false;
            State.StepRecord(item.StepId).Assignee = _actingUserId;
            Audit(AuditEvents.Claimed, item.StepId, "work item " + item.Id + " by " + _actingUserId);
        }

        /// <summary>Wakes the case for timers that are due (boundary timers, SLA warnings/breaches, join timeouts, timer steps).</summary>
        public int ProcessDueTimers()
        {
            if (State.IsClosed) return 0;
            var fired = 0;
            for (var guard = 0; guard < 100; guard++)
            {
                var due = State.Timers.Where(t => t.State == TimerStates.Pending && t.DueOn <= Now)
                    .OrderBy(t => t.DueOn).ThenBy(t => t.Id, StringComparer.Ordinal).FirstOrDefault();
                if (due == null || State.IsClosed) break;
                due.State = TimerStates.Fired;
                fired++;
                FireTimer(due);
            }
            AfterCommand();
            return fired;
        }

        /// <summary>Result of an async integration (Power Automate) for an automated step waiting on it.</summary>
        public void CompleteIntegration(string stepId, IDictionary<string, object> response, string actionId, bool success)
        {
            EnsureOpen();
            var token = State.ActiveTokens.FirstOrDefault(t => t.StepId == stepId && t.AwaitingCallback)
                        ?? throw new WorkflowException("Step '" + stepId + "' is not waiting for an integration result.");
            var step = Model.Step(stepId);
            if (!success)
            {
                Audit(AuditEvents.ActionFailed, stepId, actionId + ": integration reported failure");
                token.AwaitingCallback = false;
                if (step.AutomatedFallbackStepId != null)
                {
                    StopTokenWork(token, WorkItemStates.Cancelled);
                    EnterStep(token, step.AutomatedFallbackStepId, null);
                    AfterCommand();
                    return;
                }
                throw new WorkflowException("Integration " + actionId + " failed and step '" + stepId + "' has no fallback.");
            }
            if (actionId != null && Model.Actions.TryGetValue(actionId, out var action))
                ApplyResponseMapping(action, response);
            token.AwaitingCallback = false;
            var outcome = State.StepRecord(stepId).Outcome;
            if (outcome == null || (step.OutcomeIds.Count > 0 && !step.OutcomeIds.Contains(outcome))) outcome = step.OutcomeIds.FirstOrDefault();
            CompleteToken(token, outcome, null, null);
            AfterCommand();
        }

        /// <summary>Moves the running case onto another definition version, remapping step ids (stepMapping).</summary>
        public void MigrateTo(ServiceModel target)
        {
            EnsureOpen();
            var from = Model.Version;
            foreach (var token in State.ActiveTokens.ToList())
            {
                var mapped = MapStep(target, token.StepId);
                if (!target.HasStep(mapped))
                    throw new WorkflowException("Cannot migrate: step '" + token.StepId + "' has no mapping in v" + target.Version + ".");
                foreach (var w in State.WorkItems.Where(w => w.TokenId == token.Id)) w.StepId = mapped;
                foreach (var s in State.Slas.Where(s => s.TokenId == token.Id)) s.StepId = mapped;
                token.StepId = mapped;
            }
            foreach (var map in target.StepMapping)
            {
                if (State.Steps.TryGetValue(map.Key, out var rec) && !State.Steps.ContainsKey(map.Value))
                {
                    State.Steps.Remove(map.Key);
                    State.Steps[map.Value] = rec;
                }
            }
            Model = target;
            State.Version = target.Version;
            State.PendingMigrationVersion = null;
            Audit(AuditEvents.VersionMigrated, null, from + " -> " + target.Version);
        }

        // ====================================================================================
        // Core interpreter
        // ====================================================================================

        internal Token NewToken(string splitId, string branch)
        {
            var token = new Token { Id = State.NextId("tk"), SplitId = splitId, Branch = branch, EnteredOn = Now };
            State.Tokens.Add(token);
            return token;
        }

        internal void EnterStep(Token token, string stepId, TransitionModel via)
        {
            if (State.IsClosed || token.State != TokenStates.Active) return;
            if (--_stepBudget < 0) throw new WorkflowException("Too many automatic steps in one command; check the journey for an unguarded loop.");

            if (PendingMigration != null)
            {
                var target = PendingMigration;
                PendingMigration = null;
                stepId = MapStep(target, stepId);
                MigrateTo(target);
            }

            var step = Model.Step(stepId);
            var rec = State.StepRecord(stepId);
            rec.Visits++;
            if (step.LoopMaxIterations.HasValue && rec.Visits > step.LoopMaxIterations.Value)
            {
                Audit(AuditEvents.LoopExceeded, stepId, "visit " + rec.Visits + " > max " + step.LoopMaxIterations.Value);
                rec.Visits--;
                if (step.LoopOnExceededStepId == null)
                    throw new WorkflowException("Step '" + stepId + "' exceeded maxIterations and has no onExceededStepId.");
                EnterStep(token, step.LoopOnExceededStepId, null);
                return;
            }

            token.StepId = stepId;
            token.EnteredOn = Now;
            token.AwaitingCallback = false;
            rec.Outcome = null;
            Audit(AuditEvents.StepEntered, stepId, via == null ? null : "via " + via.Id);
            if (!string.IsNullOrEmpty(step.Status)) SetStatus(step.Status);

            RunActions(step.OnEnter, token);
            if (State.IsClosed || token.State != TokenStates.Active || token.StepId != stepId) return;

            if (step.SlaPolicyId != null && step.Type != StepTypes.End) StartSla(step.SlaPolicyId, token.Id, null, stepId);
            foreach (var timer in step.Timers)
            {
                var due = WorkingCalendar.For(Model, timer.CalendarId).Add(Now, timer.After);
                ScheduleTimer(TimerKinds.Boundary, due, token.Id, timer.Id, null);
            }

            switch (step.Type)
            {
                case StepTypes.Start:
                case StepTypes.Task:
                case StepTypes.Payment:
                    CreateWorkItem(token, step, step.AssignmentStrategyId, WorkItemKinds.Task, null);
                    if (step.Type == StepTypes.Payment && step.PaymentWindow != null && step.PaymentFailureOutcomeId != null)
                        ScheduleTimer(TimerKinds.PaymentWindow, WorkingCalendar.AlwaysOpen.Add(Now, step.PaymentWindow), token.Id, stepId, null);
                    break;
                case StepTypes.SubProcess:
                    CreateWorkItem(token, step, step.AssignmentStrategyId, WorkItemKinds.Task, null);
                    _services.Actions.StartSubProcess(State.CaseId, stepId, new Dictionary<string, object> { ["tokenId"] = token.Id });
                    break;
                case StepTypes.Approval:
                    StartApproval(token, step);
                    break;
                case StepTypes.Timer:
                    ScheduleTimer(TimerKinds.StepTimer, TimerStepDue(step), token.Id, stepId, null);
                    break;
                case StepTypes.Automated:
                    RunAutomated(token, step);
                    break;
                case StepTypes.ParallelJoin:
                    ArriveAtJoin(token, step);
                    break;
                case StepTypes.End:
                    CloseCase(step);
                    break;
                default: // decision, parallelSplit, notification: no wait
                    CompleteToken(token, null, null, null);
                    break;
            }
        }

        /// <summary>Finishes the token's current step with an outcome and follows the matching transitions.</summary>
        internal void CompleteToken(Token token, string outcomeId, string userId, string comment)
        {
            if (State.IsClosed || token.State != TokenStates.Active) return;
            var step = Model.Step(token.StepId);
            if (outcomeId != null && step.OutcomeIds.Count > 0 && !step.OutcomeIds.Contains(outcomeId))
                throw new WorkflowException("Outcome '" + outcomeId + "' is not defined on step '" + step.Id + "'.");
            if (outcomeId == null && step.IsWaiting && step.OutcomeIds.Count > 0 && step.Type != StepTypes.Start)
                throw new WorkflowException("Step '" + step.Id + "' requires an outcome.");

            var rec = State.StepRecord(step.Id);
            rec.Outcome = outcomeId;
            rec.CompletedBy = userId;
            rec.CompletedOn = Now;
            rec.Comment = comment;
            StopTokenWork(token, WorkItemStates.Completed, outcomeId, userId, comment);
            Audit(AuditEvents.StepCompleted, step.Id, outcomeId == null ? null : "outcome " + outcomeId, userId);

            if (outcomeId != null) State.SlaPausedByOutcome = step.SlaPausingOutcomes.Contains(outcomeId);
            RunActions(step.OnExit, token);
            if (State.IsClosed || token.State != TokenStates.Active) return;

            var selected = SelectTransitions(step, outcomeId);
            if (selected.Count == 0)
                throw new WorkflowException("No transition from step '" + step.Id + "'" + (outcomeId == null ? "" : " for outcome '" + outcomeId + "'") + ".");
            Follow(token, step, selected);
        }

        /// <summary>
        /// Candidates: transitions from the step whose outcomeId is empty or equals the outcome and whose condition holds,
        /// ordered by priority (empty last) then document order. Defaults only when nothing else matches.
        /// Decisions in firstMatch mode and ordinary steps take the first; parallelSplit and allMatches take all.
        /// </summary>
        public List<TransitionModel> SelectTransitions(StepModel step, string outcomeId)
        {
            var rules = Rules;
            var candidates = Model.TransitionsFrom(step.Id)
                .Where(t => t.OutcomeId == null || t.OutcomeId == outcomeId)
                .OrderBy(t => t.Priority ?? int.MaxValue).ThenBy(t => t.Order)
                .ToList();
            var matches = candidates.Where(t => !t.IsDefault && ConditionEvaluator.Evaluate(t.Condition, rules)).ToList();
            if (matches.Count == 0) matches = candidates.Where(t => t.IsDefault && ConditionEvaluator.Evaluate(t.Condition, rules)).ToList();
            var takeAll = step.Type == StepTypes.ParallelSplit || (step.Type == StepTypes.Decision && step.DecisionMode == "allMatches");
            if (!takeAll && matches.Count > 1)
            {
                // Outcome-specific transitions win over generic ones on ordinary steps.
                var specific = matches.FirstOrDefault(t => t.OutcomeId != null && t.OutcomeId == outcomeId);
                return new List<TransitionModel> { specific ?? matches[0] };
            }
            return matches;
        }

        private void Follow(Token token, StepModel from, List<TransitionModel> transitions)
        {
            var fanOut = from.Type == StepTypes.ParallelSplit || transitions.Count > 1;
            if (!fanOut)
            {
                var t = transitions[0];
                Audit(AuditEvents.TransitionTaken, from.Id, t.Id + " -> " + t.To);
                if (t.IsLoopBack && token.SplitId != null) LeaveParallelRegion(token);
                EnterStep(token, t.To, t);
                return;
            }

            var split = new SplitInstance { Id = State.NextId("sp"), SplitStepId = from.Id, ParentSplitId = token.SplitId, ParentBranch = token.Branch };
            split.Branches.AddRange(transitions.Select(t => t.Id));
            State.Splits.Add(split);
            token.State = TokenStates.Completed;
            ScheduleJoinTimeouts(split);
            var branches = transitions.Select(t => new { Transition = t, Token = NewToken(split.Id, t.Id) }).ToList();
            foreach (var b in branches)
            {
                Audit(AuditEvents.TransitionTaken, from.Id, b.Transition.Id + " -> " + b.Transition.To + " (branch)");
                EnterStep(b.Token, b.Transition.To, b.Transition);
            }
        }

        // ------------------------------------------------------------------ parallel join

        private void ArriveAtJoin(Token token, StepModel joinStep)
        {
            var join = joinStep.Join ?? new JoinModel { Mode = "all" };
            var split = FindSplitFor(token, join.SplitStepId);
            if (split == null)
            {
                // No parallel context (e.g. a join reached on a single path): pass straight through.
                CompleteToken(token, null, null, null);
                return;
            }
            var state = State.Joins.FirstOrDefault(j => j.JoinStepId == joinStep.Id && j.SplitId == split.Id);
            if (state == null)
            {
                state = new JoinState { JoinStepId = joinStep.Id, SplitId = split.Id };
                State.Joins.Add(state);
            }
            var branch = BranchOf(token, split);
            token.State = TokenStates.Completed;
            if (state.Fired)
            {
                Audit(AuditEvents.JoinArrived, joinStep.Id, "late branch " + branch + " ignored");
                return;
            }
            if (!state.Arrived.Contains(branch)) state.Arrived.Add(branch);
            Audit(AuditEvents.JoinArrived, joinStep.Id, "branch " + branch + " (" + state.Arrived.Count + "/" + split.Branches.Count + ")");
            if (state.Arrived.Count >= RequiredBranches(join, split)) FireJoin(joinStep, split, state, join.CancelRemaining, "complete");
        }

        private static int RequiredBranches(JoinModel join, SplitInstance split)
        {
            var total = split.Branches.Count;
            switch (join.Mode)
            {
                case "any": return Math.Min(1, total);
                case "quorum": return Math.Min(Math.Max(1, join.Quorum ?? total), total);
                default: return total;
            }
        }

        private void FireJoin(StepModel joinStep, SplitInstance split, JoinState state, bool cancelRemaining, string reason)
        {
            state.Fired = true;
            foreach (var t in State.Timers.Where(t => t.Kind == TimerKinds.JoinTimeout && t.Ref == split.Id && t.State == TimerStates.Pending))
                t.State = TimerStates.Cancelled;
            Audit(AuditEvents.JoinFired, joinStep.Id, reason + ", " + state.Arrived.Count + "/" + split.Branches.Count + " branches");
            if (cancelRemaining) CancelSplit(split, "join " + joinStep.Id + " fired");
            split.Closed = true;
            var continuation = NewToken(split.ParentSplitId, split.ParentBranch);
            continuation.StepId = joinStep.Id;
            CompleteToken(continuation, null, null, null);
        }

        private SplitInstance FindSplitFor(Token token, string splitStepId)
        {
            var split = State.Splits.FirstOrDefault(s => s.Id == token.SplitId);
            while (split != null && splitStepId != null && split.SplitStepId != splitStepId)
                split = State.Splits.FirstOrDefault(s => s.Id == split.ParentSplitId);
            return split;
        }

        private string BranchOf(Token token, SplitInstance split)
        {
            if (token.SplitId == split.Id) return token.Branch;
            var current = State.Splits.FirstOrDefault(s => s.Id == token.SplitId);
            while (current != null && current.ParentSplitId != split.Id)
                current = State.Splits.FirstOrDefault(s => s.Id == current.ParentSplitId);
            return current?.ParentBranch ?? token.Branch;
        }

        /// <summary>Cancels every still-active token inside the split (including nested splits).</summary>
        private void CancelSplit(SplitInstance split, string reason)
        {
            var ids = new HashSet<string> { split.Id };
            bool grew;
            do
            {
                grew = false;
                foreach (var s in State.Splits)
                    if (s.ParentSplitId != null && ids.Contains(s.ParentSplitId) && ids.Add(s.Id)) grew = true;
            } while (grew);
            foreach (var t in State.ActiveTokens.Where(t => t.SplitId != null && ids.Contains(t.SplitId)).ToList())
            {
                t.State = TokenStates.Cancelled;
                StopTokenWork(t, WorkItemStates.Cancelled);
                Audit(AuditEvents.BranchCancelled, t.StepId, reason);
            }
            foreach (var s in State.Splits.Where(s => ids.Contains(s.Id))) s.Closed = true;
        }

        /// <summary>A loop-back out of a parallel branch abandons the region: sibling branches are cancelled.</summary>
        private void LeaveParallelRegion(Token token)
        {
            var split = State.Splits.FirstOrDefault(s => s.Id == token.SplitId);
            if (split == null) return;
            var parentSplit = split.ParentSplitId;
            var parentBranch = split.ParentBranch;
            token.SplitId = null; // keep this token out of the cancellation
            CancelSplit(split, "branch looped back");
            token.SplitId = parentSplit;
            token.Branch = parentBranch;
        }

        private void ScheduleJoinTimeouts(SplitInstance split)
        {
            foreach (var join in Model.Steps.Where(s => s.Type == StepTypes.ParallelJoin && s.Join?.Timeout != null && s.Join.SplitStepId == split.SplitStepId))
                ScheduleTimer(TimerKinds.JoinTimeout, WorkingCalendar.AlwaysOpen.Add(Now, join.Join.Timeout), null, split.Id, join.Id);
        }

        // ------------------------------------------------------------------ automated / timer / end

        private void RunAutomated(Token token, StepModel step)
        {
            var queued = false;
            try
            {
                foreach (var actionId in step.AutomatedActionIds)
                    if (ExecuteAction(new ActionInvocation { ActionId = actionId }, token) == ActionOutcome.Queued) queued = true;
            }
            catch (ActionFailedException ex)
            {
                if (step.AutomatedFallbackStepId == null) throw new WorkflowException(ex.Message);
                Audit(AuditEvents.ActionFailed, step.Id, ex.Message + "; falling back to " + step.AutomatedFallbackStepId);
                StopTokenWork(token, WorkItemStates.Cancelled);
                EnterStep(token, step.AutomatedFallbackStepId, null);
                return;
            }
            if (State.IsClosed || token.State != TokenStates.Active || token.StepId != step.Id) return;
            if (queued)
            {
                token.AwaitingCallback = true;
                return;
            }
            var outcome = State.StepRecord(step.Id).Outcome;
            if (outcome == null || (step.OutcomeIds.Count > 0 && !step.OutcomeIds.Contains(outcome))) outcome = step.OutcomeIds.FirstOrDefault();
            CompleteToken(token, outcome, null, null);
        }

        private DateTime TimerStepDue(StepModel step)
        {
            if (step.TimerUntil != null)
            {
                var value = RuleExpression.Evaluate(step.TimerUntil, Rules);
                if (RuleValues.TryDate(value, out var until)) return until;
                throw new WorkflowException("Timer step '" + step.Id + "' until expression did not yield a date.");
            }
            if (step.TimerDuration == null) return Now;
            return WorkingCalendar.For(Model, step.TimerCalendarId).Add(Now, step.TimerDuration);
        }

        private void CloseCase(StepModel endStep)
        {
            State.Result = endStep.EndResult;
            State.IsClosed = true;
            State.ClosedOn = Now;
            foreach (var t in State.ActiveTokens.ToList())
            {
                t.State = t.StepId == endStep.Id ? TokenStates.Completed : TokenStates.Cancelled;
                StopTokenWork(t, WorkItemStates.Cancelled);
            }
            foreach (var s in State.Slas.Where(s => !s.Stopped)) StopSla(s);
            foreach (var t in State.Timers.Where(t => t.State == TimerStates.Pending)) t.State = TimerStates.Cancelled;
            State.Steps[endStep.Id].CompletedOn = Now;
            Audit(AuditEvents.CaseClosed, endStep.Id, "result " + State.Result);
        }

        private void FailCase(string reason)
        {
            State.Result = "error";
            State.IsClosed = true;
            State.ClosedOn = Now;
            foreach (var t in State.ActiveTokens.ToList())
            {
                t.State = TokenStates.Cancelled;
                StopTokenWork(t, WorkItemStates.Cancelled);
            }
            foreach (var s in State.Slas.Where(s => !s.Stopped)) StopSla(s);
            foreach (var t in State.Timers.Where(t => t.State == TimerStates.Pending)) t.State = TimerStates.Cancelled;
            Audit(AuditEvents.CaseClosed, null, "result error: " + reason);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Closes work items, step SLAs and timers that belong to the token.</summary>
        private void StopTokenWork(Token token, string itemState, string outcome = null, string userId = null, string comment = null)
        {
            foreach (var w in State.WorkItems.Where(w => w.TokenId == token.Id && w.State == WorkItemStates.Open))
            {
                w.State = itemState;
                w.CompletedOn = Now;
                if (itemState == WorkItemStates.Completed)
                {
                    w.Outcome = outcome;
                    w.CompletedBy = userId;
                    w.Comment = comment;
                }
            }
            foreach (var s in State.Slas.Where(s => s.TokenId == token.Id && !s.Stopped)) StopSla(s);
            foreach (var t in State.Timers.Where(t => t.TokenId == token.Id && t.State == TimerStates.Pending)) t.State = TimerStates.Cancelled;
            foreach (var a in State.Approvals.Where(a => a.TokenId == token.Id)) a.Done = true;
        }

        private void SetStatus(string status)
        {
            if (State.Status == status) return;
            State.Status = status;
        }

        private static string MapStep(ServiceModel target, string stepId)
        {
            return target.StepMapping.TryGetValue(stepId, out var mapped) ? mapped : stepId;
        }

        private void EnsureOpen()
        {
            if (State.IsClosed) throw new WorkflowException("Case " + State.CaseId + " is closed.");
        }

        private WorkItem OpenWorkItem(string id)
        {
            return State.WorkItems.FirstOrDefault(w => w.Id == id && w.State == WorkItemStates.Open)
                   ?? throw new WorkflowException("Work item '" + id + "' is not open on case " + State.CaseId + ".");
        }

        internal TimerRecord ScheduleTimer(string kind, DateTime due, string tokenId, string reference, string arg)
        {
            var timer = new TimerRecord { Id = State.NextId("tm"), Kind = kind, DueOn = due, TokenId = tokenId, Ref = reference, Arg = arg };
            State.Timers.Add(timer);
            return timer;
        }

        /// <summary>Runs after every command: re-evaluates SLA pause rules against the new state.</summary>
        private void AfterCommand()
        {
            if (!State.IsClosed) EvaluateSlaPauses();
        }

        internal void Audit(string evt, string stepId, string detail, string userId = null)
        {
            State.NewAudit.Add(new AuditEntry
            {
                At = Now,
                CaseId = State.CaseId,
                Event = evt,
                StepId = stepId,
                UserId = userId ?? _actingUserId,
                Detail = detail,
                Version = Model.Version,
            });
        }
    }
}
