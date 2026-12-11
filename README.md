# Visual Service Designer

Low-code designer for government-style e-services delivered on **Dynamics 365 + Power Pages**.
A service (journey, forms, rules, SLA, org, data) is designed visually, saved as one versioned
**service definition JSON**, then compiled into Dataverse + Power Pages artifacts and executed at
runtime by Dataverse plug-ins reading config tables.

```
            ┌──────────── schema/service-definition.schema.json ────────────┐
            │            (the contract: everything depends on it)           │
            ▼                         ▼                         ▼
   web/ (React designer)  ──►  api/ (.NET 10 Web API)  ──►  Compiler ──► Dataverse solution plan
   Journey · Forms · Rules       catalog + versions          generators   Power Pages site plan
   Org · Data · Simulate         validate / compile                          │
   Versions · Deploy             Dataverse connector                         ▼
                                                              runtime/ (Dataverse plug-ins + config rows)
```

## Repository layout

| Path | What it is |
|---|---|
| `schema/` | `service-definition.schema.json` (JSON Schema draft-07), sample validator, code generator |
| `samples/` | Full example definitions. `trade-license-renewal.json` is the reference sample used by tests and the UI |
| `web/` | React 19 + TypeScript + Vite, React Flow (`@xyflow/react`), dnd-kit, Fluent UI 2 (RTL ready) |
| `web/src/generated/` | **Generated** TS types from the schema. Do not edit |
| `api/` | .NET 10 solution `Vsd.slnx` |
| `api/src/Vsd.Domain` | Domain entities + **generated** C# definition models (`Definition/ServiceDefinition.g.cs`) |
| `api/src/Vsd.Infrastructure` | EF Core persistence. SQLite now, SQL Server by config |
| `api/src/Vsd.Dataverse` | Dataverse connector (`Microsoft.PowerPlatform.Dataverse.Client`) |
| `api/src/Vsd.Rules` | Portable rules core (netstandard2.0): values, conditions, expressions, durations, calendars. Used by the simulator **and** the runtime plug-ins |
| `api/src/Vsd.Compiler` | Semantic validator + generators (`Generators/Dataverse`, `Generators/PowerPages`) |
| `api/src/Vsd.Ai` | Optional AI assistant: Azure OpenAI settings + client, JSON Patch, schema check, prompts |
| `api/src/Vsd.Api` | Minimal API host, endpoints grouped per workstream in `Endpoints/` |
| `api/tests/Vsd.Tests` | xUnit: models, validator, compiler, API integration (SQLite temp DB) |
| `runtime/` | Dataverse plug-in assembly (net462), transition engine stub |

## Run everything locally

Prerequisites: **.NET SDK 10**, **Node 22+**. No Dataverse tenant is needed: the designer, simulator, planner and
deploy jobs work against **simulated** Dev/Test/Prod environments stored in the local SQLite database.

```bash
# 1. API: http://localhost:5080 (OpenAPI at /openapi/v1.json). Creates api/src/Vsd.Api/vsd.db and seeds samples/.
cd api && dotnet run --project src/Vsd.Api

# 2. Web designer: http://localhost:5173 (proxies /api to :5080; also opens the bundled sample offline)
cd web && npm ci && npm run dev

# 3. Runtime plug-ins (net462 build works on Linux/macOS through reference assemblies)
dotnet build runtime/Vsd.Runtime.slnx
```

A full round trip with the reference sample, **Trade License Renewal**:

1. Open the designer → *Journey / Forms / Rules / Org / Data* tabs edit the definition.
2. *Simulate*: pick sample inputs and outcomes, see the path, assignees, SLA dates and fees.
3. *Versions*: move 1.2.0 Draft → InReview → Approved → Published (publish checks run here).
4. *Deploy*: choose **Dev (simulated)** → *Plan* shows creates/updates/warnings (a simulated environment always adds a
   warning that nothing reaches Dataverse, so the deploy must be acknowledged) → *Deploy* runs a job with logs. When a
   Dataverse environment is connected the Deploy tab picks it by default.
   Plan again and it shows no changes. *Export* downloads the bundle or just the importable solution zip.

Or from a shell (pipelines do the same):

```bash
curl -X POST "localhost:5080/api/services/tradeLicenseRenewal/versions/1.2.0/plan?environment=dev"
curl -X POST "localhost:5080/api/services/tradeLicenseRenewal/versions/1.2.0/deploy?wait=true" \
     -H "content-type: application/json" -d '{"environment":"dev","acknowledgeWarnings":true}'
curl -o TradeLicenseRenewal_1_2_0_0.zip \
     "localhost:5080/api/services/tradeLicenseRenewal/versions/1.2.0/export?format=solution"
```

Tests: `cd web && npm run typecheck && npm test` · `cd api && dotnet test Vsd.slnx` ·
`dotnet test runtime/Vsd.Runtime.slnx` · `cd schema && npm ci && npm run check`.
The end-to-end tests live in `api/tests/Vsd.Tests/EndToEnd/` (save → validate → simulate → plan → deploy → export) and
`runtime/Vsd.Runtime.Tests/EndToEnd/` (compiled config row → real plug-ins run the case on the path the simulator
predicted). CI also round-trips the sample's solution zips through `pac solution unpack/pack`.

Schema changes: edit `schema/service-definition.schema.json` → `cd schema && npm run validate && npm run generate`.

### Database: SQLite now, SQL Server later

Provider is configuration only (`Vsd.Infrastructure/DependencyInjection.cs`):

```json
"Database": { "Provider": "Sqlite" },            // or "SqlServer"
"ConnectionStrings": { "Vsd": "Data Source=vsd.db" }
```

See `api/src/Vsd.Api/appsettings.SqlServer.json.example`. The model avoids provider-specific types.
The DB is created with `EnsureCreated` for now: **delete `vsd.db` after pulling schema changes** (new tables are not
added to an existing file). Before the first shared environment, switch to EF migrations (one set per provider).

## Deploy to a real Dataverse Dev environment

### One-time setup

1. **Environment**: a Power Platform environment with Dataverse (and Power Pages if you use the portal channel).
2. **App registration** (Entra ID): create one, add a client secret, then in the Power Platform admin center add it
   as an **application user** of the environment with the *System Customizer* role (metadata + rows).
3. **Publisher**: create a publisher with prefix `vsd` (Settings → Customizations → Publishers). Deploys never
   create publishers.
4. **Connect the designer**: in the web app open **Settings** (header) → *Add environment* → URL, tenant id, client
   id and secret → *Test connection*. The secret is encrypted with ASP.NET Core Data Protection in
   `App_Data/dataverse-environments.json` and never shown again. Or configure it on the API instead (secrets via
   user-secrets or environment variables, never in appsettings):

   ```bash
   cd api/src/Vsd.Api
   dotnet user-secrets init
   dotnet user-secrets set "Dataverse:DefaultEnvironment" "dvdev"
   dotnet user-secrets set "Dataverse:Environments:dvdev:DisplayName" "Dev (Dataverse)"
   dotnet user-secrets set "Dataverse:Environments:dvdev:Stage" "dev"
   dotnet user-secrets set "Dataverse:Environments:dvdev:Url" "https://<org>.crm4.dynamics.com"
   dotnet user-secrets set "Dataverse:Environments:dvdev:TenantId" "<tenant-guid>"
   dotnet user-secrets set "Dataverse:Environments:dvdev:ClientId" "<app-guid>"
   dotnet user-secrets set "Dataverse:Environments:dvdev:ClientSecret" "<secret>"
   ```

   Check it: `GET /api/dataverse/status` and `/api/dataverse/whoami`. The environment appears in the Deploy tab next to
   the simulated ones. Test/Prod stages are protected (only Approved/Published versions deploy).
5. **Runtime plug-ins**: nothing to do by hand. The first Dataverse deploy from a machine creates the signing key
   (`runtime/vsd.snk`, git-ignored: keep it, later versions must be signed with the same key), builds
   `runtime/Vsd.Runtime.Plugins` in Release whenever the sources changed, and registers the assembly, its steps and the
   `vsd_ProcessDueTimers` custom API (`RuntimeAssemblyBuilder`, `DataverseRuntimeInstaller`). The API machine needs the
   .NET SDK for that; pipelines can set `VSD_RUNTIME_ASSEMBLY` to a prebuilt signed DLL (and `VSD_RUNTIME_KEY` to a key
   kept elsewhere). Run the steps as an application user with
   the generated **VSD runtime** security role.
6. **Timers and notifications**: Deploy installs two cloud flows, *VSD: process due timers* (every 5 minutes) and
   *VSD: send notifications* (Office 365 Outlook email, SMS through the `vsd_smswebhookurl` gateway). They need a
   Dataverse and an Outlook connection, which only a person can sign in to: if the environment has none in use yet,
   pick them once under make.powerapps.com → Solutions → *your solution* → Connection references, then deploy again.
   Details: `runtime/docs/config-tables.md` → "Scheduling and delivery".

### Each deploy

1. *Deploy* tab → environment **Dev (Dataverse)** → *Plan*. The plan reads live tables, columns and choices; bound
   items (existing tables/roles) must exist, and drift since the last deploy shows as warnings.
2. *Deploy*. The job creates/updates the solution record, choices, tables, columns, relationships, the runtime
   tables (`vsd_serviceconfig`, `vsd_workflowinstance`, `vsd_workitem`, `vsd_auditlog`, `vsd_actionrequest`,
   `vsd_runtimecounter`, created on the first deploy), environment variables and the version's `vsd_serviceconfig` row,
   then publishes. Additive only: deletes of tables/columns/choices/relationships need `allowDestructive`.
3. Items the job lists as "via solution" (model-driven app, forms, views, BPF, security roles, Power Pages content)
   are applied with the exported package:

   ```bash
   unzip tradeLicenseRenewal_1_2_0_unmanaged.zip -d pkg && cd pkg       # Export in the Deploy tab
   pac solution import --path TradeLicenseRenewal_1_2_0_0.zip --settings-file deployment-settings.json --async
   pac pages upload --path artifacts/powerpages/tradeLicenseRenewal
   ```

4. Set the environment variable `vsd_tradelicenserenewal_activeversion` to the version new cases should start on.
   Cases already running keep the version they started on (see the in-flight policy).

For Test/Prod, promote the solution exported from Dev as managed (`pac solution export --managed`) rather than
deploying from the designer directly.

## What a portal service gets

- **Applicants (Power Pages)**: each request is linked to the signed-in contact (`{prefix}_applicantid`, set by the
  create form). *My requests* lists them with their status and what waits for the applicant; the read-only request page
  shows everything they submitted, the status, comments and attachments (notes; staff comments marked `*WEB*` show
  there, including the comment of a "return for information"), and links to the step when the request is back with
  them. A later portal step opens the request from `?id=`; submitting it (or pressing the outcome button of a read-only
  step) writes `{prefix}_applicantaction` and `ApplicantActionPlugin` moves the case on. Without designed table
  permissions the service gets: submit (global create), *my requests* (contact scope through the applicant lookup),
  *my contact* (self) and *request notes* (parent).
- **Staff (model-driven app)**: *My work* → work items (`vsd_workitem`) with views for my work, my teams' work, work to
  claim and all open/completed work. The work item form has an action panel (web resource `vsd_/workitem/actions.html`)
  that claims, approves, rejects, returns or completes the item with a comment, and opens the request. Owned teams and
  their queues are created by the deploy; queue work is also added to the team's Dataverse queue until it is claimed.

## API surface

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/health` | liveness |
| GET | `/api/services`, `/api/services/{key}` | catalog with versions, latest definition |
| GET/PUT | `/api/services/{key}/versions/{version}` | read / save a version (only Draft/InReview are editable) |
| POST | `/api/definitions/validate` | semantic validation → issues |
| POST | `/api/definitions/compile?targets=&format=zip\|solution&managed=` | generators → artifacts, bundle or solution zip |
| POST | `/api/simulations/run` | simulate a sample application → trace |
| POST | `/api/services/{key}/versions/{v}/plan?environment=`, `/deploy[?wait=true]` | plan and deploy jobs |
| GET | `/api/services/{key}/versions/{v}/export?managed=&format=solution` | deployment bundle or importable solution |
| GET | `/api/environments`, `/api/deployments[/{id}]` | environments, jobs with logs |
| GET | `/api/dataverse/status`, `/whoami`, `/tables` | Dataverse connectivity |
| GET/PUT/DELETE | `/api/settings/ai`, POST `/api/settings/ai/test` | optional Azure OpenAI settings (key encrypted, never returned) |
| GET | `/api/ai/status` | whether AI entry points should show |
| POST | `/api/ai/assist` | natural language → validated change preview (JSON Patch + proposed definition); saves nothing |

Versions, diff and audit endpoints: [`api/src/Vsd.Compiler/README.md`](api/src/Vsd.Compiler/README.md). OpenAPI at
`/openapi/v1.json` in Development.

## AI assistant (optional)

The designer works fully without AI. To turn it on, open **Settings → AI assistant** and enter your Azure OpenAI
endpoint (`https://<resource>.openai.azure.com`, an AI Foundry `*.services.ai.azure.com` URL, a deployment URL or the
`/openai/v1` URL), the deployment (model) name, the API version (default `2024-10-21`) and the API key, then *Test*.
The key is encrypted with ASP.NET Core Data Protection in `App_Data/ai-settings.json` and is never sent back to the
browser. Or configure it on the API (`AzureOpenAI:Endpoint`, `:Deployment`, `:ApiVersion`, `:ApiKey` via user-secrets).

The web side lives in `web/src/features/ai/`: the *Ask AI* header button and side panel (every page), the Settings
card, and the optional description in the *New service* dialog. Screenshots: `web/docs/ai/`.

How it works (`api/src/Vsd.Ai`): the page sends the current definition, the page name and the request to
`POST /api/ai/assist`. The API adds the JSON Schema and modelling rules (prompts live only in `AiPrompts.cs`) and asks
for **structured output**: a summary plus RFC 6902 JSON Patch operations, with `@id` array selectors so edits never
depend on positions. The patch is applied to a copy, checked against the schema and the semantic validator, and any
problems are sent back for up to two corrections. The designer shows the changes as a preview; nothing changes until
the user clicks *Apply*.

## The service definition (contract)

Top level: `metadata` (ids, en/ar names, entry channels, eligibility) · `versioning` (semver, status,
in-flight policy, step mapping) · `variables` · `journey` (steps, transitions, lanes, status model) ·
`subProcesses` · `forms` · `assignmentStrategies` · `approvalPolicies` · `sla` (calendars, policies) ·
`actions` · `fees` · `org` (BUs, teams, users, roles → security roles / web roles / table permissions) ·
`data` (tables, columns, choices, bound vs owned).

Key modelling choices:

- **Steps** have a `type` (`start, task, approval, decision, parallelSplit, parallelJoin, subProcess, payment, automated, timer, notification, end`), a `channel` (`portal | backoffice | system`) and typed config blocks (`join`, `payment`, `subProcess`, `loop`, `timers`...).
- **Transitions** fire on a step `outcomeId` and/or a `condition`. Decisions use `priority` + one `isDefault`. Back edges set `isLoopBack`; `step.loop.maxIterations` guards loops.
- **Conditions** are one recursive shape: `{ op: and|or|not, conditions: [...] }` or `{ op: compare, left, operator, right | rightRef }` or `{ op: expr, expression }`. Paths: `form.*`, `var.*`, `case.*`, `step.<id>.*`, `user.*`.
- **Parallel join**: `join.mode = all | any | quorum` (+ `quorum`, `cancelRemaining`, `timeout`).
- **Approvals**: `single | sequential | parallel | committee`; levels carry a `when` threshold; committee has quorum and reject rule.
- **Bindings**: `bound` = existing Dataverse object, `owned` = created by the designer, `unbound` = form-only.
- **Labels** are `{ en, ar }` everywhere.

Changing the schema: edit `schema/service-definition.schema.json` → `npm run generate` → update
`samples/` if needed → commit schema + both generated files together. CI fails if generated files are stale.

## Workstreams and folder ownership

Parallel work stays conflict-free if each workstream edits only its own folders. Shared files are
changed only through small, separate PRs.

| # | Workstream | Owns (edit freely) |
|---|---|---|
| 0 | **Foundation** (this) | `schema/`, `samples/`, `web/src/app/`, `web/src/state/`, `web/src/shared/`, `web/src/api/`, `api/src/Vsd.Domain/`, `api/src/Vsd.Api/Program.cs`, `.github/`, root files |
| 1 | **Journey designer** | `web/src/features/journey/` |
| 2 | **Forms designer** | `web/src/features/forms/` |
| 3 | **Rules & SLA** (assignment, approvals, SLA, actions) | `web/src/features/rules/` |
| 4 | **Org & Data** | `web/src/features/org/`, `web/src/features/data/`, `api/src/Vsd.Dataverse/`, `api/src/Vsd.Api/Endpoints/DataverseEndpoints.cs` |
| 5 | **Simulate** | `web/src/features/simulate/`, `api/src/Vsd.Compiler/Simulation/` (new) |
| 6 | **Compiler, Versions & Deploy** | `api/src/Vsd.Compiler/` (except `Simulation/`), `api/src/Vsd.Infrastructure/`, `api/src/Vsd.Api/Endpoints/ServiceEndpoints.cs`, `DefinitionEndpoints.cs`, `web/src/features/versions/`, `web/src/features/deploy/` |
| 7 | **Runtime** (Dataverse plug-ins + config tables) | `runtime/` |

Rules for every workstream:

1. **The definition document is the only shared state.** Web tabs read/write it via `useDefinition()`; never keep a private copy.
2. **Schema changes** (new property/enum) are a separate small PR touching `schema/` + regenerated files + sample. Prefer additive, optional properties so other branches keep compiling.
3. **Tests** live next to code: `web/src/features/<tab>/*.test.ts(x)`; `api/tests/Vsd.Tests/<Area>/`.
4. **API endpoints**: add a `Map<Area>Endpoints` extension in your own `Endpoints/<Area>Endpoints.cs`; the only edit to `Program.cs` is the one-line registration.
5. **Shared UI** goes to `web/src/shared/` via a Foundation PR; until then keep components inside your feature folder.
6. **Branches**: `ws<N>/<short-topic>` (e.g. `ws1/journey-editing`), PR into `main`, CI must be green.
