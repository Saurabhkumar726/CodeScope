# Creates a timestamped git bundle backup of the repository before pushing
$ErrorActionPreference = "Stop"

New-Item -ItemType Directory -Force -Path "backups" | Out-Null
$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$bundlePath = "backups/CodeScope-$timestamp.bundle"

git bundle create $bundlePath --all
Write-Host "Backup created: $bundlePath" -ForegroundColor Green
