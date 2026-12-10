using System;
using System.Globalization;
using System.Linq;
using Vsd.Runtime.Engine.Calendar;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Rules;
using Vsd.Runtime.Engine.State;

namespace Vsd.Runtime.Engine.Engine
{
    /// <summary>
    /// SLA clocks and timers. An SLA counts working time on its calendar. It pauses while the case status is in
    /// pauseOnStatuses, while pauseWhen holds, or (case SLA only) after an outcome marked pausesSla until the next
    /// step completes. Warnings fire at atPercent of the target, breach at 100%. Every deadline is a timer row;
    /// the host wakes the case when <see cref="CaseState.NextTimerDue"/> passes.
    /// </summary>
    public sealed partial class WorkflowEngine
    {
        private SlaPolicyModel SlaPolicy(string id)
        {
            if (id != null && Model.SlaPolicies.TryGetValue(id, out var p)) return p;
            throw new WorkflowException("SLA policy '" + id + "' is not defined.");
        }

        internal void StartSla(string policyId, string tokenId, string workItemId, string stepId)
        {
            var policy = SlaPolicy(policyId);
            var cal = WorkingCalendar.For(Model, policy.CalendarId);
            var target = IsoDuration.Parse(policy.Target);
            var sla = new SlaInstance
            {
                Id = State.NextId("sla"),
                PolicyId = policyId,
                TokenId = tokenId,
                WorkItemId = workItemId,
                StepId = stepId,
                StartedOn = Now,
                TargetMinutes = cal.WorkingMinutes(target),
                RunningSince = Now,
                DueOn = cal.Add(Now, target),
            };
            State.Slas.Add(sla);
            Audit(AuditEvents.SlaStarted, stepId, policyId + " due " + sla.DueOn.ToString("o", CultureInfo.InvariantCulture));
            ScheduleSlaTimers(sla, policy, cal);
        }

        private void ScheduleSlaTimers(SlaInstance sla, SlaPolicyModel policy, WorkingCalendar cal)
        {
            foreach (var w in policy.Warnings)
            {
                var key = w.AtPercent.ToString(CultureInfo.InvariantCulture);
                if (sla.WarningsFired.Contains(key)) continue;
                var remaining = sla.TargetMinutes * w.AtPercent / 100.0 - sla.ConsumedMinutes;
                ScheduleTimer(TimerKinds.SlaWarning, cal.AddWorkingMinutes(Now, Math.Max(0, remaining)), sla.TokenId, sla.Id, key);
            }
            if (!sla.Breached)
                ScheduleTimer(TimerKinds.SlaBreach, sla.DueOn, sla.TokenId, sla.Id, null);
        }

        internal void StopSla(SlaInstance sla)
        {
            sla.Stopped = true;
            foreach (var t in State.Timers.Where(t => t.Ref == sla.Id && t.State == TimerStates.Pending)) t.State = TimerStates.Cancelled;
        }

        private void EvaluateSlaPauses()
        {
            var rules = Rules;
            foreach (var sla in State.Slas.Where(s => !s.Stopped).ToList())
            {
                var policy = SlaPolicy(sla.PolicyId);
                var cal = WorkingCalendar.For(Model, policy.CalendarId);
                var pause = (State.Status != null && policy.PauseOnStatuses.Contains(State.Status))
                            || (policy.PauseWhen != null && ConditionEvaluator.Evaluate(policy.PauseWhen, rules))
                            || (sla.TokenId == null && sla.WorkItemId == null && State.SlaPausedByOutcome);
                if (pause && sla.RunningSince != null)
                {
                    sla.ConsumedMinutes += cal.WorkingMinutesBetween(sla.RunningSince.Value, Now);
                    sla.RunningSince = null;
                    foreach (var t in State.Timers.Where(t => t.Ref == sla.Id && t.State == TimerStates.Pending)) t.State = TimerStates.Cancelled;
                    Audit(AuditEvents.SlaPaused, sla.StepId, sla.PolicyId + " after " + Math.Round(sla.ConsumedMinutes) + " working min");
                }
                else if (!pause && sla.RunningSince == null)
                {
                    sla.RunningSince = Now;
                    sla.DueOn = cal.AddWorkingMinutes(Now, Math.Max(0, sla.TargetMinutes - sla.ConsumedMinutes));
                    ScheduleSlaTimers(sla, policy, cal);
                    Audit(AuditEvents.SlaResumed, sla.StepId, sla.PolicyId + " due " + sla.DueOn.ToString("o", CultureInfo.InvariantCulture));
                }
            }
        }

        private void FireTimer(TimerRecord timer)
        {
            Audit(AuditEvents.TimerFired, null, timer.Kind + " " + timer.Ref + (timer.Arg == null ? "" : " " + timer.Arg));
            var token = timer.TokenId == null ? null : State.Token(timer.TokenId);
            switch (timer.Kind)
            {
                case TimerKinds.Boundary:
                {
                    if (token == null || token.State != TokenStates.Active) return;
                    var step = Model.Step(token.StepId);
                    var boundary = step.Timers.FirstOrDefault(b => b.Id == timer.Ref);
                    if (boundary == null) return;
                    RunActions(boundary.Actions, token);
                    if (boundary.Interrupting && token.State == TokenStates.Active && !State.IsClosed)
                    {
                        StopTokenWork(token, WorkItemStates.Cancelled);
                        if (boundary.TargetStepId == null) throw new WorkflowException("Interrupting timer '" + boundary.Id + "' has no targetStepId.");
                        Audit(AuditEvents.TransitionTaken, step.Id, "timer " + boundary.Id + " -> " + boundary.TargetStepId);
                        if (token.SplitId != null) LeaveParallelRegion(token);
                        EnterStep(token, boundary.TargetStepId, null);
                    }
                    return;
                }
                case TimerKinds.StepTimer:
                    if (token != null && token.State == TokenStates.Active) CompleteToken(token, Model.Step(token.StepId).OutcomeIds.FirstOrDefault(), null, null);
                    return;
                case TimerKinds.PaymentWindow:
                    if (token != null && token.State == TokenStates.Active)
                        CompleteToken(token, Model.Step(token.StepId).PaymentFailureOutcomeId, null, "payment window expired");
                    return;
                case TimerKinds.SlaWarning:
                {
                    var sla = State.Slas.FirstOrDefault(s => s.Id == timer.Ref);
                    if (sla == null || sla.Stopped || sla.WarningsFired.Contains(timer.Arg)) return;
                    sla.WarningsFired.Add(timer.Arg);
                    Audit(AuditEvents.SlaWarning, sla.StepId, sla.PolicyId + " at " + timer.Arg + "%");
                    var warning = SlaPolicy(sla.PolicyId).Warnings.FirstOrDefault(w => w.AtPercent.ToString(CultureInfo.InvariantCulture) == timer.Arg);
                    if (warning != null) RunActions(warning.Actions, SlaToken(sla));
                    return;
                }
                case TimerKinds.SlaBreach:
                {
                    var sla = State.Slas.FirstOrDefault(s => s.Id == timer.Ref);
                    if (sla == null || sla.Stopped || sla.Breached) return;
                    sla.Breached = true;
                    Audit(AuditEvents.SlaBreached, sla.StepId, sla.PolicyId);
                    RunActions(SlaPolicy(sla.PolicyId).OnBreach, SlaToken(sla));
                    return;
                }
                case TimerKinds.JoinTimeout:
                {
                    var split = State.Splits.FirstOrDefault(s => s.Id == timer.Ref);
                    if (split == null || split.Closed) return;
                    var joinStep = Model.Step(timer.Arg);
                    var join = State.Joins.FirstOrDefault(j => j.JoinStepId == joinStep.Id && j.SplitId == split.Id);
                    if (join == null)
                    {
                        join = new JoinState { JoinStepId = joinStep.Id, SplitId = split.Id };
                        State.Joins.Add(join);
                    }
                    if (join.Fired) return;
                    switch (joinStep.Join.OnTimeout)
                    {
                        case "fail":
                            FailCase("join " + joinStep.Id + " timed out");
                            return;
                        case "escalate":
                        {
                            var ids = State.ActiveTokens.Where(t => t.SplitId == split.Id).Select(t => t.Id).ToList();
                            var items = State.WorkItems.Where(w => w.State == WorkItemStates.Open && ids.Contains(w.TokenId)).ToList();
                            foreach (var w in items)
                            {
                                w.Escalated = true;
                                Audit(AuditEvents.Escalated, w.StepId, "join " + joinStep.Id + " timed out");
                            }
                            return;
                        }
                        default: // continue with whatever arrived
                            FireJoin(joinStep, split, join, true, "timeout");
                            return;
                    }
                }
            }
        }

        /// <summary>The token an SLA belongs to (for "assignee" recipients and escalations).</summary>
        private Token SlaToken(SlaInstance sla)
        {
            if (sla.TokenId != null) return State.Token(sla.TokenId);
            if (sla.WorkItemId != null)
            {
                var item = State.WorkItems.FirstOrDefault(w => w.Id == sla.WorkItemId);
                if (item != null) return State.Token(item.TokenId);
            }
            return null;
        }
    }
}
