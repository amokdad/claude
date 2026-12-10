using System.Collections.Generic;
using System.Linq;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Engine;
using Vsd.Runtime.Engine.State;
using Vsd.Runtime.Tests.Fakes;

namespace Vsd.Runtime.Tests
{
    public class ApprovalTests
    {
        private static Host HostWith(System.Action<Dictionary<string, object>> edit) => new Host(Samples.TradeLicense(edit));

        private static CaseState ToApproval(Host host, double years = 1)
        {
            // South: the North + 3 years rule would send the case to inspection first.
            host.Runtime.StartCase("c1", "tradeLicenseRenewal", null, "applicant-1", Samples.Data("South", years), "submitted", "applicant-1");
            return host.Runtime.CompleteStep("c1", "review", "recommend", null, "uHuda");
        }

        private static List<WorkItem> OpenApprovals(CaseState s) =>
            s.WorkItems.Where(w => w.StepId == "approve" && w.State == WorkItemStates.Open).ToList();

        [Fact]
        public void Sequential_levels_apply_the_threshold()
        {
            var host = new Host(Samples.TradeLicense());
            var s = ToApproval(host, years: 3); // fee 4510 > 3000 → level 2 applies
            var l1 = OpenApprovals(s).Single();
            Assert.Equal("l1", l1.ApprovalLevelId);

            s = host.Runtime.Decide("c1", l1.Id, ApprovalDecisions.Approve, null, "uSara");
            var l2 = OpenApprovals(s).Single();
            Assert.Equal("l2", l2.ApprovalLevelId);
            Assert.Equal("uKhalid", l2.AssigneeUserId);
            Assert.Equal(new[] { "approve" }, s.CurrentStepIds);

            s = host.Runtime.Decide("c1", l2.Id, ApprovalDecisions.Approve, null, "uKhalid");
            Assert.Equal(new[] { "pay" }, s.CurrentStepIds);
        }

        [Fact]
        public void Reject_needs_a_comment_and_return_goes_back_to_review()
        {
            var host = new Host(Samples.TradeLicense());
            var s = ToApproval(host);
            var l1 = OpenApprovals(s).Single();
            Assert.Throws<WorkflowException>(() => host.Runtime.Decide("c1", l1.Id, ApprovalDecisions.Reject, " ", "uSara"));

            s = host.Runtime.Decide("c1", l1.Id, ApprovalDecisions.Return, "Check activity code", "uSara");
            Assert.Equal(new[] { "review" }, s.CurrentStepIds);
            Assert.Equal("returned", s.Steps["approve"].Outcome);

            s = host.Runtime.CompleteStep("c1", "review", "recommend", null, "uHuda");
            s = host.Runtime.Decide("c1", OpenApprovals(s).Single().Id, ApprovalDecisions.Reject, "Unpaid fines", "uSara");
            Assert.True(s.IsClosed);
            Assert.Equal("rejected", s.Result);
        }

        [Fact]
        public void Parallel_mode_opens_all_levels_and_needs_every_approval()
        {
            var host = HostWith(j =>
            {
                var policy = ((List<object>)j["approvalPolicies"]).Cast<Dictionary<string, object>>().Single(p => (string)p["id"] == "apRenewal");
                policy["mode"] = "parallel";
            });
            var s = ToApproval(host, years: 3);
            var items = OpenApprovals(s);
            Assert.Equal(new[] { "l1", "l2" }, items.Select(i => i.ApprovalLevelId).OrderBy(x => x));

            s = host.Runtime.Decide("c1", items.Single(i => i.ApprovalLevelId == "l2").Id, ApprovalDecisions.Approve, null, "uKhalid");
            Assert.Equal(new[] { "approve" }, s.CurrentStepIds);
            s = host.Runtime.Decide("c1", items.Single(i => i.ApprovalLevelId == "l1").Id, ApprovalDecisions.Approve, null, "uFaisal");
            Assert.Equal(new[] { "pay" }, s.CurrentStepIds);
        }

        private static Host CommitteeHost(System.Action<Dictionary<string, object>> committee = null)
        {
            return HostWith(j =>
            {
                Samples.Step(j, "approve")["approvalPolicyId"] = "apCommittee";
                var policy = ((List<object>)j["approvalPolicies"]).Cast<Dictionary<string, object>>().Single(p => (string)p["id"] == "apCommittee");
                committee?.Invoke((Dictionary<string, object>)policy["committee"]);
            });
        }

        private static string VoteOf(CaseState s, string user) =>
            s.WorkItems.Single(w => w.Kind == WorkItemKinds.Vote && w.AssigneeUserId == user && w.State == WorkItemStates.Open).Id;

        [Fact]
        public void Committee_approves_at_quorum_and_closes_remaining_votes()
        {
            var host = CommitteeHost();
            var s = ToApproval(host);
            Assert.Equal(new[] { "uKhalid", "uMona", "uSara" }, s.WorkItems.Where(w => w.Kind == WorkItemKinds.Vote).Select(w => w.AssigneeUserId).OrderBy(x => x));

            s = host.Runtime.Decide("c1", VoteOf(s, "uSara"), ApprovalDecisions.Approve, null, "uSara");
            Assert.Equal(new[] { "approve" }, s.CurrentStepIds);
            s = host.Runtime.Decide("c1", VoteOf(s, "uMona"), ApprovalDecisions.Approve, null, "uMona");
            Assert.Equal(new[] { "pay" }, s.CurrentStepIds); // quorum count = 2
            Assert.Equal(WorkItemStates.Cancelled, s.WorkItems.Single(w => w.AssigneeUserId == "uKhalid" && w.Kind == WorkItemKinds.Vote).State);
        }

        [Fact]
        public void Committee_any_reject_rejects_immediately()
        {
            var host = CommitteeHost();
            var s = ToApproval(host);
            s = host.Runtime.Decide("c1", VoteOf(s, "uMona"), ApprovalDecisions.Reject, "Legal objection", "uMona");
            Assert.True(s.IsClosed);
            Assert.Equal("rejected", s.Result);
        }

        [Fact]
        public void Committee_tie_is_broken_by_the_chair()
        {
            var host = CommitteeHost(c =>
            {
                c["memberUserIds"] = new List<object> { "uFaisal" }; // plus the 3 team members = 4
                c["quorumType"] = "majority";                        // 3 of 4
                c["rejectRule"] = "majorityReject";
            });
            var s = ToApproval(host);
            s = host.Runtime.Decide("c1", VoteOf(s, "uSara"), ApprovalDecisions.Approve, null, "uSara");
            s = host.Runtime.Decide("c1", VoteOf(s, "uMona"), ApprovalDecisions.Reject, "No", "uMona");
            s = host.Runtime.Decide("c1", VoteOf(s, "uFaisal"), ApprovalDecisions.Reject, "No", "uFaisal");
            Assert.Equal(new[] { "approve" }, s.CurrentStepIds);
            s = host.Runtime.Decide("c1", VoteOf(s, "uKhalid"), ApprovalDecisions.Approve, null, "uKhalid"); // chair
            Assert.Equal(new[] { "pay" }, s.CurrentStepIds);
        }

        [Fact]
        public void Out_of_office_users_are_replaced_by_their_delegate()
        {
            var host = HostWith(j =>
            {
                var strategies = (List<object>)j["assignmentStrategies"];
                strategies.Add(Samples.Obj(("id", "asgLayla"), ("type", "specificUser"), ("userId", "uLayla")));
                Samples.Step(j, "review")["assignmentStrategyId"] = "asgLayla";
            });
            host.Runtime.StartCase("c1", "tradeLicenseRenewal", null, "applicant-1", Samples.Data(), "submitted", "applicant-1");
            Assert.Equal("uYousef", host.Case("c1").WorkItems.Single(w => w.StepId == "review").AssigneeUserId);

            host.Clock.UtcNow = new System.DateTime(2026, 12, 21, 6, 0, 0, System.DateTimeKind.Utc); // back from leave
            host.Runtime.StartCase("c2", "tradeLicenseRenewal", null, "applicant-1", Samples.Data(), "submitted", "applicant-1");
            Assert.Equal("uLayla", host.Case("c2").WorkItems.Single(w => w.StepId == "review").AssigneeUserId);
        }

        [Fact]
        public void Manager_of_submitter_and_fallback_strategy()
        {
            var host = HostWith(j =>
            {
                var strategies = (List<object>)j["assignmentStrategies"];
                strategies.Add(Samples.Obj(("id", "asgMgr"), ("type", "managerOfSubmitter"), ("fallbackStrategyId", "asgDirector")));
                Samples.Step(j, "review")["assignmentStrategyId"] = "asgMgr";
            });
            // uSara's manager is uKhalid
            host.Runtime.StartCase("c1", "tradeLicenseRenewal", null, "uSara", Samples.Data(), "submitted", "uSara");
            Assert.Equal("uKhalid", host.Case("c1").WorkItems.Single(w => w.StepId == "review").AssigneeUserId);
            // an external applicant has no manager → fallback to the director strategy
            host.Runtime.StartCase("c2", "tradeLicenseRenewal", null, "applicant-9", Samples.Data(), "submitted", "applicant-9");
            Assert.Equal("uKhalid", host.Case("c2").WorkItems.Single(w => w.StepId == "review").AssigneeUserId);
        }
    }
}
