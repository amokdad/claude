using System.Globalization;
using System.Text.Json.Nodes;
using Vsd.Compiler.Simulation.Rules;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Simulation;

/// <summary>
/// Runs a sample application through a service definition and returns a step-by-step trace.
/// Nothing is persisted. Semantics (kept identical to the Dataverse runtime):
/// <list type="bullet">
/// <item>Transitions: candidates leave the step with outcomeId null or equal to the outcome and a condition that is
/// null or true; ordered by priority (null last) then document order; isDefault only when nothing else matched.
/// Decisions firstMatch take the first; allMatches and parallelSplit take every match.</item>
/// <item>Loop guard: entering a step for the (maxIterations + 1)th time routes to onExceededStepId.</item>
/// <item>Joins count distinct branches from their split: all, any (first), quorum (n). With cancelRemaining the
/// other branches are cancelled. A loop-back out of a branch cancels its sibling branches.</item>
/// <item>Approvals: levels filtered by "when"; sequential in order (stop at the first non-approve), parallel all at
/// once (any reject rejects), single = first applicable level, committee with quorum, reject rule and chair tie-break.</item>
/// <item>Time: people take <see cref="SimulationInput.DefaultStepDuration"/> per step on the case calendar; SLA due
/// dates use the policy calendar; outcomes with pausesSla resume the step SLA with the time left on the next visit.</item>
/// </list>
/// </summary>
public static class SimulationEngine
{
    public static SimulationResult Run(ServiceDefinition definition, SimulationInput? input = null) =>
        new SimulationRun(definition, input ?? new SimulationInput()).Execute();
}

internal sealed class SimulationRun
{
    private sealed class SplitGroup
    {
        public int Id;
        public string SplitStepId = "";
        public int Expected;
        public DateTime StartedAt;
        public string? ParentBranch;
        public List<Token> Arrived = [];
        public bool Released;
    }

    private sealed class Token
    {
        public int Id;
        public string StepId = "";
        public DateTime Clock;
        public List<SplitGroup> Stack = [];
        public string? Branch;
        public string? ViaTransitionId;
        public List<string> BranchSteps = [];
        /// <summary>Set while a step is being worked on: runs when the step completes (at Clock).</summary>
        public Action? Resume;
    }

    private readonly ServiceDefinition _def;
    private readonly SimulationInput _input;
    private readonly CaseContext _ctx;
    private readonly CaseCalendar _cal;
    private readonly Assigner _assigner;
    private readonly SimulationResult _result = new();
    private readonly Dictionary<string, Step> _steps;
    private readonly List<Token> _pending = [];
    private readonly Dictionary<string, TimeSpan> _pausedSla = [];
    private readonly IsoDuration _defaultDuration;
    private int _nextToken = 1;
    private int _nextGroup = 1;
    private bool _ended;
    private TimeSpan _servicePaused;
    private DateTime _lastClock;

    public SimulationRun(ServiceDefinition def, SimulationInput input)
    {
        _def = def;
        _input = input;
        _ctx = new CaseContext(def, input.Data ?? new JsonObject());
        _cal = new CaseCalendar(def, _ctx.Warn);
        _assigner = new Assigner(def, input, _ctx);
        _steps = (def.Journey?.Steps ?? []).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        _defaultDuration = ParseDuration(input.DefaultStepDuration, "defaultStepDuration") ?? IsoDuration.Parse("P1D");
    }

    private IEnumerable<Transition> Transitions => _def.Journey?.Transitions ?? [];

    public SimulationResult Execute()
    {
        var start = _cal.ToLocal(_input.StartAt ?? DateTimeOffset.UtcNow);
        start = new DateTime(start.Year, start.Month, start.Day, start.Hour, start.Minute, 0);
        _result.StartedAt = _cal.ToOffset(start);
        _result.TimeZone = _cal.TimeZone.Id;
        _lastClock = start;

        var startId = _def.Journey?.StartStepId;
        if (startId is null || !_steps.ContainsKey(startId))
        {
            _result.Status = "invalid";
            _result.Warnings.Add(SimMessages.Create("step.unknown", ("step", startId ?? "(startStepId)")));
            return Finish(start);
        }

        _pending.Add(new Token { Id = _nextToken++, StepId = startId, Clock = start });
        var max = _input.MaxSteps is > 0 ? _input.MaxSteps.Value : 200;
        var processed = 0;
        while (_pending.Count > 0 && !_ended)
        {
            if (++processed > max)
            {
                _result.Status = "maxStepsExceeded";
                _result.Warnings.Add(SimMessages.Create("case.maxSteps", ("max", max)));
                break;
            }
            var token = _pending.OrderBy(t => t.Clock).ThenBy(t => t.Id).First();
            _pending.Remove(token);
            Process(token);
        }

        if (!_ended && _result.Status == "completed")
        {
            _result.Status = "stuck";
            if (!_result.Warnings.Any(w => w.Code == "case.stuck")) _result.Warnings.Add(SimMessages.Create("case.stuck"));
        }
        return Finish(start);
    }

    private SimulationResult Finish(DateTime start)
    {
        _result.FinishedAt = _cal.ToOffset(_lastClock);
        _result.CaseStatus = _ctx.Status;
        var cal = _cal.Default;
        _result.WorkingDays = Math.Round(cal.WorkingTimeBetween(start, _lastClock).TotalHours / Math.Max(1, cal.WorkingDayLength.TotalHours), 2);
        _ctx.Now = _lastClock;
        _result.Variables = _ctx.AllVariables();
        _result.Fees = _ctx.ComputeFees();
        _result.TotalFee = _result.Fees.Where(f => f.Applies).Sum(f => f.Amount + f.Vat);
        _result.Currency = _result.Fees.FirstOrDefault()?.Currency;
        _result.ServiceSla = ServiceSla(start);
        _result.Warnings.AddRange(_ctx.Warnings);
        return _result;
    }

    // ------------------------------------------------------------------ step processing

    private void Process(Token token)
    {
        if (!_steps.TryGetValue(token.StepId, out var step))
        {
            _result.Warnings.Add(SimMessages.Create("step.unknown", ("step", token.StepId)));
            return;
        }
        _ctx.Now = token.Clock;
        if (token.Resume is not null)
        {
            token.Resume();
            return;
        }

        if (step.Type == StepType.ParallelJoin)
        {
            ProcessJoin(token, step);
            return;
        }

        var visit = _ctx.Visits[step.Id] = _ctx.Visits.GetValueOrDefault(step.Id) + 1;
        var entry = NewEntry(token, step, visit);

        if (step.Loop is { } loop && visit > loop.MaxIterations)
        {
            entry.Reasons.Add(SimMessages.Create("loop.exceeded", ("visits", visit), ("max", loop.MaxIterations), ("to", StepName(loop.OnExceededStepId))));
            entry.CompletedAt = entry.EnteredAt;
            Add(entry);
            if (loop.OnExceededStepId is not null) Push(token, null, loop.OnExceededStepId, token.Clock, entry);
            else Stuck(entry);
            return;
        }

        if (step.Status is not null) _ctx.Status = step.Status;
        entry.Status = _ctx.Status;
        var pausesService = ServicePaused();

        Fire(step.OnEnter, "onEnter", entry);

        if (step.Type == StepType.End)
        {
            entry.Kind = "end";
            entry.CompletedAt = entry.EnteredAt;
            var result = step.End?.Result is { } r ? RuleMapping.Camel(r.ToString()) : "success";
            entry.Reasons.Add(SimMessages.Create("case.ended", ("result", result)));
            Add(entry);
            _result.EndStepId = step.Id;
            _result.EndResult = result;
            _ended = true;
            foreach (var other in _pending.ToList()) Cancel(other, "the case ended");
            return;
        }

        var startAt = token.Clock;
        var done = startAt;
        string? outcomeId = null;
        string? forcedTo = null;

        switch (step.Type)
        {
            case StepType.Decision:
            case StepType.ParallelSplit:
                break;

            case StepType.Approval when step.ApprovalPolicyId is not null && Policy(step.ApprovalPolicyId) is { } policy:
                (outcomeId, done) = ProcessApproval(step, policy, visit, startAt, entry);
                break;

            default:
            {
                if (step.AssignmentStrategyId is not null)
                {
                    entry.Assignee = (visit > 1 ? _assigner.Sticky(step.Id, startAt, entry.Reasons) : null)
                        ?? _assigner.Resolve(step.AssignmentStrategyId, step.Id, startAt, entry.Reasons);
                    _assigner.Record(step.Id, entry.Assignee);
                }
                if (step.Type == StepType.Start)
                {
                    entry.Reasons.Insert(0, SimMessages.Create("case.started", ("who", entry.Assignee?.Name ?? _assigner.ApplicantName())));
                    if (visit == 1 && _def.Metadata?.Eligibility is { } eligibility)
                    {
                        var trace = ConditionEvaluator.Evaluate(RuleMapping.ToRule(eligibility), _ctx);
                        entry.Rules.Add(new RuleCheck { Source = "eligibility", Id = "eligibility", Matched = trace.Result, Trace = trace });
                        if (!trace.Result)
                        {
                            var m = SimMessages.Create("case.notEligible");
                            entry.Reasons.Add(m);
                            _result.Warnings.Add(m);
                        }
                    }
                }

                outcomeId = PickOutcome(step, visit, entry);

                if (step.Type == StepType.Automated)
                {
                    var ids = step.Automated?.ActionIds ?? [];
                    foreach (var id in ids) FireOne(new ActionInvocation { ActionId = id }, "automated", entry);
                    if (ids.Count > 0) entry.Reasons.Add(SimMessages.Create("automated.ran", ("count", ids.Count)));
                    if (outcomeId == "@fallback")
                    {
                        forcedTo = step.Automated?.FallbackStepId;
                        entry.Reasons.Add(SimMessages.Create("automated.fallback", ("to", StepName(forcedTo))));
                        outcomeId = null;
                    }
                }
                if (step.Type == StepType.Payment) Invoice(step, entry);
                if (step.Type == StepType.SubProcess)
                    entry.Reasons.Add(SimMessages.Create("subprocess.notSimulated", ("name", step.SubProcess?.SubProcessId ?? step.SubProcess?.ServiceId ?? "")));

                done = Advance(step, startAt, entry);
                break;
            }
        }

        // Boundary timers: the earliest interrupting timer that fires before the step finishes wins.
        foreach (var timer in (step.Timers ?? []).Select(t => (t, at: TimerFireAt(t, startAt))).Where(x => x.at is not null).OrderBy(x => x.at))
        {
            if (timer.at!.Value >= done) continue;
            var t = timer.t;
            if (t.Interrupting == true)
            {
                done = timer.at.Value;
                forcedTo = t.TargetStepId;
                outcomeId = null;
                entry.OutcomeId = null;
                entry.OutcomeLabel = null;
                entry.OutcomeAssumed = false;
                entry.Reasons.Add(SimMessages.Create("timer.interrupt", ("timer", t.Id), ("after", t.After), ("to", StepName(t.TargetStepId))));
                foreach (var a in t.Actions ?? []) FireOne(a, "timer", entry);
                break;
            }
            entry.Reasons.Add(SimMessages.Create("timer.fired", ("timer", t.Id), ("after", t.After)));
            foreach (var a in t.Actions ?? []) FireOne(a, "timer", entry);
        }

        entry.CompletedAt = _cal.ToOffset(done);
        _ctx.Now = done;
        if (step.Type != StepType.Approval || entry.Sla is null) StepSla(step, step.SlaPolicyId, outcomeId, startAt, done, entry);

        if (outcomeId is not null) _ctx.StepOutcome[step.Id] = outcomeId;
        Fire(step.OnExit, "onExit", entry);
        if (pausesService) _servicePaused += _cal.Default.WorkingTimeBetween(startAt, done);
        Add(entry);

        // Leaving the step happens when it completes, so parallel branches interleave in time order.
        void Leave() => LeaveStep(token, step, entry, outcomeId, forcedTo, done);
        if (done <= token.Clock) Leave();
        else _pending.Add(new Token
        {
            Id = _nextToken++, StepId = step.Id, Clock = done, Stack = token.Stack, Branch = token.Branch,
            BranchSteps = token.BranchSteps, ViaTransitionId = token.ViaTransitionId, Resume = Leave,
        });
    }

    private void LeaveStep(Token token, Step step, TraceEntry entry, string? outcomeId, string? forcedTo, DateTime done)
    {
        if (forcedTo is not null)
        {
            Push(token, null, forcedTo, done, entry);
            return;
        }

        var chosen = SelectTransitions(step, outcomeId, entry);
        if (chosen.Count == 0)
        {
            entry.Reasons.Add(SimMessages.Create("transition.none", ("outcome", outcomeId ?? "(none)")));
            Stuck(entry);
            return;
        }

        if (chosen.Count == 1)
        {
            Push(token, chosen[0], chosen[0].To, done, entry);
            return;
        }

        // Several transitions: a parallel region (split, or decision in allMatches mode).
        var group = new SplitGroup { Id = _nextGroup++, SplitStepId = step.Id, Expected = chosen.Count, StartedAt = done, ParentBranch = token.Branch };
        entry.Reasons.Add(SimMessages.Create("split.branches", ("count", chosen.Count), ("steps", string.Join(", ", chosen.Select(c => StepName(c.To))))));
        foreach (var tr in chosen)
        {
            var child = new Token
            {
                Id = _nextToken++, StepId = tr.To, Clock = done, Stack = [.. token.Stack, group],
                Branch = tr.To, ViaTransitionId = tr.Id,
            };
            entry.Next.Add(new TransitionTaken { TransitionId = tr.Id, ToStepId = tr.To });
            PathAdd(tr.Id);
            _pending.Add(child);
        }
    }

    private void ProcessJoin(Token token, Step step)
    {
        var join = step.Join;
        var group = token.Stack.LastOrDefault(g => join?.SplitStepId is null || g.SplitStepId == join.SplitStepId) ?? token.Stack.LastOrDefault();
        if (group is null)
        {
            var visit0 = _ctx.Visits[step.Id] = _ctx.Visits.GetValueOrDefault(step.Id) + 1;
            var pass = NewEntry(token, step, visit0);
            pass.CompletedAt = pass.EnteredAt;
            pass.Reasons.Add(SimMessages.Create("join.noSplit"));
            Add(pass);
            Continue(token, step, token.Clock, pass);
            return;
        }

        if (group.Released)
        {
            Cancel(token, "it arrived after the join had already continued");
            return;
        }

        group.Arrived.Add(token);
        var mode = join?.Mode ?? JoinMode.All;
        var required = mode switch
        {
            JoinMode.Any => 1,
            JoinMode.Quorum => (int)Math.Clamp(join?.Quorum ?? group.Expected, 1, group.Expected),
            _ => group.Expected,
        };
        if (group.Arrived.Count < required) return; // waiting for more branches

        group.Released = true;
        var visit = _ctx.Visits[step.Id] = _ctx.Visits.GetValueOrDefault(step.Id) + 1;
        var entry = NewEntry(token, step, visit);
        entry.Branch = group.ParentBranch;
        entry.CompletedAt = entry.EnteredAt;
        entry.Reasons.Add(SimMessages.Create("join.released", ("mode", RuleMapping.Camel(mode.ToString())), ("arrived", group.Arrived.Count), ("expected", group.Expected)));

        if (join?.Timeout is { } timeout && ParseDuration(timeout, $"{step.Id}.join.timeout") is { } td)
        {
            var limit = _cal.Default.Add(group.StartedAt, td);
            if (token.Clock > limit)
                entry.Reasons.Add(SimMessages.Create("join.timeout", ("timeout", timeout), ("action", join.OnTimeout is { } ot ? RuleMapping.Camel(ot.ToString()) : "continue")));
        }
        Add(entry);

        if (mode != JoinMode.All && join?.CancelRemaining != false)
            foreach (var other in _pending.Where(p => p.Stack.Contains(group)).ToList())
                Cancel(other, "the join already has enough branches");

        var parent = new Token
        {
            Id = _nextToken++, StepId = step.Id, Clock = token.Clock,
            Stack = token.Stack.TakeWhile(g => g != group).ToList(),
            Branch = group.ParentBranch,
        };
        Continue(parent, step, token.Clock, entry);
    }

    private void Continue(Token token, Step step, DateTime at, TraceEntry entry)
    {
        var chosen = SelectTransitions(step, null, entry);
        if (chosen.Count == 0)
        {
            entry.Reasons.Add(SimMessages.Create("transition.none", ("outcome", "(none)")));
            Stuck(entry);
            return;
        }
        Push(token, chosen[0], chosen[0].To, at, entry);
    }

    /// <summary>Moves a token along a transition (or a forced jump when transition is null).</summary>
    private void Push(Token from, Transition? tr, string to, DateTime at, TraceEntry entry)
    {
        entry.Next.Add(new TransitionTaken { TransitionId = tr?.Id, ToStepId = to });
        PathAdd(tr?.Id);
        var next = new Token
        {
            Id = _nextToken++, StepId = to, Clock = at, Stack = from.Stack, Branch = from.Branch, ViaTransitionId = tr?.Id,
            BranchSteps = from.Stack.Count > 0 ? [.. from.BranchSteps, from.StepId] : [],
        };

        // A loop-back to a step outside this branch leaves the parallel region: siblings are cancelled.
        if (tr?.IsLoopBack == true && from.Stack.Count > 0 && !next.BranchSteps.Contains(to))
        {
            var group = from.Stack[^1];
            group.Released = true;
            entry.Reasons.Add(SimMessages.Create("parallel.exit"));
            foreach (var sibling in _pending.Where(p => p.Stack.Contains(group)).Concat(group.Arrived).ToList())
                Cancel(sibling, "another branch looped back");
            next.Stack = from.Stack.Take(from.Stack.Count - 1).ToList();
            next.Branch = group.ParentBranch;
            next.BranchSteps = [];
        }
        _pending.Add(next);
    }

    private void Cancel(Token token, string why)
    {
        _pending.Remove(token);
        _steps.TryGetValue(token.StepId, out var step);
        var entry = new TraceEntry
        {
            Kind = "cancel", StepId = token.StepId, StepType = step is null ? null : RuleMapping.Camel(step.Type.ToString()),
            StepName = step?.Name, Branch = token.Branch, EnteredAt = _cal.ToOffset(token.Clock), CompletedAt = _cal.ToOffset(token.Clock),
            Visit = 0,
        };
        entry.Reasons.Add(SimMessages.Create("parallel.cancelled", ("why", why)));
        Add(entry);
    }

    private void Stuck(TraceEntry entry)
    {
        _result.Status = "stuck";
        entry.Reasons.Add(SimMessages.Create("case.stuck"));
        _ended = true;
    }

    // ------------------------------------------------------------------ transitions

    private List<Transition> SelectTransitions(Step step, string? outcomeId, TraceEntry entry)
    {
        var all = Transitions.Where(t => t.From == step.Id).ToList();
        var candidates = all
            .Select((t, i) => (t, i))
            .Where(x => x.t.OutcomeId is null || x.t.OutcomeId == outcomeId)
            .OrderBy(x => x.t.Priority ?? long.MaxValue).ThenBy(x => x.i)
            .Select(x => x.t)
            .ToList();

        var matched = new List<Transition>();
        foreach (var t in candidates.Where(t => t.IsDefault != true))
        {
            if (t.Condition is null) { matched.Add(t); continue; }
            var trace = ConditionEvaluator.Evaluate(RuleMapping.ToRule(t.Condition), _ctx);
            entry.Rules.Add(new RuleCheck { Source = "transition", Id = t.Id, Label = t.Label, Matched = trace.Result, Trace = trace });
            if (trace.Error is not null) _ctx.Warn(SimMessages.Create("rule.error", ("where", t.Id), ("error", trace.Error)));
            if (trace.Result) matched.Add(t);
        }

        var multi = step.Type == StepType.ParallelSplit || (step.Type == StepType.Decision && step.Decision?.Mode == DecisionMode.AllMatches);
        var isDecision = step.Type == StepType.Decision;

        if (matched.Count == 0)
        {
            var fallback = candidates.Where(t => t.IsDefault == true).Take(multi ? int.MaxValue : 1).ToList();
            if (isDecision && fallback.Count > 0)
                entry.Reasons.Add(SimMessages.Create("decision.default", ("to", StepName(fallback[0].To))));
            return fallback;
        }

        if (multi)
        {
            if (isDecision && matched.Count > 1) entry.Reasons.Add(SimMessages.Create("decision.allMatches", ("count", matched.Count)));
            if (isDecision && matched.Count == 1) entry.Reasons.Add(SimMessages.Create("decision.matched", ("rule", RuleName(matched[0])), ("to", StepName(matched[0].To))));
            return matched;
        }

        if (isDecision) entry.Reasons.Add(SimMessages.Create("decision.matched", ("rule", RuleName(matched[0])), ("to", StepName(matched[0].To))));
        return [matched[0]];
    }

    private static string RuleName(Transition t) => t.Label?.En is { Length: > 0 } l ? $"{t.Id} ({l})" : t.Id;

    // ------------------------------------------------------------------ outcomes, time, SLA

    private string? PickOutcome(Step step, int visit, TraceEntry entry)
    {
        var outcomes = step.Outcomes ?? [];
        string? Default()
        {
            if (step.Type == StepType.Payment && step.Payment?.SuccessOutcomeId is { } ok) return ok;
            return outcomes.FirstOrDefault(o => o.Style == OutcomeStyle.Positive)?.Id ?? outcomes.FirstOrDefault()?.Id;
        }

        var chosen = Chosen(step.Id, visit);
        string? id;
        if (chosen is null)
        {
            id = Default();
            if (id is not null && outcomes.Count > 1)
            {
                entry.OutcomeAssumed = true;
                entry.Reasons.Add(SimMessages.Create("outcome.assumed", ("visit", visit), ("outcome", OutcomeName(step, id))));
            }
        }
        else if (chosen == "@fallback" && step.Type == StepType.Automated && step.Automated?.FallbackStepId is not null)
        {
            return chosen;
        }
        else if (outcomes.Any(o => o.Id == chosen))
        {
            id = chosen;
            entry.Reasons.Add(SimMessages.Create("outcome.chosen", ("outcome", OutcomeName(step, id))));
        }
        else
        {
            id = Default();
            entry.OutcomeAssumed = true;
            entry.Reasons.Add(SimMessages.Create("outcome.invalid", ("outcome", chosen), ("fallback", id is null ? "none" : OutcomeName(step, id))));
        }
        SetOutcome(step, id, entry);
        return id;
    }

    private void SetOutcome(Step step, string? id, TraceEntry entry)
    {
        entry.OutcomeId = id;
        entry.OutcomeLabel = step.Outcomes?.FirstOrDefault(o => o.Id == id)?.Label;
    }

    private string? Chosen(string key, int visit)
    {
        if (_input.Outcomes is null || !_input.Outcomes.TryGetValue(key, out var list) || list is null) return null;
        var i = visit - 1;
        return i < list.Count && !string.IsNullOrWhiteSpace(list[i]) ? list[i] : null;
    }

    private static string OutcomeName(Step step, string id) => step.Outcomes?.FirstOrDefault(o => o.Id == id)?.Label?.En ?? id;

    /// <summary>Time the step takes: explicit per-step duration, the timer, or the default for human steps.</summary>
    private DateTime Advance(Step step, DateTime start, TraceEntry entry)
    {
        if (_input.Durations?.TryGetValue(step.Id, out var custom) == true && ParseDuration(custom, $"durations.{step.Id}") is { } cd)
            return _cal.Default.Add(start, cd);

        switch (step.Type)
        {
            case StepType.Task:
            case StepType.Payment:
            case StepType.Approval:
                return _cal.Default.Add(start, _defaultDuration);
            case StepType.Timer:
            {
                if (ParseDuration(step.Timer?.Duration, $"{step.Id}.timer.duration") is { } d)
                {
                    entry.Reasons.Add(SimMessages.Create("timer.wait", ("duration", d.Text)));
                    return _cal.Get(step.Timer?.CalendarId).Add(start, d);
                }
                if (step.Timer?.Until is { Length: > 0 } until)
                {
                    try
                    {
                        if (RuleValues.TryDate(RuleExpression.Evaluate(until, _ctx), out var u) && u > start)
                        {
                            entry.Reasons.Add(SimMessages.Create("timer.wait", ("duration", "until " + _cal.Format(u))));
                            return u;
                        }
                    }
                    catch (RuleException ex)
                    {
                        _ctx.Warn(SimMessages.Create("rule.error", ("where", step.Id + ".timer.until"), ("error", ex.Message)));
                    }
                }
                return start;
            }
            default:
                return start;
        }
    }

    private DateTime? TimerFireAt(BoundaryTimer t, DateTime start)
    {
        var d = ParseDuration(t.After, $"timer {t.Id}");
        return d is null ? null : _cal.Get(t.CalendarId).Add(start, d);
    }

    private void StepSla(Step step, string? policyId, string? outcomeId, DateTime start, DateTime done, TraceEntry entry)
    {
        var policy = _def.Sla?.Policies?.FirstOrDefault(p => p.Id == policyId);
        if (policy is null) return;
        var target = ParseDuration(policy.Target, $"sla {policy.Id}");
        if (target is null) return;
        var cal = _cal.Get(policy.CalendarId);
        var begin = cal.NextWorkingMoment(start);

        DateTime due;
        TimeSpan total;
        TimeSpan consumedBefore = TimeSpan.Zero;
        var fullDue = cal.Add(begin, target);
        total = cal.WorkingTimeBetween(begin, fullDue);
        if (_pausedSla.Remove(step.Id, out var remaining))
        {
            due = cal.AddWorkingTime(begin, remaining);
            consumedBefore = total - remaining;
            entry.Reasons.Add(SimMessages.Create("sla.resumed", ("policy", policy.Name ?? policy.Id), ("remaining", Math.Round(remaining.TotalHours, 1))));
        }
        else due = fullDue;

        var used = consumedBefore + cal.WorkingTimeBetween(begin, done);
        var info = new SlaInfo
        {
            PolicyId = policy.Id, Name = policy.Name, Target = policy.Target, CalendarId = policy.CalendarId,
            StartedAt = _cal.ToOffset(start), DueAt = _cal.ToOffset(due), CompletedAt = _cal.ToOffset(done),
            Breached = done > due, UsedPercent = total > TimeSpan.Zero ? Math.Round(used / total * 100, 1) : 0,
            PausedMinutes = 0,
        };
        entry.Sla = info;
        entry.Reasons.Add(SimMessages.Create("sla.due", ("policy", policy.Name ?? policy.Id), ("target", policy.Target), ("due", _cal.Format(due))));

        foreach (var w in (policy.Warnings ?? []).OrderBy(w => w.AtPercent))
        {
            if (info.UsedPercent < w.AtPercent) continue;
            entry.Reasons.Add(SimMessages.Create("sla.warning", ("policy", policy.Name ?? policy.Id), ("percent", w.AtPercent)));
            foreach (var a in w.Actions ?? []) FireOne(a, "slaWarning", entry);
        }
        if (info.Breached)
        {
            entry.Reasons.Add(SimMessages.Create("sla.breached", ("policy", policy.Name ?? policy.Id), ("due", _cal.Format(due)), ("done", _cal.Format(done))));
            foreach (var a in policy.OnBreach ?? []) FireOne(a, "slaBreach", entry);
        }

        var outcome = step.Outcomes?.FirstOrDefault(o => o.Id == outcomeId);
        if (outcome?.PausesSla == true && !info.Breached)
        {
            _pausedSla[step.Id] = total - used;
            entry.Reasons.Add(SimMessages.Create("sla.paused", ("policy", policy.Name ?? policy.Id), ("outcome", outcome.Label?.En ?? outcome.Id)));
        }
    }

    private bool ServicePaused()
    {
        var policy = _def.Sla?.Policies?.FirstOrDefault(p => p.Id == _def.Sla?.ServiceSlaPolicyId);
        if (policy is null) return false;
        if (_ctx.Status is not null && policy.PauseOnStatuses?.Contains(_ctx.Status) == true) return true;
        return policy.PauseWhen is not null && ConditionEvaluator.IsTrue(RuleMapping.ToRule(policy.PauseWhen), _ctx);
    }

    private SlaInfo? ServiceSla(DateTime start)
    {
        var policy = _def.Sla?.Policies?.FirstOrDefault(p => p.Id == _def.Sla?.ServiceSlaPolicyId);
        if (policy is null || ParseDuration(policy.Target, $"sla {policy.Id}") is not { } target) return null;
        var cal = _cal.Get(policy.CalendarId);
        var begin = cal.NextWorkingMoment(start);
        var baseDue = cal.Add(begin, target);
        var total = cal.WorkingTimeBetween(begin, baseDue);
        var due = _servicePaused > TimeSpan.Zero ? cal.AddWorkingTime(baseDue, _servicePaused) : baseDue;
        var used = cal.WorkingTimeBetween(begin, _lastClock) - _servicePaused;
        return new SlaInfo
        {
            PolicyId = policy.Id, Name = policy.Name, Target = policy.Target, CalendarId = policy.CalendarId,
            StartedAt = _cal.ToOffset(start), DueAt = _cal.ToOffset(due), CompletedAt = _ended ? _cal.ToOffset(_lastClock) : null,
            Breached = _lastClock > due, PausedMinutes = Math.Round(_servicePaused.TotalMinutes),
            UsedPercent = total > TimeSpan.Zero ? Math.Round(Math.Max(0, used / total * 100), 1) : 0,
        };
    }

    // ------------------------------------------------------------------ approvals

    private ApprovalPolicy? Policy(string id) => _def.ApprovalPolicies?.FirstOrDefault(p => p.Id == id);

    private (string? OutcomeId, DateTime Done) ProcessApproval(Step step, ApprovalPolicy policy, int visit, DateTime start, TraceEntry entry)
    {
        var approveId = policy.ApproveOutcomeId ?? "approved";
        var outcomeId = PickApprovalOutcome(step, policy, visit, entry);
        var kind = KindOf(policy, outcomeId);
        entry.Approval = [];
        var duration = _input.Durations?.TryGetValue(step.Id, out var custom) == true && ParseDuration(custom, $"durations.{step.Id}") is { } cd ? cd : _defaultDuration;

        if (policy.Mode == ApprovalMode.Committee)
            return Committee(step, policy, outcomeId, kind, start, duration, entry);

        var levels = new List<(Level Level, ApprovalLevelTrace Trace)>();
        foreach (var level in policy.Levels ?? [])
        {
            var lt = new ApprovalLevelTrace { LevelId = level.Id, Name = level.Name, Included = true };
            if (level.When is not null)
            {
                lt.When = ConditionEvaluator.Evaluate(RuleMapping.ToRule(level.When), _ctx);
                lt.Included = lt.When.Result;
                entry.Rules.Add(new RuleCheck { Source = "level", Id = level.Id, Label = level.Name, Matched = lt.Included, Trace = lt.When });
                entry.Reasons.Add(SimMessages.Create(lt.Included ? "approval.levelIncluded" : "approval.levelSkipped", ("level", level.Name?.En ?? level.Id)));
            }
            if (policy.Mode == ApprovalMode.Single && levels.Any(l => l.Trace.Included)) lt.Included = false;
            entry.Approval.Add(lt);
            levels.Add((level, lt));
        }

        var included = levels.Where(l => l.Trace.Included).ToList();
        if (included.Count == 0)
        {
            entry.Reasons.Add(SimMessages.Create("approval.noLevels"));
            if (step.AssignmentStrategyId is not null)
            {
                entry.Assignee = _assigner.Resolve(step.AssignmentStrategyId, step.Id, start, entry.Reasons);
                _assigner.Record(step.Id, entry.Assignee);
            }
            return (outcomeId, _cal.Default.Add(start, duration));
        }

        var t = start;
        var final = "approve";
        var parallel = policy.Mode == ApprovalMode.Parallel;
        DateTime done = start;
        for (var i = 0; i < included.Count; i++)
        {
            var (level, lt) = included[i];
            if (!parallel && final != "approve")
            {
                lt.Decision = "notNeeded";
                entry.Reasons.Add(SimMessages.Create("approval.notNeeded", ("level", level.Name?.En ?? level.Id), ("decision", final)));
                continue;
            }
            var at = parallel ? start : t;
            lt.Assignee = _assigner.Resolve(level.AssignmentStrategyId, step.Id, at, entry.Reasons);
            _assigner.Record(step.Id, lt.Assignee);
            entry.Assignee = lt.Assignee;
            var levelOverride = Chosen($"{step.Id}#{level.Id}", visit);
            var decision = levelOverride is not null ? KindOf(policy, levelOverride) : parallel || i == included.Count - 1 ? kind : "approve";
            lt.Decision = decision;
            var levelDone = _cal.Default.Add(at, duration);
            lt.DecidedAt = _cal.ToOffset(levelDone);
            entry.Reasons.Add(SimMessages.Create("approval.levelDecision", ("level", level.Name?.En ?? level.Id), ("user", lt.Assignee.Name ?? "—"), ("decision", decision)));
            if (level.SlaPolicyId is not null) StepSla(step, level.SlaPolicyId, null, at, levelDone, entry);
            t = levelDone;
            if (levelDone > done) done = levelDone;
            if (parallel)
            {
                if (decision == "reject") final = "reject";
                else if (decision == "return" && final != "reject") final = "return";
            }
            else final = decision;
        }

        var resultId = final switch
        {
            "approve" => approveId,
            "reject" => policy.RejectOutcomeId ?? outcomeId,
            "return" => policy.ReturnOutcomeId ?? outcomeId,
            _ => final,
        };
        SetOutcome(step, resultId, entry);
        return (resultId, done);
    }

    private string? PickApprovalOutcome(Step step, ApprovalPolicy policy, int visit, TraceEntry entry)
    {
        var chosen = Chosen(step.Id, visit);
        var id = chosen ?? policy.ApproveOutcomeId ?? step.Outcomes?.FirstOrDefault()?.Id;
        if (chosen is null && id is not null)
        {
            entry.OutcomeAssumed = true;
            entry.Reasons.Add(SimMessages.Create("outcome.assumed", ("visit", visit), ("outcome", OutcomeName(step, id))));
        }
        else if (id is not null) entry.Reasons.Add(SimMessages.Create("outcome.chosen", ("outcome", OutcomeName(step, id))));
        SetOutcome(step, id, entry);
        return id;
    }

    private static string KindOf(ApprovalPolicy policy, string? outcomeId)
    {
        if (outcomeId is null) return "approve";
        if (outcomeId == (policy.ApproveOutcomeId ?? "approved") || outcomeId == "approve") return "approve";
        if (outcomeId == (policy.RejectOutcomeId ?? "rejected") || outcomeId == "reject") return "reject";
        if (outcomeId == (policy.ReturnOutcomeId ?? "returned") || outcomeId == "return") return "return";
        return outcomeId;
    }

    private (string? OutcomeId, DateTime Done) Committee(Step step, ApprovalPolicy policy, string? outcomeId, string kind, DateTime start, IsoDuration duration, TraceEntry entry)
    {
        var c = policy.Committee ?? new Committee();
        var team = _assigner.Team(c.TeamId);
        var members = c.MemberUserIds is { Count: > 0 } m ? m : team?.MemberUserIds ?? [];
        var n = Math.Max(1, members.Count);
        var required = (int)Math.Clamp(c.QuorumType switch
        {
            QuorumType.Count => c.QuorumValue ?? n,
            QuorumType.Majority => n / 2 + 1,
            QuorumType.Percent => Math.Ceiling(n * (c.QuorumValue ?? 100) / 100.0),
            _ => n,
        }, 1, n);
        var rule = c.RejectRule ?? RejectRule.AnyReject;
        var rejectsNeeded = rule switch
        {
            RejectRule.AnyReject => 1,
            RejectRule.MajorityReject => n / 2 + 1,
            _ => required,
        };

        var votes = members.Select(u => new CommitteeVote { UserId = u, Name = _assigner.UserName(u), Vote = "notNeeded", IsChair = u == c.ChairUserId }).ToList();
        var available = votes.Where(v => !_assigner.IsOutOfOffice(v.UserId, start)).ToList();
        foreach (var away in votes.Except(available)) away.Vote = "absent";
        var baseCount = kind switch { "approve" => required, "reject" => rejectsNeeded, _ => 1 };
        var baseVote = kind is "approve" or "reject" or "return" ? kind : "approve";
        foreach (var v in available.Take(baseCount)) v.Vote = baseVote;
        foreach (var v in votes)
            if (Chosen($"{step.Id}#{v.UserId}", _ctx.Visits.GetValueOrDefault(step.Id)) is { } ov) v.Vote = KindOf(policy, ov);

        var approvals = votes.Count(v => v.Vote == "approve");
        var rejects = votes.Count(v => v.Vote == "reject");
        string final;
        if (rejects >= rejectsNeeded) final = "reject";
        else if (approvals >= required) final = "approve";
        else if (approvals == rejects && approvals > 0 && votes.FirstOrDefault(v => v.IsChair) is { } chair && chair.Vote is "approve" or "reject")
        {
            final = chair.Vote;
            entry.Reasons.Add(SimMessages.Create("approval.chairCasting", ("user", chair.Name)));
        }
        else if (votes.Any(v => v.Vote == "return")) final = "return";
        else final = "reject";

        entry.Reasons.Add(SimMessages.Create("approval.committee", ("team", team?.Name ?? c.TeamId ?? "committee"),
            ("approvals", approvals), ("rejects", rejects), ("quorum", required), ("rule", RuleMapping.Camel(rule.ToString())), ("result", final)));
        entry.Assignee = new Assignee { Kind = "queue", Id = team?.Id ?? c.TeamId, Name = team?.Name ?? "Committee", TeamId = team?.Id, StrategyId = policy.Id };
        var done = _cal.Default.Add(start, duration);
        entry.Approval!.Add(new ApprovalLevelTrace
        {
            LevelId = "committee", Included = true, Assignee = entry.Assignee, Decision = final, Votes = votes, DecidedAt = _cal.ToOffset(done),
        });
        var resultId = final switch
        {
            "approve" => policy.ApproveOutcomeId ?? outcomeId,
            "reject" => policy.RejectOutcomeId ?? outcomeId,
            "return" => policy.ReturnOutcomeId ?? outcomeId,
            _ => outcomeId,
        };
        SetOutcome(step, resultId, entry);
        return (resultId, done);
    }

    // ------------------------------------------------------------------ actions, fees

    private void Fire(List<ActionInvocation>? list, string trigger, TraceEntry entry)
    {
        foreach (var a in list ?? []) FireOne(a, trigger, entry);
    }

    private void FireOne(ActionInvocation inv, string trigger, TraceEntry entry)
    {
        var action = _def.Actions?.FirstOrDefault(a => a.Id == inv.ActionId);
        var fired = new ActionFired
        {
            ActionId = inv.ActionId, Name = action?.Name ?? inv.ActionId, Type = action is null ? null : RuleMapping.Camel(action.Type.ToString()),
            Trigger = trigger,
        };
        if (action is null) fired.Detail = "action not defined";
        if (inv.When is not null)
        {
            var trace = ConditionEvaluator.Evaluate(RuleMapping.ToRule(inv.When), _ctx);
            entry.Rules.Add(new RuleCheck { Source = "action", Id = inv.ActionId, Matched = trace.Result, Trace = trace });
            if (!trace.Result)
            {
                fired.Skipped = true;
                fired.Detail = trace.Text;
            }
        }
        entry.Actions.Add(fired);
    }

    private void Invoice(Step step, TraceEntry entry)
    {
        var all = _ctx.ComputeFees();
        var ids = step.Payment?.FeeIds;
        var lines = all.Where(f => f.Applies && (ids is null || ids.Contains(f.FeeId))).ToList();
        foreach (var f in all.Where(f => f.When is not null && (ids is null || ids.Contains(f.FeeId))))
            entry.Rules.Add(new RuleCheck { Source = "fee", Id = f.FeeId, Label = f.Name, Matched = f.Applies, Trace = f.When! });
        var amount = lines.Sum(f => f.Amount + f.Vat);
        var currency = step.Payment?.Currency ?? lines.FirstOrDefault()?.Currency ?? "";
        entry.Reasons.Add(SimMessages.Create("payment.invoice",
            ("amount", amount.ToString("#,0.##", CultureInfo.InvariantCulture)), ("currency", currency),
            ("fees", string.Join(" + ", lines.Select(f => $"{f.Name?.En ?? f.FeeId} {f.Amount.ToString("#,0.##", CultureInfo.InvariantCulture)}")))));
    }

    // ------------------------------------------------------------------ helpers

    private TraceEntry NewEntry(Token token, Step step, int visit) => new()
    {
        StepId = step.Id, StepType = RuleMapping.Camel(step.Type.ToString()), StepName = step.Name, Branch = token.Branch,
        Visit = visit, EnteredAt = _cal.ToOffset(token.Clock), CompletedAt = _cal.ToOffset(token.Clock),
    };

    private void Add(TraceEntry entry)
    {
        entry.Seq = _result.Trace.Count + 1;
        _result.Trace.Add(entry);
        if (entry.StepId is not null && entry.Kind != "cancel" && !_result.Path.StepIds.Contains(entry.StepId)) _result.Path.StepIds.Add(entry.StepId);
        var done = _cal.ToLocal(entry.CompletedAt);
        if (done > _lastClock) _lastClock = done;
    }

    private void PathAdd(string? transitionId)
    {
        if (transitionId is not null && !_result.Path.TransitionIds.Contains(transitionId)) _result.Path.TransitionIds.Add(transitionId);
    }

    private string StepName(string? id) =>
        id is not null && _steps.TryGetValue(id, out var s) ? s.Name?.En ?? id : id ?? "(none)";

    private IsoDuration? ParseDuration(string? text, string where)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (IsoDuration.TryParse(text, out var d) && !d.Negative) return d;
        _ctx.Warn(SimMessages.Create("rule.error", ("where", where), ("error", $"'{text}' is not an ISO 8601 duration")));
        return null;
    }
}
