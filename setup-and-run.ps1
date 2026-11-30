<#
  APAC Claims Platform - local setup + run (Windows PowerShell)

  Usage (from the repo root):
      powershell -ExecutionPolicy Bypass -File .\setup-and-run.ps1          # first time: asks for the DB password
      powershell -ExecutionPolicy Bypass -File .\setup-and-run.ps1 -SkipSecrets   # later runs

  What it does:
    1. Stores the Supabase connection string as a .NET user-secret for the 3 services (never written to the repo)
    2. Starts Kafka + Kafka UI in Docker
    3. Opens a window each for: Claims API (:5080), Analytics (:5090), Notifications, Angular (:4200)
#>
param([switch]$SkipSecrets)
$ErrorActionPreference = "Stop"
$root     = Split-Path -Parent $MyInvocation.MyCommand.Path
$backend  = Join-Path $root "chubb-backend"
$frontend = Join-Path $root "chubb-frontend"
$services = "ClaimsPlatform.Api", "ClaimsPlatform.NotificationService", "ClaimsPlatform.AnalyticsService"

function Step($msg) { Write-Host "`n==> $msg" -ForegroundColor Cyan }

# ---------- prerequisites ----------
Step "Checking prerequisites"
foreach ($tool in "dotnet", "docker", "npm") {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool is not installed or not on PATH." }
}
# Windows PowerShell treats a native command's stderr as an error under "Stop", so relax it for this probe.
$ErrorActionPreference = "Continue"
docker info 2>&1 | Out-Null
$dockerOk = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = "Stop"
if (-not $dockerOk) {
    Write-Host "Docker Desktop is not running. Start Docker Desktop, wait until it says 'Engine running', then run this script again." -ForegroundColor Yellow
    exit 1
}
Write-Host "dotnet, docker, npm OK"

# ---------- 1. secrets ----------
if (-not $SkipSecrets) {
    Step "Supabase database password"
    Write-Host "Find or reset it in Supabase: Connect > Reset database password (avoid ; and quotes)."
    $secure = Read-Host "Database password" -AsSecureString
    $plain  = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
    if ([string]::IsNullOrWhiteSpace($plain)) { throw "Password cannot be empty." }

    $cs = "Host=aws-1-ap-northeast-1.pooler.supabase.com;Port=5432;Database=postgres;" +
          "Username=postgres.ganlqnmyyernjpeldrbf;Password=$plain;SSL Mode=Require;Trust Server Certificate=true"

    Push-Location $backend
    foreach ($p in $services) {
        dotnet user-secrets init --project "src/$p" *> $null
        dotnet user-secrets set "ConnectionStrings:Postgres" $cs --project "src/$p" | Out-Null
        Write-Host "  secret saved for $p"
    }
    Pop-Location
    $plain = $null; $cs = $null
}

# ---------- 2. Kafka ----------
Step "Starting Kafka (docker compose)"
Push-Location $backend
$ErrorActionPreference = "Continue"
docker compose up -d
$ErrorActionPreference = "Stop"
if ($LASTEXITCODE -ne 0) { Pop-Location; throw "docker compose failed - see output above." }
Pop-Location

# ---------- 3. build once so the windows start fast ----------
Step "Building backend"
$ErrorActionPreference = "Continue"
dotnet build (Join-Path $backend "ClaimsPlatform.sln") -v quiet
$ErrorActionPreference = "Stop"
if ($LASTEXITCODE -ne 0) { throw "Backend build failed - see errors above." }

if (-not (Test-Path (Join-Path $frontend "node_modules"))) {
    Step "Installing frontend packages"
    Push-Location $frontend; npm install; Pop-Location
}

# ---------- 4. launch ----------
Step "Launching services in separate windows"
function Launch($title, $dir, $cmd) {
    Start-Process powershell -ArgumentList "-NoExit", "-Command", "`$host.UI.RawUI.WindowTitle='$title'; Set-Location '$dir'; $cmd"
}
Launch "Claims API :5080"   $backend  "dotnet run --no-build --project src/ClaimsPlatform.Api"
Launch "Analytics :5090"    $backend  "dotnet run --no-build --project src/ClaimsPlatform.AnalyticsService"
Launch "Notifications"      $backend  "dotnet run --no-build --project src/ClaimsPlatform.NotificationService"
Launch "Angular :4200"      $frontend "npm start"

Step "Waiting for the Claims API to report healthy"
$ok = $false
for ($i = 0; $i -lt 30; $i++) {
    Start-Sleep -Seconds 2
    try { $r = Invoke-WebRequest "http://localhost:5080/health" -UseBasicParsing -TimeoutSec 3; if ($r.StatusCode -eq 200) { $ok = $true; break } } catch { }
}
if ($ok) {
    Write-Host "Claims API is healthy and connected to Supabase." -ForegroundColor Green
} else {
    Write-Host "Claims API not healthy yet - check the 'Claims API :5080' window for errors (usually a wrong password)." -ForegroundColor Yellow
}

Write-Host @"

  App        http://localhost:4200     (demo password: Passw0rd!)
  API docs   http://localhost:5080/scalar/v1
  Kafka UI   http://localhost:8080

  Demo users: claimant@example.com | officer1.my@insurer.test | manager.my@insurer.test
  To stop: close the four windows, then 'docker compose down' in backend.
"@ -ForegroundColor Green
Start-Process "http://localhost:4200"
