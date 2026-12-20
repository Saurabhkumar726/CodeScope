# CodeScope Architecture

CodeScope uses a **modular monolith** for the web/API domain paired with a separate isolated analysis worker (`CodeScope.Worker`).

## Dependency Boundaries
- `CodeScope.Domain`: Entities, enums, and invariants. Zero dependency on Infrastructure or third-party analysis engines (enforced by `ArchitectureBoundaryTests`).
- `CodeScope.Contracts`: Versioned API DTOs (`/api/v1`) and `SafeIntakeOptions`.
- `CodeScope.Application`: Interfaces (`ICodeScopeRepository`, `IArtifactStorage`, `IArtifactIntakeService`, `IReportGenerator`), `DependencyCycleDetector`, and `ReportGenerator` (JSON, HTML, SARIF 2.1.0).
- `CodeScope.AnalysisEngine.*`: Independent `IArtifactAnalyzer` modules (`Metadata`, `Decompiler`, `Source`, `Rules`).
- `CodeScope.Infrastructure`: EF Core (`PostgreSQL` for Docker/prod, `SQLite` for zero-config local dev) and path-traversal-safe private artifact storage.
- `CodeScope.Worker`: Dedicated non-root container polling queued `AnalysisRun` rows and cleaning up ephemeral job directories.
- `CodeScope.API`: ASP.NET Core Web API with OpenAPI, problem details, and `/health/live` + `/health/ready`.
- `CodeScope.Cli` (`codescope-inspect`): Standalone CLI for local scripts and CI pipelines.
- `CodeScope.Web`: Blazor Web App (Interactive Server) styled with the **Workshop / Field Notes** palette.
