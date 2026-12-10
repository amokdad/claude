using System;
using System.Collections.Generic;
using System.Linq;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Engine;
using Vsd.Runtime.Engine.State;
using Vsd.Runtime.Tests.Fakes;

namespace Vsd.Runtime.Tests
{
    /// <summary>End-to-end journeys of the reference sample (trade license renewal) on in-memory ports.</summary>
    public class JourneyTests
    {
        private readonly Host _host = new Host(Samples.TradeLicense());

        private CaseState Submit(string caseId = "c1", string region = "North", double years = 1, string risk = "low")
        {
            return _host.Runtime.StartCase(caseId, "tradeLicenseRenewal", null, "applicant-1", Samples.Data(region, years, risk), "submitted", "applicant-1");
        }

        private static WorkItem Open(CaseState s, string stepId) =>
            s.WorkItems.Single(w => w.StepId == stepId && w.State == WorkItemStates.Open);

        [Fact]
        public void Happy_path_without_inspection_closes_with_success()
        {
            var s = Submit();
            Assert.Equal("1.2.0", s.Version);
            Assert.Equal(new[] { "review" }, s.CurrentStepIds);
            Assert.Equal("underReview", s.Status);
            Assert.Equal("uOmar", Open(s, "review").AssigneeUserId); // North round-robin, Layla is out of office
            Assert.Contains(_host.Gateway.Integrations, i => i.ActionId == "verifyIdentity" && (string)i.Body["idNumber"] == "784-1990-1234567-1");
            Assert.Contains(_host.Gateway.Records, r => r.StartsWith("vsd_licenserenewal:"));
            Assert.Contains(_host.Gateway.Notifications, n => n.ActionId == "notifyReceipt" && n.ToApplicant);

            s = _host.Runtime.CompleteStep("c1", "review", "recommend", null, "uOmar");
            Assert.Equal(new[] { "approve" }, s.CurrentStepIds); // default branch of the decision
            var level1 = Open(s, "approve");
            Assert.Equal("l1", level1.ApprovalLevelId);
            Assert.True(level1.ClaimRequired);
            Assert.Equal("teamLicensingManagers", level1.TeamId);

            s = _host.Runtime.Decide("c1", level1.Id, ApprovalDecisions.Approve, null, "uSara");
            Assert.Equal(new[] { "pay" }, s.CurrentStepIds); // fee 1510 <= 3000: no level 2
            Assert.Equal("applicant-1", Open(s, "pay").AssigneeUserId);

            s = _host.Runtime.CompleteStep("c1", "pay", "paid", null, "applicant-1");
            Assert.True(s.IsClosed);
            Assert.Equal("success", s.Result);
            Assert.Equal("completed", s.Status);
            Assert.Equal("2028-01-15T00:00:00.0000000Z", ((Dictionary<string, object>)((Dictionary<string, object>)s.Data["form"])["license"])["vsd_expirydate"]);
            Assert.Contains("tl-certificate.pdf", _host.Gateway.Documents);
            Assert.DoesNotContain(s.Timers, t => t.State == TimerStates.Pending);
            Assert.All(s.Slas, x => Assert.True(x.Stopped));
            Assert.Contains(_host.AuditFor("c1", AuditEvents.CaseClosed), a => a.Contains("success"));
            Assert.Contains(_host.AuditFor("c1", AuditEvents.Claimed), a => a.Contains("uSara"));
        }

        [Fact]
        public void Assignment_by_region_round_robin_least_loaded_and_queue()
        {
            Assert.Equal("uOmar", Open(Submit("n1"), "review").AssigneeUserId);
            Assert.Equal("uYousef", Open(Submit("n2"), "review").AssigneeUserId);
            Assert.Equal("uOmar", Open(Submit("n3"), "review").AssigneeUserId);

            _host.Workload.ExtraLoad["uHuda"] = 3;
            Assert.Equal("uTariq", Open(Submit("s1", "South"), "review").AssigneeUserId);

            var east = Open(Submit("e1", "East"), "review");
            Assert.Null(east.AssigneeUserId);
            Assert.Equal("Licensing managers", east.Queue);
            Assert.True(east.ClaimRequired);
        }

        [Fact]
        public void Wrong_outcome_or_inactive_step_is_rejected()
        {
            Submit();
            Assert.Throws<WorkflowException>(() => _host.Runtime.CompleteStep("c1", "review", "paid", null, "uOmar"));
            Assert.Throws<WorkflowException>(() => _host.Runtime.CompleteStep("c1", "pay", "paid", null, "uOmar"));
            Assert.Equal(new[] { "review" }, _host.Case("c1").CurrentStepIds); // nothing persisted on failure
        }

        [Fact]
        public void Parallel_inspection_and_noc_join_then_approval()
        {
            Submit(risk: "high");
            var s = _host.Runtime.CompleteStep("c1", "review", "recommend", null, "uOmar");
            Assert.Equal(new[] { "inspection", "noc" }, s.CurrentStepIds.OrderBy(x => x));
            Assert.Equal("inspection", s.Status);
            Assert.Equal("uRami", Open(s, "inspection").AssigneeUserId); // least loaded, first on tie
            Assert.True(s.ActiveTokens.Single(t => t.StepId == "noc").AwaitingCallback);
            Assert.Contains(_host.Gateway.Integrations, i => i.ActionId == "requestNoc" && i.Async && (string)i.Body["licenseNo"] == "TL-1001");

            s = _host.Runtime.CompleteStep("c1", "inspection", "pass", null, "uRami");
            Assert.Equal(new[] { "noc" }, s.CurrentStepIds); // waiting at the join for the other branch
            Assert.Contains(_host.AuditFor("c1", AuditEvents.JoinArrived), a => a.Contains("(1/2)"));

            s = _host.Runtime.CompleteIntegration("c1", "noc", "requestNoc", true, new Dictionary<string, object> { ["status"] = "issued" });
            Assert.Equal(new[] { "approve" }, s.CurrentStepIds);
            Assert.Equal("issued", s.Steps["noc"].Outcome);
            Assert.Single(_host.AuditFor("c1", AuditEvents.JoinFired));
        }

        [Fact]
        public void Loop_back_from_a_branch_cancels_the_sibling_branch()
        {
            Submit(risk: "high");
            _host.Runtime.CompleteStep("c1", "review", "recommend", null, "uOmar");
            var s = _host.Runtime.CompleteStep("c1", "inspection", "fail", "Fire exits blocked", "uRami");
            Assert.Equal(new[] { "review" }, s.CurrentStepIds);
            Assert.Equal(2, s.Steps["review"].Visits);
            Assert.Null(s.ActiveTokens.Single().SplitId);
            Assert.Contains(_host.AuditFor("c1", AuditEvents.BranchCancelled), a => a.StartsWith("noc|"));
            Assert.Throws<WorkflowException>(() => _host.Runtime.CompleteIntegration("c1", "noc", "requestNoc", true, null));
        }

        [Fact]
        public void Loop_guard_routes_to_rejected_on_the_fourth_review()
        {
            Submit();
            for (var i = 0; i < 3; i++)
            {
                _host.Runtime.CompleteStep("c1", "review", "returnForInfo", "Upload tenancy contract", "uOmar");
                Assert.Equal("infoRequested", _host.Case("c1").Status);
                _host.Runtime.CompleteStep("c1", "info", "resubmitted", null, "applicant-1");
            }
            var s = _host.Case("c1");
            Assert.True(s.IsClosed);
            Assert.Equal("rejected", s.Result);
            Assert.Single(_host.AuditFor("c1", AuditEvents.LoopExceeded));
            Assert.Contains("tl-rejection.pdf", _host.Gateway.Documents); // onEnter of the rejected end step
            Assert.Contains(_host.Gateway.Notifications, n => n.ActionId == "notifyRejected");
        }

        [Fact]
        public void Revisited_step_returns_to_the_same_reviewer()
        {
            Submit("c1");
            Submit("c2");
            Submit("c3"); // round-robin would pick uYousef next
            _host.Runtime.CompleteStep("c1", "review", "returnForInfo", "Upload contract", "uOmar");
            var s = _host.Runtime.CompleteStep("c1", "info", "resubmitted", null, "applicant-1");
            Assert.Equal("uOmar", Open(s, "review").AssigneeUserId);
        }

        [Fact]
        public void Rejected_outcome_ends_the_case_and_cancels_open_work()
        {
            Submit();
            var s = _host.Runtime.CompleteStep("c1", "review", "reject", "Not eligible", "uOmar");
            Assert.True(s.IsClosed);
            Assert.Equal("rejected", s.Status);
            Assert.DoesNotContain(s.WorkItems, w => w.State == WorkItemStates.Open);
            Assert.Throws<WorkflowException>(() => _host.Runtime.CompleteStep("c1", "review", "recommend", null, "uOmar"));
        }

        [Fact]
        public void Automated_step_failure_retries_then_falls_back()
        {
            var model = Samples.TradeLicense(j =>
            {
                var action = ((List<object>)j["actions"]).Cast<Dictionary<string, object>>().Single(a => (string)a["id"] == "requestNoc");
                action["async"] = false;
            });
            var host = new Host(model);
            host.Gateway.Failing.Add("municipality");
            host.Runtime.StartCase("c1", "tradeLicenseRenewal", null, "applicant-1", Samples.Data(risk: "high"), "submitted", "applicant-1");
            var s = host.Runtime.CompleteStep("c1", "review", "recommend", null, "uOmar");
            Assert.Equal(3, host.Gateway.Integrations.Count(i => i.ActionId == "requestNoc")); // retry.maxAttempts
            Assert.Equal(2, s.ActiveTokens.Count(t => t.StepId == "inspection")); // fallbackStepId on the noc branch
        }

        [Fact]
        public void Synchronous_integration_sets_the_automated_outcome()
        {
            var model = Samples.TradeLicense(j =>
            {
                var action = ((List<object>)j["actions"]).Cast<Dictionary<string, object>>().Single(a => (string)a["id"] == "requestNoc");
                action["async"] = false;
            });
            var host = new Host(model);
            host.Gateway.Responses["municipality"] = new Dictionary<string, object> { ["status"] = "refused" };
            host.Runtime.StartCase("c1", "tradeLicenseRenewal", null, "applicant-1", Samples.Data(risk: "high"), "submitted", "applicant-1");
            var s = host.Runtime.CompleteStep("c1", "review", "recommend", null, "uOmar");
            // refused loops back to review and abandons the inspection branch
            Assert.Equal(new[] { "review" }, s.CurrentStepIds);
            Assert.Equal("refused", s.Steps["noc"].Outcome);
        }
    }
}
