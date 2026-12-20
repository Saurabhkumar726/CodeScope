# Changelog

All notable changes to CodeScope will be documented in this file.

## [0.1.0] - 2026-12-21
### Added
- Solution scaffold matching the CodeScope blueprint (`frontend/`, `backend/`, `tests/`, `docker/`, `scripts/`).
- `CodeScope.Domain`, `CodeScope.Contracts`, and `CodeScope.Application` (interfaces, `DependencyCycleDetector`, `ReportGenerator`).
- Analysis engine modules: `ManagedMetadataAnalyzer` (ECMA-335), `DecompilerService` (`ICSharpCode.Decompiler`), `RoslynSourceAnalyzer` (syntax & XML-only `.csproj`), and `StaticRuleAnalyzer` (`CS0001`–`CS0003`).
- `CodeScope.Infrastructure` (EF Core PostgreSQL/SQLite, private local artifact storage, safe intake validation).
- `CodeScope.Worker` isolated background analysis worker.
- `CodeScope.API` (`/api/v1` endpoints, OpenAPI, `/health/live`, `/health/ready`).
- `CodeScope.Web` Blazor Interactive Server UI with **Workshop / Field Notes** design system.
- Docker Compose stack, non-root Dockerfiles (`api`, `worker`, `web`), GitHub Actions CI workflow, and community files (`LICENSE`, `NOTICE`, `CONTRIBUTING.md`, `SECURITY.md`, `CODE_OF_CONDUCT.md`, `SUPPORT.md`).
- Pre-push backup script (`scripts/backup-before-push.ps1`).
