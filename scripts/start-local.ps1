# CodeScope local quick-start script (starts API + Blazor Web UI with SQLite)
$ErrorActionPreference = "Stop"

# Run in Development environment so Blazor Static Web Assets (_framework/blazor.web.js & app.css) serve cleanly
$env:ASPNETCORE_ENVIRONMENT = "Development"

Write-Host "Building CodeScope API and Web UI (sequentially to avoid lock collisions)..." -ForegroundColor Cyan
dotnet build backend/CodeScope.API/CodeScope.API.csproj
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet build frontend/CodeScope.Web/CodeScope.Web.csproj
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Starting CodeScope API (http://localhost:5080) and Web UI (http://localhost:5180)..." -ForegroundColor Cyan
$api = Start-Process -FilePath "dotnet" -ArgumentList "run --project backend/CodeScope.API --no-build --urls http://localhost:5080" -PassThru -NoNewWindow
Start-Sleep -Seconds 2
$web = Start-Process -FilePath "dotnet" -ArgumentList "run --project frontend/CodeScope.Web --no-build --urls http://localhost:5180" -PassThru -NoNewWindow

Write-Host "CodeScope Web UI: http://localhost:5180" -ForegroundColor Green
Write-Host "CodeScope API:    http://localhost:5080/health/ready" -ForegroundColor Green
Write-Host "Press Ctrl+C to stop both services." -ForegroundColor Yellow

try {
    Wait-Process -Id $api.Id, $web.Id
} finally {
    if (-not $api.HasExited) { Stop-Process -Id $api.Id -Force }
    if (-not $web.HasExited) { Stop-Process -Id $web.Id -Force }
}
