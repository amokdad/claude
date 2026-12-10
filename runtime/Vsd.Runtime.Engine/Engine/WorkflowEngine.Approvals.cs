using System;
using System.Collections.Generic;
using System.Linq;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Rules;
using Vsd.Runtime.Engine.State;

namespace Vsd.Runtime.Engine.Engine
{
    public static class ApprovalDecisions
    {
        public const string Approve = "approve";
        public const string Reject = "reject";
        public const string Return = "return";
    }

    /// <summary>
    /// Approval steps: single, sequential (levels in order, each level only when its "when" holds),
    /// parallel (all applicable levels at once) and committee (one vote item per member, quorum + reject rule,
    /// chair breaks ties).
    /// </summary>
    public sealed partial class WorkflowEngine
    {
        /// <summary>Records a decision on an approval or committee-vote work item.</summary>
        public void Decide(string workItemId, string decision, string comment)
        {
            EnsureOpen();
            var item = OpenWorkItem(workItemId);
            if (item.Kind != WorkItemKinds.Approval && item.Kind != WorkItemKinds.Vote)
                throw new WorkflowException("Work item '" + workItemId + "' is not an approval.");
            var approval = State.Approvals.FirstOrDefault(a => a.TokenId == item.TokenId && !a.Done)
                           ?? throw new WorkflowException("No running approval for work item '" + workItemId + "'.");
            var policy = Policy(approval.PolicyId);
            if (decision != ApprovalDecisions.Approve && decision != ApprovalDecisions.Reject && decision != ApprovalDecisions.Return)
                throw new WorkflowException("Unknown approval decision '" + decision + "'.");
            if (decision == ApprovalDecisions.Reject && policy.RequireCommentOnReject && string.IsNullOrWhiteSpace(comment))
                throw new WorkflowException("A comment is required to reject.");
            if (decision == ApprovalDecisions.Return && policy.ReturnOutcomeId == null)
                throw new WorkflowException("Approval policy '" + policy.Id + "' does not allow returning.");
            if (item.ClaimRequired && item.AssigneeUserId == null) Claim(item.Id);

            var voter = _actingUserId ?? item.AssigneeUserId;
            item.State = WorkItemStates.Completed;
            item.Outcome = decision;
            item.CompletedBy = voter;
            item.Comment = comment;
            item.CompletedOn = Now;
            foreach (var s in State.Slas.Where(s => s.WorkItemId == item.Id && !s.Stopped)) StopSla(s);
            Audit(AuditEvents.ApprovalDecision, item.StepId, decision + (item.ApprovalLevelId == null ? "" : " at level " + item.ApprovalLevelId), voter);

            var token = State.Token(item.TokenId);
            if (policy.Mode == "committee")
            {
                approval.Votes[voter ?? item.Id] = decision;
                var verdict = CommitteeVerdict(policy, approval);
                if (verdict != null) FinishApproval(token, approval, policy, verdict, comment);
            }
            else if (decision != ApprovalDecisions.Approve)
            {
                FinishApproval(token, approval, policy, decision, comment);
            }
            else if (policy.Mode == "parallel")
            {
                var open = State.WorkItems.Any(w => w.TokenId == token.Id && w.Kind == WorkItemKinds.Approval && w.State == WorkItemStates.Open);
                if (!open) FinishApproval(token, approval, policy, ApprovalDecisions.Approve, comment);
            }
            else
            {
                approval.CurrentIndex++;
                if (approval.CurrentIndex < approval.Levels.Count) CreateLevelItem(token, approval, policy);
                else FinishApproval(token, approval, policy, ApprovalDecisions.Approve, comment);
            }
            AfterCommand();
        }

        private ApprovalPolicyModel Policy(string id)
        {
            if (id != null && Model.ApprovalPolicies.TryGetValue(id, out var p)) return p;
            throw new WorkflowException("Approval policy '" + id + "' is not defined.");
        }

        private void StartApproval(Token token, StepModel step)
        {
            var policy = Policy(step.ApprovalPolicyId);
            var approval = new ApprovalState { TokenId = token.Id, PolicyId = policy.Id };
            State.Approvals.Add(approval);
            if (policy.Mode == "committee")
            {
                var c = policy.Committee ?? throw new WorkflowException("Committee policy '" + policy.Id + "' has no committee.");
                var members = new List<string>(c.MemberUserIds);
                if (c.TeamId != null && Model.Teams.TryGetValue(c.TeamId, out var team))
                    members.AddRange(team.MemberUserIds);
                approval.Members = members.Distinct().ToList();
                if (approval.Members.Count == 0) throw new WorkflowException("Committee '" + policy.Id + "' has no members.");
                foreach (var member in approval.Members)
                {
                    var assignee = Assignments.ApplyDelegation(member, true);
                    var item = NewWorkItem(token, step.Id, WorkItemKinds.Vote);
                    item.AssigneeUserId = assignee;
                    Audit(AuditEvents.Assigned, step.Id, "vote " + item.Id + " -> " + assignee);
                }
                return;
            }

            var rules = Rules;
            approval.Levels = policy.Levels.Where(l => ConditionEvaluator.Evaluate(l.When, rules)).Select(l => l.Id).ToList();
            if (approval.Levels.Count == 0)
            {
                Audit(AuditEvents.ApprovalDecision, step.Id, "no applicable level: auto-approved");
                FinishApproval(token, approval, policy, ApprovalDecisions.Approve, null);
                return;
            }
            if (policy.Mode == "single") approval.Levels = approval.Levels.Take(1).ToList();
            if (policy.Mode == "parallel")
            {
                for (approval.CurrentIndex = 0; approval.CurrentIndex < approval.Levels.Count; approval.CurrentIndex++)
                    CreateLevelItem(token, approval, policy);
                approval.CurrentIndex = 0;
            }
            else
            {
                CreateLevelItem(token, approval, policy);
            }
        }

        private void CreateLevelItem(Token token, ApprovalState approval, ApprovalPolicyModel policy)
        {
            var level = policy.Levels.First(l => l.Id == approval.Levels[approval.CurrentIndex]);
            var item = CreateWorkItem(token, Model.Step(token.StepId), level.AssignmentStrategyId, WorkItemKinds.Approval, level.Id);
            if (level.SlaPolicyId != null) StartSla(level.SlaPolicyId, null, item.Id, token.StepId);
        }

        /// <summary>Returns approve / reject when the committee has decided, otherwise null.</summary>
        private static string CommitteeVerdict(ApprovalPolicyModel policy, ApprovalState approval)
        {
            var c = policy.Committee;
            var n = approval.Members.Count;
            var approvals = approval.Votes.Values.Count(v => (v as string) == ApprovalDecisions.Approve);
            var rejects = approval.Votes.Values.Count(v => (v as string) == ApprovalDecisions.Reject);
            var majority = n / 2 + 1;
            int quorum;
            switch (c.QuorumType)
            {
                case "count": quorum = (int)Math.Min(n, Math.Max(1, c.QuorumValue ?? majority)); break;
                case "percent": quorum = (int)Math.Min(n, Math.Max(1, Math.Ceiling(n * (c.QuorumValue ?? 50) / 100.0))); break;
                case "all": quorum = n; break;
                default: quorum = majority; break;
            }

            switch (c.RejectRule)
            {
                case "quorumReject": if (rejects >= quorum) return ApprovalDecisions.Reject; break;
                case "majorityReject": if (rejects >= majority) return ApprovalDecisions.Reject; break;
                default: if (rejects > 0) return ApprovalDecisions.Reject; break;
            }
            if (approvals >= quorum) return ApprovalDecisions.Approve;

            if (approval.Votes.Count < n) return null;
            // Everyone voted and neither rule was met: a tie goes to the chair, anything else is a rejection.
            if (approvals == rejects && c.ChairUserId != null && approval.Votes.TryGetValue(c.ChairUserId, out var chairVote))
                return (chairVote as string) == ApprovalDecisions.Approve ? ApprovalDecisions.Approve : ApprovalDecisions.Reject;
            return ApprovalDecisions.Reject;
        }

        private void FinishApproval(Token token, ApprovalState approval, ApprovalPolicyModel policy, string decision, string comment)
        {
            approval.Done = true;
            foreach (var w in State.WorkItems.Where(w => w.TokenId == token.Id && w.State == WorkItemStates.Open))
            {
                w.State = WorkItemStates.Cancelled;
                w.CompletedOn = Now;
            }
            var outcome = decision == ApprovalDecisions.Approve ? policy.ApproveOutcomeId
                : decision == ApprovalDecisions.Reject ? policy.RejectOutcomeId
                : policy.ReturnOutcomeId;
            CompleteToken(token, outcome, _actingUserId, comment);
        }
    }
}
