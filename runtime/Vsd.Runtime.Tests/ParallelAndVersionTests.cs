using System;
using System.Collections.Generic;
using System.Linq;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Json;
using Vsd.Runtime.Engine.State;
using Vsd.Runtime.Tests.Fakes;

namespace Vsd.Runtime.Tests
{
    public class ParallelAndVersionTests
    {
        /// <summary>start → split → (a | b | c) → join(mode) → after → end</summary>
        private static ServiceModel ThreeBranches(string joinJson, string version = "1.0.0")
        {
            var json = @"{
              ""metadata"": { ""id"": ""par"" },
              ""versioning"": { ""version"": """ + version + @""", ""status"": ""published"" },
              ""journey"": {
                ""startStepId"": ""start"",
                ""steps"": [
                  { ""id"": ""start"", ""type"": ""start"", ""outcomes"": [{ ""id"": ""go"" }] },
                  { ""id"": ""split"", ""type"": ""parallelSplit"" },
                  { ""id"": ""a"", ""type"": ""task"", ""outcomes"": [{ ""id"": ""done"" }] },
                  { ""id"": ""b"", ""type"": ""task"", ""outcomes"": [{ ""id"": ""done"" }] },
                  { ""id"": ""c"", ""type"": ""task"", ""outcomes"": [{ ""id"": ""done"" }] },
                  { ""id"": ""join"", ""type"": ""parallelJoin"", ""join"": " + joinJson + @" },
                  { ""id"": ""after"", ""type"": ""task"", ""outcomes"": [{ ""id"": ""done"" }] },
                  { ""id"": ""end"", ""type"": ""end"", ""end"": { ""result"": ""success"" } }
                ],
                ""transitions"": [
                  { ""id"": ""t0"", ""from"": ""start"", ""to"": ""split"", ""outcomeId"": ""go"" },
                  { ""id"": ""ta"", ""from"": ""split"", ""to"": ""a"" },
                  { ""id"": ""tb"", ""from"": ""split"", ""to"": ""b"" },
                  { ""id"": ""tc"", ""from"": ""split"", ""to"": ""c"", ""condition"": { ""op"": ""compare"", ""left"": ""form.withC"", ""operator"": ""eq"", ""right"": true } },
                  { ""id"": ""ja"", ""from"": ""a"", ""to"": ""join"" },
                  { ""id"": ""jb"", ""from"": ""b"", ""to"": ""join"" },
                  { ""id"": ""jc"", ""from"": ""c"", ""to"": ""join"" },
                  { ""id"": ""tj"", ""from"": ""join"", ""to"": ""after"" },
                  { ""id"": ""te"", ""from"": ""after"", ""to"": ""end"" }
                ]
              }
            }";
            return ServiceModel.Parse(json);
        }

        private static Host Start(ServiceModel model, bool withC = true)
        {
            var host = new Host(model);
            var data = new Dictionary<string, object> { ["form"] = new Dictionary<string, object> { ["withC"] = withC } };
            host.Runtime.StartCase("p1", "par", null, "u1", data, "go", "u1");
            return host;
        }

        [Fact]
        public void Conditional_branches_and_join_all()
        {
            var host = Start(ThreeBranches(@"{ ""mode"": ""all"", ""splitStepId"": ""split"" }"), withC: false);
            Assert.Equal(new[] { "a", "b" }, host.Case("p1").CurrentStepIds.OrderBy(x => x));
            host.Runtime.CompleteStep("p1", "a", "done", null, "u1");
            Assert.Equal(new[] { "b" }, host.Case("p1").CurrentStepIds);
            var s = host.Runtime.CompleteStep("p1", "b", "done", null, "u1");
            Assert.Equal(new[] { "after" }, s.CurrentStepIds);
            Assert.Null(s.ActiveTokens.Single().SplitId);
        }

        [Fact]
        public void Quorum_join_cancels_the_remaining_branch()
        {
            var host = Start(ThreeBranches(@"{ ""mode"": ""quorum"", ""quorum"": 2, ""splitStepId"": ""split"", ""cancelRemaining"": true }"));
            host.Runtime.CompleteStep("p1", "c", "done", null, "u1");
            var s = host.Runtime.CompleteStep("p1", "a", "done", null, "u1");
            Assert.Equal(new[] { "after" }, s.CurrentStepIds);
            Assert.Equal(WorkItemStates.Cancelled, s.WorkItems.Single(w => w.StepId == "b").State);
        }

        [Fact]
        public void Any_join_without_cancel_lets_late_branches_finish_quietly()
        {
            var host = Start(ThreeBranches(@"{ ""mode"": ""any"", ""splitStepId"": ""split"" }"));
            var s = host.Runtime.CompleteStep("p1", "b", "done", null, "u1");
            Assert.Equal(new[] { "a", "after", "c" }, s.CurrentStepIds.OrderBy(x => x));
            s = host.Runtime.CompleteStep("p1", "a", "done", null, "u1");
            Assert.Equal(new[] { "after", "c" }, s.CurrentStepIds.OrderBy(x => x));
            Assert.Contains(host.AuditFor("p1", AuditEvents.JoinArrived), a => a.Contains("late branch"));
            Assert.Single(host.AuditFor("p1", AuditEvents.JoinFired));
        }

        [Fact]
        public void Join_timeout_continue_and_fail()
        {
            var host = Start(ThreeBranches(@"{ ""mode"": ""all"", ""splitStepId"": ""split"", ""timeout"": ""P2D"", ""onTimeout"": ""continue"" }"));
            host.Runtime.CompleteStep("p1", "a", "done", null, "u1");
            host.Clock.Advance(TimeSpan.FromDays(2));
            var s = host.Runtime.ProcessDueTimers("p1");
            Assert.Equal(new[] { "after" }, s.CurrentStepIds);
            Assert.Contains(host.AuditFor("p1", AuditEvents.JoinFired), a => a.StartsWith("join|timeout"));

            var failing = Start(ThreeBranches(@"{ ""mode"": ""all"", ""splitStepId"": ""split"", ""timeout"": ""P2D"", ""onTimeout"": ""fail"" }"));
            failing.Clock.Advance(TimeSpan.FromDays(3));
            s = failing.Runtime.ProcessDueTimers("p1");
            Assert.True(s.IsClosed);
            Assert.Equal("error", s.Result);
        }

        [Fact]
        public void Sample_join_timeout_escalates_open_branch_work()
        {
            var host = new Host(Samples.TradeLicense());
            host.Runtime.StartCase("c1", "tradeLicenseRenewal", null, "applicant-1", Samples.Data(risk: "high"), "submitted", "applicant-1");
            host.Runtime.CompleteStep("c1", "review", "recommend", null, "uOmar");
            host.Clock.Advance(TimeSpan.FromDays(5));
            var s = host.Runtime.ProcessDueTimers("c1");
            Assert.True(s.WorkItems.Single(w => w.StepId == "inspection").Escalated);
            Assert.Equal(new[] { "inspection", "noc" }, s.CurrentStepIds.OrderBy(x => x));
        }

        // ---------------------------------------------------------------- versions

        private static ServiceModel SampleV(string version, string policy, bool renameReview = false)
        {
            return Samples.TradeLicense(j =>
            {
                var v = (Dictionary<string, object>)j["versioning"];
                v["inFlightPolicy"] = policy;
                if (!renameReview) return;
                v["stepMapping"] = new List<object> { Samples.Obj(("fromStepId", "review"), ("toStepId", "review2")) };
                Samples.Step(j, "review")["id"] = "review2";
                foreach (var t in Samples.Transitions(j).Cast<Dictionary<string, object>>())
                {
                    if ((string)t["from"] == "review") t["from"] = "review2";
                    if ((string)t["to"] == "review") t["to"] = "review2";
                }
            }, version);
        }

        [Fact]
        public void Cases_stay_pinned_to_their_version()
        {
            var host = new Host(SampleV("1.2.0", "finishOnOriginal"));
            host.Runtime.StartCase("old", "tradeLicenseRenewal", null, "a", Samples.Data(), "submitted", "a");
            host.Definitions.Add(SampleV("1.3.0", "finishOnOriginal", renameReview: true));
            host.Runtime.StartCase("new", "tradeLicenseRenewal", null, "a", Samples.Data(), "submitted", "a");

            Assert.Equal("1.3.0", host.Case("new").Version);
            Assert.Equal(new[] { "review2" }, host.Case("new").CurrentStepIds);

            var s = host.Runtime.ApplyPublishedVersion("old", "1.3.0");
            Assert.Equal("1.2.0", s.Version);
            s = host.Runtime.CompleteStep("old", "review", "recommend", null, "uOmar");
            Assert.Equal("1.2.0", s.Version);
            Assert.Equal(new[] { "approve" }, s.CurrentStepIds);
        }

        [Fact]
        public void Migrate_immediately_remaps_running_steps()
        {
            var host = new Host(SampleV("1.2.0", "finishOnOriginal"));
            host.Runtime.StartCase("c1", "tradeLicenseRenewal", null, "a", Samples.Data(), "submitted", "a");
            host.Definitions.Add(SampleV("1.3.0", "migrateImmediately", renameReview: true));

            var s = host.Runtime.ApplyPublishedVersion("c1", "1.3.0");
            Assert.Equal("1.3.0", s.Version);
            Assert.Equal(new[] { "review2" }, s.CurrentStepIds);
            Assert.Equal("review2", s.WorkItems.Single(w => w.State == WorkItemStates.Open).StepId);
            Assert.Contains(host.AuditFor("c1", AuditEvents.VersionMigrated), a => a.Contains("1.2.0 -> 1.3.0"));

            s = host.Runtime.CompleteStep("c1", "review2", "recommend", null, "uOmar");
            Assert.Equal(new[] { "approve" }, s.CurrentStepIds);
        }

        [Fact]
        public void Migrate_at_next_step_switches_on_the_next_transition()
        {
            var host = new Host(SampleV("1.2.0", "finishOnOriginal"));
            host.Runtime.StartCase("c1", "tradeLicenseRenewal", null, "a", Samples.Data(), "submitted", "a");
            host.Definitions.Add(SampleV("1.3.0", "migrateAtNextStep", renameReview: true));

            var s = host.Runtime.ApplyPublishedVersion("c1", "1.3.0");
            Assert.Equal("1.2.0", s.Version);
            Assert.Equal("1.3.0", s.PendingMigrationVersion);

            s = host.Runtime.CompleteStep("c1", "review", "returnForInfo", "x", "uOmar");
            Assert.Equal("1.3.0", s.Version);
            Assert.Null(s.PendingMigrationVersion);
            s = host.Runtime.CompleteStep("c1", "info", "resubmitted", null, "a");
            Assert.Equal(new[] { "review2" }, s.CurrentStepIds);
        }

        [Fact]
        public void State_survives_a_json_round_trip()
        {
            var host = new Host(Samples.TradeLicense());
            host.Runtime.StartCase("c1", "tradeLicenseRenewal", null, "applicant-1", Samples.Data(risk: "high"), "submitted", "applicant-1");
            host.Runtime.CompleteStep("c1", "review", "recommend", null, "uOmar");
            var json = host.Cases.Rows["c1"];
            Assert.Equal(json, CaseState.FromJson(json).ToJson());
            Assert.IsType<Dictionary<string, object>>(JsonValue.Parse(json));
        }
    }
}
