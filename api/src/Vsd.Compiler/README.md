# Compiler, versions and deploy (workstream 6)

## Pipeline

```
ServiceDefinition ──validate──► generators ──► DeploymentComponent[] ──► plan (diff vs last deploy + live env) ──► deploy job
                                    │                                                              │
                                    └──► artifacts (JSON per kind, deployment-settings.json) ──► solution zip (managed/unmanaged)
```

Every generator describes its output as **components** `(target, kind, key, spec)`. Files, plans, snapshots
and the solution manifest are all derived from the same list, so they never disagree. Keys are stable across
versions; specs are compared as canonical JSON.

| Target | Kinds |
|---|---|
| `dataverse` | `solution`, `choice` (incl. generated case status choice), `table`, `column` (incl. auto-number request id, `serviceversion`, `currentstepid`, `casestatus` on the case table), `relationship`, `businessUnit`, `team`, `queue`, `securityRole` (table privileges derived from step actors) |
| `modeldriven` | `appModule`, `sitemap`, `form` (main forms from back-office forms, default form per owned table), `view` (active, mine, per status category), `bpf` (human steps in journey order) |
| `powerpages` | `webRole`, `tablePermission` (global/contact/account/self/parent), `multistepForm`, `basicForm`, `webPage` (landing, per portal step, my requests, request details), `list`, `siteSetting` (incl. Web API), `contentSnippet` (en/ar) |
| `alm` | `environmentVariable` (active version, portal URL, connector base URLs, payment secrets), `connectionReference`; `deployment-settings.json` in `pac` format |
| `runtime` | the runtime's own tables as owned `table`/`column`/`relationship` components (`vsd_serviceconfig`, `vsd_workflowinstance`, `vsd_workitem`, `vsd_auditlog`, `vsd_actionrequest`, `vsd_runtimecounter`, plus the `vsd_workflowinstanceid` lookup on tables a `createRecord` relates to the case; fixed `vsd` prefix), and one `configRecord` per `service@version` in `vsd_serviceconfig` carrying the full definition (`RuntimePlatform.ToColumns`; see `runtime/docs/config-tables.md`) |

Bound items (existing tables, roles, teams) are references: the plan checks they exist and never changes them.

## Plan

`DeploymentPlanner.Plan(desired, lastDeployed, live)` returns Create / Update / Delete / NoChange / Reference /
Retain items and warnings:

- **Blocking**: bound item missing in the environment, column type change, protected environment with a version that is not approved, retired version.
- **Warning** (must be acknowledged): drift (environment edited or item deleted since the last deploy), column length shrink, choice option removed, data loss on delete.
- Deletes of tables/columns/choices/relationships run only with `allowDestructive`.
- Runtime rows of older versions are **retained**, so in-flight cases keep their version's config.

## Versions

Draft → InReview → Approved → Published → Retired (InReview/Approved can go back to Draft). Only Draft and
InReview are editable. Approve/publish run `VersionRules.PublishChecks`: no validation errors, and with a
`migrate*` in-flight policy every step removed since `basedOnVersion` needs a step mapping. New cases start on
the `…_activeversion` environment variable; each case stores the version it started on (`…_serviceversion`).

## API

| Method | Path | |
|---|---|---|
| GET | `/api/services/{key}/versions` | versions with status, next statuses, environments where live |
| POST | `/api/services/{key}/versions/{v}/status` | `{ status, comment }` |
| POST | `/api/services/{key}/versions/{v}/drafts` | `{ version? }` new draft from a version |
| GET | `/api/services/{key}/diff?from=&to=` | definition diff by id |
| GET | `/api/services/{key}/audit` | audit trail |
| GET | `/api/environments` | Dev/Test/Prod (simulated), Dataverse when configured |
| POST | `/api/services/{key}/versions/{v}/plan?environment=` | plan, stored as a plan job |
| POST | `/api/services/{key}/versions/{v}/deploy[?wait=true]` | `{ environment, acknowledgeWarnings, allowDestructive, planJobId? }` |
| GET | `/api/deployments[?service=&environment=]`, `/api/deployments/{id}` | jobs with logs |
| GET | `/api/services/{key}/versions/{v}/export?managed=` | solution zip |
| POST | `/api/definitions/compile?format=zip&managed=` | zip from a definition file (CI without the DB) |

Callers name themselves with an `X-User` header until authentication lands.

## Environments

`simulated` environments live in the designer DB, so the full plan → deploy → drift loop works without a tenant.
One `dataverse` environment is added per configured, non-sample `Dataverse:Environments:<name>` (Test/Prod stages
are protected). Plans read tables, columns (type and length, for drift) and global choices. Deploy applies the
solution record, choices, tables, columns, relationships (with their lookups), environment variables and the
runtime config row (upsert by `vsd_servicekey` + `vsd_serviceversion`) directly through the SDK, then publishes.
Security roles ship in the solution zip; app module, forms, views, BPF and Power Pages content are generated as
artifacts but are not in the solution package yet (`pac pages upload` for the portal); the job log lists them.

The export bundle carries the importable solution (`<Solution>_<version>.zip`: `solution.xml`, `customizations.xml`,
`[Content_Types].xml`, `environmentvariabledefinitions/…` at the root; `?format=solution` returns it alone). Root
components list only what the package carries; security roles get stable ids. CI round-trips it through
`pac solution unpack/pack`.
The publisher for the prefix must already exist in the environment.

New tables were added to `VsdDbContext`; with `EnsureCreated`, delete a local `vsd.db` created before this change.
