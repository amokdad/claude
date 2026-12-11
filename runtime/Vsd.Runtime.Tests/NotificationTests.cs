using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Vsd.Runtime.Engine.Json;
using Vsd.Runtime.Engine.Ports;
using Vsd.Runtime.Plugins.Dataverse;
using Vsd.Runtime.Tests.Fakes;

namespace Vsd.Runtime.Tests
{
    /// <summary>What the engine prepares for the notification flow: addresses, rendered texts, Dataverse lookups.</summary>
    public class NotificationTests
    {
        private static void Submit(Host host) =>
            host.Runtime.StartCase("c1", "tradeLicenseRenewal", null, "applicant-1", Samples.Data(), "submitted", "applicant-1");

        [Fact]
        public void Applicant_receipt_uses_the_form_email_and_phone_and_a_bilingual_default_text()
        {
            var host = new Host(Samples.TradeLicense());
            Submit(host);

            var receipt = host.Gateway.Notifications.Single(n => n.ActionId == "notifyReceipt");
            Assert.Equal(new[] { "applicant@example.com" }, receipt.RecipientEmails);
            Assert.Equal(new[] { "+971501234567" }, receipt.RecipientPhones);
            Assert.Equal("Trade License Renewal: Receipt to applicant", receipt.RenderedSubject["en"]);
            Assert.StartsWith("تجديد الرخصة التجارية", receipt.RenderedSubject["ar"]);
            Assert.Contains("Current status", receipt.RenderedBody["en"]);
        }

        [Fact]
        public void Subject_and_body_placeholders_are_filled_from_the_case()
        {
            var host = new Host(Samples.TradeLicense(json =>
            {
                var receipt = ((List<object>)json["actions"]).Cast<Dictionary<string, object>>().Single(a => (string)a["id"] == "notifyReceipt");
                var notify = (Dictionary<string, object>)receipt["notify"];
                notify["subject"] = Samples.Obj(("en", "License {{form.license.number}} received"), ("ar", "تم استلام الرخصة {{form.license.number}}"));
                notify["body"] = Samples.Obj(("en", "Case {{case.id}}, {{form.renewalPeriodYears}} year(s).{{form.missing}}"));
            }));
            Submit(host);

            var n = host.Gateway.Notifications.Single(x => x.ActionId == "notifyReceipt");
            Assert.Equal("License TL-1001 received", n.RenderedSubject["en"]);
            Assert.Equal("تم استلام الرخصة TL-1001", n.RenderedSubject["ar"]);
            Assert.Equal("Case c1, 1 year(s).", n.RenderedBody["en"]);
            Assert.Equal("Case c1, 1 year(s).", n.RenderedBody["ar"]); // falls back to English
        }

        [Fact]
        public void Form_placeholders_fall_back_to_the_bound_case_column()
        {
            var host = new Host(Samples.TradeLicense(json =>
            {
                var receipt = ((List<object>)json["actions"]).Cast<Dictionary<string, object>>().Single(a => (string)a["id"] == "notifyReceipt");
                ((Dictionary<string, object>)receipt["notify"])["subject"] = Samples.Obj(("en", "Employees: {{form.employees}}"));
            }));
            var data = Samples.Data();
            data["case"] = new Dictionary<string, object> { ["vsd_employees"] = 12.0 };
            host.Runtime.StartCase("c1", "tradeLicenseRenewal", null, "applicant-1", data, "submitted", "applicant-1");
            Assert.Equal("Employees: 12", host.Gateway.Notifications.Single(x => x.ActionId == "notifyReceipt").RenderedSubject["en"]);
        }

        [Fact]
        public void Users_with_an_email_in_the_definition_get_it_others_are_looked_up_in_Dataverse()
        {
            var omar = Guid.NewGuid();
            var host = new Host(Samples.TradeLicense(json =>
            {
                foreach (var u in ((List<object>)((Dictionary<string, object>)json["org"])["users"]).Cast<Dictionary<string, object>>())
                {
                    if ((string)u["id"] == "uOmar") u["dataverseId"] = omar.ToString();
                    else u["email"] = (string)u["id"] + "@gov.example";
                }
            }));
            Submit(host);
            host.Clock.UtcNow = Host.Monday10Dubai.AddDays(3);
            host.Runtime.ProcessDueTimers("c1");

            var reminder = host.Gateway.Notifications.First(n => n.ActionId == "notifyAssigneeReminder");
            Assert.Contains(omar.ToString(), reminder.DataverseUserIds);
            Assert.Empty(reminder.RecipientEmails);
            var warning = host.Gateway.Notifications.FirstOrDefault(n => n.ActionId == "notifyManagerWarning");
            if (warning != null) Assert.All(warning.RecipientEmails, e => Assert.EndsWith("@gov.example", e));
        }

        [Fact]
        public void Gateway_payload_carries_the_email_and_sms_the_flow_sends()
        {
            var org = new FakeOrganizationService();
            var omar = org.Create(new Entity("systemuser") { ["internalemailaddress"] = "omar@gov.example", ["mobilephone"] = "+971500000001" });
            var defId = org.Create(new Entity("environmentvariabledefinition") { ["schemaname"] = NotificationDelivery.SmsWebhookVariable });
            org.Create(new Entity("environmentvariablevalue") { ["environmentvariabledefinitionid"] = defId, ["value"] = "https://sms.example/send" });
            var instance = org.Create(new Entity(RuntimeSchema.Instance.Table));

            var request = new NotificationRequest
            {
                CaseId = instance.ToString(),
                ActionId = "notifyReceipt",
                Channels = new List<string> { "email", "sms", "portal" },
                ToApplicant = true,
                RecipientEmails = new List<string> { "applicant@example.com" },
                RecipientPhones = new List<string> { "+971501234567" },
                DataverseUserIds = new List<string> { omar.ToString() },
                RenderedSubject = new Dictionary<string, string> { ["en"] = "Received", ["ar"] = "تم الاستلام" },
                RenderedBody = new Dictionary<string, string> { ["en"] = "We got it <today>.", ["ar"] = "استلمنا طلبك." },
            };
            new DataverseActionGateway(org).Notify(request);

            var row = Assert.Single(org.All(RuntimeSchema.ActionRequest.Table));
            Assert.Equal("notify", row.GetAttributeValue<string>(RuntimeSchema.ActionRequest.Type));
            Assert.Equal("pending", row.GetAttributeValue<string>(RuntimeSchema.ActionRequest.Status));
            var payload = (Dictionary<string, object>)JsonValue.Parse(row.GetAttributeValue<string>(RuntimeSchema.ActionRequest.Payload));
            var email = (Dictionary<string, object>)payload["email"];
            Assert.Equal("applicant@example.com;omar@gov.example", email["to"]);
            Assert.Equal("Received | تم الاستلام", email["subject"]);
            Assert.Contains("We got it &lt;today&gt;.", (string)email["body"]);
            Assert.Contains("dir=\"rtl\"", (string)email["body"]);
            var sms = (Dictionary<string, object>)payload["sms"];
            Assert.Equal("https://sms.example/send", sms["webhookUrl"]);
            Assert.Equal(new object[] { "+971501234567", "+971500000001" }, ((List<object>)sms["to"]).ToArray());
            Assert.Equal(new object[] { "portal" }, ((List<object>)payload["undelivered"]).ToArray());
        }

        [Fact]
        public void Without_an_sms_gateway_or_addresses_the_payload_says_why()
        {
            var org = new FakeOrganizationService();
            var instance = org.Create(new Entity(RuntimeSchema.Instance.Table));
            new DataverseActionGateway(org).Notify(new NotificationRequest
            {
                CaseId = instance.ToString(),
                Channels = new List<string> { "email", "sms" },
                RecipientPhones = new List<string> { "+971501234567" },
            });
            var payload = (Dictionary<string, object>)JsonValue.Parse(Assert.Single(org.All(RuntimeSchema.ActionRequest.Table)).GetAttributeValue<string>(RuntimeSchema.ActionRequest.Payload));
            Assert.False(payload.ContainsKey("email"));
            Assert.False(payload.ContainsKey("sms"));
            var warnings = ((List<object>)payload["warnings"]).Cast<string>().ToList();
            Assert.Contains(warnings, w => w.StartsWith("Email:", StringComparison.Ordinal));
            Assert.Contains(warnings, w => w.Contains(NotificationDelivery.SmsWebhookVariable));
        }
    }
}
