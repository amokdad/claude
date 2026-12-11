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

## Scheduling and delivery: the runtime cloud flows

Dataverse has no cron for plug-ins, and email/SMS must leave the transaction, so every Dataverse deploy also installs
two solution-aware cloud flows (`api/src/Vsd.Infrastructure/Deployment/Dataverse/DataverseRuntimeFlows.cs`):

| Flow | Trigger | What it does |
|---|---|---|
| **VSD: process due timers** | Recurrence, every 5 minutes | Calls the custom API `vsd_ProcessDueTimers` (up to 50 due cases per call): SLA warnings and breaches, timer steps, boundary timers, join timeouts |
| **VSD: send notifications** | Row added to `vsd_actionrequest` with `vsd_type = notify` | Sends the payload's `email` with Office 365 Outlook, POSTs each `sms` number to the SMS gateway, then sets `vsd_status` to `succeeded` (with `vsd_response` = delivered channels and warnings) or `failed` |

Timers therefore fire up to 5 minutes after they are due (proved on Dev: a 3-minute timer step and a 2-minute SLA breach
fired on the next runs). Fine for SLAs in hours or days; keep timer steps no shorter than that.

They use two connection references, **VSD runtime: Dataverse** (`vsd_runtime_dataverse`) and **VSD runtime: Office 365
Outlook** (`vsd_runtime_outlook`). A connection is a sign-in only a person can give, so:

- If the environment already has a connection reference for the same connector with a connection, the deploy reuses
  that connection and turns the flows on.
- Otherwise the flows are installed **off** and the deploy log says so. Once per environment: make.powerapps.com →
  Solutions → the service's solution → Connection references → pick or create a connection for each, then deploy again
  (or turn the flows on). Later deploys keep the choice, update the flow definitions when they change and turn them on.

Notifications send from the mailbox of the Outlook connection. The engine prepares everything (runtime
`NotificationDelivery`) so the flow holds no logic. Notify `payload`:

```json
{ "channels": ["email", "sms"], "users": [], "teams": [], "applicant": true, "templateId": "tl-receipt",
  "email": { "to": "a@x.com;b@y.com", "subject": "Trade License Renewal: Receipt | تجديد ...", "body": "<html>en + ar (rtl)</html>" },
  "sms":   { "to": ["+9715..."], "text": "...", "webhookUrl": "https://..." },
  "undelivered": ["portal"], "warnings": ["SMS: set environment variable vsd_smswebhookurl ..."] }
```

- **Recipients**: `user:`/`role:`/`manager`/`assignee` use the org user's `email`, else the Dataverse user
  (`dataverseId` → `internalemailaddress`, `mobilephone`); teams expand to their members; `applicant` uses the form fields
  of type `email` / `phone` (`form.<id>`, then the binding path, then `case.<column>`), else the submitter (contact,
  then systemuser).
- **Text**: `notify.subject` / `notify.body` per language with `{{path}}` placeholders (`form.*`, `case.*`, `var.*`,
  `step.<id>.*`; an empty `form.<id>` falls back to the field's bound column on the case); without them, "<service name>: <action name>" and a status line, in English and Arabic.
- **SMS is pluggable**: set environment variable `vsd_smswebhookurl` (created by the deploy) to any HTTPS endpoint that
  accepts `{ "to", "text", "caseId", "actionRequestId" }` (an SMS provider, Azure Communication Services behind a
  Function, a Logic App). Empty means SMS is reported under `warnings`.
- `teams` and `portal` channels have no sender yet and are listed under `undelivered`.

## Power Automate for integrations

A flow triggered on create of `vsd_actionrequest` with `vsd_type = integration` calls the connector named by
`connectorKey`, retries per `vsd_maxattempts` / `vsd_backoff`, then writes `vsd_response` and sets `vsd_status`. For
`waitForCallback` requests the `ActionRequestCallbackPlugin` resumes the waiting automated step. These flows are
per-connector and built by the integration team; the deploy does not generate them.

## Security

Plug-ins write as SYSTEM so the runtime can assign work to any user or team. Who may act on a work item is
enforced by Dataverse row security: `vsd_workitem` is user/team-owned, and back-office roles get Basic (own) or
Business Unit write on it. The acting user is recorded in `vsd_auditlog`.
