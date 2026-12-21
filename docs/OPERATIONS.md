# Operations & Self-Hosting Runbook

## Starting with Docker Compose (Recommended)
```powershell
.\scripts\setup.ps1
docker compose up -d --build
```
Check health:
- Web UI: `http://localhost:8080`
- API Readiness: `http://localhost:5080/health/ready`
- Operator & Audit Log: `http://localhost:8080/app/audit`

## Upgrading
```bash
# 1. Back up the database and artifact volume first.
docker compose exec postgres pg_dump -U "${POSTGRES_USER:-codescope}" "${POSTGRES_DB:-codescope}" > backup.sql

# 2. Pull / rebuild updated images and restart.
docker compose pull
docker compose up -d --build

# 3. Inspect status and logs.
docker compose ps
docker compose logs -f
```

## Stopping Safely
```bash
# Preserves named volumes (database & uploaded artifacts)
docker compose down
```

> **Warning (Destructive)**: `docker compose down -v` deletes the PostgreSQL and artifact named volumes permanently. Never run it as a routine stop or restart command.

## Restoring PostgreSQL
```bash
docker compose exec -T postgres psql -U "${POSTGRES_USER:-codescope}" "${POSTGRES_DB:-codescope}" < backup.sql
```

## Local Development (SQLite)
```powershell
.\scripts\start-local.ps1
```
- Web UI: `http://localhost:5180`
- API: `http://localhost:5080`
- CLI: `dotnet run --project backend/CodeScope.Cli -- <path-to-dll-or-cs> --format json`
