# Runtime (Dataverse plug-ins)

Plug-in assembly that executes published service definitions inside Dataverse.
Targets .NET Framework 4.6.2 (Dataverse sandbox requirement). Builds on Linux/macOS via
`Microsoft.NETFramework.ReferenceAssemblies`.

```bash
dotnet build runtime/Vsd.Runtime.slnx
```

Config model: the compiler's Dataverse generator emits `runtime-config.json` and `definition.json`;
these become rows in config tables the plug-ins read. No business logic is hard-coded per service.
