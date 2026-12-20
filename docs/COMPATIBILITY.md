# Compatibility Matrix

| Dimension | Baseline |
| --- | --- |
| Runtime | .NET 10 LTS (`net10.0`, pinned via `global.json`) |
| Supported Inputs | Managed `.dll` / `.exe`, `.cs`, `.csproj`, `.sln`, source `.zip` |
| Unsupported / Limited | Native PE binaries (metadata classification only, no C# decompilation), obfuscated assemblies |
| Database | PostgreSQL 17 (Docker Compose) or SQLite (local development) |
| Report Formats | JSON, standalone HTML, SARIF 2.1.0 |
| Execution Guarantee | Static analysis only — uploaded artifacts and MSBuild targets are never executed |
