namespace Vsd.Runtime.Plugins.Dataverse
{
    /// <summary>
    /// Logical names of the runtime config and execution tables (see runtime/docs/config-tables.md).
    /// The compiler's Dataverse generator creates these tables once per environment; they are service-agnostic.
    /// </summary>
    public static class RuntimeSchema
    {
        /// <summary>
        /// Config rows emitted by the compiler's RuntimeConfigGenerator (workstream 6), one {prefix}_serviceconfig row per
        /// service version keyed "service@version". Record field names map to columns as {prefix}_ + lower-case field
        /// name (serviceKey → vsd_servicekey). The row carries the full definition, so the engine needs no other
        /// config table ({prefix}_stepconfig / transitionconfig / ruleconfig are for reporting and tooling).
        /// </summary>
        public static class Definition
        {
            public const string Table = "vsd_serviceconfig";
            public const string Id = "vsd_serviceconfigid";
            public const string Name = "vsd_name";
            public const string ServiceId = "vsd_servicekey";
            public const string Version = "vsd_serviceversion";
            public const string Status = "vsd_status";
            public const string InFlightPolicy = "vsd_inflightpolicy";
            public const string Json = "vsd_definition";
            public const string ModifiedOn = "modifiedon";
            public const string StatusPublished = "published";
        }

        /// <summary>
        /// Environment variable {prefix}_{slug}_activeversion (compiler's ALM generator) names the version new cases
        /// start on. Falls back to the highest published serviceconfig row when it is not set.
        /// </summary>
        public static class EnvironmentVariable
        {
            public const string DefinitionTable = "environmentvariabledefinition";
            public const string DefinitionId = "environmentvariabledefinitionid";
            public const string SchemaName = "schemaname";
            public const string DefaultValue = "defaultvalue";
            public const string ValueTable = "environmentvariablevalue";
            public const string Value = "value";

            public static string ActiveVersion(string prefix, string serviceId) => prefix + "_" + Slug(serviceId) + "_activeversion";
        }

        /// <summary>Columns the compiler adds to each service's case table; the runtime keeps them in sync.</summary>
        public static class CaseColumns
        {
            public static string Version(string prefix) => prefix + "_serviceversion";
            public static string CurrentStep(string prefix) => prefix + "_currentstepid";
            public static string Status(string prefix) => prefix + "_casestatus";
            /// <summary>Contact who applied (set by the portal form): the applicant's "My requests" list filters on it.</summary>
            public static string Applicant(string prefix) => prefix + "_applicantid";
            /// <summary>
            /// Written by the portal when the applicant finishes their step ("outcomeId", "stepId:outcomeId", optionally
            /// followed by "|nonce" so the same answer twice is still a change). ApplicantActionPlugin completes the step.
            /// </summary>
            public static string ApplicantAction(string prefix) => prefix + "_applicantaction";
        }

        /// <summary>"tradeLicenseRenewal" → "tradelicenserenewal" (same as the compiler's Naming.Slug).</summary>
        public static string Slug(string value)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var ch in (value ?? "").ToLowerInvariant())
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9')) sb.Append(ch);
            return sb.ToString();
        }

        /// <summary>
        /// Option value of a status in the generated case status choice. Same FNV-1a scheme as the compiler's
        /// Naming.StableOptionValue, applied in statusModel order.
        /// </summary>
        public static int StatusOptionValue(System.Collections.Generic.IList<string> statusIds, string statusId)
        {
            var used = new System.Collections.Generic.HashSet<long>();
            foreach (var id in statusIds)
            {
                uint h = 2166136261;
                foreach (var ch in id) { h ^= ch; h *= 16777619; }
                var v = 100000000L + h % 900000;
                while (!used.Add(v)) v++;
                if (id == statusId) return (int)v;
            }
            return -1;
        }

        /// <summary>
        /// Engine state per running case (owned by the runtime solution). The version is pinned here and mirrored to
        /// the case table's {prefix}_serviceversion column.
        /// </summary>
        public static class Instance
        {
            public const string Table = "vsd_workflowinstance";
            public const string Id = "vsd_workflowinstanceid";
            public const string Name = "vsd_name";
            public const string ServiceId = "vsd_serviceid";
            public const string Version = "vsd_version";
            public const string RegardingTable = "vsd_regardingtable";
            public const string RegardingId = "vsd_regardingid";
            public const string SubmitterRef = "vsd_submitterref";
            public const string FormData = "vsd_formdata";
            public const string StartOutcome = "vsd_startoutcome";
            public const string State = "vsd_state";
            public const string Status = "vsd_status";
            public const string CurrentSteps = "vsd_currentsteps";
            public const string NextTimerDue = "vsd_nexttimerdue";
            public const string IsClosed = "vsd_isclosed";
            public const string Result = "vsd_result";
        }

        /// <summary>Tasks, approval levels and committee votes. Back-office users act by setting outcome / decision.</summary>
        public static class WorkItem
        {
            public const string Table = "vsd_workitem";
            public const string Id = "vsd_workitemid";
            public const string Name = "vsd_name";
            public const string Instance = "vsd_workflowinstanceid";
            public const string Key = "vsd_key";
            public const string StepId = "vsd_stepid";
            public const string Kind = "vsd_kind";
            public const string State = "vsd_state";
            public const string AssigneeRef = "vsd_assigneeref";
            public const string TeamRef = "vsd_teamref";
            public const string Queue = "vsd_queue";
            public const string ClaimRequired = "vsd_claimrequired";
            public const string Escalated = "vsd_escalated";
            public const string Outcome = "vsd_outcome";
            public const string Decision = "vsd_decision";
            public const string Comment = "vsd_comment";
            public const string Claim = "vsd_claim";
            public const string Owner = "ownerid";
            /// <summary>What the inbox offers: JSON [{ "type": "outcome"|"decision"|"claim", "id", "en", "ar" }].</summary>
            public const string Actions = "vsd_actions";
            /// <summary>The case record the work is about, so the inbox can open it.</summary>
            public const string RegardingTable = "vsd_regardingtable";
            public const string RegardingId = "vsd_regardingid";
            public const string CaseNumber = "vsd_casenumber";
        }

        public static class Audit
        {
            public const string Table = "vsd_auditlog";
            public const string Instance = "vsd_workflowinstanceid";
            public const string Name = "vsd_name";
            public const string Event = "vsd_event";
            public const string StepId = "vsd_stepid";
            public const string UserRef = "vsd_userref";
            public const string Detail = "vsd_detail";
            public const string Version = "vsd_version";
            public const string At = "vsd_at";
        }

        /// <summary>Outbound work for async processing: notifications, documents, integrations (Power Automate), flows.</summary>
        public static class ActionRequest
        {
            public const string Table = "vsd_actionrequest";
            public const string Id = "vsd_actionrequestid";
            public const string Instance = "vsd_workflowinstanceid";
            public const string Name = "vsd_name";
            public const string Type = "vsd_type";
            public const string ActionId = "vsd_actionid";
            public const string StepId = "vsd_stepid";
            public const string Payload = "vsd_payload";
            public const string Response = "vsd_response";
            public const string Status = "vsd_status";
            public const string MaxAttempts = "vsd_maxattempts";
            public const string Backoff = "vsd_backoff";
            public const string StatusPending = "pending";
            public const string StatusSucceeded = "succeeded";
            public const string StatusFailed = "failed";
        }

        public static class Counter
        {
            public const string Table = "vsd_runtimecounter";
            public const string Id = "vsd_runtimecounterid";
            public const string Name = "vsd_name";
            public const string Value = "vsd_value";
        }

        /// <summary>Lookup set on records created by createRecord with relateToCase = true.</summary>
        public const string RelatedInstanceLookup = "vsd_workflowinstanceid";
    }
}
