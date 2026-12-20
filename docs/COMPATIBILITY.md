# Compatibility Matrix

| Dimension | Baseline |
| --- | --- |
| Runtime | .NET 10 LTS (`net10.0`, pinned via `global.json`) |
| Supported Inputs | Managed `.dll` / `.exe`, `.cs`, `.csproj`, `.sln`, source `.zip` |
| Unsupported / Limited | Native PE binaries (metadata classification only, no C# decompilation), obfuscated assemblies |
| Database | PostgreSQL 17 (Docker Compose) or SQLite (local development with binary `DateTimeOffset` ordering) |
| Report Formats | JSON, standalone HTML, SARIF 2.1.0, CycloneDX 1.5 SBOM |
| Interfaces | Blazor Web UI (light/dark Workshop theme), ASP.NET Core `/api/v1`, standalone `codescope-inspect` CLI |
| Execution Guarantee | Static analysis only — uploaded artifacts and MSBuild targets are never executed |
