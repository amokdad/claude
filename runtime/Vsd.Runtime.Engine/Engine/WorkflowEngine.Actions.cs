using System;
using System.Collections.Generic;
using System.Linq;
using Vsd.Runtime.Engine.Definition;
using Vsd.Runtime.Engine.Json;
using Vsd.Runtime.Engine.Ports;
using Vsd.Runtime.Engine.Rules;
using Vsd.Runtime.Engine.State;

namespace Vsd.Runtime.Engine.Engine
{
    public enum ActionOutcome
    {
        Done,
        Queued,
        Skipped,
    }

    public sealed class ActionFailedException : Exception
    {
        public ActionFailedException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Service actions: notify, updateField, generateDocument, callApi, createRecord, startSubProcess, assign,
    /// escalate, runFlow, customPlugin. An invocation's "when" is checked first. Synchronous failures are retried
    /// up to retry.maxAttempts; integrations marked async are queued for Power Automate with their retry policy.
    /// </summary>
    public sealed partial class WorkflowEngine
    {
        internal void RunActions(IEnumerable<ActionInvocation> invocations, Token token)
        {
            foreach (var inv in invocations)
            {
                if (State.IsClosed && token != null) break;
                ExecuteAction(inv, token);
            }
        }

        internal ActionOutcome ExecuteAction(ActionInvocation inv, Token token)
        {
            if (!Model.Actions.TryGetValue(inv.ActionId ?? "", out var action))
                throw new WorkflowException("Action '" + inv.ActionId + "' is not defined.");
            var stepId = token?.StepId;
            if (!ConditionEvaluator.Evaluate(inv.When, Rules))
            {
                Audit(AuditEvents.ActionSkipped, stepId, action.Id + ": when=false");
                return ActionOutcome.Skipped;
            }

            var parameters = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var source in new[] { action.Block("params"), inv.Params })
                if (source != null) foreach (var kv in source) parameters[kv.Key] = kv.Value;

            Exception last = null;
            for (var attempt = 1; attempt <= action.MaxAttempts; attempt++)
            {
                try
                {
                    var outcome = Dispatch(action, parameters, token);
                    Audit(outcome == ActionOutcome.Queued ? AuditEvents.ActionQueued : AuditEvents.ActionExecuted, stepId,
                        action.Id + " (" + action.Type + ")" + (attempt > 1 ? " attempt " + attempt : ""));
                    return outcome;
                }
                catch (WorkflowException)
                {
                    throw; // configuration errors are not retried
                }
                catch (Exception ex)
                {
                    last = ex;
                    Audit(AuditEvents.ActionFailed, stepId, action.Id + " attempt " + attempt + ": " + ex.Message);
                }
            }
            throw new ActionFailedException("Action '" + action.Id + "' failed after " + action.MaxAttempts + " attempt(s): " + last?.Message, last);
        }

        private ActionOutcome Dispatch(ActionModel action, Dictionary<string, object> parameters, Token token)
        {
            var gateway = _services.Actions;
            var stepId = token?.StepId;
            switch (action.Type)
            {
                case "notify":
                    gateway.Notify(BuildNotification(action, token));
                    return ActionOutcome.Done;

                case "updateField":
                {
                    var block = action.Block("updateField");
                    var target = J.Str(block, "target") ?? throw new WorkflowException("updateField '" + action.Id + "' has no target.");
                    var value = RuleExpression.Evaluate(J.Str(block, "valueExpression"), Rules);
                    CaseData.Set(State, target, value);
                    Audit(AuditEvents.FieldUpdated, stepId, target + " = " + RuleValues.ToText(value));
                    return ActionOutcome.Done;
                }

                case "createRecord":
                {
                    var block = action.Block("createRecord");
                    var values = EvaluateMappings(J.Objs(block, "values"));
                    gateway.CreateRecord(State.CaseId, J.Str(block, "table"), values, J.Bool(block, "relateToCase"));
                    return ActionOutcome.Done;
                }

                case "generateDocument":
                {
                    var block = action.Block("generateDocument");
                    gateway.GenerateDocument(State.CaseId, J.Str(block, "templateId"), J.Str(block, "format") ?? "pdf", J.Str(block, "attachTo") ?? "case");
                    return ActionOutcome.Done;
                }

                case "callApi":
                {
                    var block = action.Block("callApi");
                    var request = new IntegrationRequest
                    {
                        CaseId = State.CaseId,
                        ActionId = action.Id,
                        StepId = stepId,
                        TokenId = token?.Id,
                        ConnectorKey = J.Str(block, "connectorKey"),
                        Method = J.Str(block, "method") ?? "POST",
                        Path = J.Str(block, "path"),
                        Async = action.Async,
                        MaxAttempts = action.MaxAttempts,
                        Backoff = action.Backoff,
                    };
                    foreach (var kv in EvaluateMappings(J.Objs(block, "requestMapping"))) request.Body[kv.Key] = kv.Value;
                    var response = gateway.CallApi(request);
                    if (response == null) return ActionOutcome.Queued;
                    ApplyResponseMapping(action, response);
                    return ActionOutcome.Done;
                }

                case "runFlow":
                {
                    var block = action.Block("runFlow");
                    gateway.RunFlow(State.CaseId, J.Str(block, "flowName"), EvaluateMappings(J.Objs(block, "inputs")));
                    return ActionOutcome.Done;
                }

                case "customPlugin":
                {
                    var block = action.Block("customPlugin");
                    var config = J.Obj(block, "config") ?? new Dictionary<string, object>();
                    gateway.RunCustom(State.CaseId, J.Str(block, "typeName"), config);
                    return ActionOutcome.Done;
                }

                case "startSubProcess":
                    gateway.StartSubProcess(State.CaseId, stepId, parameters);
                    return ActionOutcome.Done;

                case "assign":
                case "escalate":
                {
                    var strategyId = J.Str(parameters, "toStrategyId") ?? J.Str(parameters, "strategyId")
                                     ?? throw new WorkflowException(action.Type + " action '" + action.Id + "' needs params.toStrategyId.");
                    var items = State.WorkItems.Where(w => w.State == WorkItemStates.Open && (token == null || w.TokenId == token.Id)).ToList();
                    Reassign(items, strategyId, action.Type == "escalate");
                    return ActionOutcome.Done;
                }

                default:
                    throw new WorkflowException("Unknown action type '" + action.Type + "'.");
            }
        }

        private Dictionary<string, object> EvaluateMappings(IEnumerable<Dictionary<string, object>> mappings)
        {
            var rules = Rules;
            var values = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var m in mappings)
            {
                var target = J.Str(m, "target");
                if (target == null) continue;
                values[target] = RuleExpression.Evaluate(J.Str(m, "source"), rules);
            }
            return values;
        }

        private void ApplyResponseMapping(ActionModel action, IDictionary<string, object> response)
        {
            if (response == null) return;
            var block = action.Block("callApi");
            foreach (var m in J.Objs(block, "responseMapping"))
            {
                var source = J.Str(m, "source");
                var target = J.Str(m, "target");
                if (source == null || target == null) continue;
                object value = response;
                foreach (var part in source.Split('.'))
                    value = value is IDictionary<string, object> d && d.TryGetValue(part, out var next) ? next : null;
                CaseData.Set(State, target, value);
            }
        }

        private NotificationRequest BuildNotification(ActionModel action, Token token)
        {
            var block = action.Block("notify");
            var request = new NotificationRequest
            {
                CaseId = State.CaseId,
                ActionId = action.Id,
                StepId = token?.StepId,
                Channels = J.Strs(block, "channels"),
                TemplateId = J.Str(block, "templateId"),
                Subject = J.Obj(block, "subject"),
                Body = J.Obj(block, "body"),
            };
            var open = State.WorkItems.Where(w => w.State == WorkItemStates.Open && (token == null || w.TokenId == token.Id)).ToList();
            foreach (var r in J.Strs(block, "recipients"))
            {
                var colon = r.IndexOf(':');
                var kind = colon < 0 ? r : r.Substring(0, colon);
                var id = colon < 0 ? null : r.Substring(colon + 1);
                switch (kind)
                {
                    case "applicant":
                        request.ToApplicant = true;
                        break;
                    case "assignee":
                        foreach (var w in open)
                        {
                            if (w.AssignedToApplicant) request.ToApplicant = true;
                            else if (w.AssigneeUserId != null) request.RecipientUserIds.Add(w.AssigneeUserId);
                            else if (w.TeamId != null) request.RecipientTeamIds.Add(w.TeamId);
                        }
                        break;
                    case "manager":
                        foreach (var w in open.Where(w => w.AssigneeUserId != null))
                            if (Model.Users.TryGetValue(w.AssigneeUserId, out var u) && u.ManagerUserId != null) request.RecipientUserIds.Add(u.ManagerUserId);
                        break;
                    case "user":
                        request.RecipientUserIds.Add(id);
                        break;
                    case "team":
                        request.RecipientTeamIds.Add(id);
                        break;
                    case "role":
                        request.RecipientUserIds.AddRange(Model.Users.Values.Where(u => u.RoleIds.Contains(id)).Select(u => u.Id));
                        break;
                }
            }
            request.RecipientUserIds = request.RecipientUserIds.Distinct().ToList();
            request.RecipientTeamIds = request.RecipientTeamIds.Distinct().ToList();
            ResolveDelivery(request, action);
            return request;
        }

        /// <summary>
        /// Fills in what the delivery flow needs: addresses (org users' email, team members, the applicant's email and
        /// phone fields), Dataverse ids to look up when the definition has no address, and the rendered texts.
        /// </summary>
        private void ResolveDelivery(NotificationRequest request, ActionModel action)
        {
            request.ActionName = J.Str(action.Raw, "name") ?? action.Id;
            var users = new List<string>(request.RecipientUserIds);
            foreach (var teamId in request.RecipientTeamIds)
            {
                if (!Model.Teams.TryGetValue(teamId, out var team)) { AddGuid(request.DataverseTeamIds, teamId); continue; }
                if (team.MemberUserIds.Count > 0) users.AddRange(team.MemberUserIds);
                else AddGuid(request.DataverseTeamIds, team.DataverseId);
            }
            foreach (var userId in users.Distinct())
            {
                if (Model.Users.TryGetValue(userId, out var user))
                {
                    if (!string.IsNullOrWhiteSpace(user.Email)) AddText(request.RecipientEmails, user.Email);
                    else AddGuid(request.DataverseUserIds, user.DataverseId);
                }
                else AddGuid(request.DataverseUserIds, userId); // a raw systemuser id
            }
            if (request.ToApplicant)
            {
                request.ApplicantRef = State.SubmitterUserId;
                var rules = Rules;
                foreach (var field in Model.ContactFields)
                {
                    var value = RuleValues.ToText(rules.Resolve("form." + field.FieldId));
                    if (string.IsNullOrWhiteSpace(value) && field.Path != null) value = RuleValues.ToText(rules.Resolve(field.Path));
                    if (string.IsNullOrWhiteSpace(value) && field.Column != null) value = RuleValues.ToText(rules.Resolve("case." + field.Column));
                    AddText(field.Kind == "email" ? request.RecipientEmails : request.RecipientPhones, value);
                }
            }

            var service = Model.Name;
            var label = request.ActionName;
            foreach (var lang in new[] { "en", "ar" })
            {
                var serviceName = J.Str(service, lang) ?? J.Str(service, "en") ?? Model.ServiceId;
                var subject = J.Str(request.Subject, lang) ?? J.Str(request.Subject, "en");
                var body = J.Str(request.Body, lang) ?? J.Str(request.Body, "en");
                request.RenderedSubject[lang] = subject != null ? Render(subject) : serviceName + ": " + label;
                request.RenderedBody[lang] = body != null
                    ? Render(body)
                    : lang == "ar"
                        ? "تم تحديث طلبك (" + serviceName + "). الحالة الحالية: " + (State.Status ?? "") + "."
                        : "Your request (" + serviceName + ") has been updated. Current status: " + (State.Status ?? "") + ".";
            }
        }

        /// <summary>Replaces {{path}} placeholders (form.*, case.*, var.*, step.*, ...) with the case's values.</summary>
        internal string Render(string template)
        {
            if (string.IsNullOrEmpty(template) || template.IndexOf("{{", StringComparison.Ordinal) < 0) return template;
            var rules = Rules;
            return System.Text.RegularExpressions.Regex.Replace(template, @"\{\{\s*([A-Za-z0-9_.]+)\s*\}\}",
                m =>
                {
                    var path = m.Groups[1].Value;
                    var text = RuleValues.ToText(rules.Resolve(path));
                    // A case created in the back office has no form data: use the field's bound column on the case.
                    if (string.IsNullOrEmpty(text) && path.StartsWith("form.", StringComparison.Ordinal)
                        && Model.FieldColumns.TryGetValue(path.Substring(5), out var column))
                        text = RuleValues.ToText(rules.Resolve("case." + column));
                    return text ?? "";
                });
        }

        private static void AddText(List<string> list, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            value = value.Trim();
            if (!list.Contains(value, StringComparer.OrdinalIgnoreCase)) list.Add(value);
        }

        private static void AddGuid(List<string> list, string value)
        {
            if (Guid.TryParse(value, out var id) && !list.Contains(id.ToString())) list.Add(id.ToString());
        }
    }
}
