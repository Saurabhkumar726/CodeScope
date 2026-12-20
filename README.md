# CodeScope

**Understand the structure behind the software.**

An open-source, self-hosted .NET reverse engineering and code intelligence platform built with .NET 10 LTS, Blazor Interactive Server, ASP.NET Core Web API, `PEReader`/`MetadataReader`, `ICSharpCode.Decompiler`, and Roslyn.

## Pillars
- **INSPECT**: Safe artifact intake (`.dll`, `.exe`, `.zip`, `.cs`, `.csproj`, `.sln`), SHA-256 hashing, and ECMA-335 metadata extraction.
- **UNDERSTAND**: On-demand bounded C# decompilation, Roslyn syntax parsing (without executing MSBuild), typed dependency graphs with cycle detection, and deterministic static findings.
- **DOCUMENT**: Immutable analysis runs exported as JSON or standalone HTML reports with checksums.

## Security Model
CodeScope is **static-analysis only**. Uploaded DLLs, EXEs, build scripts, and project targets are never executed.

## Quick Start (Local .NET 10)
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
docker compose up -d
```
- Web UI: `http://localhost:8080`
- API: `http://localhost:5080`

## Solution Structure
```
frontend/CodeScope.Web              Blazor Web App (Interactive Server)
backend/CodeScope.API               ASP.NET Core Web API (/api/v1)
backend/CodeScope.Application       Use cases, interfaces, reports, cycle detection
backend/CodeScope.Domain            Entities, enums, invariants
backend/CodeScope.Contracts         Versioned DTOs & intake options
backend/CodeScope.Infrastructure    EF Core (PostgreSQL/SQLite), private storage
backend/CodeScope.AnalysisEngine    IArtifactAnalyzer, classifier, safe ZIP extractor
backend/CodeScope.AnalysisEngine.Metadata    PEReader + MetadataReader
backend/CodeScope.AnalysisEngine.Decompiler  ICSharpCode.Decompiler
backend/CodeScope.AnalysisEngine.Source      Roslyn C# & XML .csproj analyzer
backend/CodeScope.AnalysisEngine.Rules       Deterministic baseline rules
backend/CodeScope.Worker            Dedicated isolated background worker
tests/                              Unit, Analysis, Security, Integration tests
```

## License
Apache License 2.0 (candidate baseline; verify third-party notices before public launch).
