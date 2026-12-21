# CodeScope

**Understand the structure behind the software.**

An open-source, self-hosted .NET reverse engineering and code intelligence platform built with .NET 10 LTS, Blazor Interactive Server, ASP.NET Core Web API, `PEReader`/`MetadataReader`, `ICSharpCode.Decompiler`, and Roslyn.

## Capabilities
- **Safe Artifact Intake**: `.dll`, `.exe`, `.zip`, `.cs`, `.csproj`, `.sln` with SHA-256 hashing, duplicate detection, signature validation, and path-traversal/zip-bomb protection.
- **Assembly Metadata & Manifest Resources**: ECMA-335 inspection of identity, target framework, references, namespaces, types, members, tokens, and manifest resource counts.
- **C# Decompiler & IL Explorer**: Bounded on-demand C# reconstruction and ECMA-335 CIL disassembly with Copy action and limitation notices.
- **Roslyn Source Analysis**: Parses C# syntax and `.csproj` references as XML only — never executes MSBuild or uploaded build targets.
- **Dependency Graph**: Interactive SVG map with observed vs. inferred edges and automatic circular reference detection.
- **Static Rules & Triage**: Baseline rules `CS0001`–`CS0005`, severity filtering, review statuses (`Open`, `Confirmed`, `Dismissed`, `FalsePositive`), and audit logging.
- **Search & Comparison**: Run-scoped symbol search (types and members) and analysis snapshot diff (`/app/compare`).
- **Analysis Profiles**: `full`, `quick`, `metadata`, `source`, and `security` profiles.
- **Exports**: JSON, standalone HTML, **SARIF 2.1.0**, and **CycloneDX 1.5 SBOM**.
- **CLI**: Standalone `codescope-inspect` tool for local scripts and CI pipelines.
- **UI**: Light and Dark **Workshop / Field Notes** themes, `/app/audit` operator view, and security response headers.

## Security Model
CodeScope is **static-analysis only**. Uploaded DLLs, EXEs, build scripts, and project targets are never executed.

## Quick Start (Local .NET 10 + SQLite)
```powershell
dotnet build CodeScope.sln
dotnet test CodeScope.sln
.\scripts\start-local.ps1
```
- Web UI: `http://localhost:5180`
- API Health: `http://localhost:5080/health/ready`

## Quick Start (Docker Compose + PostgreSQL + Isolated Worker)
```powershell
.\scripts\setup.ps1
docker compose up -d --build
```
- Web UI: `http://localhost:8080`
- API Health: `http://localhost:5080/health/ready`

## CLI Usage
```powershell
dotnet run --project backend/CodeScope.Cli -- backend/CodeScope.Domain/bin/Debug/net10.0/CodeScope.Domain.dll --format json
```

## Documentation
- [Architecture](docs/ARCHITECTURE.md)
- [Compatibility Matrix](docs/COMPATIBILITY.md)
- [Operations & Backup Runbook](docs/OPERATIONS.md)
- [Security Policy](SECURITY.md)
- [Contributing Guide](CONTRIBUTING.md)

## License
Apache License 2.0 (see [LICENSE](LICENSE) and [NOTICE](NOTICE)).
