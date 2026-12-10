# Runtime tables

Service-agnostic tables the plug-ins read and write. Created once per environment by the solution the compiler
emits (workstream 6). All text columns are plain strings so the same model works on any Dataverse environment.

| Table | Purpose | Key columns |
|---|---|---|
| `vsd_servicedefinition` | Compiled definition per service version (config) | `vsd_serviceid`, `vsd_version`, `vsd_status` (`draft`…`published`), `vsd_definitionjson` (memo, the compiler's `definition.json`), `vsd_effectivefrom`, `vsd_effectiveto` |
| `vsd_workflowinstance` | One per case; **pins the version** | `vsd_serviceid`, `vsd_version`, `vsd_regardingtable` + `vsd_regardingid` (the case record, e.g. `vsd_licenserenewal`), `vsd_submitterref`, `vsd_formdata` (memo JSON), `vsd_startoutcome`, `vsd_state` (memo JSON, engine state), `vsd_status`, `vsd_currentsteps`, `vsd_nexttimerdue` (datetime, indexed), `vsd_isclosed`, `vsd_result` |
| `vsd_workitem` | Tasks, approval levels, committee votes | `vsd_workflowinstanceid` (lookup), `vsd_key`, `vsd_stepid`, `vsd_kind` (`task`/`approval`/`vote`), `vsd_state` (`open`/`completed`/`cancelled`), `ownerid`, `vsd_assigneeref`, `vsd_teamref`, `vsd_queue`, `vsd_claimrequired`, `vsd_escalated`, **user inputs:** `vsd_outcome`, `vsd_decision` (`approve`/`reject`/`return`), `vsd_comment`, `vsd_claim` |
| `vsd_auditlog` | Append-only audit trail | `vsd_workflowinstanceid`, `vsd_event`, `vsd_stepid`, `vsd_userref`, `vsd_detail`, `vsd_version`, `vsd_at` |
| `vsd_actionrequest` | Outbound work processed asynchronously | `vsd_workflowinstanceid`, `vsd_type` (`notify`/`document`/`integration`/`flow`/`subProcess`/`custom`), `vsd_actionid`, `vsd_stepid`, `vsd_payload` (JSON), `vsd_status` (`pending`/`succeeded`/`failed`), `vsd_response` (JSON), `vsd_maxattempts`, `vsd_backoff` |
| `vsd_runtimecounter` | Round-robin pointers | `vsd_name`, `vsd_value` (int) |

Records created by `createRecord` with `relateToCase` get the lookup `vsd_workflowinstanceid`.

## Plug-in registration

| Class | Message / table | Stage | Filtering attributes |
|---|---|---|---|
| `StartCasePlugin` | Create `vsd_workflowinstance` | PostOperation, sync | |
| `WorkItemPlugin` | Update `vsd_workitem` | PostOperation, sync | `vsd_outcome`, `vsd_decision`, `vsd_claim` |
| `ActionRequestCallbackPlugin` | Update `vsd_actionrequest` | PostOperation, sync | `vsd_status` |
| `PublishVersionPlugin` | Update `vsd_servicedefinition` | PostOperation, **async** | `vsd_status` |
| `ProcessDueTimersPlugin` | Custom API `vsd_ProcessDueTimers` (in: `InstanceId` string, optional; out: `Processed` int) | Main operation | |

## Scheduling

Dataverse has no cron for plug-ins. `vsd_ProcessDueTimers` processes up to 50 cases whose `vsd_nexttimerdue` has
passed. Call it every few minutes from a recurrence trigger (a cloud flow with only a "Perform an unbound action"
step, or an Azure Function). The trigger holds no logic.

## Power Automate

Power Automate is used for external integrations only: a flow triggered on create of `vsd_actionrequest` with
`vsd_type = integration` calls the connector named by `connectorKey`, retries per `vsd_maxattempts` /
`vsd_backoff`, then writes `vsd_response` and sets `vsd_status`. For `waitForCallback` requests the
`ActionRequestCallbackPlugin` resumes the waiting automated step. Notifications and documents use the same
request rows so delivery (email, SMS, portal, Teams) stays outside the transaction.

## Security

Plug-ins write as SYSTEM so the runtime can assign work to any user or team. Who may act on a work item is
enforced by Dataverse row security: `vsd_workitem` is user/team-owned, and back-office roles get Basic (own) or
Business Unit write on it. The acting user is recorded in `vsd_auditlog`.
