<#
  APAC Claims Platform - run everything locally (Windows PowerShell)

  Usage (from the repo root):
      powershell -ExecutionPolicy Bypass -File .\setup-and-run.ps1
      powershell -ExecutionPolicy Bypass -File .\setup-and-run.ps1 -UseSecrets   # use your user-secrets DB (e.g. a hosted Postgres) instead of the local container

  What it does:
    1. Starts PostgreSQL (schema auto-created), Kafka and Kafka UI in Docker
    2. Builds the backend, installs frontend packages if needed
    3. Opens a window each for: Claims API (:5080), Analytics (:5090), Notifications, Angular (:4200)
#>
param([switch]$UseSecrets)
$ErrorActionPreference = "Stop"
$root     = Split-Path -Parent $MyInvocation.MyCommand.Path
$backend  = Join-Path $root "backend"
$frontend = Join-Path $root "frontend"
$localDb  = "Host=localhost;Port=5433;Database=claims;Username=claims;Password=claims_dev"

function Step($msg) { Write-Host "`n==> $msg" -ForegroundColor Cyan }

# ---------- prerequisites ----------
Step "Checking prerequisites"
foreach ($tool in "dotnet", "docker", "npm") {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool is not installed or not on PATH." }
}
# Windows PowerShell treats a native command's stderr as an error under "Stop", so relax it for native calls.
$ErrorActionPreference = "Continue"
docker info 2>&1 | Out-Null
$dockerOk = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = "Stop"
if (-not $dockerOk) {
    Write-Host "Docker Desktop is not running. Start it, wait for 'Engine running', then run this script again." -ForegroundColor Yellow
    exit 1
}
Write-Host "dotnet, docker, npm OK"

# ---------- 1. infrastructure ----------
Step "Starting PostgreSQL + Kafka (docker compose)"
Push-Location $backend
$ErrorActionPreference = "Continue"
docker compose up -d
$ok = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = "Stop"
Pop-Location
if (-not $ok) { throw "docker compose failed - see output above." }

Write-Host "Waiting for PostgreSQL to accept connections..."
$ErrorActionPreference = "Continue"
for ($i = 0; $i -lt 30; $i++) {
    docker compose -f (Join-Path $backend "docker-compose.yml") exec -T postgres pg_isready -U claims -d claims 2>&1 | Out-Null
    if ($LASTEXITCODE -eq 0) { break }
    Start-Sleep -Seconds 2
}
$ErrorActionPreference = "Stop"

# ---------- 2. build ----------
Step "Building backend"
$ErrorActionPreference = "Continue"
dotnet build (Join-Path $backend "ClaimsPlatform.sln") -v quiet
$ok = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = "Stop"
if (-not $ok) { throw "Backend build failed - see errors above." }

if (-not (Test-Path (Join-Path $frontend "node_modules"))) {
    Step "Installing frontend packages"
    Push-Location $frontend; npm install; Pop-Location
}

# ---------- 3. launch ----------
Step "Launching services in separate windows"
# Environment variables override user-secrets, so this guarantees the local database unless -UseSecrets.
$dbEnv = if ($UseSecrets) { "" } else { "`$env:ConnectionStrings__Postgres='$localDb'; " }
function Launch($title, $dir, $cmd) {
    Start-Process powershell -ArgumentList "-NoExit", "-Command", "`$host.UI.RawUI.WindowTitle='$title'; Set-Location '$dir'; $dbEnv$cmd"
}
Launch "Claims API :5080"   $backend  "dotnet run --no-build --project src/ClaimsPlatform.Api"
Launch "Analytics :5090"    $backend  "dotnet run --no-build --project src/ClaimsPlatform.AnalyticsService"
Launch "Notifications"      $backend  "dotnet run --no-build --project src/ClaimsPlatform.NotificationService"
Launch "Angular :4200"      $frontend "npm start"

Step "Waiting for the Claims API to report healthy"
$healthy = $false
for ($i = 0; $i -lt 40; $i++) {
    Start-Sleep -Seconds 2
    try { $r = Invoke-WebRequest "http://localhost:5080/health" -UseBasicParsing -TimeoutSec 3; if ($r.StatusCode -eq 200) { $healthy = $true; break } } catch { }
}
if ($healthy) { Write-Host "Claims API is healthy and connected to the database." -ForegroundColor Green }
else { Write-Host "Claims API not healthy yet - check the 'Claims API :5080' window for errors." -ForegroundColor Yellow }

Write-Host @"

  App        http://localhost:4200     (demo password: Passw0rd!)
  API docs   http://localhost:5080/scalar/v1
  Kafka UI   http://localhost:8080

  Demo users: claimant@example.com | officer1.my@insurer.test | manager.my@insurer.test
  To stop: close the four windows, then 'docker compose down' in backend\  (add -v to wipe the local database)
"@ -ForegroundColor Green
Start-Process "http://localhost:4200"
