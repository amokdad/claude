using Vsd.Compiler.Simulation.Rules;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Simulation;

/// <summary>
/// Resolves assignment strategies against the org model. Out-of-office: a user is away when the org
/// model's outOfOffice window covers the time (until is inclusive of that day) or the input lists them.
/// With useOutOfOfficeDelegates (default on, inherited through byFieldValue) an away user's delegate takes
/// the task; without it, team strategies skip away users.
/// </summary>
internal sealed class Assigner(ServiceDefinition def, SimulationInput input, CaseContext ctx)
{
    private readonly Dictionary<string, int> _roundRobin = [];
    private readonly Dictionary<string, int> _assigned = [];
    private readonly HashSet<string> _extraOoo = [.. input.OutOfOfficeUserIds ?? []];
    private readonly Dictionary<string, Assignee> _byStep = [];
    private string? _lastUserId;

    public Assignee Resolve(string? strategyId, string stepId, DateTime at, List<SimMessage> reasons) =>
        Resolve(strategyId, stepId, at, reasons, null, []);

    public User? User(string? id) => def.Org?.Users?.FirstOrDefault(u => u.Id == id);

    public Team? Team(string? id) => def.Org?.Teams?.FirstOrDefault(t => t.Id == id);

    public string UserName(string? id) => User(id)?.Name ?? id ?? "";

    public string ApplicantName()
    {
        foreach (var p in new[] { "applicant.name", "applicant.contact.fullname", "user.name" })
            if (ctx.Lookup(p) is string s && s.Length > 0) return s;
        return "Applicant";
    }

    public bool IsOutOfOffice(string userId, DateTime at)
    {
        if (_extraOoo.Contains(userId)) return true;
        var ooo = User(userId)?.OutOfOffice;
        if (ooo is null) return false;
        if (ooo.From is { } from && at < from.DateTime) return false;
        if (ooo.Until is { } until)
        {
            var end = until.DateTime.TimeOfDay == TimeSpan.Zero ? until.DateTime.Date.AddDays(1) : until.DateTime;
            if (at >= end) return false;
        }
        return true;
    }

    /// <summary>On a revisit (loop-back), the task returns to the user who had it, unless they are now away.</summary>
    public Assignee? Sticky(string stepId, DateTime at, List<SimMessage> reasons)
    {
        if (!_byStep.TryGetValue(stepId, out var previous) || previous.Kind != "user" || previous.Id is null) return null;
        if (IsOutOfOffice(previous.Id, at)) return null;
        reasons.Add(SimMessages.Create("assign.sticky", ("user", previous.Name)));
        return new Assignee { Kind = "user", Id = previous.Id, Name = previous.Name, TeamId = previous.TeamId, StrategyId = previous.StrategyId };
    }

    public void Record(string stepId, Assignee a)
    {
        _byStep[stepId] = a;
        if (a.Id is not null) ctx.StepAssignee[stepId] = a.Id;
        if (a.Kind == "user" && a.Id is not null)
        {
            _assigned[a.Id] = _assigned.GetValueOrDefault(a.Id) + 1;
            _lastUserId = a.Id;
        }
    }

    public int Load(string userId) => (input.Workload?.GetValueOrDefault(userId) ?? 0) + _assigned.GetValueOrDefault(userId);

    private Assignee UserAssignee(string userId, AssignmentStrategy s, string? teamId = null, string? delegatedFrom = null) => new()
    {
        Kind = "user", Id = userId, Name = UserName(userId), TeamId = teamId, StrategyId = s.Id, DelegatedFromUserId = delegatedFrom,
    };

    /// <summary>Applies out-of-office: returns the user, their delegate, or null when they must be skipped.</summary>
    private string? Available(string userId, DateTime at, bool useDelegates, List<SimMessage> reasons)
    {
        if (!IsOutOfOffice(userId, at)) return userId;
        var del = User(userId)?.OutOfOffice?.DelegateUserId;
        if (useDelegates && del is not null && !IsOutOfOffice(del, at))
        {
            reasons.Add(SimMessages.Create("assign.delegate", ("user", UserName(userId)), ("delegate", UserName(del))));
            return del;
        }
        reasons.Add(SimMessages.Create("assign.skipOoo", ("user", UserName(userId))));
        return null;
    }

    private List<string> Members(AssignmentStrategy s, out string teamName)
    {
        var team = Team(s.TeamId);
        if (team is not null)
        {
            teamName = team.Name ?? team.Id;
            return team.MemberUserIds ?? [];
        }
        teamName = s.RoleId ?? s.TeamId ?? s.Id;
        return s.RoleId is null ? [] : (def.Org?.Users ?? []).Where(u => u.RoleIds?.Contains(s.RoleId) == true).Select(u => u.Id).ToList();
    }

    private Assignee Resolve(string? strategyId, string stepId, DateTime at, List<SimMessage> reasons, bool? inheritedDelegates, HashSet<string> visiting)
    {
        var s = def.AssignmentStrategies?.FirstOrDefault(x => x.Id == strategyId);
        if (s is null)
        {
            reasons.Add(SimMessages.Create("assign.none", ("detail", strategyId is null ? "no assignment strategy" : $"strategy {strategyId} not found")));
            return new Assignee();
        }
        if (!visiting.Add(s.Id))
        {
            reasons.Add(SimMessages.Create("assign.none", ("detail", $"strategy {s.Id} refers to itself")));
            return new Assignee { StrategyId = s.Id };
        }

        var useDelegates = s.UseOutOfOfficeDelegates ?? inheritedDelegates ?? true;
        var result = ResolveCore(s, stepId, at, reasons, useDelegates, visiting);

        if (result.Kind == "none" && s.FallbackStrategyId is not null)
        {
            reasons.Add(SimMessages.Create("assign.fallback", ("strategy", s.Name ?? s.Id), ("fallback", StrategyName(s.FallbackStrategyId))));
            result = Resolve(s.FallbackStrategyId, stepId, at, reasons, useDelegates, visiting);
        }
        return result;
    }

    private string StrategyName(string? id) =>
        def.AssignmentStrategies?.FirstOrDefault(x => x.Id == id)?.Name ?? id ?? "";

    private Assignee ResolveCore(AssignmentStrategy s, string stepId, DateTime at, List<SimMessage> reasons, bool useDelegates, HashSet<string> visiting)
    {
        switch (s.Type)
        {
            case AssignmentType.Submitter:
            {
                var who = ApplicantName();
                reasons.Add(SimMessages.Create("assign.submitter", ("who", who)));
                return new Assignee { Kind = "applicant", Id = "applicant", Name = who, StrategyId = s.Id };
            }
            case AssignmentType.System:
                reasons.Add(SimMessages.Create("assign.system"));
                return new Assignee { Kind = "system", Id = "system", Name = "System", StrategyId = s.Id };

            case AssignmentType.SpecificUser:
            {
                if (User(s.UserId) is null)
                {
                    reasons.Add(SimMessages.Create("assign.none", ("detail", $"user {s.UserId} not in the org model")));
                    return new Assignee { StrategyId = s.Id };
                }
                reasons.Add(SimMessages.Create("assign.specificUser", ("user", UserName(s.UserId))));
                var u = Available(s.UserId!, at, useDelegates, reasons);
                if (u is null)
                {
                    reasons.RemoveAt(reasons.Count - 1);
                    reasons.Add(SimMessages.Create("assign.oooNoDelegate", ("user", UserName(s.UserId))));
                    return UserAssignee(s.UserId!, s);
                }
                return UserAssignee(u, s, delegatedFrom: u == s.UserId ? null : s.UserId);
            }

            case AssignmentType.RoundRobin:
            {
                var members = Members(s, out var teamName);
                if (members.Count == 0) break;
                var ptr = _roundRobin.GetValueOrDefault(s.Id);
                for (var k = 0; k < members.Count; k++)
                {
                    var idx = (ptr + k) % members.Count;
                    var candidate = members[idx];
                    var u = Available(candidate, at, useDelegates, reasons);
                    if (u is null) continue;
                    _roundRobin[s.Id] = idx + 1;
                    reasons.Insert(Math.Max(0, reasons.Count - (u == candidate ? 0 : 1)),
                        SimMessages.Create("assign.roundRobin", ("team", teamName), ("user", UserName(candidate))));
                    return UserAssignee(u, s, s.TeamId, u == candidate ? null : candidate);
                }
                reasons.Add(SimMessages.Create("assign.none", ("detail", $"everyone in {teamName} is out of office")));
                return new Assignee { StrategyId = s.Id };
            }

            case AssignmentType.LeastLoaded:
            {
                var members = Members(s, out var teamName);
                if (members.Count == 0) break;
                var available = members.Where(m => !IsOutOfOffice(m, at)).ToList();
                foreach (var away in members.Except(available))
                    reasons.Add(SimMessages.Create("assign.skipOoo", ("user", UserName(away))));
                if (available.Count == 0)
                {
                    reasons.Add(SimMessages.Create("assign.none", ("detail", $"everyone in {teamName} is out of office")));
                    return new Assignee { StrategyId = s.Id };
                }
                var pick = available.OrderBy(Load).ThenBy(members.IndexOf).First();
                reasons.Add(SimMessages.Create("assign.leastLoaded", ("team", teamName), ("user", UserName(pick)), ("load", Load(pick))));
                return UserAssignee(pick, s, s.TeamId);
            }

            case AssignmentType.TeamQueue:
            {
                var team = Team(s.TeamId);
                var queue = s.Queue ?? team?.Name ?? s.TeamId ?? s.Id;
                reasons.Add(SimMessages.Create("assign.teamQueue", ("queue", queue)));
                return new Assignee { Kind = "queue", Id = s.TeamId ?? s.Id, Name = queue, TeamId = s.TeamId, StrategyId = s.Id };
            }

            case AssignmentType.ByFieldValue:
            {
                var value = ctx.Resolve(s.Field ?? "");
                var map = s.ValueMap ?? [];
                var hit = map.FirstOrDefault(m => m.IsDefault != true && RuleValues.AreEqual(value, RuleMapping.FromJson(m.Value)));
                var isDefault = hit is null;
                hit ??= map.FirstOrDefault(m => m.IsDefault == true);
                if (hit is null)
                {
                    reasons.Add(SimMessages.Create("assign.none", ("detail", $"{s.Field} = {RuleValues.Format(value)} matched no mapping and there is no default")));
                    return new Assignee { StrategyId = s.Id };
                }
                reasons.Add(SimMessages.Create(isDefault ? "assign.byFieldValueDefault" : "assign.byFieldValue",
                    ("field", s.Field), ("value", RuleValues.Format(value)), ("strategy", StrategyName(hit.StrategyId))));
                return Resolve(hit.StrategyId, stepId, at, reasons, useDelegates, visiting);
            }

            case AssignmentType.ManagerOfSubmitter:
            {
                var submitterId = ctx.Lookup("user.id") as string ?? ctx.Lookup("applicant.userId") as string;
                var managerId = ctx.Lookup("user.managerUserId") as string ?? User(submitterId)?.ManagerUserId;
                if (managerId is null || User(managerId) is null)
                {
                    reasons.Add(SimMessages.Create("assign.none", ("detail", "the submitter's manager is unknown (set user.id or user.managerUserId in the sample data)")));
                    return new Assignee { StrategyId = s.Id };
                }
                reasons.Add(SimMessages.Create("assign.manager", ("user", UserName(managerId))));
                var u = Available(managerId, at, useDelegates, reasons) ?? managerId;
                return UserAssignee(u, s, delegatedFrom: u == managerId ? null : managerId);
            }

            case AssignmentType.PreviousAssignee:
            {
                var prev = s.PreviousStepId is not null ? ctx.StepAssignee.GetValueOrDefault(s.PreviousStepId) : _lastUserId;
                if (prev is null || User(prev) is null)
                {
                    reasons.Add(SimMessages.Create("assign.none", ("detail", "no previous assignee yet")));
                    return new Assignee { StrategyId = s.Id };
                }
                reasons.Add(SimMessages.Create("assign.previous", ("step", s.PreviousStepId ?? "the previous step"), ("user", UserName(prev))));
                return UserAssignee(prev, s);
            }

            case AssignmentType.Expression:
            {
                object? v;
                try { v = RuleExpression.Evaluate(s.Expression ?? "", ctx); }
                catch (RuleException ex)
                {
                    reasons.Add(SimMessages.Create("rule.error", ("where", s.Id), ("error", ex.Message)));
                    return new Assignee { StrategyId = s.Id };
                }
                var text = RuleValues.Format(v);
                reasons.Add(SimMessages.Create("assign.expression", ("value", text)));
                var user = def.Org?.Users?.FirstOrDefault(u => u.Id == text || u.Name == text);
                if (user is not null)
                {
                    var u = Available(user.Id, at, useDelegates, reasons) ?? user.Id;
                    return UserAssignee(u, s, delegatedFrom: u == user.Id ? null : user.Id);
                }
                var team = def.Org?.Teams?.FirstOrDefault(t => t.Id == text || t.Name == text);
                if (team is not null) return new Assignee { Kind = "queue", Id = team.Id, Name = team.Name ?? team.Id, TeamId = team.Id, StrategyId = s.Id };
                if (def.AssignmentStrategies?.Any(x => x.Id == text) == true) return Resolve(text, stepId, at, reasons, useDelegates, visiting);
                reasons.Add(SimMessages.Create("assign.none", ("detail", $"{text} is not a user, team or strategy")));
                return new Assignee { StrategyId = s.Id };
            }

            case AssignmentType.ApprovalChain:
                reasons.Add(SimMessages.Create("assign.none", ("detail", "approval chain strategies are resolved by the approval step's policy")));
                return new Assignee { StrategyId = s.Id };
        }

        reasons.Add(SimMessages.Create("assign.none", ("detail", $"strategy {s.Id} has no team members")));
        return new Assignee { StrategyId = s.Id };
    }
}
