# Working in this repo

Read README.md first: it has the layout, the service definition contract and the **workstream ownership map**.

- Only edit folders your workstream owns (README → "Workstreams and folder ownership"). Shared files change via small separate PRs.
- Never hand-edit `web/src/generated/**` or `api/src/Vsd.Domain/Definition/ServiceDefinition.g.cs`. Change `schema/service-definition.schema.json`, then `cd schema && npm run generate`, and commit both.
- Keep `samples/trade-license-renewal.json` valid (`cd schema && npm run validate`); tests across web and api load it.
- Web: `cd web && npm run typecheck && npm test`. API: `cd api && dotnet build Vsd.slnx && dotnet test Vsd.slnx`. Runtime: `dotnet build runtime/Vsd.Runtime.slnx`.
- Target .NET 10 (`net10.0`); runtime plug-ins stay on `net462`. Package versions are central in `api/Directory.Packages.props`.
- Database provider is config-driven (Sqlite now, SqlServer later). Do not use provider-specific SQL or column types.
- All user-facing labels are `{ en, ar }`; UI must work in RTL (Fluent `dir="rtl"`, logical CSS, no hard-coded left/right).
- Branch naming: `ws<N>/<topic>`; PR into `main`; CI green before merge.
