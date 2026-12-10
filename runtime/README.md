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

How a case runs: the portal or back office creates a `vsd_workflowinstance` → `StartCasePlugin` pins the active
version and enters the start step → users act on `vsd_workitem` rows (`vsd_outcome`, `vsd_decision`, `vsd_claim`)
→ `WorkItemPlugin` advances the engine → side effects become `vsd_actionrequest` rows → timers are woken by the
`vsd_ProcessDueTimers` custom API → every step is written to `vsd_auditlog`.

Plug-ins must be strong-name signed before registration: `sn -k vsd.snk`, then set `SignAssembly` and
`AssemblyOriginatorKeyFile` in `Vsd.Runtime.Plugins.csproj`.
