# Contributing to CodeScope

Thank you for your interest in contributing to CodeScope!

## Architecture Rules
- `CodeScope.Domain` must have **zero** dependencies on Infrastructure or third-party analysis engines.
- Never execute uploaded DLLs, EXEs, build targets, MSBuild scripts, or repository code during static analysis.
- Every analysis output must be scoped to an immutable `AnalysisRun` ID with provenance (`RuleId`, `AnalyzerId`, `Version`, `Evidence`).
- Keep UI styling aligned with the **Workshop / Field Notes** palette (`#202725`, `#F4F1E8`, `#B76445`, `#74826A`, `#C49A52`, `#74818A`).

## Development Workflow
```powershell
dotnet restore CodeScope.sln
dotnet build CodeScope.sln --no-restore
dotnet test CodeScope.sln --no-build
```

## Pull Requests
1. Keep changes focused and include unit, analysis, security, or integration tests as appropriate.
2. Do not commit `.env`, `data/`, `*.db`, `bin/`, `obj/`, or `backups/`.
3. Update `CHANGELOG.md` for user-visible changes.
