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
| `api/src/Vsd.Api` | Minimal API host, endpoints grouped per workstream in `Endpoints/` |
| `api/tests/Vsd.Tests` | xUnit: models, validator, compiler, API integration (SQLite temp DB) |
| `runtime/` | Dataverse plug-in assembly (net462), transition engine stub |

## Getting started

Prerequisites: Node 22+, .NET SDK 10.

```bash
# API  (http://localhost:5080, seeds the samples into vsd.db on first run)
cd api && dotnet run --project src/Vsd.Api

# Web  (http://localhost:5173, proxies /api to :5080; works offline with the bundled sample)
cd web && npm ci && npm run dev

# Schema: validate samples and regenerate TS + C# types after editing the schema
cd schema && npm ci && npm run validate && npm run generate
```

Tests: `cd web && npm test` · `cd api && dotnet test Vsd.slnx` · `cd schema && npm run check`.

### Database: SQLite now, SQL Server later

Provider is configuration only (`Vsd.Infrastructure/DependencyInjection.cs`):

```json
"Database": { "Provider": "Sqlite" },            // or "SqlServer"
"ConnectionStrings": { "Vsd": "Data Source=vsd.db" }
```

See `api/src/Vsd.Api/appsettings.SqlServer.json.example`. The model avoids provider-specific types.
The DB is created with `EnsureCreated` for now; before the first shared environment, switch to EF
migrations (one migrations set per provider).

### Dataverse

Set `Dataverse:ConnectionString` via user-secrets or environment variable (never commit it):

```bash
cd api/src/Vsd.Api
dotnet user-secrets init
dotnet user-secrets set "Dataverse:ConnectionString" "AuthType=ClientSecret;Url=https://<org>.crm.dynamics.com;ClientId=...;ClientSecret=..."
```

`GET /api/dataverse/status`, `/whoami`, `/tables`.

## API surface (v0)

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/health` | liveness |
| GET | `/api/services` | catalog with versions |
| GET | `/api/services/{key}` | latest definition |
| GET/PUT | `/api/services/{key}/versions/{version}` | read / save a version (published versions are immutable) |
| POST | `/api/definitions/validate` | semantic validation → issues |
| POST | `/api/definitions/compile?targets=dataverse,powerpages` | run generators → artifacts |
| GET | `/api/dataverse/status`, `/whoami`, `/tables` | Dataverse connectivity |

OpenAPI at `/openapi/v1.json` in Development.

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
