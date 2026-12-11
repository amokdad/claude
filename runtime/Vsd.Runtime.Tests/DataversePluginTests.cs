using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Vsd.Runtime.Engine.Json;
using Vsd.Runtime.Plugins;
using Vsd.Runtime.Plugins.Dataverse;
using Vsd.Runtime.Tests.Fakes;

namespace Vsd.Runtime.Tests
{
    /// <summary>
    /// The real plug-in classes and Dataverse adapters against an in-memory organization service:
    /// config row → case start → work items with owners → user actions → integration callback → timers → publish.
    /// </summary>
    [Collection("plugins")] // PluginContext.ClockOverride is static
    public class DataversePluginTests : IDisposable
    {
        private static readonly Guid Sara = Guid.Parse("11111111-0000-0000-0000-000000000001");
        private static readonly Guid Rami = Guid.Parse("11111111-0000-0000-0000-000000000002");
        private static readonly Guid Omar = Guid.Parse("11111111-0000-0000-0000-000000000003");
        private static readonly Guid ManagersTeam = Guid.Parse("22222222-0000-0000-0000-000000000001");

        private readonly FakeOrganizationService _org = new FakeOrganizationService();
        private readonly FakeTracing _trace = new FakeTracing();
        private readonly TestClock _clock = new TestClock(Host.Monday10Dubai);

        public DataversePluginTests()
        {
            PluginContext.ClockOverride = _clock;
            _org.Now = () => _clock.UtcNow;
        }

        public void Dispose() => PluginContext.ClockOverride = null;

        private Guid Deploy(string version = "1.2.0", string status = "published", Action<Dictionary<string, object>> edit = null)
        {
            var json = Samples.TradeLicenseJson();
            var v = (Dictionary<string, object>)json["versioning"];
            v["version"] = version;
            v["status"] = status;
            var org = (Dictionary<string, object>)json["org"];
            foreach (var u in ((List<object>)org["users"]).Cast<Dictionary<string, object>>())
            {
                if ((string)u["id"] == "uSara") u["dataverseId"] = Sara.ToString();
                if ((string)u["id"] == "uRami") u["dataverseId"] = Rami.ToString();
                if ((string)u["id"] == "uOmar") u["dataverseId"] = Omar.ToString();
            }
            foreach (var t in ((List<object>)org["teams"]).Cast<Dictionary<string, object>>())
                if ((string)t["id"] == "teamLicensingManagers") t["dataverseId"] = ManagersTeam.ToString();
            edit?.Invoke(json);

            var row = new Entity(RuntimeSchema.Definition.Table);
            row[RuntimeSchema.Definition.ServiceId] = "tradeLicenseRenewal";
            row[RuntimeSchema.Definition.Version] = version;
            row[RuntimeSchema.Definition.Status] = char.ToUpperInvariant(status[0]) + status.Substring(1); // compiler writes the enum name
            row[RuntimeSchema.Definition.Json] = JsonValue.Write(json);
            return _org.Create(row);
        }

        private void Run(PluginBase plugin, Entity target, Guid user, int depth = 1, ParameterCollection inputs = null, ParameterCollection outputs = null)
        {
            var ctx = new FakePluginContext { InitiatingUserId = user, UserId = user, Depth = depth, OutputParameters = outputs ?? new ParameterCollection() };
            if (inputs != null) ctx.InputParameters = inputs;
            if (target != null) ctx.InputParameters["Target"] = target;
            plugin.Execute(new FakeServiceProvider(ctx, _org, _trace));
        }

        private Guid Submit(string risk = "low", double years = 1)
        {
            EnsureBaseline();
            var license = new Entity("vsd_licenserenewal");
            license["vsd_identityverified"] = false;
            license["vsd_fee"] = new Money(0m);
            var licenseId = _org.Create(license);

            var instance = new Entity(RuntimeSchema.Instance.Table);
            instance[RuntimeSchema.Instance.ServiceId] = "tradeLicenseRenewal";
            instance[RuntimeSchema.Instance.RegardingTable] = "vsd_licenserenewal";
            instance[RuntimeSchema.Instance.RegardingId] = licenseId.ToString();
            instance[RuntimeSchema.Instance.SubmitterRef] = "contact:42";
            instance[RuntimeSchema.Instance.StartOutcome] = "submitted";
            instance[RuntimeSchema.Instance.FormData] = JsonValue.Write(Samples.Data(years: years, risk: risk)["form"]);
            var id = _org.Create(instance);
            instance.Id = id;
            Run(new StartCasePlugin(), instance, Guid.NewGuid());
            return id;
        }

        private Entity Instance(Guid id) => _org.All(RuntimeSchema.Instance.Table).Single(e => e.Id == id);

        private Entity OpenItem(string stepId) => _org.All(RuntimeSchema.WorkItem.Table)
            .Single(w => w.GetAttributeValue<string>(RuntimeSchema.WorkItem.StepId) == stepId && w.GetAttributeValue<string>(RuntimeSchema.WorkItem.State) == "open");

        private void Act(Entity item, Guid user, params (string Key, object Value)[] changes)
        {
            var target = new Entity(RuntimeSchema.WorkItem.Table, item.Id);
            foreach (var c in changes) target[c.Key] = c.Value;
            _org.Update(target);
            Run(new WorkItemPlugin(), target, user);
        }

        [Fact]
        public void Start_pins_the_version_and_mirrors_work_items_audit_and_requests()
        {
            var id = Submit();
            var instance = Instance(id);
            Assert.Equal("1.2.0", instance.GetAttributeValue<string>(RuntimeSchema.Instance.Version));
            Assert.Equal("review", instance.GetAttributeValue<string>(RuntimeSchema.Instance.CurrentSteps));
            Assert.Equal("underReview", instance.GetAttributeValue<string>(RuntimeSchema.Instance.Status));
            Assert.False(instance.GetAttributeValue<bool>(RuntimeSchema.Instance.IsClosed));
            Assert.NotNull(instance.GetAttributeValue<DateTime?>(RuntimeSchema.Instance.NextTimerDue));

            // The compiler's case columns on the case record stay in sync.
            var caseRecord = _org.All("vsd_licenserenewal").Single(e => e.Id == Guid.Parse(instance.GetAttributeValue<string>(RuntimeSchema.Instance.RegardingId)));
            Assert.Equal("1.2.0", caseRecord.GetAttributeValue<string>("vsd_serviceversion"));
            Assert.Equal("review", caseRecord.GetAttributeValue<string>("vsd_currentstepid"));
            var statusIds = new List<string> { "submitted", "underReview", "infoRequested", "inspection", "pendingApproval", "pendingPayment", "completed", "rejected" };
            Assert.Equal(RuntimeSchema.StatusOptionValue(statusIds, "underReview"), caseRecord.GetAttributeValue<OptionSetValue>("vsd_casestatus").Value);
            Assert.InRange(caseRecord.GetAttributeValue<OptionSetValue>("vsd_casestatus").Value, 100000000, 100899999);

            // No region on the applicant → default row of byFieldValue → managers queue, owned by the mapped team.
            var review = OpenItem("review");
            Assert.Equal(ManagersTeam, review.GetAttributeValue<EntityReference>("ownerid").Id);
            Assert.True(review.GetAttributeValue<bool>(RuntimeSchema.WorkItem.ClaimRequired));

            var requests = _org.All(RuntimeSchema.ActionRequest.Table);
            Assert.Contains(requests, r => r.GetAttributeValue<string>(RuntimeSchema.ActionRequest.Type) == "integration"
                                          && r.GetAttributeValue<string>(RuntimeSchema.ActionRequest.ActionId) == "verifyIdentity"
                                          && r.GetAttributeValue<int>(RuntimeSchema.ActionRequest.MaxAttempts) == 3);
            Assert.Contains(requests, r => r.GetAttributeValue<string>(RuntimeSchema.ActionRequest.Type) == "notify");
            var renewal = _org.All("vsd_licenserenewal").Single(r => r.Contains(RuntimeSchema.RelatedInstanceLookup));
            Assert.Equal(id, renewal.GetAttributeValue<EntityReference>(RuntimeSchema.RelatedInstanceLookup).Id);

            var audit = _org.All(RuntimeSchema.Audit.Table).Select(a => a.GetAttributeValue<string>(RuntimeSchema.Audit.Event)).ToList();
            Assert.Contains("caseStarted", audit);
            Assert.Contains("stepEntered", audit);
            Assert.Contains("slaStarted", audit);
        }

        [Fact]
        public void A_new_case_record_starts_its_workflow_and_moves_past_the_start_step()
        {
            EnsureBaseline();
            var license = new Entity("vsd_licenserenewal") { ["vsd_identityverified"] = false, ["vsd_fee"] = new Money(0m) };
            license.Id = _org.Create(license);

            Run(new CaseCreatedPlugin("tradeLicenseRenewal", null), license, Sara);

            var instance = _org.All(RuntimeSchema.Instance.Table).Single();
            Assert.Equal("vsd_licenserenewal", instance.GetAttributeValue<string>(RuntimeSchema.Instance.RegardingTable));
            Assert.Equal(license.Id.ToString(), instance.GetAttributeValue<string>(RuntimeSchema.Instance.RegardingId));
            Assert.Equal("submitted", instance.GetAttributeValue<string>(RuntimeSchema.Instance.StartOutcome)); // the start step's only outcome

            // In Dataverse the instance's Create fires StartCasePlugin.
            Run(new StartCasePlugin(), instance, Sara, depth: 2);
            Assert.Equal("review", Instance(instance.Id).GetAttributeValue<string>(RuntimeSchema.Instance.CurrentSteps));
            Assert.Equal("review", _org.All("vsd_licenserenewal").Single(e => e.Id == license.Id).GetAttributeValue<string>("vsd_currentstepid"));
        }

        [Fact]
        public void A_case_step_without_a_service_key_fails_clearly()
        {
            var license = new Entity("vsd_licenserenewal", Guid.NewGuid());
            var ex = Assert.Throws<InvalidPluginExecutionException>(() => Run(new CaseCreatedPlugin(), license, Sara));
            Assert.Contains("service key", ex.Message);
        }

        [Fact]
        public void Back_office_claims_completes_and_approves_through_work_items()
        {
            var id = Submit();
            Act(OpenItem("review"), Sara, (RuntimeSchema.WorkItem.Claim, true), (RuntimeSchema.WorkItem.Outcome, "recommend"));
            Assert.Equal("approve", Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.CurrentSteps));

            var completed = _org.All(RuntimeSchema.WorkItem.Table).Single(w => w.GetAttributeValue<string>(RuntimeSchema.WorkItem.StepId) == "review");
            Assert.Equal("completed", completed.GetAttributeValue<string>(RuntimeSchema.WorkItem.State));
            Assert.Equal(Sara, completed.GetAttributeValue<EntityReference>("ownerid").Id);

            var approval = OpenItem("approve");
            Assert.Equal("approval", approval.GetAttributeValue<string>(RuntimeSchema.WorkItem.Kind));
            Act(approval, Sara, (RuntimeSchema.WorkItem.Decision, "approve"));
            Assert.Equal("pay", Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.CurrentSteps));

            var claimedBy = _org.All(RuntimeSchema.Audit.Table).Where(a => a.GetAttributeValue<string>(RuntimeSchema.Audit.Event) == "claimed")
                .Select(a => a.GetAttributeValue<string>(RuntimeSchema.Audit.UserRef));
            Assert.Contains("uSara", claimedBy);
        }

        [Fact]
        public void Invalid_actions_surface_as_plugin_errors_and_nested_updates_are_ignored()
        {
            Submit();
            var review = OpenItem("review");
            var ex = Assert.Throws<InvalidPluginExecutionException>(() => Act(review, Sara, (RuntimeSchema.WorkItem.Outcome, "paid")));
            Assert.Contains("not defined", ex.Message);

            var target = new Entity(RuntimeSchema.WorkItem.Table, review.Id) { [RuntimeSchema.WorkItem.Outcome] = "recommend" };
            Run(new WorkItemPlugin(), target, Sara, depth: 2);
            Assert.Equal("open", OpenItem("review").GetAttributeValue<string>(RuntimeSchema.WorkItem.State));
        }

        [Fact]
        public void Integration_callback_completes_the_waiting_automated_step()
        {
            var id = Submit(risk: "high");
            Act(OpenItem("review"), Sara, (RuntimeSchema.WorkItem.Claim, true), (RuntimeSchema.WorkItem.Outcome, "recommend"));
            Assert.Equal("inspection,noc", Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.CurrentSteps));
            Act(OpenItem("inspection"), Rami, (RuntimeSchema.WorkItem.Outcome, "pass"));

            var request = _org.All(RuntimeSchema.ActionRequest.Table).Single(r => r.GetAttributeValue<string>(RuntimeSchema.ActionRequest.ActionId) == "requestNoc");
            var update = new Entity(RuntimeSchema.ActionRequest.Table, request.Id)
            {
                [RuntimeSchema.ActionRequest.Status] = RuntimeSchema.ActionRequest.StatusSucceeded,
                [RuntimeSchema.ActionRequest.Response] = "{\"status\":\"issued\",\"nocNumber\":\"N-77\"}",
            };
            _org.Update(update);
            Run(new ActionRequestCallbackPlugin(), update, Guid.Empty);
            Assert.Equal("approve", Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.CurrentSteps));
        }

        [Fact]
        public void Due_timers_custom_api_wakes_cases()
        {
            var id = Submit();
            var outputs = new ParameterCollection();
            Run(new ProcessDueTimersPlugin(), null, Guid.Empty, outputs: outputs);
            Assert.Equal(0, outputs["Processed"]); // nothing due yet

            _clock.UtcNow = Host.Monday10Dubai.AddDays(4); // Friday: review SLA breached (Thursday 10:00)
            Run(new ProcessDueTimersPlugin(), null, Guid.Empty, outputs: outputs);
            Assert.Equal(1, outputs["Processed"]);
            Assert.True(OpenItem("review").GetAttributeValue<bool>(RuntimeSchema.WorkItem.Escalated));
            Assert.True(Instance(id).GetAttributeValue<DateTime?>(RuntimeSchema.Instance.NextTimerDue) > _clock.UtcNow);
        }

        [Fact]
        public void Case_field_updates_are_written_back_to_the_regarding_record()
        {
            Deploy(edit: j =>
            {
                var actions = (List<object>)j["actions"];
                actions.Add(Samples.Obj(("id", "setFee"), ("type", "updateField"),
                    ("updateField", Samples.Obj(("target", "case.vsd_fee"), ("valueExpression", "var.totalFee")))));
                Samples.Step(j, "review")["onEnter"] = new List<object> { Samples.Obj(("actionId", "setFee")) };
            });
            var id = Submit(years: 2);
            var regarding = Guid.Parse(Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.RegardingId));
            var license = _org.All("vsd_licenserenewal").Single(e => e.Id == regarding);
            Assert.Equal(3010m, license.GetAttributeValue<Money>("vsd_fee").Value);
        }

        [Fact]
        public void Publishing_a_version_migrates_running_cases_per_policy()
        {
            var id = Submit();
            var v13 = Deploy("1.3.0", "draft", j => ((Dictionary<string, object>)j["versioning"])["inFlightPolicy"] = "migrateImmediately");
            Assert.Equal("1.2.0", Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.Version));

            var publish = new Entity(RuntimeSchema.Definition.Table, v13) { [RuntimeSchema.Definition.Status] = "published" };
            _org.Update(publish);
            Run(new PublishVersionPlugin(), publish, Guid.Empty);
            Assert.Equal("1.3.0", Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.Version));
        }

        [Fact]
        public void New_cases_take_the_latest_published_version()
        {
            Deploy("1.10.0", "published");
            Deploy("2.0.0", "draft");
            var id = Submit();
            Assert.Equal("1.10.0", Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.Version));
        }

        [Fact]
        public void Active_version_environment_variable_wins()
        {
            Deploy("1.3.0", "published");
            var def = new Entity(RuntimeSchema.EnvironmentVariable.DefinitionTable);
            def[RuntimeSchema.EnvironmentVariable.SchemaName] = "vsd_tradelicenserenewal_activeversion";
            def[RuntimeSchema.EnvironmentVariable.DefaultValue] = "1.3.0";
            var defId = _org.Create(def);
            Assert.Equal("1.3.0", Instance(Submit()).GetAttributeValue<string>(RuntimeSchema.Instance.Version));

            var value = new Entity(RuntimeSchema.EnvironmentVariable.ValueTable);
            value[RuntimeSchema.EnvironmentVariable.DefinitionId] = new EntityReference(RuntimeSchema.EnvironmentVariable.DefinitionTable, defId);
            value[RuntimeSchema.EnvironmentVariable.Value] = "1.2.0";
            _org.Create(value);
            Assert.Equal("1.2.0", Instance(Submit()).GetAttributeValue<string>(RuntimeSchema.Instance.Version));
        }

        // Every test deploys the sample 1.2.0 first.
        private void EnsureBaseline()
        {
            if (!_org.All(RuntimeSchema.Definition.Table).Any(d => d.GetAttributeValue<string>(RuntimeSchema.Definition.Version) == "1.2.0"))
                Deploy();
        }
    
        [Fact]
        public void Inbox_items_carry_their_title_actions_and_request()
        {
            _org.Create(new Entity("queue") { ["name"] = "Licensing managers" });
            Submit();
            var review = OpenItem("review");
            Assert.StartsWith("Review", review.GetAttributeValue<string>(RuntimeSchema.WorkItem.Name));
            Assert.Equal("vsd_licenserenewal", review.GetAttributeValue<string>(RuntimeSchema.WorkItem.RegardingTable));
            var actions = ((List<object>)JsonValue.Parse(review.GetAttributeValue<string>(RuntimeSchema.WorkItem.Actions))).Cast<Dictionary<string, object>>().ToList();
            Assert.Equal("claim", (string)actions[0]["type"]);
            Assert.Contains(actions, a => (string)a["type"] == "outcome" && (string)a["id"] == "returnForInfo" && a["ar"] != null);
            // Queue work also sits in the Dataverse queue with the team's name until it is claimed.
            Assert.Contains(_org.Executed, r => r.RequestName == "AddToQueue");
        }

        [Fact]
        public void Returned_request_shows_the_comment_on_the_portal_and_the_applicant_resubmits()
        {
            var id = Submit();
            Act(OpenItem("review"), Sara, (RuntimeSchema.WorkItem.Claim, true), (RuntimeSchema.WorkItem.Outcome, "returnForInfo"),
                (RuntimeSchema.WorkItem.Comment, "Please upload the new tenancy contract."));
            Assert.Equal("info", Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.CurrentSteps));
            var note = Assert.Single(_org.All("annotation"));
            Assert.Equal("*WEB* Please upload the new tenancy contract.", note.GetAttributeValue<string>("notetext"));

            // The portal's edit form writes the hidden applicant-action column; the plug-in completes the step.
            var caseId = Guid.Parse(Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.RegardingId));
            var update = new Entity("vsd_licenserenewal", caseId) { ["vsd_applicantaction"] = "info:resubmitted|1733900000000" };
            _org.Update(update);
            Run(new ApplicantActionPlugin("tradeLicenseRenewal", null), update, Guid.NewGuid());
            Assert.Equal("review", Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.CurrentSteps));

            // Not waiting on the applicant any more: a second click is refused with a clear message.
            var again = new Entity("vsd_licenserenewal", caseId) { ["vsd_applicantaction"] = "resubmitted|2" };
            var ex = Assert.Throws<InvalidPluginExecutionException>(() => Run(new ApplicantActionPlugin("tradeLicenseRenewal", null), again, Guid.NewGuid()));
            Assert.Contains("not waiting for you", ex.Message);
        }

        [Fact]
        public void Applicant_action_values_parse()
        {
            ApplicantActionPlugin.ParseAction("info:resubmitted|123", out var step, out var outcome);
            Assert.Equal(("info", "resubmitted"), (step, outcome));
            ApplicantActionPlugin.ParseAction("done", out step, out outcome);
            Assert.Equal((null, "done"), (step, outcome));
            ApplicantActionPlugin.ParseAction("viewResult:|9", out step, out outcome);
            Assert.Equal(("viewResult", null), (step, outcome));
        }
}
}
