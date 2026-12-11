using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Engine;
using Vsd.Runtime.Engine.Json;
using Vsd.Runtime.Engine.Ports;
using Vsd.Runtime.Engine.State;

namespace Vsd.Runtime.Tests.Fakes
{
    public sealed class TestClock : IClock
    {
        public TestClock(DateTime utcNow) { UtcNow = utcNow; }

        public DateTime UtcNow { get; set; }

        public void Advance(TimeSpan by) => UtcNow = UtcNow.Add(by);
    }

    public sealed class InMemoryDefinitions : IDefinitionStore
    {
        private readonly Dictionary<string, ServiceModel> _models = new Dictionary<string, ServiceModel>();
        private readonly HashSet<string> _published = new HashSet<string>();

        public void Add(ServiceModel model, bool published = true)
        {
            _models[model.ServiceId + "|" + model.Version] = model;
            if (published) _published.Add(model.ServiceId + "|" + model.Version);
        }

        public ServiceModel Load(string serviceId, string version)
        {
            return _models.TryGetValue(serviceId + "|" + version, out var m) ? m : throw new WorkflowException("missing " + serviceId + " " + version);
        }

        public string LatestPublishedVersion(string serviceId, DateTime nowUtc)
        {
            return _models.Values.Where(m => m.ServiceId == serviceId && _published.Contains(m.ServiceId + "|" + m.Version))
                .Select(m => m.Version).OrderByDescending(v => new Version(v)).FirstOrDefault();
        }
    }

    /// <summary>Stores state as JSON so every command exercises the serialization round trip.</summary>
    public sealed class InMemoryCases : ICaseRepository
    {
        public readonly Dictionary<string, string> Rows = new Dictionary<string, string>();
        public readonly List<AuditEntry> Audit = new List<AuditEntry>();

        public CaseState Load(string caseId) => Rows.TryGetValue(caseId, out var json) ? CaseState.FromJson(json) : null;

        public void Save(CaseState state) => Rows[state.CaseId] = state.ToJson();

        public void AppendAudit(IEnumerable<AuditEntry> entries) => Audit.AddRange(entries);

        public IEnumerable<CaseState> All => Rows.Values.Select(CaseState.FromJson);
    }

    public sealed class InMemoryWorkload : IWorkloadProvider
    {
        private readonly InMemoryCases _cases;
        public readonly Dictionary<string, int> Counters = new Dictionary<string, int>();
        public readonly Dictionary<string, int> ExtraLoad = new Dictionary<string, int>();

        public InMemoryWorkload(InMemoryCases cases) { _cases = cases; }

        public int OpenItemCount(string userId)
        {
            var open = _cases.All.SelectMany(c => c.WorkItems).Count(w => w.State == WorkItemStates.Open && w.AssigneeUserId == userId);
            return open + (ExtraLoad.TryGetValue(userId, out var extra) ? extra : 0);
        }

        public int NextRoundRobinIndex(string key, int count)
        {
            Counters.TryGetValue(key, out var value);
            Counters[key] = value + 1;
            return value % count;
        }
    }

    public sealed class RecordingGateway : IActionGateway
    {
        public readonly List<NotificationRequest> Notifications = new List<NotificationRequest>();
        public readonly List<string> Documents = new List<string>();
        public readonly List<IntegrationRequest> Integrations = new List<IntegrationRequest>();
        public readonly List<string> Records = new List<string>();
        public readonly List<string> Flows = new List<string>();
        public readonly List<string> SubProcesses = new List<string>();

        /// <summary>Synchronous responses by connector key; connectors not listed (or async actions) are queued.</summary>
        public readonly Dictionary<string, Dictionary<string, object>> Responses = new Dictionary<string, Dictionary<string, object>>();

        /// <summary>Connector keys that throw, to exercise retry and fallback.</summary>
        public readonly HashSet<string> Failing = new HashSet<string>();

        public void Notify(NotificationRequest request) => Notifications.Add(request);

        public string CreateRecord(string caseId, string table, IDictionary<string, object> values, bool relateToCase)
        {
            Records.Add(table + ":" + JsonValue.Write(values));
            return Guid.NewGuid().ToString();
        }

        public void GenerateDocument(string caseId, string templateId, string format, string attachTo) => Documents.Add(templateId + "." + format);

        public IDictionary<string, object> CallApi(IntegrationRequest request)
        {
            Integrations.Add(request);
            if (Failing.Contains(request.ConnectorKey)) throw new InvalidOperationException(request.ConnectorKey + " unavailable");
            if (request.Async) return null;
            return Responses.TryGetValue(request.ConnectorKey, out var r) ? r : new Dictionary<string, object>();
        }

        public void RunFlow(string caseId, string flowName, IDictionary<string, object> inputs) => Flows.Add(flowName);

        public void StartSubProcess(string caseId, string stepId, IDictionary<string, object> parameters) => SubProcesses.Add(stepId);

        public void RunCustom(string caseId, string typeName, IDictionary<string, object> config) { }
    }

    /// <summary>Wires the runtime to in-memory ports with a controllable clock.</summary>
    public sealed class Host
    {
        // Monday 7 Dec 2026, 10:00 in Dubai (UTC+4).
        public static readonly DateTime Monday10Dubai = new DateTime(2026, 12, 7, 6, 0, 0, DateTimeKind.Utc);

        public readonly TestClock Clock = new TestClock(Monday10Dubai);
        public readonly InMemoryDefinitions Definitions = new InMemoryDefinitions();
        public readonly InMemoryCases Cases = new InMemoryCases();
        public readonly InMemoryWorkload Workload;
        public readonly RecordingGateway Gateway = new RecordingGateway();
        public readonly WorkflowRuntime Runtime;

        public Host(params ServiceModel[] models)
        {
            Workload = new InMemoryWorkload(Cases);
            foreach (var m in models) Definitions.Add(m);
            Runtime = new WorkflowRuntime(Definitions, Cases, new EngineServices { Workload = Workload, Actions = Gateway, Clock = Clock });
        }

        public CaseState Case(string id) => Cases.Load(id);

        public IEnumerable<string> AuditFor(string caseId, string evt) =>
            Cases.Audit.Where(a => a.CaseId == caseId && a.Event == evt).Select(a => (a.StepId ?? "") + "|" + a.Detail);
    }

    public static class Samples
    {
        public static string Path => System.IO.Path.Combine(AppContext.BaseDirectory, "samples", "trade-license-renewal.json");

        public static Dictionary<string, object> TradeLicenseJson() => (Dictionary<string, object>)JsonValue.Parse(File.ReadAllText(Path));

        /// <summary>Sample definition, optionally modified, marked published at the given version.</summary>
        public static ServiceModel TradeLicense(Action<Dictionary<string, object>> edit = null, string version = "1.2.0")
        {
            var json = TradeLicenseJson();
            ((Dictionary<string, object>)json["versioning"])["version"] = version;
            ((Dictionary<string, object>)json["versioning"])["status"] = "published";
            edit?.Invoke(json);
            return ServiceModel.FromJson(JsonValue.Parse(JsonValue.Write(json)));
        }

        /// <summary>Applicant data for the sample form.</summary>
        public static Dictionary<string, object> Data(string region = "North", double years = 1, string risk = "low", bool premisesChanged = false)
        {
            return new Dictionary<string, object>
            {
                ["form"] = new Dictionary<string, object>
                {
                    ["renewalPeriodYears"] = years,
                    ["premisesChanged"] = premisesChanged,
                    ["activity"] = new Dictionary<string, object> { ["riskLevel"] = risk },
                    ["license"] = new Dictionary<string, object> { ["number"] = "TL-1001", ["status"] = "active", ["vsd_expirydate"] = "2027-01-15T00:00:00Z" },
                    ["contactEmail"] = "applicant@example.com",
                    ["mobile"] = "+971501234567",
                },
                ["applicant"] = new Dictionary<string, object>
                {
                    ["account"] = new Dictionary<string, object> { ["region"] = region },
                    ["contact"] = new Dictionary<string, object> { ["emiratesId"] = "784-1990-1234567-1" },
                },
            };
        }

        public static List<object> Steps(Dictionary<string, object> json) => (List<object>)((Dictionary<string, object>)json["journey"])["steps"];

        public static List<object> Transitions(Dictionary<string, object> json) => (List<object>)((Dictionary<string, object>)json["journey"])["transitions"];

        public static Dictionary<string, object> Step(Dictionary<string, object> json, string id) =>
            Steps(json).Cast<Dictionary<string, object>>().First(s => (string)s["id"] == id);

        public static Dictionary<string, object> Obj(params (string Key, object Value)[] props)
        {
            var d = new Dictionary<string, object>();
            foreach (var p in props) d[p.Key] = p.Value;
            return d;
        }
    }
}
