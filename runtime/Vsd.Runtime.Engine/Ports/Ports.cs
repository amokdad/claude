using System;
using System.Collections.Generic;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.State;

namespace Vsd.Runtime.Engine.Ports
{
    /// <summary>Loads compiled definitions from the config table (one row per service version).</summary>
    public interface IDefinitionStore
    {
        ServiceModel Load(string serviceId, string version);

        /// <summary>Version currently effective for new cases (published, inside effectiveFrom/To), or null.</summary>
        string LatestPublishedVersion(string serviceId, DateTime nowUtc);
    }

    /// <summary>Loads and saves case runtime state and appends the audit log.</summary>
    public interface ICaseRepository
    {
        CaseState Load(string caseId);
        void Save(CaseState state);
        void AppendAudit(IEnumerable<AuditEntry> entries);
    }

    /// <summary>Org lookups the assignment strategies need beyond what the definition carries.</summary>
    public interface IWorkloadProvider
    {
        /// <summary>Open work items currently assigned to the user across all cases.</summary>
        int OpenItemCount(string userId);

        /// <summary>Next position for a round-robin strategy (persisted per strategy, modulo count).</summary>
        int NextRoundRobinIndex(string key, int count);
    }

    /// <summary>
    /// Side effects. The Dataverse host writes request rows (notifications, documents, integrations,
    /// flows) that are processed asynchronously: Power Automate handles external integrations only.
    /// </summary>
    public interface IActionGateway
    {
        void Notify(NotificationRequest request);
        string CreateRecord(string caseId, string table, IDictionary<string, object> values, bool relateToCase);
        void GenerateDocument(string caseId, string templateId, string format, string attachTo);

        /// <summary>Synchronous call returns the response; return null when it was queued for async processing.</summary>
        IDictionary<string, object> CallApi(IntegrationRequest request);

        void RunFlow(string caseId, string flowName, IDictionary<string, object> inputs);
        void StartSubProcess(string caseId, string stepId, IDictionary<string, object> parameters);
        void RunCustom(string caseId, string typeName, IDictionary<string, object> config);
    }

    public interface IClock
    {
        DateTime UtcNow { get; }
    }

    public sealed class SystemClock : IClock
    {
        public DateTime UtcNow => DateTime.UtcNow;
    }

    public sealed class NotificationRequest
    {
        public string CaseId;
        public string ActionId;
        public string StepId;
        public List<string> Channels = new List<string>();
        public List<string> RecipientUserIds = new List<string>();
        public List<string> RecipientTeamIds = new List<string>();
        public bool ToApplicant;
        public string TemplateId;
        public Dictionary<string, object> Subject;
        public Dictionary<string, object> Body;
    }

    public sealed class IntegrationRequest
    {
        public string CaseId;
        public string ActionId;
        public string StepId;
        public string TokenId;
        public string ConnectorKey;
        public string Method;
        public string Path;
        public bool Async;
        public int MaxAttempts;
        public string Backoff;
        public Dictionary<string, object> Body = new Dictionary<string, object>(StringComparer.Ordinal);
    }
}
