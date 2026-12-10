using System;
using System.Collections.Generic;
using System.Linq;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Rules;
using Vsd.Runtime.Engine.State;

namespace Vsd.Runtime.Engine.Engine
{
    /// <summary>Where a work item goes.</summary>
    public sealed class AssignmentResult
    {
        public string UserId;
        public string TeamId;
        public string Queue;
        public bool ClaimRequired;
        public bool Applicant;
        public bool System;
        public string StrategyId;

        public bool IsEmpty => UserId == null && TeamId == null && Queue == null && !Applicant && !System;

        public override string ToString()
        {
            if (Applicant) return "applicant";
            if (System) return "system";
            if (UserId != null) return "user:" + UserId;
            return "queue:" + (Queue ?? TeamId) + (ClaimRequired ? " (claim)" : "");
        }
    }

    /// <summary>
    /// Assignment strategies: specificUser, teamQueue, roundRobin, leastLoaded, byFieldValue,
    /// managerOfSubmitter, previousAssignee, submitter, approvalChain, system, expression.
    /// Out-of-office users are replaced by their delegate when useOutOfOfficeDelegates is on;
    /// an empty result falls back to fallbackStrategyId.
    /// </summary>
    public sealed class AssignmentResolver
    {
        private readonly WorkflowEngine _engine;
        private readonly Ports.IWorkloadProvider _workload;

        internal AssignmentResolver(WorkflowEngine engine, Ports.IWorkloadProvider workload)
        {
            _engine = engine;
            _workload = workload;
        }

        private ServiceModel Model => _engine.Model;
        private CaseState State => _engine.State;

        public AssignmentResult Resolve(string strategyId, string stepId) => Resolve(strategyId, stepId, 0);

        private AssignmentResult Resolve(string strategyId, string stepId, int depth)
        {
            if (strategyId == null) return new AssignmentResult();
            if (depth > 8) throw new WorkflowException("Assignment strategy '" + strategyId + "' nests too deeply.");
            if (!Model.AssignmentStrategies.TryGetValue(strategyId, out var s))
                throw new WorkflowException("Assignment strategy '" + strategyId + "' is not defined.");

            var result = Apply(s, stepId, depth) ?? new AssignmentResult();
            if (result.UserId != null)
            {
                var delegated = ApplyDelegation(result.UserId, s.UseOutOfOfficeDelegates);
                if (delegated == null) result.UserId = null;
                else result.UserId = delegated;
            }
            if (result.IsEmpty && s.FallbackStrategyId != null) return Resolve(s.FallbackStrategyId, stepId, depth + 1);
            if (result.StrategyId == null) result.StrategyId = s.Id;
            return result;
        }

        private AssignmentResult Apply(AssignmentStrategyModel s, string stepId, int depth)
        {
            switch (s.Type)
            {
                case "specificUser":
                    return new AssignmentResult { UserId = s.UserId };
                case "teamQueue":
                    return new AssignmentResult { TeamId = s.TeamId, Queue = s.Queue ?? s.TeamId, ClaimRequired = s.ClaimMode == "claim" };
                case "roundRobin":
                {
                    var members = Available(Members(s));
                    if (members.Count == 0) return null;
                    var index = _workload.NextRoundRobinIndex(Model.ServiceId + ":" + s.Id, members.Count);
                    return new AssignmentResult { UserId = members[((index % members.Count) + members.Count) % members.Count], TeamId = s.TeamId };
                }
                case "leastLoaded":
                {
                    var members = Available(Members(s));
                    if (members.Count == 0) return null;
                    var best = members
                        .Select((u, i) => new { User = u, Order = i, Load = _workload.OpenItemCount(u) + OpenInThisCase(u) })
                        .OrderBy(x => x.Load).ThenBy(x => x.Order).First();
                    return new AssignmentResult { UserId = best.User, TeamId = s.TeamId };
                }
                case "byFieldValue":
                {
                    var value = _engine.Rules.Resolve(s.Field);
                    var row = s.ValueMap.FirstOrDefault(r => !r.IsDefault && RuleValues.AreEqual(value, r.Value))
                              ?? s.ValueMap.FirstOrDefault(r => r.IsDefault);
                    return row == null ? null : Resolve(row.StrategyId, stepId, depth + 1);
                }
                case "managerOfSubmitter":
                    return new AssignmentResult { UserId = ManagerOf(State.SubmitterUserId) };
                case "previousAssignee":
                {
                    string user = null;
                    if (s.PreviousStepId != null && State.Steps.TryGetValue(s.PreviousStepId, out var rec)) user = rec.Assignee ?? rec.CompletedBy;
                    if (user == null)
                        user = State.WorkItems.Where(w => w.StepId == stepId && w.AssigneeUserId != null)
                            .OrderByDescending(w => w.CreatedOn).Select(w => w.CompletedBy ?? w.AssigneeUserId).FirstOrDefault();
                    return new AssignmentResult { UserId = user };
                }
                case "submitter":
                    return new AssignmentResult { Applicant = true, UserId = null };
                case "approvalChain":
                {
                    var last = State.WorkItems.Where(w => w.Kind == WorkItemKinds.Approval && w.StepId == stepId && w.CompletedBy != null)
                        .OrderByDescending(w => w.CompletedOn).Select(w => w.CompletedBy).FirstOrDefault()
                        ?? State.WorkItems.Where(w => w.CompletedBy != null).OrderByDescending(w => w.CompletedOn).Select(w => w.CompletedBy).FirstOrDefault();
                    return new AssignmentResult { UserId = ManagerOf(last) };
                }
                case "system":
                    return new AssignmentResult { System = true };
                case "expression":
                    return new AssignmentResult { UserId = RuleValues.ToText(RuleExpression.Evaluate(s.Expression, _engine.Rules)) };
                default:
                    throw new WorkflowException("Unknown assignment type '" + s.Type + "'.");
            }
        }

        private List<string> Members(AssignmentStrategyModel s)
        {
            var members = new List<string>();
            if (s.TeamId != null && Model.Teams.TryGetValue(s.TeamId, out var team)) members.AddRange(team.MemberUserIds);
            if (s.RoleId != null) members.AddRange(Model.Users.Values.Where(u => u.RoleIds.Contains(s.RoleId)).Select(u => u.Id));
            return members.Distinct().ToList();
        }

        private List<string> Available(List<string> users) => users.Where(u => !IsOutOfOffice(u)).ToList();

        private int OpenInThisCase(string userId) => State.WorkItems.Count(w => w.State == WorkItemStates.Open && w.AssigneeUserId == userId);

        private string ManagerOf(string userId)
        {
            return userId != null && Model.Users.TryGetValue(userId, out var u) ? u.ManagerUserId : null;
        }

        private bool IsOutOfOffice(string userId)
        {
            if (userId == null || !Model.Users.TryGetValue(userId, out var u)) return false;
            var today = _engine.Now.Date;
            if (u.OutOfOfficeFrom == null && u.OutOfOfficeUntil == null) return false;
            return (u.OutOfOfficeFrom == null || u.OutOfOfficeFrom.Value <= today) && (u.OutOfOfficeUntil == null || today <= u.OutOfOfficeUntil.Value);
        }

        /// <summary>Follows out-of-office delegates (up to 5 hops). Returns null if nobody available.</summary>
        public string ApplyDelegation(string userId, bool useDelegates)
        {
            if (!useDelegates) return userId;
            var current = userId;
            for (var hop = 0; hop < 5 && current != null; hop++)
            {
                if (!IsOutOfOffice(current)) return current;
                current = Model.Users[current].DelegateUserId;
            }
            return current != null && !IsOutOfOffice(current) ? current : null;
        }
    }

    public sealed partial class WorkflowEngine
    {
        private AssignmentResolver _assignments;

        public AssignmentResolver Assignments => _assignments ?? (_assignments = new AssignmentResolver(this, _services.Workload));

        internal WorkItem NewWorkItem(Token token, string stepId, string kind)
        {
            var item = new WorkItem { Id = State.NextId("wi"), TokenId = token.Id, StepId = stepId, Kind = kind, CreatedOn = Now };
            State.WorkItems.Add(item);
            return item;
        }

        internal WorkItem CreateWorkItem(Token token, StepModel step, string strategyId, string kind, string levelId)
        {
            var item = NewWorkItem(token, step.Id, kind);
            item.ApprovalLevelId = levelId;
            // A revisited task (e.g. back from "return for info") goes to the person who handled it before,
            // unless they are now out of office. Same rule as the simulator.
            var previous = PreviousHandler(step);
            if (kind == WorkItemKinds.Task && previous != null && Assignments.ApplyDelegation(previous, true) == previous)
            {
                ApplyAssignment(item, new AssignmentResult { UserId = previous, StrategyId = "revisit" });
                return item;
            }
            ApplyAssignment(item, Assignments.Resolve(strategyId, step.Id));
            return item;
        }

        private void ApplyAssignment(WorkItem item, AssignmentResult a)
        {
            item.AssigneeUserId = a.UserId;
            item.TeamId = a.TeamId;
            item.Queue = a.Queue;
            item.ClaimRequired = a.ClaimRequired;
            item.AssignedToApplicant = a.Applicant;
            item.AssignedToSystem = a.System;
            if (a.Applicant) item.AssigneeUserId = State.SubmitterUserId;
            if (item.AssigneeUserId != null) State.StepRecord(item.StepId).Assignee = item.AssigneeUserId;
            Audit(a.IsEmpty ? AuditEvents.Unassigned : AuditEvents.Assigned, item.StepId, item.Id + " -> " + a);
        }

        private string PreviousHandler(StepModel step)
        {
            if (!State.Steps.TryGetValue(step.Id, out var rec) || rec.Visits < 2) return null;
            var last = State.WorkItems.Where(w => w.StepId == step.Id && w.Kind == WorkItemKinds.Task && w.State == WorkItemStates.Completed
                                                  && !w.AssignedToApplicant && !w.AssignedToSystem)
                .OrderByDescending(w => w.CompletedOn).FirstOrDefault();
            var user = last?.CompletedBy ?? last?.AssigneeUserId;
            return user != null && Model.Users.ContainsKey(user) ? user : null;
        }

        /// <summary>Reassigns open work items (escalation or assign action).</summary>
        internal void Reassign(IEnumerable<WorkItem> items, string strategyId, bool escalation)
        {
            foreach (var item in items.ToList())
            {
                ApplyAssignment(item, Assignments.Resolve(strategyId, item.StepId));
                if (escalation)
                {
                    item.Escalated = true;
                    Audit(AuditEvents.Escalated, item.StepId, item.Id + " via " + strategyId);
                }
            }
        }
    }
}
