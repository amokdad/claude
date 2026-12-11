using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Json;
using Vsd.Runtime.Engine.Ports;
using Vsd.Runtime.Engine.State;

namespace Vsd.Runtime.Plugins.Dataverse
{
    /// <summary>Reads compiled definitions from the compiler's vsd_serviceconfig rows. Parsed models are cached per row version.</summary>
    public sealed class DataverseDefinitionStore : IDefinitionStore
    {
        private static readonly ConcurrentDictionary<string, ServiceModel> Cache = new ConcurrentDictionary<string, ServiceModel>();
        private readonly IOrganizationService _service;

        public DataverseDefinitionStore(IOrganizationService service) { _service = service; }

        public ServiceModel Load(string serviceId, string version)
        {
            var q = new QueryExpression(RuntimeSchema.Definition.Table)
            {
                ColumnSet = new ColumnSet(RuntimeSchema.Definition.Json, RuntimeSchema.Definition.ModifiedOn),
                TopCount = 1,
            };
            q.Criteria.AddCondition(RuntimeSchema.Definition.ServiceId, ConditionOperator.Equal, serviceId);
            q.Criteria.AddCondition(RuntimeSchema.Definition.Version, ConditionOperator.Equal, version);
            var row = _service.RetrieveMultiple(q).Entities.FirstOrDefault()
                      ?? throw new WorkflowException("Definition " + serviceId + " v" + version + " is not deployed.");
            var stamp = row.GetAttributeValue<DateTime?>(RuntimeSchema.Definition.ModifiedOn)?.Ticks.ToString(CultureInfo.InvariantCulture) ?? "";
            var key = serviceId + "|" + version + "|" + row.Id + "|" + stamp;
            return Cache.GetOrAdd(key, _ => ServiceModel.Parse(row.GetAttributeValue<string>(RuntimeSchema.Definition.Json)));
        }

        /// <summary>The {prefix}_{service}_activeversion environment variable, else the highest published version.</summary>
        public string LatestPublishedVersion(string serviceId, DateTime nowUtc)
        {
            var fromEnvironment = ActiveVersionVariable(serviceId);
            if (!string.IsNullOrWhiteSpace(fromEnvironment)) return fromEnvironment.Trim();

            var q = new QueryExpression(RuntimeSchema.Definition.Table) { ColumnSet = new ColumnSet(RuntimeSchema.Definition.Version) };
            q.Criteria.AddCondition(RuntimeSchema.Definition.ServiceId, ConditionOperator.Equal, serviceId);
            q.Criteria.AddCondition(RuntimeSchema.Definition.Status, ConditionOperator.Equal, RuntimeSchema.Definition.StatusPublished);
            return _service.RetrieveMultiple(q).Entities
                .Select(e => e.GetAttributeValue<string>(RuntimeSchema.Definition.Version))
                .OrderByDescending(SemVerKey, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        private string ActiveVersionVariable(string serviceId)
        {
            // Prefix-agnostic: the schema name is {prefix}_{slug}_activeversion.
            var q = new QueryExpression(RuntimeSchema.EnvironmentVariable.DefinitionTable)
            {
                ColumnSet = new ColumnSet(RuntimeSchema.EnvironmentVariable.SchemaName, RuntimeSchema.EnvironmentVariable.DefaultValue),
            };
            q.Criteria.AddCondition(RuntimeSchema.EnvironmentVariable.SchemaName, ConditionOperator.EndsWith,
                "_" + RuntimeSchema.Slug(serviceId) + "_activeversion");
            var definition = _service.RetrieveMultiple(q).Entities.FirstOrDefault();
            if (definition == null) return null;

            var vq = new QueryExpression(RuntimeSchema.EnvironmentVariable.ValueTable) { ColumnSet = new ColumnSet(RuntimeSchema.EnvironmentVariable.Value), TopCount = 1 };
            vq.Criteria.AddCondition(RuntimeSchema.EnvironmentVariable.DefinitionId, ConditionOperator.Equal, definition.Id);
            var value = _service.RetrieveMultiple(vq).Entities.FirstOrDefault()?.GetAttributeValue<string>(RuntimeSchema.EnvironmentVariable.Value);
            return string.IsNullOrWhiteSpace(value) ? definition.GetAttributeValue<string>(RuntimeSchema.EnvironmentVariable.DefaultValue) : value;
        }

        private static string SemVerKey(string v)
        {
            return string.Join(".", (v ?? "0").Split('.').Select(p => int.TryParse(p, out var n) ? n.ToString("D6", CultureInfo.InvariantCulture) : p));
        }
    }

    /// <summary>
    /// Persists case state on vsd_workflowinstance, mirrors work items to vsd_workitem (owner = assignee or team),
    /// writes case.* changes back to the regarding record and appends vsd_auditlog rows.
    /// </summary>
    public sealed class DataverseCaseRepository : ICaseRepository
    {
        private readonly IOrganizationService _service;
        private readonly IDefinitionStore _definitions;

        public DataverseCaseRepository(IOrganizationService service, IDefinitionStore definitions)
        {
            _service = service;
            _definitions = definitions;
        }

        public CaseState Load(string caseId)
        {
            var row = _service.Retrieve(RuntimeSchema.Instance.Table, Guid.Parse(caseId), new ColumnSet(
                RuntimeSchema.Instance.State, RuntimeSchema.Instance.RegardingTable, RuntimeSchema.Instance.RegardingId));
            var json = row.GetAttributeValue<string>(RuntimeSchema.Instance.State);
            if (string.IsNullOrEmpty(json)) return null;
            var state = CaseState.FromJson(json);
            var regarding = Regarding(row);
            if (regarding != null)
            {
                var record = _service.Retrieve(regarding.LogicalName, regarding.Id, new ColumnSet(true));
                var caseRoot = state.Root("case");
                foreach (var attr in record.Attributes) caseRoot[attr.Key] = DataverseValues.ToPlain(attr.Value);
            }
            return state;
        }

        public void Save(CaseState state)
        {
            var id = Guid.Parse(state.CaseId);
            var row = new Entity(RuntimeSchema.Instance.Table, id);
            row[RuntimeSchema.Instance.State] = state.ToJson();
            row[RuntimeSchema.Instance.ServiceId] = state.ServiceId;
            row[RuntimeSchema.Instance.Version] = state.Version;
            row[RuntimeSchema.Instance.Status] = state.Status;
            row[RuntimeSchema.Instance.CurrentSteps] = string.Join(",", state.CurrentStepIds);
            row[RuntimeSchema.Instance.NextTimerDue] = state.NextTimerDue;
            row[RuntimeSchema.Instance.IsClosed] = state.IsClosed;
            row[RuntimeSchema.Instance.Result] = state.Result;
            _service.Update(row);

            var model = _definitions.Load(state.ServiceId, state.Version);
            SaveWorkItems(state, model);
            WriteBackCaseRecord(state, model);
        }

        public void AppendAudit(IEnumerable<AuditEntry> entries)
        {
            foreach (var e in entries)
            {
                var row = new Entity(RuntimeSchema.Audit.Table);
                row[RuntimeSchema.Audit.Instance] = new EntityReference(RuntimeSchema.Instance.Table, Guid.Parse(e.CaseId));
                row[RuntimeSchema.Audit.Name] = Truncate(e.ToString(), 100);
                row[RuntimeSchema.Audit.Event] = e.Event;
                row[RuntimeSchema.Audit.StepId] = e.StepId;
                row[RuntimeSchema.Audit.UserRef] = e.UserId;
                row[RuntimeSchema.Audit.Detail] = e.Detail;
                row[RuntimeSchema.Audit.Version] = e.Version;
                row[RuntimeSchema.Audit.At] = e.At;
                _service.Create(row);
            }
        }

        private void SaveWorkItems(CaseState state, ServiceModel model)
        {
            var q = new QueryExpression(RuntimeSchema.WorkItem.Table)
            {
                ColumnSet = new ColumnSet(RuntimeSchema.WorkItem.Key, RuntimeSchema.WorkItem.State, RuntimeSchema.WorkItem.AssigneeRef,
                    RuntimeSchema.WorkItem.TeamRef, RuntimeSchema.WorkItem.Escalated, RuntimeSchema.WorkItem.StepId),
            };
            q.Criteria.AddCondition(RuntimeSchema.WorkItem.Instance, ConditionOperator.Equal, Guid.Parse(state.CaseId));
            var existing = _service.RetrieveMultiple(q).Entities
                .GroupBy(e => e.GetAttributeValue<string>(RuntimeSchema.WorkItem.Key))
                .ToDictionary(g => g.Key ?? "", g => g.First());

            foreach (var item in state.WorkItems)
            {
                existing.TryGetValue(item.Id, out var row);
                var target = row == null ? new Entity(RuntimeSchema.WorkItem.Table) : new Entity(RuntimeSchema.WorkItem.Table, row.Id);
                var changed = row == null
                              || row.GetAttributeValue<string>(RuntimeSchema.WorkItem.State) != item.State
                              || row.GetAttributeValue<string>(RuntimeSchema.WorkItem.AssigneeRef) != item.AssigneeUserId
                              || row.GetAttributeValue<string>(RuntimeSchema.WorkItem.TeamRef) != item.TeamId
                              || row.GetAttributeValue<string>(RuntimeSchema.WorkItem.StepId) != item.StepId
                              || row.GetAttributeValue<bool>(RuntimeSchema.WorkItem.Escalated) != item.Escalated;
                if (!changed) continue;

                target[RuntimeSchema.WorkItem.State] = item.State;
                target[RuntimeSchema.WorkItem.StepId] = item.StepId;
                target[RuntimeSchema.WorkItem.AssigneeRef] = item.AssigneeUserId;
                target[RuntimeSchema.WorkItem.TeamRef] = item.TeamId;
                target[RuntimeSchema.WorkItem.Queue] = item.Queue;
                target[RuntimeSchema.WorkItem.ClaimRequired] = item.ClaimRequired;
                target[RuntimeSchema.WorkItem.Escalated] = item.Escalated;
                if (item.State != WorkItemStates.Open)
                {
                    target[RuntimeSchema.WorkItem.Outcome] = item.Outcome;
                    target[RuntimeSchema.WorkItem.Comment] = item.Comment;
                }
                var owner = OwnerFor(item, model);
                if (owner != null) target[RuntimeSchema.WorkItem.Owner] = owner;

                if (row == null)
                {
                    target[RuntimeSchema.WorkItem.Instance] = new EntityReference(RuntimeSchema.Instance.Table, Guid.Parse(state.CaseId));
                    target[RuntimeSchema.WorkItem.Key] = item.Id;
                    target[RuntimeSchema.WorkItem.Kind] = item.Kind;
                    target[RuntimeSchema.WorkItem.Name] = Truncate(item.StepId + (item.ApprovalLevelId == null ? "" : " / " + item.ApprovalLevelId), 100);
                    _service.Create(target);
                }
                else
                {
                    _service.Update(target);
                }
            }
        }

        /// <summary>Maps a definition user/team id to the Dataverse owner (dataverseId in the org model).</summary>
        public static EntityReference OwnerFor(WorkItem item, ServiceModel model)
        {
            if (item.AssigneeUserId != null && !item.AssignedToApplicant && model.Users.TryGetValue(item.AssigneeUserId, out var user)
                && Guid.TryParse(user.DataverseId, out var userGuid))
                return new EntityReference("systemuser", userGuid);
            if (item.AssigneeUserId != null && Guid.TryParse(item.AssigneeUserId, out var rawUser) && !item.AssignedToApplicant)
                return new EntityReference("systemuser", rawUser);
            if (item.TeamId != null && model.Teams.TryGetValue(item.TeamId, out var team) && Guid.TryParse(team.DataverseId, out var teamGuid))
                return new EntityReference("team", teamGuid);
            return null;
        }

        /// <summary>
        /// Updates the case record: the compiler's {prefix}_serviceversion / _currentstepid / _casestatus columns,
        /// plus any case.* fields changed by actions (typed like the current attribute value).
        /// </summary>
        private void WriteBackCaseRecord(CaseState state, ServiceModel model)
        {
            var instance = _service.Retrieve(RuntimeSchema.Instance.Table, Guid.Parse(state.CaseId),
                new ColumnSet(RuntimeSchema.Instance.RegardingTable, RuntimeSchema.Instance.RegardingId));
            var regarding = Regarding(instance);
            if (regarding == null) return;

            var fields = state.DirtyPaths.Where(p => p.StartsWith("case.", StringComparison.Ordinal) && p.Split('.').Length == 2)
                .Select(p => p.Substring(5)).Distinct().ToList();
            var update = new Entity(regarding.LogicalName, regarding.Id);
            if (fields.Count > 0)
            {
                var current = _service.Retrieve(regarding.LogicalName, regarding.Id, new ColumnSet(fields.ToArray()));
                var caseRoot = state.Root("case");
                foreach (var f in fields)
                {
                    current.Attributes.TryGetValue(f, out var existing);
                    update[f] = DataverseValues.FromPlain(caseRoot.TryGetValue(f, out var v) ? v : null, existing);
                }
            }

            update[RuntimeSchema.CaseColumns.Version(model.Prefix)] = state.Version;
            update[RuntimeSchema.CaseColumns.CurrentStep(model.Prefix)] = DataverseCaseRepository.Truncate(string.Join(",", state.CurrentStepIds), 100);
            var option = state.Status == null ? -1 : RuntimeSchema.StatusOptionValue(model.StatusIds, state.Status);
            if (option >= 0) update[RuntimeSchema.CaseColumns.Status(model.Prefix)] = new OptionSetValue(option);
            _service.Update(update);
        }

        private static EntityReference Regarding(Entity instance)
        {
            var table = instance.GetAttributeValue<string>(RuntimeSchema.Instance.RegardingTable);
            var id = instance.GetAttributeValue<string>(RuntimeSchema.Instance.RegardingId);
            return !string.IsNullOrEmpty(table) && Guid.TryParse(id, out var guid) ? new EntityReference(table, guid) : null;
        }

        internal static string Truncate(string s, int max) => s == null || s.Length <= max ? s : s.Substring(0, max);
    }

    /// <summary>Workload counts from vsd_workitem; round-robin pointers in vsd_runtimecounter.</summary>
    public sealed class DataverseWorkload : IWorkloadProvider
    {
        private readonly IOrganizationService _service;

        public DataverseWorkload(IOrganizationService service) { _service = service; }

        public int OpenItemCount(string userId)
        {
            var q = new QueryExpression(RuntimeSchema.WorkItem.Table) { ColumnSet = new ColumnSet(false) };
            q.Criteria.AddCondition(RuntimeSchema.WorkItem.AssigneeRef, ConditionOperator.Equal, userId);
            q.Criteria.AddCondition(RuntimeSchema.WorkItem.State, ConditionOperator.Equal, WorkItemStates.Open);
            return _service.RetrieveMultiple(q).Entities.Count;
        }

        public int NextRoundRobinIndex(string key, int count)
        {
            var q = new QueryExpression(RuntimeSchema.Counter.Table) { ColumnSet = new ColumnSet(RuntimeSchema.Counter.Value), TopCount = 1 };
            q.Criteria.AddCondition(RuntimeSchema.Counter.Name, ConditionOperator.Equal, key);
            var row = _service.RetrieveMultiple(q).Entities.FirstOrDefault();
            if (row == null)
            {
                var created = new Entity(RuntimeSchema.Counter.Table);
                created[RuntimeSchema.Counter.Name] = key;
                created[RuntimeSchema.Counter.Value] = 1;
                _service.Create(created);
                return 0;
            }
            var value = row.GetAttributeValue<int>(RuntimeSchema.Counter.Value);
            var update = new Entity(RuntimeSchema.Counter.Table, row.Id);
            update[RuntimeSchema.Counter.Value] = (value + 1) % Math.Max(1, count);
            _service.Update(update);
            return value % Math.Max(1, count);
        }
    }

    /// <summary>
    /// Side effects become vsd_actionrequest rows processed asynchronously (Power Automate for external
    /// integrations, server-side email/SMS/document generation). Records are created directly.
    /// </summary>
    public sealed class DataverseActionGateway : IActionGateway
    {
        private readonly IOrganizationService _service;

        public DataverseActionGateway(IOrganizationService service) { _service = service; }

        public void Notify(NotificationRequest r)
        {
            var payload = new Dictionary<string, object>
            {
                ["channels"] = r.Channels,
                ["users"] = r.RecipientUserIds,
                ["teams"] = r.RecipientTeamIds,
                ["applicant"] = r.ToApplicant,
                ["templateId"] = r.TemplateId,
                ["subject"] = r.Subject,
                ["body"] = r.Body,
            };
            foreach (var kv in NotificationDelivery.Build(_service, r)) payload[kv.Key] = kv.Value;
            Queue(r.CaseId, "notify", r.ActionId, r.StepId, payload, 1, null);
        }

        public string CreateRecord(string caseId, string table, IDictionary<string, object> values, bool relateToCase)
        {
            var row = new Entity(table);
            foreach (var kv in values) row[kv.Key] = DataverseValues.FromPlain(kv.Value, null);
            if (relateToCase) row[RuntimeSchema.RelatedInstanceLookup] = new EntityReference(RuntimeSchema.Instance.Table, Guid.Parse(caseId));
            return _service.Create(row).ToString();
        }

        public void GenerateDocument(string caseId, string templateId, string format, string attachTo)
        {
            Queue(caseId, "document", null, null, new Dictionary<string, object> { ["templateId"] = templateId, ["format"] = format, ["attachTo"] = attachTo }, 1, null);
        }

        public IDictionary<string, object> CallApi(IntegrationRequest r)
        {
            Queue(r.CaseId, "integration", r.ActionId, r.StepId, new Dictionary<string, object>
            {
                ["connectorKey"] = r.ConnectorKey,
                ["method"] = r.Method,
                ["path"] = r.Path,
                ["body"] = r.Body,
                ["waitForCallback"] = r.Async,
            }, r.MaxAttempts, r.Backoff);
            return null; // always asynchronous inside Dataverse
        }

        public void RunFlow(string caseId, string flowName, IDictionary<string, object> inputs)
        {
            Queue(caseId, "flow", null, null, new Dictionary<string, object> { ["flowName"] = flowName, ["inputs"] = inputs }, 1, null);
        }

        public void StartSubProcess(string caseId, string stepId, IDictionary<string, object> parameters)
        {
            Queue(caseId, "subProcess", null, stepId, new Dictionary<string, object>(parameters), 1, null);
        }

        public void RunCustom(string caseId, string typeName, IDictionary<string, object> config)
        {
            Queue(caseId, "custom", null, null, new Dictionary<string, object> { ["typeName"] = typeName, ["config"] = config }, 1, null);
        }

        private void Queue(string caseId, string type, string actionId, string stepId, Dictionary<string, object> payload, int maxAttempts, string backoff)
        {
            var row = new Entity(RuntimeSchema.ActionRequest.Table);
            row[RuntimeSchema.ActionRequest.Instance] = new EntityReference(RuntimeSchema.Instance.Table, Guid.Parse(caseId));
            row[RuntimeSchema.ActionRequest.Name] = DataverseCaseRepository.Truncate(type + ":" + (actionId ?? stepId ?? ""), 100);
            row[RuntimeSchema.ActionRequest.Type] = type;
            row[RuntimeSchema.ActionRequest.ActionId] = actionId;
            row[RuntimeSchema.ActionRequest.StepId] = stepId;
            row[RuntimeSchema.ActionRequest.Payload] = JsonValue.Write(payload);
            row[RuntimeSchema.ActionRequest.Status] = RuntimeSchema.ActionRequest.StatusPending;
            row[RuntimeSchema.ActionRequest.MaxAttempts] = maxAttempts;
            row[RuntimeSchema.ActionRequest.Backoff] = backoff;
            _service.Create(row);
        }
    }

    /// <summary>Conversion between Dataverse attribute values and the engine's plain values.</summary>
    public static class DataverseValues
    {
        public static object ToPlain(object value)
        {
            switch (value)
            {
                case null: return null;
                case Money m: return (double)m.Value;
                case OptionSetValue o: return (double)o.Value;
                case OptionSetValueCollection oc: return oc.Select(o => (object)(double)o.Value).ToList();
                case EntityReference r: return new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["id"] = r.Id.ToString(), ["table"] = r.LogicalName, ["name"] = r.Name,
                };
                case AliasedValue a: return ToPlain(a.Value);
                case Guid g: return g.ToString();
                case int i: return (double)i;
                case long l: return (double)l;
                case decimal d: return (double)d;
                case double x: return x;
                case DateTime dt: return dt.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
                case bool b: return b;
                case string s: return s;
                default: return Convert.ToString(value, CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Converts back, shaped like the attribute's current value when one is known.</summary>
        public static object FromPlain(object value, object existing)
        {
            if (value == null) return null;
            switch (existing)
            {
                case Money _: return new Money(Convert.ToDecimal(Num(value), CultureInfo.InvariantCulture));
                case OptionSetValue _: return new OptionSetValue((int)Num(value));
                case int _: return (int)Num(value);
                case long _: return (long)Num(value);
                case decimal _: return Convert.ToDecimal(Num(value), CultureInfo.InvariantCulture);
                case double _: return Num(value);
                case DateTime _: return Date(value);
                case bool _: return value is bool b ? b : bool.Parse(Convert.ToString(value, CultureInfo.InvariantCulture));
                case EntityReference er when value is string s && Guid.TryParse(s, out var g): return new EntityReference(er.LogicalName, g);
                case string _: return Engine.Rules.RuleValues.ToText(value);
            }
            if (value is Dictionary<string, object> map && map.TryGetValue("id", out var id) && Guid.TryParse(Convert.ToString(id, CultureInfo.InvariantCulture), out var refId))
                return new EntityReference(J.Str(map, "table") ?? J.Str(map, "logicalName"), refId);
            if (value is double d) return Math.Abs(d % 1) < double.Epsilon && Math.Abs(d) < int.MaxValue ? (object)(int)d : Convert.ToDecimal(d, CultureInfo.InvariantCulture);
            if (value is string str && Engine.Rules.RuleValues.TryDate(str, out var dt)) return dt;
            if (value is bool || value is string || value is DateTime) return value;
            return JsonValue.Write(value);
        }

        private static double Num(object v) => Engine.Rules.RuleValues.TryNumber(v, out var d) ? d : 0;

        private static DateTime Date(object v) => Engine.Rules.RuleValues.TryDate(v, out var d) ? d : DateTime.MinValue;
    }
}
