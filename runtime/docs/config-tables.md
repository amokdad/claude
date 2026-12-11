# Runtime tables

Config comes from the compiler (workstream 6, `RuntimeConfigGenerator` / `AlmGenerator`). All tables below are
compiled with every service (`api/src/Vsd.Compiler/Generators/Runtime/RuntimePlatform.cs`), so the first deploy to an
environment creates them and later deploys see them unchanged. Text columns are plain strings.

## From the compiler

| Item | Used for |
|---|---|
| `vsd_serviceconfig` row per `service@version` | The engine loads `vsd_definition` (full definition JSON) by `vsd_servicekey` + `vsd_serviceversion`. `vsd_status` (`Published`, case-insensitive) triggers in-flight migration. Field → column rule: `vsd_` + lower-case field name. |
| `vsd_stepconfig`, `vsd_transitionconfig`, `vsd_ruleconfig` | Not read by the engine (the service row already carries everything); kept for reporting/tooling |
| Environment variable `vsd_<slug>_activeversion` | Version new cases start on (current value, else default). Falls back to the highest published `vsd_serviceconfig` |
| Case table columns `vsd_serviceversion`, `vsd_currentstepid`, `vsd_casestatus` | Written after every command: pinned version, current step ids (comma-separated), status choice value (same FNV scheme as the compiler's `StableOptionValue`) |

The `vsd` prefix is the publisher prefix (`data.publisherPrefix`, default `vsd`).

## Runtime tables

| Table | Purpose | Key columns |
|---|---|---|
| `vsd_workflowinstance` | One per case; **pins the version** | `vsd_serviceid`, `vsd_version`, `vsd_regardingtable` + `vsd_regardingid` (the case record, e.g. `vsd_licenserenewal`), `vsd_submitterref`, `vsd_formdata` (memo JSON), `vsd_startoutcome`, `vsd_state` (memo JSON, engine state), `vsd_status`, `vsd_currentsteps`, `vsd_nexttimerdue` (datetime, indexed), `vsd_isclosed`, `vsd_result` |
| `vsd_workitem` | Tasks, approval levels, committee votes | `vsd_workflowinstanceid` (lookup), `vsd_key`, `vsd_stepid`, `vsd_kind` (`task`/`approval`/`vote`), `vsd_state` (`open`/`completed`/`cancelled`), `ownerid`, `vsd_assigneeref`, `vsd_teamref`, `vsd_queue`, `vsd_claimrequired`, `vsd_escalated`, **user inputs:** `vsd_outcome`, `vsd_decision` (`approve`/`reject`/`return`), `vsd_comment`, `vsd_claim`; **for the inbox:** `vsd_actions` (JSON of the buttons to offer), `vsd_regardingtable` + `vsd_regardingid`, `vsd_casenumber`. Queue-enabled: queue work is added to the Dataverse queue named like the team until claimed |
| `vsd_auditlog` | Append-only audit trail | `vsd_workflowinstanceid`, `vsd_event`, `vsd_stepid`, `vsd_userref`, `vsd_detail`, `vsd_version`, `vsd_at` |
| `vsd_actionrequest` | Outbound work processed asynchronously | `vsd_workflowinstanceid`, `vsd_type` (`notify`/`document`/`integration`/`flow`/`subProcess`/`custom`), `vsd_actionid`, `vsd_stepid`, `vsd_payload` (JSON), `vsd_status` (`pending`/`succeeded`/`failed`), `vsd_response` (JSON), `vsd_maxattempts`, `vsd_backoff` |
| `vsd_runtimecounter` | Round-robin pointers | `vsd_name`, `vsd_value` (int) |

Records created by `createRecord` with `relateToCase` get the lookup `vsd_workflowinstanceid`.

Portal services also get `{prefix}_applicantid` (contact lookup, set by the portal create form) and
`{prefix}_applicantaction` on the case table. The portal writes `stepId:outcomeId|nonce` to the latter when the applicant
finishes a later portal step; `ApplicantActionPlugin` completes that step. A staff comment that hands the case back to
the applicant is added to the case as a note starting with `*WEB*`, which the portal request page shows.

## Plug-in registration

| Class | Message / table | Stage | Filtering attributes |
|---|---|---|---|
| `CaseCreatedPlugin` | Create of each service's case table (unsecure configuration = service key) | PostOperation, sync | |
| `ApplicantActionPlugin` | Update of each service's case table (unsecure configuration = service key) | PostOperation, sync | `{prefix}_applicantaction` |
| `StartCasePlugin` | Create `vsd_workflowinstance` | PostOperation, sync | |
| `WorkItemPlugin` | Update `vsd_workitem` | PostOperation, sync | `vsd_outcome`, `vsd_decision`, `vsd_claim` |
| `ActionRequestCallbackPlugin` | Update `vsd_actionrequest` | PostOperation, sync | `vsd_status` |
| `PublishVersionPlugin` | Update `vsd_serviceconfig` | PostOperation, **async** | `vsd_status` |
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
