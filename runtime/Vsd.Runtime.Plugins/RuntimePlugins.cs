using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Engine;
using Vsd.Runtime.Engine.Json;
using Vsd.Runtime.Plugins.Dataverse;

namespace Vsd.Runtime.Plugins
{
    /// <summary>
    /// Create of vsd_workflowinstance (PostOperation, synchronous). Pins the effective definition version
    /// (or the one given in vsd_version), loads vsd_formdata as form.*, and enters the start step. When
    /// vsd_startoutcome is set (portal submission) the start step completes immediately.
    /// </summary>
    public sealed class StartCasePlugin : PluginBase
    {
        protected override void ExecuteCore(PluginContext ctx)
        {
            var target = ctx.Target;
            if (target == null || target.LogicalName != RuntimeSchema.Instance.Table) return;
            if (!string.IsNullOrEmpty(target.GetAttributeValue<string>(RuntimeSchema.Instance.State))) return;

            var serviceId = target.GetAttributeValue<string>(RuntimeSchema.Instance.ServiceId)
                            ?? throw new InvalidPluginExecutionException("vsd_serviceid is required to start a case.");
            var version = target.GetAttributeValue<string>(RuntimeSchema.Instance.Version);
            var data = new Dictionary<string, object>(StringComparer.Ordinal);
            var formJson = target.GetAttributeValue<string>(RuntimeSchema.Instance.FormData);
            data["form"] = string.IsNullOrEmpty(formJson) ? new Dictionary<string, object>(StringComparer.Ordinal) : JsonValue.Parse(formJson);
            var regardingTable = target.GetAttributeValue<string>(RuntimeSchema.Instance.RegardingTable);
            var regardingId = target.GetAttributeValue<string>(RuntimeSchema.Instance.RegardingId);
            if (!string.IsNullOrEmpty(regardingTable) && Guid.TryParse(regardingId, out var rid))
            {
                var record = ctx.Service.Retrieve(regardingTable, rid, new ColumnSet(true));
                data["case"] = record.Attributes.ToDictionary(a => a.Key, a => DataverseValues.ToPlain(a.Value), StringComparer.Ordinal);
            }

            var submitter = target.GetAttributeValue<string>(RuntimeSchema.Instance.SubmitterRef) ?? ctx.Execution.InitiatingUserId.ToString();
            var state = ctx.Runtime.StartCase(target.Id.ToString(), serviceId, version, submitter, data,
                target.GetAttributeValue<string>(RuntimeSchema.Instance.StartOutcome), submitter);
            ctx.Tracing.Trace("VSD case {0} started on {1} v{2}; at {3}", state.CaseId, serviceId, state.Version, string.Join(",", state.CurrentStepIds));
        }
    }

    /// <summary>
    /// Create of a service's case table (e.g. vsd_contactrequestcase; PostOperation, synchronous). The step's unsecure
    /// configuration is the service key. Creates the case's vsd_workflowinstance, which StartCasePlugin then starts.
    /// When the start step has a single outcome (a portal or back-office submission) it is completed right away, so
    /// the case moves on to the next step.
    /// </summary>
    public sealed class CaseCreatedPlugin : PluginBase
    {
        private readonly string _serviceId;

        public CaseCreatedPlugin() : this(null, null) { }

        /// <summary>Dataverse passes the step's unsecure and secure configuration.</summary>
        public CaseCreatedPlugin(string unsecureConfiguration, string secureConfiguration)
        {
            _serviceId = string.IsNullOrWhiteSpace(unsecureConfiguration) ? null : unsecureConfiguration.Trim();
        }

        protected override void ExecuteCore(PluginContext ctx)
        {
            var target = ctx.Target;
            if (target == null || target.Id == Guid.Empty) return;
            if (string.IsNullOrEmpty(_serviceId))
                throw new InvalidPluginExecutionException("The VSD case step has no service key in its configuration.");

            var version = ctx.Definitions.LatestPublishedVersion(_serviceId, ctx.Clock.UtcNow);
            var model = version == null ? null : ctx.Definitions.Load(_serviceId, version);
            var start = model?.StartStepId == null ? null : model.Step(model.StartStepId);
            var startOutcome = start != null && start.OutcomeIds.Count == 1 ? start.OutcomeIds[0] : null;

            var instance = new Entity(RuntimeSchema.Instance.Table);
            instance[RuntimeSchema.Instance.Name] = _serviceId + " " + target.Id.ToString("N").Substring(0, 8);
            instance[RuntimeSchema.Instance.ServiceId] = _serviceId;
            instance[RuntimeSchema.Instance.RegardingTable] = target.LogicalName;
            instance[RuntimeSchema.Instance.RegardingId] = target.Id.ToString();
            instance[RuntimeSchema.Instance.SubmitterRef] = ctx.Execution.InitiatingUserId.ToString();
            if (startOutcome != null) instance[RuntimeSchema.Instance.StartOutcome] = startOutcome;
            var id = ctx.Service.Create(instance);
            ctx.Tracing.Trace("VSD case record {0}/{1} → workflow instance {2} ({3}, start outcome {4})",
                target.LogicalName, target.Id, id, _serviceId, startOutcome ?? "none");
        }
    }

    /// <summary>
    /// Update of vsd_workitem (PostOperation, synchronous, filtering attributes vsd_outcome, vsd_decision, vsd_claim).
    /// A back-office user completes a task by setting vsd_outcome, decides an approval/vote with vsd_decision
    /// (approve | reject | return) and takes a queue item with vsd_claim = true. vsd_comment is passed along.
    /// </summary>
    public sealed class WorkItemPlugin : PluginBase
    {
        protected override void ExecuteCore(PluginContext ctx)
        {
            var target = ctx.Target;
            if (target == null || target.LogicalName != RuntimeSchema.WorkItem.Table) return;
            if (ctx.Execution.Depth > 1) return; // our own writes back to the work item

            var row = ctx.Service.Retrieve(RuntimeSchema.WorkItem.Table, target.Id, new ColumnSet(
                RuntimeSchema.WorkItem.Instance, RuntimeSchema.WorkItem.Key, RuntimeSchema.WorkItem.Kind, RuntimeSchema.WorkItem.StepId,
                RuntimeSchema.WorkItem.AssigneeRef));
            var caseId = row.GetAttributeValue<EntityReference>(RuntimeSchema.WorkItem.Instance)?.Id.ToString()
                         ?? throw new InvalidPluginExecutionException("Work item is not linked to a workflow instance.");
            var key = row.GetAttributeValue<string>(RuntimeSchema.WorkItem.Key);
            var kind = row.GetAttributeValue<string>(RuntimeSchema.WorkItem.Kind);
            var comment = target.GetAttributeValue<string>(RuntimeSchema.WorkItem.Comment);

            var state = ctx.Cases.Load(caseId) ?? throw new InvalidPluginExecutionException("Case has no runtime state.");
            var model = ctx.Definitions.Load(state.ServiceId, state.Version);
            var actor = ctx.ActingUser(model);

            if (target.GetAttributeValue<bool>(RuntimeSchema.WorkItem.Claim))
                ctx.Runtime.Claim(caseId, key, actor);

            var decision = target.GetAttributeValue<string>(RuntimeSchema.WorkItem.Decision);
            var outcome = target.GetAttributeValue<string>(RuntimeSchema.WorkItem.Outcome);
            if (!string.IsNullOrEmpty(decision) && (kind == "approval" || kind == "vote"))
                ctx.Runtime.Decide(caseId, key, decision, comment, actor);
            else if (!string.IsNullOrEmpty(outcome) && kind == "task")
                ctx.Runtime.CompleteStep(caseId, row.GetAttributeValue<string>(RuntimeSchema.WorkItem.StepId), outcome, comment, actor);
        }
    }

    /// <summary>
    /// Update of vsd_actionrequest (PostOperation, filtering attribute vsd_status). The Power Automate flow that
    /// performs an integration writes vsd_response (JSON) and sets vsd_status to succeeded/failed; for an
    /// automated step waiting on it, the runtime applies the response mapping and moves on.
    /// </summary>
    public sealed class ActionRequestCallbackPlugin : PluginBase
    {
        protected override void ExecuteCore(PluginContext ctx)
        {
            var target = ctx.Target;
            if (target == null || target.LogicalName != RuntimeSchema.ActionRequest.Table) return;
            var status = target.GetAttributeValue<string>(RuntimeSchema.ActionRequest.Status);
            if (status != RuntimeSchema.ActionRequest.StatusSucceeded && status != RuntimeSchema.ActionRequest.StatusFailed) return;

            var row = ctx.Service.Retrieve(RuntimeSchema.ActionRequest.Table, target.Id, new ColumnSet(
                RuntimeSchema.ActionRequest.Instance, RuntimeSchema.ActionRequest.Type, RuntimeSchema.ActionRequest.ActionId,
                RuntimeSchema.ActionRequest.StepId, RuntimeSchema.ActionRequest.Response, RuntimeSchema.ActionRequest.Payload));
            if (row.GetAttributeValue<string>(RuntimeSchema.ActionRequest.Type) != "integration") return;
            var payload = JsonValue.Parse(row.GetAttributeValue<string>(RuntimeSchema.ActionRequest.Payload) ?? "{}");
            if (!J.Bool(payload, "waitForCallback")) return;

            var caseId = row.GetAttributeValue<EntityReference>(RuntimeSchema.ActionRequest.Instance).Id.ToString();
            var responseJson = row.GetAttributeValue<string>(RuntimeSchema.ActionRequest.Response);
            var response = string.IsNullOrEmpty(responseJson) ? null : JsonValue.Parse(responseJson) as Dictionary<string, object>;
            ctx.Runtime.CompleteIntegration(caseId, row.GetAttributeValue<string>(RuntimeSchema.ActionRequest.StepId),
                row.GetAttributeValue<string>(RuntimeSchema.ActionRequest.ActionId), status == RuntimeSchema.ActionRequest.StatusSucceeded, response);
        }
    }

    /// <summary>
    /// Custom API vsd_ProcessDueTimers (optional input InstanceId; output Processed). Wakes every open case whose
    /// vsd_nexttimerdue has passed (SLA warnings/breaches, boundary timers, join timeouts, timer steps).
    /// Called on a schedule by a recurrence trigger; the trigger only calls the API and holds no logic.
    /// </summary>
    public sealed class ProcessDueTimersPlugin : PluginBase
    {
        public const int BatchSize = 50;

        protected override void ExecuteCore(PluginContext ctx)
        {
            var ids = new List<string>();
            if (ctx.Execution.InputParameters.Contains("InstanceId") && ctx.Execution.InputParameters["InstanceId"] is string one && one.Length > 0)
            {
                ids.Add(one);
            }
            else
            {
                var q = new QueryExpression(RuntimeSchema.Instance.Table) { ColumnSet = new ColumnSet(false), TopCount = BatchSize };
                q.Criteria.AddCondition(RuntimeSchema.Instance.IsClosed, ConditionOperator.Equal, false);
                q.Criteria.AddCondition(RuntimeSchema.Instance.NextTimerDue, ConditionOperator.LessEqual, ctx.Clock.UtcNow);
                q.AddOrder(RuntimeSchema.Instance.NextTimerDue, OrderType.Ascending);
                ids.AddRange(ctx.Service.RetrieveMultiple(q).Entities.Select(e => e.Id.ToString()));
            }

            var processed = 0;
            foreach (var id in ids)
            {
                try
                {
                    ctx.Runtime.ProcessDueTimers(id);
                    processed++;
                }
                catch (WorkflowException ex)
                {
                    // One broken case must not block the others; it stays due and is retried next run.
                    ctx.Tracing.Trace("VSD timers for case {0} failed: {1}", id, ex.Message);
                }
            }
            ctx.Execution.OutputParameters["Processed"] = processed;
        }
    }

    /// <summary>
    /// Update of vsd_serviceconfig (PostOperation, async, filtering attribute vsd_status). When a version is
    /// published, applies its inFlightPolicy to running cases of that service on other versions.
    /// </summary>
    public sealed class PublishVersionPlugin : PluginBase
    {
        protected override void ExecuteCore(PluginContext ctx)
        {
            var target = ctx.Target;
            if (target == null || target.LogicalName != RuntimeSchema.Definition.Table) return;
            // The compiler writes the status enum name ("Published"); compare case-insensitively.
            if (!string.Equals(target.GetAttributeValue<string>(RuntimeSchema.Definition.Status), RuntimeSchema.Definition.StatusPublished, StringComparison.OrdinalIgnoreCase)) return;

            var row = ctx.Service.Retrieve(RuntimeSchema.Definition.Table, target.Id,
                new ColumnSet(RuntimeSchema.Definition.ServiceId, RuntimeSchema.Definition.Version));
            var serviceId = row.GetAttributeValue<string>(RuntimeSchema.Definition.ServiceId);
            var version = row.GetAttributeValue<string>(RuntimeSchema.Definition.Version);
            var model = ctx.Definitions.Load(serviceId, version);
            if (model.InFlightPolicy == "finishOnOriginal") return;

            var q = new QueryExpression(RuntimeSchema.Instance.Table) { ColumnSet = new ColumnSet(false) };
            q.Criteria.AddCondition(RuntimeSchema.Instance.ServiceId, ConditionOperator.Equal, serviceId);
            q.Criteria.AddCondition(RuntimeSchema.Instance.IsClosed, ConditionOperator.Equal, false);
            q.Criteria.AddCondition(RuntimeSchema.Instance.Version, ConditionOperator.NotEqual, version);
            foreach (var instance in ctx.Service.RetrieveMultiple(q).Entities)
            {
                try
                {
                    ctx.Runtime.ApplyPublishedVersion(instance.Id.ToString(), version);
                }
                catch (WorkflowException ex)
                {
                    ctx.Tracing.Trace("VSD migration of case {0} to v{1} skipped: {2}", instance.Id, version, ex.Message);
                }
            }
        }
    }
}
