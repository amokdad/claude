# Runtime (Dataverse plug-ins)

Executes published service definitions inside Dataverse. No business logic is hard-coded per service: the
compiler's runtime config row (`vsd_serviceconfig`, one per `service@version`, carrying the full definition) is
interpreted by the engine. New cases start on the `vsd_<service>_activeversion` environment variable.

| Project | Target | What |
|---|---|---|
| `Vsd.Runtime.Engine` | netstandard2.0 (BCL only) | Workflow engine: rules, expressions, working calendars, transitions, parallel split/join, approvals, assignment, SLA, timers, actions, version pinning/migration, audit |
| `Vsd.Runtime.Plugins` | net462 | Plug-ins + Dataverse adapters. Compiles the engine sources in, so it registers as **one** assembly |
| `Vsd.Runtime.Tests` | net10.0 | xUnit: engine scenarios on the reference sample, and the real plug-ins against an in-memory `IOrganizationService` |

```bash
dotnet build runtime/Vsd.Runtime.slnx
dotnet test runtime/Vsd.Runtime.slnx
```

- [docs/semantics.md](docs/semantics.md): rule, transition, join, approval, assignment and SLA semantics (shared with the simulator).
- Rules are not re-implemented here: `Vsd.Runtime.Engine` and the plug-in assembly use the simulator's portable rules core (`api/src/Vsd.Rules`: project reference for the engine, source link for the plug-in assembly); `Rules/RuleValues.cs` only adapts runtime JSON to it and keeps dates in UTC.
- [docs/config-tables.md](docs/config-tables.md): tables, plug-in registration, timer scheduling, Power Automate boundary.

How a case runs: the portal or back office creates a record on the service's case table → `CaseCreatedPlugin`
creates its `vsd_workflowinstance` → `StartCasePlugin` pins the active
version and enters the start step → users act on `vsd_workitem` rows (`vsd_outcome`, `vsd_decision`, `vsd_claim`)
→ `WorkItemPlugin` advances the engine → side effects become `vsd_actionrequest` rows → timers are woken by the
`vsd_ProcessDueTimers` custom API → every step is written to `vsd_auditlog`.

## Installing it in Dataverse

Deploy installs or upgrades the engine on a real Dataverse environment (`DataverseRuntimeInstaller`): the plug-in
assembly, its types, the steps below (one `CaseCreatedPlugin` step per service case table, configured with the
service key) and the `vsd_ProcessDueTimers` custom API. Everything is matched by name, and the assembly is only
uploaded again when its bytes change. Deploy looks for the built assembly at
`runtime/Vsd.Runtime.Plugins/bin/Release/net462/` (or `VSD_RUNTIME_ASSEMBLY`), and skips the install with a hint
when it's missing or unsigned.

Dataverse only accepts strong-name signed plug-ins. Make a key once per machine and keep it (an upgrade must be
signed with the same key). It is git-ignored and never committed:

```powershell
$rsa = New-Object System.Security.Cryptography.RSACryptoServiceProvider 1024
[IO.File]::WriteAllBytes("runtime\vsd.snk", $rsa.ExportCspBlob($true))
dotnet build runtime/Vsd.Runtime.slnx -c Release
```

`POST /api/services/{key}/versions/{version}/runtime-check?environment=<key>` then runs one test case through the
engine on a development environment and reports each step, owner and the audit log.
