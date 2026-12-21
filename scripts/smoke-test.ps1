# Automated end-to-end smoke test for CodeScope.API (starts temporary SQLite instance, exercises all core flows, cleans up)
$ErrorActionPreference = "Stop"

$port = 5089
$base = "http://localhost:$port"
$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("codescope-smoke-" + [Guid]::NewGuid().ToString("N"))
$dbFile = Join-Path $tempRoot "smoke.db"
$storageDir = Join-Path $tempRoot "artifacts"
New-Item -ItemType Directory -Force -Path $storageDir | Out-Null

$env:Database__Provider = "Sqlite"
$env:ConnectionStrings__CodeScope = "Data Source=$dbFile"
$env:SafeIntake__StorageRoot = $storageDir
$env:Worker__RunEmbedded = "true"
$env:ASPNETCORE_ENVIRONMENT = "Development"

$dllToTest = "backend/CodeScope.Domain/bin/Release/net10.0/CodeScope.Domain.dll"
if (-not (Test-Path $dllToTest)) {
    throw "Build Release first: missing $dllToTest"
}

Write-Host "Starting temporary CodeScope.API on $base ..." -ForegroundColor Cyan
$proc = Start-Process -FilePath "dotnet" -ArgumentList "backend/CodeScope.API/bin/Release/net10.0/CodeScope.API.dll --urls $base" -PassThru -NoNewWindow

try {
    # Wait for readiness
    $ready = $false
    for ($i = 0; $i -lt 30; $i++) {
        try {
            $h = Invoke-RestMethod -Uri "$base/health/ready" -TimeoutSec 2
            if ($h.status -eq "Healthy") { $ready = $true; break }
        } catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $ready) { throw "API did not become healthy on $base" }
    Write-Host "[OK] /health/ready" -ForegroundColor Green

    # Auth status, register (Owner), login, users
    $authStatus = Invoke-RestMethod -Uri "$base/api/v1/auth/status"
    $reg = Invoke-RestMethod -Method Post -Uri "$base/api/v1/auth/register" -ContentType "application/json" -Body '{"username":"smokeowner","password":"Password123!","displayName":"Smoke Owner"}'
    if ($reg.user.role -ne "Owner") { throw "First user should be Owner, got $($reg.user.role)" }
    $users = Invoke-RestMethod -Uri "$base/api/v1/auth/users"
    if ($users.Count -lt 1) { throw "Expected registered user in /auth/users" }
    Write-Host "[OK] Auth register/status/users (Owner role assigned)" -ForegroundColor Green

    # Workspaces & Projects
    $workspaces = Invoke-RestMethod -Uri "$base/api/v1/workspaces"
    $wsId = $workspaces[0].id
    $proj = Invoke-RestMethod -Method Post -Uri "$base/api/v1/projects" -ContentType "application/json" -Body (@{ workspaceId = $wsId; name = "SmokeProject"; description = "E2E smoke" } | ConvertTo-Json)
    Write-Host "[OK] Project created: $($proj.id)" -ForegroundColor Green

    # Upload DLL via curl.exe (multipart/form-data)
    $uploadJson = curl.exe -sS -F "file=@$dllToTest" "$base/api/v1/projects/$($proj.id)/artifacts"
    $art = $uploadJson | ConvertFrom-Json
    if (-not $art.id) { throw "Artifact upload failed: $uploadJson" }
    Write-Host "[OK] Artifact uploaded: $($art.fileName) ($($art.sha256Hash.Substring(0,12))...)" -ForegroundColor Green

    # Start analysis run and wait for completion
    $run = Invoke-RestMethod -Method Post -Uri "$base/api/v1/projects/$($proj.id)/analysis-runs" -ContentType "application/json" -Body (@{ artifactId = $art.id; engineProfile = "full" } | ConvertTo-Json)
    $final = $null
    for ($i = 0; $i -lt 30; $i++) {
        $final = Invoke-RestMethod -Uri "$base/api/v1/analysis-runs/$($run.id)"
        if ($final.state -in @("Completed", "CompletedWithWarnings", "Failed")) { break }
        Start-Sleep -Milliseconds 500
    }
    if ($final.state -notin @("Completed", "CompletedWithWarnings")) { throw "Run ended in unexpected state: $($final.state) - $($final.errorMessage)" }
    Write-Host "[OK] AnalysisRun completed: $($final.state) - $($final.summary)" -ForegroundColor Green

    # Assemblies, search, dependencies, findings, modernization
    $asms = Invoke-RestMethod -Uri "$base/api/v1/analysis-runs/$($run.id)/assemblies"
    if ($asms.Count -lt 1) { throw "Expected >=1 assembly" }
    $hits = Invoke-RestMethod -Uri "$base/api/v1/analysis-runs/$($run.id)/search?q=Workspace"
    if ($hits.Count -lt 1) { throw "Expected search hit for Workspace" }
    $graph = Invoke-RestMethod -Uri "$base/api/v1/analysis-runs/$($run.id)/dependencies"
    $findings = Invoke-RestMethod -Uri "$base/api/v1/analysis-runs/$($run.id)/findings"
    $mod = Invoke-RestMethod -Uri "$base/api/v1/analysis-runs/$($run.id)/modernization"
    Write-Host "[OK] Assemblies ($($asms.Count)), Search ($($hits.Count)), Deps ($($graph.edges.Count)), Findings ($($findings.Count)), Modernization ($($mod.readinessLevel))" -ForegroundColor Green

    # Compare & API breaking-change diff
    $diff = Invoke-RestMethod -Uri "$base/api/v1/analysis-runs/compare?baseRunId=$($run.id)&targetRunId=$($run.id)"
    $apiDiff = Invoke-RestMethod -Uri "$base/api/v1/analysis-runs/api-diff?baseRunId=$($run.id)&targetRunId=$($run.id)"
    if ($apiDiff.hasBreakingChanges) { throw "Self-diff must not have breaking changes" }
    Write-Host "[OK] Snapshot compare & API surface diff" -ForegroundColor Green

    # Export all 6 report formats: json, html, sarif, sbom, pdf, md
    foreach ($fmt in @("json", "html", "sarif", "sbom", "pdf", "md")) {
        $rep = Invoke-RestMethod -Method Post -Uri "$base/api/v1/analysis-runs/$($run.id)/reports" -ContentType "application/json" -Body (@{ format = $fmt } | ConvertTo-Json)
        if (-not $rep.id) { throw "Report format $fmt failed" }
    }
    Write-Host "[OK] Exported all 6 report formats (json, html, sarif, sbom, pdf, md)" -ForegroundColor Green

    # Audit & Retention sweep
    $audits = Invoke-RestMethod -Uri "$base/api/v1/audit-events"
    $sweep = Invoke-RestMethod -Method Post -Uri "$base/api/v1/ops/retention-sweep"
    Write-Host "[OK] Audit events ($($audits.Count)) & Retention sweep (purged=$($sweep.purgedRuns))" -ForegroundColor Green

    Write-Host "`nALL END-TO-END SMOKE CHECKS PASSED!" -ForegroundColor Green
}
finally {
    if ($proc -and -not $proc.HasExited) { Stop-Process -Id $proc.Id -Force }
    Start-Sleep -Milliseconds 300
    if (Test-Path $tempRoot) { Remove-Item -Path $tempRoot -Recurse -Force -ErrorAction SilentlyContinue }
}
