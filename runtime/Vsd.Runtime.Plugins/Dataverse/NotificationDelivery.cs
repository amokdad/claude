using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Vsd.Runtime.Engine.Ports;

namespace Vsd.Runtime.Plugins.Dataverse
{
    /// <summary>
    /// Turns a notification into what the "VSD: send notifications" cloud flow delivers, stored in the
    /// vsd_actionrequest payload:
    /// <code>
    /// "email": { "to": "a@x.com;b@y.com", "subject": "...", "body": "&lt;html&gt;" }      (channel email)
    /// "sms":   { "to": ["+9715..."], "text": "...", "webhookUrl": "https://..." }           (channel sms)
    /// "undelivered": ["teams", ...], "warnings": ["..."]
    /// </code>
    /// Addresses come from the engine (definition emails, the applicant's email/phone fields) plus Dataverse lookups:
    /// systemusers and team members without an address in the definition, and the case submitter (contact or user).
    /// SMS is pluggable: the flow POSTs { to, text, caseId } to the URL in environment variable vsd_smswebhookurl
    /// (any SMS gateway, an Azure Function or a Logic App); without it SMS is reported as undelivered.
    /// </summary>
    public static class NotificationDelivery
    {
        public const string SmsWebhookVariable = "vsd_smswebhookurl";
        private static readonly string[] Delivered = { "email", "sms" };

        public static Dictionary<string, object> Build(IOrganizationService service, NotificationRequest r)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            var warnings = new List<string>();
            var emails = new List<string>(r.RecipientEmails);
            var phones = new List<string>(r.RecipientPhones);
            var channels = r.Channels.Count == 0 ? new List<string> { "email" } : r.Channels;

            try
            {
                var userIds = new List<Guid>(r.DataverseUserIds.Select(Guid.Parse));
                foreach (var team in r.DataverseTeamIds) userIds.AddRange(TeamMembers(service, Guid.Parse(team)));
                foreach (var user in userIds.Distinct()) AddContact(service, "systemuser", user, "internalemailaddress", "mobilephone", emails, phones);
                if (r.ToApplicant && Guid.TryParse(r.ApplicantRef, out var applicant)
                    && !r.RecipientEmails.Any() && !r.RecipientPhones.Any())
                {
                    if (!AddContact(service, "contact", applicant, "emailaddress1", "mobilephone", emails, phones))
                        AddContact(service, "systemuser", applicant, "internalemailaddress", "mobilephone", emails, phones);
                }
            }
            catch (Exception ex)
            {
                warnings.Add("Recipient lookup failed: " + ex.Message);
            }

            var subjectEn = Text(r.RenderedSubject, "en");
            var subjectAr = Text(r.RenderedSubject, "ar");
            var bodyEn = Text(r.RenderedBody, "en");
            var bodyAr = Text(r.RenderedBody, "ar");

            if (channels.Contains("email"))
            {
                if (emails.Count == 0) warnings.Add("Email: no recipient has an email address.");
                else
                    result["email"] = new Dictionary<string, object>
                    {
                        ["to"] = string.Join(";", emails),
                        ["subject"] = subjectAr == null || subjectAr == subjectEn ? subjectEn : subjectEn + " | " + subjectAr,
                        ["body"] = Html(subjectEn, bodyEn, subjectAr, bodyAr),
                    };
            }
            if (channels.Contains("sms"))
            {
                var url = EnvironmentVariable(service, SmsWebhookVariable);
                if (phones.Count == 0) warnings.Add("SMS: no recipient has a mobile number.");
                else if (string.IsNullOrWhiteSpace(url)) warnings.Add("SMS: set environment variable " + SmsWebhookVariable + " to an SMS gateway URL.");
                else
                    result["sms"] = new Dictionary<string, object>
                    {
                        ["to"] = phones,
                        ["text"] = string.Join("\n", new[] { bodyEn, bodyAr }.Where(t => !string.IsNullOrEmpty(t)).Distinct()),
                        ["webhookUrl"] = url.Trim(),
                    };
            }
            var undelivered = channels.Where(c => !Delivered.Contains(c)).ToList();
            if (undelivered.Count > 0) result["undelivered"] = undelivered;
            if (warnings.Count > 0) result["warnings"] = warnings;
            return result;
        }

        internal static string Html(string subjectEn, string bodyEn, string subjectAr, string bodyAr)
        {
            var sb = new StringBuilder("<html><body style=\"font-family:Segoe UI,Tahoma,Arial,sans-serif\">");
            Block(sb, "ltr", "en", subjectEn, bodyEn);
            if (!string.IsNullOrEmpty(bodyAr) && bodyAr != bodyEn)
            {
                sb.Append("<hr/>");
                Block(sb, "rtl", "ar", subjectAr, bodyAr);
            }
            return sb.Append("</body></html>").ToString();
        }

        private static void Block(StringBuilder sb, string dir, string lang, string subject, string body)
        {
            sb.Append("<div dir=\"").Append(dir).Append("\" lang=\"").Append(lang).Append("\">");
            if (!string.IsNullOrEmpty(subject)) sb.Append("<p><strong>").Append(WebUtility.HtmlEncode(subject)).Append("</strong></p>");
            if (!string.IsNullOrEmpty(body)) sb.Append("<p>").Append(WebUtility.HtmlEncode(body).Replace("\n", "<br/>")).Append("</p>");
            sb.Append("</div>");
        }

        private static string Text(Dictionary<string, string> texts, string lang) =>
            texts != null && texts.TryGetValue(lang, out var t) && !string.IsNullOrWhiteSpace(t) ? t : null;

        private static bool AddContact(IOrganizationService service, string table, Guid id, string emailColumn, string phoneColumn,
            List<string> emails, List<string> phones)
        {
            var q = new QueryExpression(table) { ColumnSet = new ColumnSet(emailColumn, phoneColumn), TopCount = 1 };
            q.Criteria.AddCondition(table + "id", ConditionOperator.Equal, id);
            var row = service.RetrieveMultiple(q).Entities.FirstOrDefault();
            if (row == null) return false;
            Add(emails, row.GetAttributeValue<string>(emailColumn));
            Add(phones, row.GetAttributeValue<string>(phoneColumn));
            return true;
        }

        private static IEnumerable<Guid> TeamMembers(IOrganizationService service, Guid teamId)
        {
            var q = new QueryExpression("teammembership") { ColumnSet = new ColumnSet("systemuserid") };
            q.Criteria.AddCondition("teamid", ConditionOperator.Equal, teamId);
            return service.RetrieveMultiple(q).Entities.Select(e => e.GetAttributeValue<Guid>("systemuserid")).Where(g => g != Guid.Empty).ToList();
        }

        private static void Add(List<string> list, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            value = value.Trim();
            if (!list.Contains(value, StringComparer.OrdinalIgnoreCase)) list.Add(value);
        }

        /// <summary>Current value of an environment variable, else its default; null when it does not exist.</summary>
        public static string EnvironmentVariable(IOrganizationService service, string schemaName)
        {
            var q = new QueryExpression(RuntimeSchema.EnvironmentVariable.DefinitionTable)
            {
                ColumnSet = new ColumnSet(RuntimeSchema.EnvironmentVariable.DefaultValue),
                TopCount = 1,
            };
            q.Criteria.AddCondition(RuntimeSchema.EnvironmentVariable.SchemaName, ConditionOperator.Equal, schemaName);
            var definition = service.RetrieveMultiple(q).Entities.FirstOrDefault();
            if (definition == null) return null;
            var vq = new QueryExpression(RuntimeSchema.EnvironmentVariable.ValueTable) { ColumnSet = new ColumnSet(RuntimeSchema.EnvironmentVariable.Value), TopCount = 1 };
            vq.Criteria.AddCondition(RuntimeSchema.EnvironmentVariable.DefinitionId, ConditionOperator.Equal, definition.Id);
            var value = service.RetrieveMultiple(vq).Entities.FirstOrDefault()?.GetAttributeValue<string>(RuntimeSchema.EnvironmentVariable.Value);
            return string.IsNullOrWhiteSpace(value) ? definition.GetAttributeValue<string>(RuntimeSchema.EnvironmentVariable.DefaultValue) : value;
        }
    }
}
