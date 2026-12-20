$ErrorActionPreference = "Stop"

Write-Host "CodeScope Local Setup" -ForegroundColor Cyan

if (-not (Test-Path ".env")) {
    $bytes = New-Object byte[] 24
    [System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
    $password = [Convert]::ToBase64String($bytes).Replace("/", "_").Replace("+", "-").TrimEnd("=")
    @"
POSTGRES_DB=codescope
POSTGRES_USER=codescope
POSTGRES_PASSWORD=$password
"@ | Set-Content -Path ".env" -Encoding UTF8
    Write-Host "Created .env with a generated PostgreSQL password." -ForegroundColor Green
} else {
    Write-Host ".env already exists; leaving unchanged." -ForegroundColor Yellow
}

if (Get-Command docker -ErrorAction SilentlyContinue) {
    Write-Host "Docker detected. Run 'docker compose up -d' to start the full isolated stack." -ForegroundColor Green
} else {
    Write-Host "Docker not found. You can run locally with .NET 10 SDK using SQLite (default in appsettings.json)." -ForegroundColor Yellow
}
