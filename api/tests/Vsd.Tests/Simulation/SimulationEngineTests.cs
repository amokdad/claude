using System.Text.Json.Nodes;
using Vsd.Compiler.Simulation;
using Vsd.Domain.Definition;

namespace Vsd.Tests.Simulation;

public class SimulationEngineTests
{
    // Monday 7 Dec 2026, 09:00 Dubai time.
    private static readonly DateTimeOffset Monday = new(2026, 12, 7, 9, 0, 0, TimeSpan.FromHours(4));

    private static ServiceDefinition Sample() => DefinitionJson.Parse(TestPaths.TradeLicenseRenewal);

    private static SimulationInput Input(string region = "South", int years = 1, string risk = "low", bool premisesChanged = false,
        Dictionary<string, List<string>>? outcomes = null) => new()
    {
        StartAt = Monday,
        Data = new JsonObject
        {
            ["form"] = new JsonObject
            {
                ["renewalPeriodYears"] = years,
                ["premisesChanged"] = premisesChanged,
                ["activity"] = new JsonObject { ["riskLevel"] = risk },
            },
            ["applicant"] = new JsonObject
            {
                ["name"] = "Mariam Haddad",
                ["account"] = new JsonObject { ["region"] = region },
            },
        },
        Outcomes = outcomes,
    };

    private static SimulationResult Run(SimulationInput input, ServiceDefinition? def = null) => SimulationEngine.Run(def ?? Sample(), input);

    private static List<string?> Steps(SimulationResult r) => r.Trace.Where(t => t.Kind != "cancel").Select(t => t.StepId).ToList();

    private static TraceEntry Visit(SimulationResult r, string stepId, int visit = 1) =>
        r.Trace.Single(t => t.StepId == stepId && t.Visit == visit && t.Kind != "cancel");

    private static bool HasReason(TraceEntry e, string code) => e.Reasons.Any(x => x.Code == code);

    [Fact]
    public void Happy_path_with_default_outcomes_completes()
    {
        var r = Run(Input());
        Assert.Equal("completed", r.Status);
        Assert.Equal("success", r.EndResult);
        Assert.Equal("completed", r.EndStepId);
        Assert.Equal(["submit", "review", "needsInspection", "approve", "pay", "issue", "completed"], Steps(r));
        Assert.Equal(["t1", "t5", "t7", "t13", "t14", "t15"], r.Path.TransitionIds);
        Assert.Equal(1510, r.TotalFee);  // 1 × 1500 + knowledge fee 10
        Assert.True(HasReason(Visit(r, "needsInspection"), "decision.default"));
        Assert.All(r.Trace.Where(t => t.OutcomeId is not null && t.StepId is "review" or "approve"), t => Assert.True(t.OutcomeAssumed));

        var submit = Visit(r, "submit");
        Assert.Equal("applicant", submit.Assignee!.Kind);
        Assert.Equal("Mariam Haddad", submit.Assignee.Name);
        Assert.Equal(["verifyIdentity", "createRenewalRecord", "notifyReceipt"], submit.Actions.Select(a => a.ActionId));
        Assert.Equal(["extendExpiry", "generateCertificate", "notifyCompleted"], Visit(r, "issue").Actions.Select(a => a.ActionId));
        Assert.Equal("completed", r.CaseStatus);
    }

    // ---- The three cases the Dataverse runtime tests too (must stay in step with runtime/).

    [Theory]
    [InlineData("North", 3, "low", false, true)]   // region North and 3 years
    [InlineData("North", 2, "low", false, false)]
    [InlineData("South", 1, "high", false, true)]   // var.needsInspection via risk level
    [InlineData("South", 1, "low", true, true)]     // var.needsInspection via premises changed
    [InlineData("South", 3, "low", false, false)]
    public void Decision_t6_matches_runtime(string region, int years, string risk, bool changed, bool inspect)
    {
        var r = Run(Input(region, years, risk, changed));
        var gw = Visit(r, "needsInspection");
        var t6 = gw.Rules.Single(x => x.Id == "t6");
        Assert.Equal(inspect, t6.Matched);
        Assert.Equal(inspect ? "split" : "approve", gw.Next.Single().ToStepId);
        Assert.Equal(inspect ? "t6" : "t7", gw.Next.Single().TransitionId);
    }

    [Theory]
    [InlineData("North", "uOmar", "user")]                       // round-robin, first in rotation
    [InlineData("South", "uHuda", "user")]                       // least loaded, tie → team order
    [InlineData("East", "teamLicensingManagers", "queue")]       // default mapping
    public void Review_by_region_matches_runtime(string region, string expectedId, string kind)
    {
        var review = Visit(Run(Input(region)), "review");
        Assert.Equal(kind, review.Assignee!.Kind);
        Assert.Equal(expectedId, review.Assignee.Id);
        Assert.Contains(review.Reasons, x => x.Code is "assign.byFieldValue" or "assign.byFieldValueDefault");
    }

    [Theory]
    [InlineData(1, "low", false)]   // 1510
    [InlineData(2, "low", true)]    // 3010 > 3000
    [InlineData(1, "high", false)]  // 2260 (inspection path)
    [InlineData(3, "high", true)]   // 5260
    public void Approval_level_two_threshold_matches_runtime(int years, string risk, bool levelTwo)
    {
        var r = Run(Input("South", years, risk));
        var approve = Visit(r, "approve");
        var l2 = approve.Approval!.Single(l => l.LevelId == "l2");
        Assert.Equal(levelTwo, l2.Included);
        Assert.Equal(levelTwo, approve.Rules.Single(x => x.Id == "l2").Matched);
        if (levelTwo)
        {
            Assert.Equal("uKhalid", l2.Assignee!.Id);
            Assert.Equal("approve", approve.Approval!.Single(l => l.LevelId == "l1").Decision);
        }
        Assert.Equal("completed", r.Status);
    }

    // ----

    [Fact]
    public void Parallel_split_and_join_all()
    {
        var r = Run(Input("South", 1, "high"));
        Assert.Equal("completed", r.Status);
        var split = Visit(r, "split");
        Assert.Equal(["inspection", "noc"], split.Next.Select(n => n.ToStepId).OrderBy(x => x));
        Assert.Equal("inspection", Visit(r, "inspection").Branch);
        Assert.Equal("noc", Visit(r, "noc").Branch);
        var join = Visit(r, "join");
        Assert.True(HasReason(join, "join.released"));
        Assert.Equal("2", join.Reasons.Single(x => x.Code == "join.released").Args["arrived"]);
        Assert.Null(join.Branch);
        // Join waits for the slower branch (inspection takes a working day; NOC is instant).
        Assert.Equal(Visit(r, "inspection").CompletedAt, join.EnteredAt);
        Assert.Equal("system", Visit(r, "noc").Assignee!.Kind);
        Assert.Equal(["requestNoc"], Visit(r, "noc").Actions.Select(a => a.ActionId));
        Assert.Contains("t10", r.Path.TransitionIds);
        Assert.Contains("t11", r.Path.TransitionIds);
    }

    [Fact]
    public void Failed_inspection_loops_back_and_cancels_the_other_branch()
    {
        var r = Run(Input("South", 1, "high", outcomes: new() { ["inspection"] = ["fail"] }));
        Assert.Equal("completed", r.Status);
        var insp = Visit(r, "inspection");
        Assert.Equal("fail", insp.OutcomeId);
        Assert.True(HasReason(insp, "parallel.exit"));
        Assert.Contains(r.Trace, t => t.Kind == "cancel" && t.StepId == "join");  // the NOC result was already waiting at the join
        var review2 = Visit(r, "review", 2);
        Assert.Null(review2.Branch);
        Assert.Equal("pass", Visit(r, "inspection", 2).OutcomeId);    // second visit uses the default
        Assert.Equal(1, r.Trace.Count(t => t.StepId == "join" && t.Kind == "step"));
    }

    [Fact]
    public void Return_for_info_goes_back_to_the_same_reviewer_and_resumes_the_sla()
    {
        var r = Run(Input("North", outcomes: new() { ["review"] = ["returnForInfo", "recommend"] }));
        Assert.Equal("completed", r.Status);
        Assert.Equal(["submit", "review", "info", "review", "needsInspection", "approve", "pay", "issue", "completed"], Steps(r));
        var first = Visit(r, "review");
        Assert.False(first.OutcomeAssumed);
        Assert.True(HasReason(first, "sla.paused"));
        var second = Visit(r, "review", 2);
        Assert.Equal(first.Assignee!.Id, second.Assignee!.Id);
        Assert.True(HasReason(second, "assign.sticky"));
        Assert.True(HasReason(second, "sla.resumed"));
        Assert.Equal("infoRequested", Visit(r, "info").Status);
        Assert.True(r.ServiceSla!.PausedMinutes > 0);  // infoRequested pauses the end-to-end SLA
    }

    [Fact]
    public void Loop_guard_routes_to_rejected_after_max_iterations()
    {
        var r = Run(Input(outcomes: new() { ["review"] = ["returnForInfo", "returnForInfo", "returnForInfo", "returnForInfo"] }));
        Assert.Equal("rejected", r.EndStepId);
        Assert.Equal("rejected", r.EndResult);
        var fourth = Visit(r, "review", 4);
        Assert.True(HasReason(fourth, "loop.exceeded"));
        Assert.Equal(["generateRejectionLetter", "notifyRejected"], Visit(r, "rejected").Actions.Select(a => a.ActionId));
    }

    [Fact]
    public void Out_of_office_users_are_skipped_or_delegated()
    {
        // Omar is away with no delegate → skipped; Layla is away until 18 Dec with delegate Yousef.
        var input = Input("North");
        input.OutOfOfficeUserIds = ["uOmar"];
        var review = Visit(Run(input), "review");
        Assert.Equal("uYousef", review.Assignee!.Id);
        Assert.Equal("uLayla", review.Assignee.DelegatedFromUserId);
        Assert.True(HasReason(review, "assign.skipOoo"));
        Assert.True(HasReason(review, "assign.delegate"));

        // After Layla's leave ends she gets the task herself.
        input.StartAt = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.FromHours(4));
        Assert.Equal("uLayla", Visit(Run(input), "review").Assignee!.Id);
    }

    [Fact]
    public void Least_loaded_uses_workload()
    {
        var input = Input("South");
        input.Workload = new() { ["uHuda"] = 5, ["uTariq"] = 1 };
        var review = Visit(Run(input), "review");
        Assert.Equal("uTariq", review.Assignee!.Id);
        Assert.Equal("1", review.Reasons.Single(x => x.Code == "assign.leastLoaded").Args["load"]);
    }

    [Fact]
    public void Automated_fallback_routes_to_the_fallback_step()
    {
        var r = Run(Input("South", 1, "high", outcomes: new() { ["noc"] = ["@fallback"] }));
        var noc = Visit(r, "noc");
        Assert.True(HasReason(noc, "automated.fallback"));
        Assert.Equal("inspection", noc.Next.Single().ToStepId);
        Assert.Null(noc.Next.Single().TransitionId);
        Assert.Equal("completed", r.Status);
    }

    [Fact]
    public void Interrupting_timer_closes_an_unanswered_info_request()
    {
        var input = Input(outcomes: new() { ["review"] = ["returnForInfo"] });
        input.Durations = new() { ["info"] = "P20D" };
        var r = Run(input);
        var info = Visit(r, "info");
        Assert.True(HasReason(info, "timer.interrupt"));
        Assert.Null(info.OutcomeId);
        Assert.Contains(info.Actions, a => a.ActionId == "notifyAutoClosed" && a.Trigger == "timer");
        Assert.Equal("rejected", r.EndStepId);
        // 14 calendar days (no calendar on the timer) after entering the info step.
        Assert.Equal(info.EnteredAt.AddDays(14), info.CompletedAt);
    }

    [Fact]
    public void Sla_due_dates_use_the_working_calendar_and_breaches_fire_actions()
    {
        var r = Run(Input());
        var review = Visit(r, "review");
        // Entered Mon 7 Dec 09:00 (Dubai); 3 working days → Thu 10 Dec 09:00.
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(4)), review.Sla!.DueAt);
        Assert.False(review.Sla.Breached);

        var input = Input();
        input.Durations = new() { ["review"] = "P4D" };
        var late = Visit(Run(input), "review");
        Assert.True(late.Sla!.Breached);
        Assert.Contains(late.Actions, a => a.ActionId == "escalateToManagers" && a.Trigger == "slaBreach");
        Assert.Contains(late.Actions, a => a.ActionId == "notifyAssigneeReminder" && a.Trigger == "slaWarning");
        // Non-interrupting reminder after 2 working days.
        Assert.Contains(late.Actions, a => a.ActionId == "notifyAssigneeReminder" && a.Trigger == "timer");
    }

    [Fact]
    public void Sequential_approval_reject_and_per_level_override()
    {
        var rejected = Run(Input("South", 3, outcomes: new() { ["approve"] = ["rejected"] }));
        var a = Visit(rejected, "approve");
        Assert.Equal("approve", a.Approval!.Single(l => l.LevelId == "l1").Decision);
        Assert.Equal("reject", a.Approval!.Single(l => l.LevelId == "l2").Decision);
        Assert.Equal("rejected", rejected.EndStepId);

        var returned = Run(Input("South", 3, outcomes: new() { ["approve#l1"] = ["returned"] }));
        var b = Visit(returned, "approve");
        Assert.Equal("return", b.Approval!.Single(l => l.LevelId == "l1").Decision);
        Assert.Equal("notNeeded", b.Approval!.Single(l => l.LevelId == "l2").Decision);
        Assert.Equal("returned", b.OutcomeId);
        Assert.Equal("review", b.Next.Single().ToStepId);
        Assert.Equal("completed", returned.Status);  // second approval visit approves by default
    }

    [Fact]
    public void Committee_quorum_and_reject_rule()
    {
        var def = Sample();
        def.Journey.Steps.Single(s => s.Id == "approve").ApprovalPolicyId = "apCommittee";

        var ok = Visit(Run(Input(), def), "approve");
        var votes = ok.Approval!.Single().Votes!;
        Assert.Equal(2, votes.Count(v => v.Vote == "approve"));
        Assert.Equal("approved", ok.OutcomeId);
        Assert.Equal("queue", ok.Assignee!.Kind);

        var no = Run(Input(outcomes: new() { ["approve"] = ["rejected"] }), def);
        Assert.Equal("rejected", Visit(no, "approve").OutcomeId);
        Assert.Equal("rejected", no.EndStepId);

        // Explicit votes: Sara approves, Khalid (chair) rejects → anyReject rejects.
        var split = Run(Input(outcomes: new() { ["approve#uSara"] = ["approved"], ["approve#uKhalid"] = ["rejected"] }), def);
        Assert.Equal("rejected", Visit(split, "approve").OutcomeId);
    }

    [Fact]
    public void Eligibility_is_checked_at_submission()
    {
        var input = Input();
        input.Data!["form"]!["license"] = new JsonObject { ["status"] = "cancelled", ["daysToExpiry"] = 30 };
        var r = Run(input);
        var check = Visit(r, "submit").Rules.Single(x => x.Source == "eligibility");
        Assert.False(check.Matched);
        Assert.Contains(r.Warnings, w => w.Code == "case.notEligible");

        input.Data!["form"]!["license"] = new JsonObject { ["status"] = "active", ["daysToExpiry"] = 30 };
        Assert.True(Visit(Run(input), "submit").Rules.Single(x => x.Source == "eligibility").Matched);
    }

    [Fact]
    public void Missing_transition_reports_stuck()
    {
        var def = Sample();
        def.Journey.Transitions.RemoveAll(t => t.Id == "t14");
        var r = Run(Input(), def);
        Assert.Equal("stuck", r.Status);
        Assert.True(HasReason(Visit(r, "pay"), "transition.none"));
    }

    [Fact]
    public void Endless_loops_stop_at_max_steps()
    {
        var def = Sample();
        def.Journey.Steps.Single(s => s.Id == "review").Loop = null!;
        var input = Input(outcomes: new() { ["review"] = Enumerable.Repeat("returnForInfo", 500).ToList() });
        input.MaxSteps = 40;
        var r = Run(input, def);
        Assert.Equal("maxStepsExceeded", r.Status);
    }

    [Fact]
    public void Variables_and_fees_are_reported()
    {
        var r = Run(Input("North", 2, "high"));
        Assert.Equal(true, r.Variables["needsInspection"]);
        Assert.Equal("North", r.Variables["region"]);
        Assert.Equal(3760d, r.Variables["totalFee"]);  // 3000 + 750 + 10
        Assert.Equal(3760d, r.TotalFee);
        Assert.Contains("3,760", Visit(r, "pay").Reasons.Single(x => x.Code == "payment.invoice").Text);
        Assert.Equal("AED", r.Currency);
    }
}
