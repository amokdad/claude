namespace Vsd.Runtime.Plugins.Dataverse
{
    /// <summary>
    /// Logical names of the runtime config and execution tables (see runtime/docs/config-tables.md).
    /// The compiler's Dataverse generator creates these tables once per environment; they are service-agnostic.
    /// </summary>
    public static class RuntimeSchema
    {
        /// <summary>One row per service version: the compiled definition JSON the engine executes.</summary>
        public static class Definition
        {
            public const string Table = "vsd_servicedefinition";
            public const string Id = "vsd_servicedefinitionid";
            public const string Name = "vsd_name";
            public const string ServiceId = "vsd_serviceid";
            public const string Version = "vsd_version";
            public const string Status = "vsd_status";
            public const string Json = "vsd_definitionjson";
            public const string EffectiveFrom = "vsd_effectivefrom";
            public const string EffectiveTo = "vsd_effectiveto";
            public const string ModifiedOn = "modifiedon";
            public const string StatusPublished = "published";
        }

        /// <summary>One row per running case; the version is pinned here when the case starts.</summary>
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
