using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
using Vsd.Domain.Definition;
using ConditionOperator = Microsoft.Xrm.Sdk.Query.ConditionOperator;

namespace Vsd.Infrastructure.Deployment.Dataverse;

/// <summary>
/// End-to-end check of the installed workflow engine: creates a test case record, then plays the back-office and portal
/// users by picking the first outcome of each open work item until the case closes, and reports where the case went,
/// who each work item was assigned to and what the audit log recorded. The test records stay, commented "Runtime check".
/// </summary>
public sealed class DataverseRuntimeCheck(IDataverseRequestExecutor executor)
{
    public const int MaxSteps = 10;

    public sealed record Result(bool Closed, Guid CaseId, Guid? InstanceId, IReadOnlyList<string> Log);

    public async Task<Result> RunAsync(ServiceDefinition def, string caseTable, CancellationToken ct)
    {
        var log = new List<string>();
        var caseId = ((CreateResponse)await executor.ExecuteAsync(new CreateRequest { Target = new Entity(caseTable) }, ct)).id;
        log.Add($"Created a {caseTable} record ({caseId}) at {DateTimeOffset.UtcNow:HH:mm:ss} UTC.");

        var instance = await FirstAsync("vsd_workflowinstance", ct, q =>
        {
            q.ColumnSet = new ColumnSet("vsd_currentsteps", "vsd_status", "vsd_isclosed", "vsd_version");
            q.Criteria.AddCondition("vsd_regardingid", ConditionOperator.Equal, caseId.ToString());
        });
        if (instance is null)
        {
            log.Add("No workflow instance was created: the engine's step on the case table is not registered or did not run.");
            return new Result(false, caseId, null, log);
        }
        log.Add($"Workflow instance {instance.Id} started on version {instance.GetAttributeValue<string>("vsd_version")}.");

        var steps = (def.Journey?.Steps ?? []).Where(s => s.Id is not null).ToDictionary(s => s.Id, StringComparer.Ordinal);
        var closed = false;
        for (var i = 0; i < MaxSteps; i++)
        {
            instance = await RetrieveAsync("vsd_workflowinstance", instance.Id, ct, "vsd_currentsteps", "vsd_status", "vsd_isclosed");
            var current = instance.GetAttributeValue<string>("vsd_currentsteps") ?? "";
            if (instance.GetAttributeValue<bool>("vsd_isclosed"))
            {
                log.Add($"Case closed (status {instance.GetAttributeValue<string>("vsd_status")}).");
                closed = true;
                break;
            }
            log.Add($"Case is at {current} (status {instance.GetAttributeValue<string>("vsd_status")}).");

            var items = await ListAsync("vsd_workitem", ct, q =>
            {
                q.ColumnSet = new ColumnSet("vsd_stepid", "vsd_kind", "vsd_key", "ownerid", "vsd_teamref", "vsd_assigneeref");
                q.Criteria.AddCondition("vsd_workflowinstanceid", ConditionOperator.Equal, instance.Id);
                q.Criteria.AddCondition("vsd_state", ConditionOperator.Equal, "open");
            });
            if (items.Count == 0)
            {
                log.Add("No open work item: the case is waiting on something else (a timer or an integration).");
                break;
            }
            var item = items[0];
            var stepId = item.GetAttributeValue<string>("vsd_stepid");
            var kind = item.GetAttributeValue<string>("vsd_kind");
            var owner = item.GetAttributeValue<EntityReference>("ownerid");
            log.Add($"Work item on {stepId} ({kind}) is owned by {owner?.LogicalName} {owner?.Name ?? owner?.Id.ToString()}"
                    + (item.GetAttributeValue<string>("vsd_teamref") is { Length: > 0 } team ? $", team {team}" : "") + ".");

            var update = new Entity("vsd_workitem", item.Id);
            if (kind is "approval" or "vote")
            {
                update["vsd_decision"] = "approve";
                log.Add($"Deciding {stepId}: approve.");
            }
            else
            {
                var outcome = steps.TryGetValue(stepId ?? "", out var step) ? step.Outcomes?.FirstOrDefault()?.Id : null;
                if (outcome is null)
                {
                    log.Add($"Step {stepId} has no outcome to choose; stopping.");
                    break;
                }
                update["vsd_outcome"] = outcome;
                update["vsd_comment"] = "Runtime check";
                log.Add($"Completing {stepId} with outcome {outcome}.");
            }
            await executor.ExecuteAsync(new UpdateRequest { Target = update }, ct);
        }

        var audit = await ListAsync("vsd_auditlog", ct, q =>
        {
            q.ColumnSet = new ColumnSet("vsd_event", "vsd_stepid");
            q.Criteria.AddCondition("vsd_workflowinstanceid", ConditionOperator.Equal, instance.Id);
            q.AddOrder("vsd_at", OrderType.Ascending);
        });
        log.Add($"Audit log: {audit.Count} entries ({string.Join(", ", audit.Select(a => a.GetAttributeValue<string>("vsd_event") + (a.GetAttributeValue<string>("vsd_stepid") is { } s ? "@" + s : "")))}).");

        var record = await RetrieveAsync(caseTable, caseId, ct, "vsd_currentstepid", "vsd_serviceversion");
        log.Add($"Case record now shows step {record.GetAttributeValue<string>("vsd_currentstepid")} on version {record.GetAttributeValue<string>("vsd_serviceversion")}.");
        return new Result(closed, caseId, instance.Id, log);
    }

    private async Task<Entity> RetrieveAsync(string table, Guid id, CancellationToken ct, params string[] columns) =>
        ((RetrieveResponse)await executor.ExecuteAsync(new RetrieveRequest { Target = new EntityReference(table, id), ColumnSet = new ColumnSet(columns) }, ct)).Entity;

    private async Task<List<Entity>> ListAsync(string table, CancellationToken ct, Action<QueryExpression> build)
    {
        var q = new QueryExpression(table);
        build(q);
        return ((RetrieveMultipleResponse)await executor.ExecuteAsync(new RetrieveMultipleRequest { Query = q }, ct)).EntityCollection.Entities.ToList();
    }

    private async Task<Entity?> FirstAsync(string table, CancellationToken ct, Action<QueryExpression> build) =>
        (await ListAsync(table, ct, build)).FirstOrDefault();
}
