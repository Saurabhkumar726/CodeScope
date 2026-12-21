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
- IL disassembler (`GET /api/v1/members/{id}/il`) and side-by-side C#/IL view with Copy action.
- Interactive SVG dependency map with cycle highlighting.
- Analysis snapshot comparison (`GET /api/v1/analysis-runs/compare` and `/app/compare`).
- Expanded static rules (`CS0004` high fan-out, `CS0005` secret-bearing member name heuristic).
- Standalone CLI (`codescope-inspect --format json|text`).
- Security response headers, project deletion, audit/operator view (`/app/audit`), GitHub templates, dark/light theme toggle, Public API surface filter, and manifest resource count metric.
- SARIF 2.1.0 and CycloneDX 1.5 SBOM report exports.
- Engine analysis profiles (`full`, `quick`, `metadata`, `source`, `security`) and workspace creation UI.
- Finding review & triage workflow (`PATCH /api/v1/findings/{id}/review`), severity filter, and `finding.reviewed` audit logging.
- Run-scoped symbol search (`GET /api/v1/analysis-runs/{id}/search` and Search tab in `RunDetail.razor`) and Project Artifacts re-run table.
- Authentication & workspace roles (`UserAccount`, PBKDF2-SHA256, HMAC tokens, `/app/login`, role management UI, optional `Auth:Required` middleware, persistent browser sessions).
- SignalR live progress hub (`/hubs/analysis`), Server-Sent Events stream (`/api/v1/analysis-runs/{id}/events-stream`), and `EventSource` client hook.
- Public API surface breaking-change diff (`/api/v1/analysis-runs/api-diff`), Modernization Readiness (.NET 10 LTS), and exportable diff JSON.
- Expanded static rules `CS0006`–`CS0010` (layer violations, minimal internal types, weak crypto, TLS bypass, risky execution/deserialization) and cyclomatic complexity estimate.
- Syntax-highlighted C#/IL/source viewer with line numbers, Source Files browser tab, and redacted `appsettings*.json` configuration inventory.
- PDF 1.4 and Markdown (with Mermaid diagram) report exports, CycloneDX 1.5 license inventory hints, artifact/run deletion, retention sweep, `OutOfProcessParserGuard`, dashboard KPI cards, and CLI `sarif` & `diff` modes.
