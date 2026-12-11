using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;

namespace Vsd.Infrastructure.Deployment.Dataverse;

/// <summary>
/// Installs the two cloud flows the workflow engine needs to act on its own (see runtime/docs/config-tables.md):
/// <list type="bullet">
/// <item><b>VSD: process due timers</b>: every 5 minutes calls the vsd_ProcessDueTimers custom API, so SLA warnings,
/// breaches, timer steps and boundary timers fire.</item>
/// <item><b>VSD: send notifications</b>: on create of a vsd_actionrequest of type notify, sends the email the engine
/// prepared (Office 365 Outlook), posts SMS to the vsd_smswebhookurl gateway when set, then marks the request
/// succeeded or failed.</item>
/// </list>
/// Flows are solution-aware and use connection references (VSD runtime: Dataverse / Outlook). A connection is a sign-in
/// that only a person can give, so the first deploy to an environment reuses a connection already used by another
/// connection reference for the same connector, or asks for one to be chosen once in the maker portal. Every later
/// deploy keeps that choice, updates the flow definitions when they change and turns the flows on.
/// </summary>
public sealed class DataverseRuntimeFlows(IDataverseRequestExecutor executor, string? solution, Func<string, Task> log)
{
    public const string DataverseConnector = "shared_commondataserviceforapps";
    public const string OutlookConnector = "shared_office365";
    public const string DataverseReference = "vsd_runtime_dataverse";
    public const string OutlookReference = "vsd_runtime_outlook";
    public const string SmsWebhookVariable = "vsd_smswebhookurl";
    public const int TimerIntervalMinutes = 5;

    public static readonly Guid TimersFlowId = new("6f1e0a52-3d0b-4c39-9a11-7d5a0c2f1a01");
    public static readonly Guid NotificationsFlowId = new("6f1e0a52-3d0b-4c39-9a11-7d5a0c2f1a02");

    public sealed record ConnectionRef(string LogicalName, string DisplayName, string Connector);

    public sealed record FlowSpec(Guid Id, string Name, string Description, IReadOnlyList<ConnectionRef> References, JsonObject Definition);

    public static readonly ConnectionRef Dataverse = new(DataverseReference, "VSD runtime: Dataverse", DataverseConnector);
    public static readonly ConnectionRef Outlook = new(OutlookReference, "VSD runtime: Office 365 Outlook", OutlookConnector);

    public static IReadOnlyList<FlowSpec> Flows =>
    [
        new(TimersFlowId, "VSD: process due timers",
            $"Every {TimerIntervalMinutes} minutes wakes cases whose SLA, timer step or boundary timer is due (custom API vsd_ProcessDueTimers).",
            [Dataverse], TimersDefinition()),
        new(NotificationsFlowId, "VSD: send notifications",
            "Sends the email and SMS of each notify action request the workflow engine queues, then marks it succeeded or failed.",
            [Dataverse, Outlook], NotificationsDefinition()),
    ];

    public async Task InstallAsync(CancellationToken ct)
    {
        await EnsureSmsVariableAsync(ct);
        var bound = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var reference in Flows.SelectMany(f => f.References).DistinctBy(r => r.LogicalName))
            bound[reference.LogicalName] = await EnsureConnectionReferenceAsync(reference, ct);

        foreach (var flow in Flows)
        {
            var missing = flow.References.Where(r => !bound[r.LogicalName]).Select(r => r.DisplayName).ToList();
            await EnsureFlowAsync(flow, turnOn: missing.Count == 0, ct);
            if (missing.Count > 0)
                await log($"\"{flow.Name}\" is installed but off: choose a connection for {string.Join(" and ", missing)} once " +
                          $"(make.powerapps.com → Solutions → {solution ?? "Default Solution"} → Connection references), then deploy again.");
        }
    }

    /// <summary>The scheduled flow: Recurrence → Perform an unbound action (vsd_ProcessDueTimers).</summary>
    internal static JsonObject TimersDefinition() => Definition(
        new JsonObject
        {
            ["Recurrence"] = new JsonObject
            {
                ["type"] = "Recurrence",
                ["recurrence"] = new JsonObject { ["frequency"] = "Minute", ["interval"] = TimerIntervalMinutes },
            },
        },
        new JsonObject
        {
            ["Process_due_timers"] = Dataverse_("PerformUnboundAction", new JsonObject { ["actionName"] = DataverseRuntimeInstaller.DueTimersApi }),
        });

    /// <summary>
    /// The notification flow. Trigger: row added to vsd_actionrequest with vsd_type = notify. The payload's "email"
    /// and "sms" blocks are prepared by the engine (runtime NotificationDelivery); the flow only delivers them.
    /// </summary>
    internal static JsonObject NotificationsDefinition()
    {
        const string payload = "outputs('Payload')";
        var sendEmail = new JsonObject
        {
            ["type"] = "OpenApiConnection",
            ["inputs"] = new JsonObject
            {
                ["host"] = Host(OutlookConnector, "SendEmailV2"),
                ["parameters"] = new JsonObject
                {
                    ["emailMessage/To"] = $"@{payload}?['email']?['to']",
                    ["emailMessage/Subject"] = $"@{payload}?['email']?['subject']",
                    ["emailMessage/Body"] = $"@{payload}?['email']?['body']",
                    ["emailMessage/Importance"] = "Normal",
                },
                ["authentication"] = "@parameters('$authentication')",
            },
        };
        var postSms = new JsonObject
        {
            ["type"] = "Http",
            ["inputs"] = new JsonObject
            {
                ["method"] = "POST",
                ["uri"] = $"@{{{payload}?['sms']?['webhookUrl']}}",
                ["headers"] = new JsonObject { ["Content-Type"] = "application/json" },
                ["body"] = new JsonObject
                {
                    ["to"] = "@{items('For_each_number')}",
                    ["text"] = $"@{{{payload}?['sms']?['text']}}",
                    ["caseId"] = "@{triggerOutputs()?['body/_vsd_workflowinstanceid_value']}",
                    ["actionRequestId"] = "@{triggerOutputs()?['body/vsd_actionrequestid']}",
                },
            },
        };
        return Definition(
            new JsonObject
            {
                ["When_an_action_request_is_added"] = new JsonObject
                {
                    ["type"] = "OpenApiConnectionWebhook",
                    ["inputs"] = new JsonObject
                    {
                        ["host"] = Host(DataverseConnector, "SubscribeWebhookTrigger"),
                        ["parameters"] = new JsonObject
                        {
                            ["subscriptionRequest/message"] = 1,               // added
                            ["subscriptionRequest/entityname"] = "vsd_actionrequest",
                            ["subscriptionRequest/scope"] = 4,                 // organization
                            ["subscriptionRequest/filterexpression"] = "vsd_type eq 'notify'",
                        },
                        ["authentication"] = "@parameters('$authentication')",
                    },
                },
            },
            new JsonObject
            {
                ["Payload"] = new JsonObject
                {
                    ["runAfter"] = new JsonObject(),
                    ["type"] = "Compose",
                    ["inputs"] = "@json(coalesce(triggerOutputs()?['body/vsd_payload'], '{}'))",
                },
                ["Deliver"] = new JsonObject
                {
                    ["runAfter"] = new JsonObject { ["Payload"] = new JsonArray("Succeeded") },
                    ["type"] = "Scope",
                    ["actions"] = new JsonObject
                    {
                        ["If_there_is_an_email"] = If($"@empty({payload}?['email'])", new JsonObject(), new JsonObject { ["Send_an_email"] = sendEmail }),
                        ["If_there_is_an_SMS"] = If($"@empty({payload}?['sms'])", new JsonObject(), new JsonObject
                        {
                            ["For_each_number"] = new JsonObject
                            {
                                ["type"] = "Foreach",
                                ["foreach"] = $"@{payload}?['sms']?['to']",
                                ["actions"] = new JsonObject { ["Post_SMS"] = postSms },
                            },
                        }, runAfter: new JsonObject { ["If_there_is_an_email"] = new JsonArray("Succeeded") }),
                    },
                },
                ["Mark_succeeded"] = MarkRequest("succeeded",
                    $"@{{concat('{{\"delivered\":true,\"email\":', if(empty({payload}?['email']), 'false', 'true'), ',\"sms\":', if(empty({payload}?['sms']), 'false', 'true'), ',\"warnings\":', string(coalesce({payload}?['warnings'], json('[]'))), ',\"undelivered\":', string(coalesce({payload}?['undelivered'], json('[]'))), '}}')}}",
                    new JsonObject { ["Deliver"] = new JsonArray("Succeeded") }),
                ["Mark_failed"] = MarkRequest("failed",
                    "@{take(string(result('Deliver')), 4000)}",
                    new JsonObject { ["Deliver"] = new JsonArray("Failed", "TimedOut") }),
            });
    }

    private static JsonObject MarkRequest(string status, string response, JsonObject runAfter)
    {
        var action = Dataverse_("UpdateRecord", new JsonObject
        {
            ["entityName"] = "vsd_actionrequests",
            ["recordId"] = "@triggerOutputs()?['body/vsd_actionrequestid']",
            ["item/vsd_status"] = status,
            ["item/vsd_response"] = response,
        });
        action["runAfter"] = runAfter;
        return action;
    }

    /// <summary>Condition: runs <paramref name="whenFalse"/> when <paramref name="isEmpty"/> evaluates to false.</summary>
    private static JsonObject If(string isEmpty, JsonObject whenTrue, JsonObject whenFalse, JsonObject? runAfter = null) => new()
    {
        ["runAfter"] = runAfter ?? new JsonObject(),
        ["type"] = "If",
        ["expression"] = new JsonObject { ["equals"] = new JsonArray(isEmpty, false) },
        ["actions"] = whenFalse,
        ["else"] = new JsonObject { ["actions"] = whenTrue },
    };

    private static JsonObject Dataverse_(string operation, JsonObject parameters) => new()
    {
        ["runAfter"] = new JsonObject(),
        ["type"] = "OpenApiConnection",
        ["inputs"] = new JsonObject
        {
            ["host"] = Host(DataverseConnector, operation),
            ["parameters"] = parameters,
            ["authentication"] = "@parameters('$authentication')",
        },
    };

    private static JsonObject Host(string connector, string operation) => new()
    {
        ["connectionName"] = connector,
        ["operationId"] = operation,
        ["apiId"] = "/providers/Microsoft.PowerApps/apis/" + connector,
    };

    private static JsonObject Definition(JsonObject triggers, JsonObject actions) => new()
    {
        ["$schema"] = "https://schema.management.azure.com/providers/Microsoft.Logic/schemas/2016-06-01/workflowdefinition.json#",
        ["contentVersion"] = "1.0.0.0",
        ["parameters"] = new JsonObject
        {
            ["$connections"] = new JsonObject { ["defaultValue"] = new JsonObject(), ["type"] = "Object" },
            ["$authentication"] = new JsonObject { ["defaultValue"] = new JsonObject(), ["type"] = "SecureObject" },
        },
        ["triggers"] = triggers,
        ["actions"] = actions,
    };

    /// <summary>The workflow row's clientdata: connection references by connector, plus the definition.</summary>
    public static string ClientData(FlowSpec flow)
    {
        var references = new JsonObject();
        foreach (var r in flow.References)
            references[r.Connector] = new JsonObject
            {
                ["runtimeSource"] = "embedded",
                ["connection"] = new JsonObject { ["connectionReferenceLogicalName"] = r.LogicalName },
                ["api"] = new JsonObject { ["name"] = r.Connector },
            };
        return new JsonObject
        {
            ["properties"] = new JsonObject
            {
                ["connectionReferences"] = references,
                ["definition"] = flow.Definition.DeepClone(),
                ["templateName"] = "",
            },
            ["schemaVersion"] = "1.0.0.0",
        }.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    /// <summary>
    /// Creates the connection reference when missing. Returns true when it has a connection: its own, or one reused from
    /// another connection reference for the same connector (a connection someone already signed in to in this environment).
    /// </summary>
    private async Task<bool> EnsureConnectionReferenceAsync(ConnectionRef reference, CancellationToken ct)
    {
        var connectorId = "/providers/Microsoft.PowerApps/apis/" + reference.Connector;
        var existing = await FirstAsync("connectionreference", ct, q =>
        {
            q.ColumnSet = new ColumnSet("connectionid");
            q.Criteria.AddCondition("connectionreferencelogicalname", ConditionOperator.Equal, reference.LogicalName);
        });
        if (existing?.GetAttributeValue<string>("connectionid") is { Length: > 0 }) return true;

        var reuse = await FirstAsync("connectionreference", ct, q =>
        {
            q.ColumnSet = new ColumnSet("connectionid", "connectionreferencedisplayname");
            q.Criteria.AddCondition("connectorid", ConditionOperator.Equal, connectorId);
            q.Criteria.AddCondition("connectionid", ConditionOperator.NotNull);
            q.Criteria.AddCondition("connectionreferencelogicalname", ConditionOperator.NotEqual, reference.LogicalName);
        });
        var connectionId = reuse?.GetAttributeValue<string>("connectionid");

        if (existing is null)
        {
            var row = new Entity("connectionreference")
            {
                ["connectionreferencelogicalname"] = reference.LogicalName,
                ["connectionreferencedisplayname"] = reference.DisplayName,
                ["connectorid"] = connectorId,
                ["description"] = "Used by the Visual Service Designer runtime flows.",
            };
            if (connectionId is not null)
            {
                row["connectionid"] = connectionId;
                try
                {
                    await CreateAsync(row, ct);
                    await log($"Created connection reference \"{reference.DisplayName}\" using the connection of \"{reuse!.GetAttributeValue<string>("connectionreferencedisplayname")}\".");
                    return true;
                }
                catch (Exception ex) when (IsConnectionDenied(ex))
                {
                    // Someone else's connection that the deploy's app user may not use: leave it for a person to pick.
                    row.Attributes.Remove("connectionid");
                }
            }
            await CreateAsync(row, ct);
            await log($"Created connection reference \"{reference.DisplayName}\" (no connection yet).");
            return false;
        }
        if (connectionId is null) return false;
        try
        {
            await executor.ExecuteAsync(new UpdateRequest { Target = new Entity("connectionreference", existing.Id) { ["connectionid"] = connectionId } }, ct);
            await log($"Connection reference \"{reference.DisplayName}\" now uses the connection of \"{reuse!.GetAttributeValue<string>("connectionreferencedisplayname")}\".");
            return true;
        }
        catch (Exception ex) when (IsConnectionDenied(ex))
        {
            return false;
        }
    }

    private async Task EnsureFlowAsync(FlowSpec flow, bool turnOn, CancellationToken ct)
    {
        var clientData = ClientData(flow);
        var existing = await FirstAsync("workflow", ct, q =>
        {
            q.ColumnSet = new ColumnSet("clientdata", "statecode", "name");
            q.Criteria.AddCondition("workflowid", ConditionOperator.Equal, flow.Id);
        });
        var isOn = existing?.GetAttributeValue<OptionSetValue>("statecode")?.Value == 1;
        if (existing is null)
        {
            var row = new Entity("workflow", flow.Id)
            {
                ["workflowid"] = flow.Id,
                ["name"] = flow.Name,
                ["description"] = flow.Description,
                ["category"] = new OptionSetValue(5),  // modern flow
                ["type"] = new OptionSetValue(1),      // definition
                ["primaryentity"] = "none",
                ["clientdata"] = clientData,
            };
            await CreateAsync(row, ct);
            await log($"Created cloud flow \"{flow.Name}\".");
        }
        else if (!SameJson(existing.GetAttributeValue<string>("clientdata"), clientData))
        {
            if (isOn) await SetStateAsync(flow.Id, on: false, ct);
            isOn = false;
            await executor.ExecuteAsync(new UpdateRequest { Target = new Entity("workflow", flow.Id) { ["clientdata"] = clientData, ["description"] = flow.Description } }, ct);
            await log($"Updated cloud flow \"{flow.Name}\".");
        }

        if (turnOn && !isOn)
        {
            try
            {
                await SetStateAsync(flow.Id, on: true, ct);
                await log($"Turned on \"{flow.Name}\".");
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                await log($"\"{flow.Name}\" is installed but off: it could not be turned on from the deploy ({ex.Message}). " +
                          "Turn it on once in make.powerapps.com (Solutions → the solution → Cloud flows) as the owner of its connections.");
            }
        }
    }

    private Task SetStateAsync(Guid id, bool on, CancellationToken ct) =>
        executor.ExecuteAsync(new UpdateRequest
        {
            Target = new Entity("workflow", id)
            {
                ["statecode"] = new OptionSetValue(on ? 1 : 0),
                ["statuscode"] = new OptionSetValue(on ? 2 : 1),
            },
        }, ct);

    /// <summary>Environment variable for the SMS gateway URL (empty by default: SMS is reported as undelivered).</summary>
    private async Task EnsureSmsVariableAsync(CancellationToken ct)
    {
        var existing = await FirstAsync("environmentvariabledefinition", ct, q =>
        {
            q.ColumnSet = new ColumnSet("schemaname");
            q.Criteria.AddCondition("schemaname", ConditionOperator.Equal, SmsWebhookVariable);
        });
        if (existing is not null) return;
        await CreateAsync(new Entity("environmentvariabledefinition")
        {
            ["schemaname"] = SmsWebhookVariable,
            ["displayname"] = "VSD: SMS gateway URL",
            ["description"] = "HTTPS endpoint that receives { to, text, caseId } as JSON for each SMS. Leave empty to skip SMS.",
            ["type"] = new OptionSetValue(100000000), // string
        }, ct);
        await log($"Created environment variable {SmsWebhookVariable} (set it to an SMS gateway URL to send SMS).");
    }

    /// <summary>Dataverse refuses a connection the caller has no rights on (403 ConnectionAuthorizationFailed).</summary>
    internal static bool IsConnectionDenied(Exception ex) =>
        ex.ToString().Contains("ConnectionAuthorizationFailed", StringComparison.OrdinalIgnoreCase)
        || ex.ToString().Contains("does not have the minimum required permission", StringComparison.OrdinalIgnoreCase);

    internal static bool SameJson(string? a, string b)
    {
        if (string.IsNullOrWhiteSpace(a)) return false;
        try
        {
            var left = JsonNode.Parse(a);
            var right = JsonNode.Parse(b);
            // Dataverse adds its own keys to clientdata; compare what we own.
            return JsonNode.DeepEquals(left?["properties"]?["definition"], right?["properties"]?["definition"])
                && JsonNode.DeepEquals(left?["properties"]?["connectionReferences"], right?["properties"]?["connectionReferences"]);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<Guid> CreateAsync(Entity row, CancellationToken ct)
    {
        var create = new CreateRequest { Target = row };
        if (solution is not null) create["SolutionUniqueName"] = solution;
        return ((CreateResponse)await executor.ExecuteAsync(create, ct)).id;
    }

    private async Task<Entity?> FirstAsync(string table, CancellationToken ct, Action<QueryExpression> shape)
    {
        var q = new QueryExpression(table) { TopCount = 1 };
        shape(q);
        return ((RetrieveMultipleResponse)await executor.ExecuteAsync(new RetrieveMultipleRequest { Query = q }, ct)).EntityCollection.Entities.FirstOrDefault();
    }
}
