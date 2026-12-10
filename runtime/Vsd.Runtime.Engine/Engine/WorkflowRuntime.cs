using System;
using System.Collections.Generic;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Ports;
using Vsd.Runtime.Engine.State;

namespace Vsd.Runtime.Engine.Engine
{
    /// <summary>
    /// Entry point used by the plug-ins: load case → pin/resolve definition version → run one engine command →
    /// save state → append audit. The pinned version (<see cref="CaseState.Version"/>) is always used unless the
    /// newer published version's inFlightPolicy asks for migration.
    /// </summary>
    public sealed class WorkflowRuntime
    {
        private readonly IDefinitionStore _definitions;
        private readonly ICaseRepository _cases;
        private readonly EngineServices _services;

        public WorkflowRuntime(IDefinitionStore definitions, ICaseRepository cases, EngineServices services)
        {
            _definitions = definitions;
            _cases = cases;
            _services = services;
        }

        /// <summary>Creates runtime state for a new case on the currently effective version (or an explicit one).</summary>
        public CaseState StartCase(string caseId, string serviceId, string version, string submitterUserId,
            IDictionary<string, object> data, string startOutcomeId, string actingUserId)
        {
            var now = _services.Clock.UtcNow;
            version = version ?? _definitions.LatestPublishedVersion(serviceId, now)
                      ?? throw new WorkflowException("Service '" + serviceId + "' has no published version.");
            var model = _definitions.Load(serviceId, version);
            var state = new CaseState { CaseId = caseId, SubmitterUserId = submitterUserId };
            if (data != null) foreach (var kv in data) state.Data[kv.Key] = kv.Value;
            var engine = new WorkflowEngine(model, state, _services, actingUserId);
            engine.Start(startOutcomeId);
            Persist(state);
            return state;
        }

        public CaseState CompleteStep(string caseId, string stepId, string outcomeId, string comment, string actingUserId,
            IDictionary<string, object> dataChanges = null)
        {
            return Run(caseId, actingUserId, e =>
            {
                if (dataChanges != null) foreach (var kv in dataChanges) CaseData.Set(e.State, kv.Key, kv.Value);
                e.CompleteStep(stepId, outcomeId, comment);
            });
        }

        public CaseState Decide(string caseId, string workItemId, string decision, string comment, string actingUserId)
            => Run(caseId, actingUserId, e => e.Decide(workItemId, decision, comment));

        public CaseState Claim(string caseId, string workItemId, string actingUserId)
            => Run(caseId, actingUserId, e => e.Claim(workItemId));

        public CaseState ProcessDueTimers(string caseId)
            => Run(caseId, null, e => e.ProcessDueTimers());

        public CaseState CompleteIntegration(string caseId, string stepId, string actionId, bool success, IDictionary<string, object> response)
            => Run(caseId, null, e => e.CompleteIntegration(stepId, response, actionId, success));

        /// <summary>Immediately migrates a running case to a version (migrateImmediately / admin action).</summary>
        public CaseState Migrate(string caseId, string targetVersion)
        {
            return Run(caseId, null, e => e.MigrateTo(_definitions.Load(e.State.ServiceId, targetVersion)), skipAutoMigration: true);
        }

        /// <summary>
        /// Called when a version is published: applies its inFlightPolicy to one running case.
        /// finishOnOriginal: nothing. migrateAtNextStep: flag the case, it switches on its next step entry.
        /// migrateImmediately: remap now via stepMapping.
        /// </summary>
        public CaseState ApplyPublishedVersion(string caseId, string publishedVersion)
        {
            var state = _cases.Load(caseId);
            if (state.IsClosed || state.Version == publishedVersion) return state;
            var target = _definitions.Load(state.ServiceId, publishedVersion);
            switch (target.InFlightPolicy)
            {
                case "migrateImmediately":
                    return Migrate(caseId, publishedVersion);
                case "migrateAtNextStep":
                    state.PendingMigrationVersion = publishedVersion;
                    Persist(state);
                    return state;
                default:
                    return state;
            }
        }

        private CaseState Run(string caseId, string actingUserId, Action<WorkflowEngine> command, bool skipAutoMigration = false)
        {
            var state = _cases.Load(caseId) ?? throw new WorkflowException("Case " + caseId + " has no runtime state.");
            var model = _definitions.Load(state.ServiceId, state.Version);
            var engine = new WorkflowEngine(model, state, _services, actingUserId);
            if (!skipAutoMigration && state.PendingMigrationVersion != null)
                engine.PendingMigration = _definitions.Load(state.ServiceId, state.PendingMigrationVersion);
            command(engine);
            Persist(state);
            return state;
        }

        private void Persist(CaseState state)
        {
            _cases.Save(state);
            if (state.NewAudit.Count > 0) _cases.AppendAudit(state.NewAudit);
            state.NewAudit = new List<AuditEntry>();
            state.DirtyPaths.Clear();
        }
    }
}
