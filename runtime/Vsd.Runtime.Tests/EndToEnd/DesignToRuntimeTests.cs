using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.Xrm.Sdk;
using Vsd.Compiler;
using Vsd.Compiler.Components;
using Vsd.Compiler.Deployment;
using Vsd.Compiler.Generators.Runtime;
using Vsd.Compiler.Simulation;
using Vsd.Compiler.Validation;
using Vsd.Domain.Definition;
using Vsd.Runtime.Engine.Json;
using Vsd.Runtime.Plugins;
using Vsd.Runtime.Plugins.Dataverse;
using Vsd.Runtime.Tests.Fakes;
using JsonValue = Vsd.Runtime.Engine.Json.JsonValue;

namespace Vsd.Runtime.Tests.EndToEnd
{
    /// <summary>
    /// Trade License Renewal from design to running cases, across modules:
    /// definition → validate → simulate → compile → plan (empty environment) → apply the compiled runtime config row
    /// and environment variable to an in-memory Dataverse → real plug-ins run the case → the path, status choice
    /// values and case columns match what the designer and the simulator said.
    /// </summary>
    [Collection("plugins")]
    public class DesignToRuntimeTests : IDisposable
    {
        private static readonly Guid Sara = Guid.Parse("11111111-0000-0000-0000-000000000001");
        private static readonly Guid Rami = Guid.Parse("11111111-0000-0000-0000-000000000002");
        private static readonly Guid Omar = Guid.Parse("11111111-0000-0000-0000-000000000003");
        private static readonly Guid Khalid = Guid.Parse("11111111-0000-0000-0000-000000000004");
        private static readonly Guid ManagersTeam = Guid.Parse("22222222-0000-0000-0000-000000000001");

        private readonly FakeOrganizationService _org = new FakeOrganizationService();
        private readonly TestClock _clock = new TestClock(Host.Monday10Dubai);

        public DesignToRuntimeTests()
        {
            PluginContext.ClockOverride = _clock;
            _org.Now = () => _clock.UtcNow;
        }

        public void Dispose() => PluginContext.ClockOverride = null;

        /// <summary>The designer's document: the sample with Dataverse ids filled in by the Org tab, published.</summary>
        private static ServiceDefinition Design()
        {
            var json = Samples.TradeLicenseJson();
            ((Dictionary<string, object>)json["versioning"])["status"] = "published";
            var org = (Dictionary<string, object>)json["org"];
            var ids = new Dictionary<string, Guid> { ["uSara"] = Sara, ["uRami"] = Rami, ["uOmar"] = Omar, ["uKhalid"] = Khalid };
            foreach (var u in ((List<object>)org["users"]).Cast<Dictionary<string, object>>())
                if (ids.TryGetValue((string)u["id"], out var id)) u["dataverseId"] = id.ToString();
            foreach (var t in ((List<object>)org["teams"]).Cast<Dictionary<string, object>>())
                if ((string)t["id"] == "teamLicensingManagers") t["dataverseId"] = ManagersTeam.ToString();
            return DefinitionJson.Parse(JsonValue.Write(json));
        }

        private static JsonObject SampleInput(string risk, double years) => (JsonObject)JsonNode.Parse(JsonValue.Write(Samples.Data(years: years, risk: risk)));

        private IReadOnlyList<DeploymentComponent> CompileAndDeploy(ServiceDefinition def)
        {
            var compiled = new ServiceCompiler(Vsd.Compiler.DependencyInjection.AllGenerators()).Compile(def);
            Assert.True(compiled.Success, string.Join("; ", compiled.Issues.Select(i => i.Message)));
            var components = compiled.Components;

            // A first deploy to an empty environment creates everything and blocks on nothing that the runtime needs.
            var plan = DeploymentPlanner.Plan(def.Metadata.Id, def.Versioning.Version, "dev", components, Array.Empty<DeploymentComponent>(), LiveState.Unknown);
            Assert.DoesNotContain(plan.Warnings, w => w.Severity == PlanSeverity.Blocking);
            var created = plan.Changes.Where(c => c.Action == ChangeAction.Create).Select(c => c.Kind + ":" + c.Key).ToHashSet();
            foreach (var table in new[] { RuntimeSchema.Definition.Table, RuntimeSchema.Instance.Table, RuntimeSchema.WorkItem.Table, RuntimeSchema.Audit.Table, RuntimeSchema.ActionRequest.Table, RuntimeSchema.Counter.Table })
                Assert.Contains("table:" + table, created);

            // What the Deploy tab writes: the config row (same mapping as DataverseDeploymentTarget) and the active version.
            var record = components.Single(c => c.Kind == "configRecord");
            var row = new Entity(RuntimePlatform.RecordTable(record));
            foreach (var kv in RuntimePlatform.ToColumns(record)) row[kv.Key] = kv.Value;
            _org.Create(row);

            var activeVersion = components.Single(c => c.Kind == "environmentVariable" && c.Key == RuntimeSchema.EnvironmentVariable.ActiveVersion("vsd", def.Metadata.Id));
            var envVar = new Entity(RuntimeSchema.EnvironmentVariable.DefinitionTable);
            envVar[RuntimeSchema.EnvironmentVariable.SchemaName] = activeVersion.Key;
            envVar[RuntimeSchema.EnvironmentVariable.DefaultValue] = (string)activeVersion.Spec["defaultValue"];
            _org.Create(envVar);
            return components;
        }

        private void Run(PluginBase plugin, Entity target, Guid user)
        {
            var ctx = new FakePluginContext { InitiatingUserId = user, UserId = user, Depth = 1, OutputParameters = new ParameterCollection() };
            if (target != null) ctx.InputParameters["Target"] = target;
            plugin.Execute(new FakeServiceProvider(ctx, _org, new FakeTracing()));
        }

        private Guid Submit(JsonObject input)
        {
            var renewal = new Entity("vsd_licenserenewal");
            var renewalId = _org.Create(renewal);
            var instance = new Entity(RuntimeSchema.Instance.Table);
            instance[RuntimeSchema.Instance.ServiceId] = "tradeLicenseRenewal";
            instance[RuntimeSchema.Instance.RegardingTable] = "vsd_licenserenewal";
            instance[RuntimeSchema.Instance.RegardingId] = renewalId.ToString();
            instance[RuntimeSchema.Instance.SubmitterRef] = "contact:42";
            instance[RuntimeSchema.Instance.StartOutcome] = "submitted";
            instance[RuntimeSchema.Instance.FormData] = input["form"]!.ToJsonString();
            instance.Id = _org.Create(instance);
            Run(new StartCasePlugin(), instance, Guid.NewGuid());
            return instance.Id;
        }

        private Entity Instance(Guid id) => _org.All(RuntimeSchema.Instance.Table).Single(e => e.Id == id);

        /// <summary>Plays the simulator's outcomes on the real plug-ins until the case closes.</summary>
        private void Drive(Guid id, SimulationResult sim)
        {
            var outcomes = sim.Trace.Where(t => t.OutcomeId != null).GroupBy(t => t.StepId).ToDictionary(g => g.Key, g => g.Select(t => t.OutcomeId).ToList());
            for (var guard = 0; guard < 50 && !Instance(id).GetAttributeValue<bool>(RuntimeSchema.Instance.IsClosed); guard++)
            {
                var item = _org.All(RuntimeSchema.WorkItem.Table).FirstOrDefault(w => w.GetAttributeValue<string>(RuntimeSchema.WorkItem.State) == "open");
                if (item != null)
                {
                    var target = new Entity(RuntimeSchema.WorkItem.Table, item.Id);
                    var kind = item.GetAttributeValue<string>(RuntimeSchema.WorkItem.Kind);
                    if (kind == "approval" || kind == "vote") target[RuntimeSchema.WorkItem.Decision] = "approve";
                    else
                    {
                        target[RuntimeSchema.WorkItem.Claim] = true;
                        target[RuntimeSchema.WorkItem.Outcome] = outcomes[item.GetAttributeValue<string>(RuntimeSchema.WorkItem.StepId)].First();
                    }
                    _org.Update(target);
                    Run(new WorkItemPlugin(), target, Sara);
                    continue;
                }

                // Nothing for people to do: an integration step is waiting for its callback.
                var request = _org.All(RuntimeSchema.ActionRequest.Table).First(r =>
                    r.GetAttributeValue<string>(RuntimeSchema.ActionRequest.Type) == "integration"
                    && r.GetAttributeValue<string>(RuntimeSchema.ActionRequest.Status) == RuntimeSchema.ActionRequest.StatusPending
                    && Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.CurrentSteps).Split(',').Contains(r.GetAttributeValue<string>(RuntimeSchema.ActionRequest.StepId)));
                var callback = new Entity(RuntimeSchema.ActionRequest.Table, request.Id)
                {
                    [RuntimeSchema.ActionRequest.Status] = RuntimeSchema.ActionRequest.StatusSucceeded,
                    [RuntimeSchema.ActionRequest.Response] = "{\"status\":\"issued\",\"nocNumber\":\"N-77\"}",
                };
                _org.Update(callback);
                Run(new ActionRequestCallbackPlugin(), callback, Guid.Empty);
            }
            Assert.True(Instance(id).GetAttributeValue<bool>(RuntimeSchema.Instance.IsClosed), "case did not close");
        }

        [Theory]
        [InlineData("high", 2.0)] // inspection + NOC in parallel, level-2 approval (fee above threshold)
        [InlineData("low", 1.0)]  // straight through
        public void Sample_runs_on_the_runtime_the_way_the_simulator_said(string risk, double years)
        {
            var def = Design();
            Assert.DoesNotContain(DefinitionValidator.Validate(def), i => i.Severity == IssueSeverity.Error);

            var input = SampleInput(risk, years);
            var sim = SimulationEngine.Run(def, new SimulationInput { Data = input, StartAt = new DateTimeOffset(Host.Monday10Dubai) });
            Assert.Equal("completed", sim.Status);

            var components = CompileAndDeploy(def);
            var id = Submit(input);
            Assert.Equal(def.Versioning.Version, Instance(id).GetAttributeValue<string>(RuntimeSchema.Instance.Version));
            Drive(id, sim);

            // Same steps visited, same end, same result.
            var entered = _org.All(RuntimeSchema.Audit.Table)
                .Where(a => a.GetAttributeValue<string>(RuntimeSchema.Audit.Event) == "stepEntered")
                .Select(a => a.GetAttributeValue<string>(RuntimeSchema.Audit.StepId)).Distinct().OrderBy(s => s).ToList();
            Assert.Equal(sim.Path.StepIds.Distinct().OrderBy(s => s).ToList(), entered);
            var instance = Instance(id);
            Assert.Equal(sim.EndResult, instance.GetAttributeValue<string>(RuntimeSchema.Instance.Result));
            Assert.Equal(sim.CaseStatus, instance.GetAttributeValue<string>(RuntimeSchema.Instance.Status));

            // The case record carries the compiler's columns with the compiler's status choice values.
            var caseRecord = _org.All("vsd_licenserenewal").Single(e => e.Id == Guid.Parse(instance.GetAttributeValue<string>(RuntimeSchema.Instance.RegardingId)));
            Assert.Equal("1.2.0", caseRecord.GetAttributeValue<string>(RuntimeSchema.CaseColumns.Version("vsd")));
            var statusChoice = components.Single(c => c.Kind == "choice" && c.Key == "vsd_tradelicenserenewalstatus");
            var expected = statusChoice.Spec["options"]!.AsArray().OfType<JsonObject>()
                .Single(o => (string)o["statusId"] == sim.CaseStatus)["value"]!.GetValue<long>();
            Assert.Equal(expected, caseRecord.GetAttributeValue<OptionSetValue>(RuntimeSchema.CaseColumns.Status("vsd")).Value);
            Assert.All(new[] { RuntimeSchema.CaseColumns.Version("vsd"), RuntimeSchema.CaseColumns.CurrentStep("vsd"), RuntimeSchema.CaseColumns.Status("vsd") },
                col => Assert.Contains(components, c => c.Kind == "column" && c.Key == "vsd_licenserenewal." + col));

            // createRecord relateToCase sets the lookup the compiler created.
            Assert.Contains(components, c => c.Kind == "column" && c.Key == "vsd_licenserenewal." + RuntimeSchema.RelatedInstanceLookup);
        }
    }
}
