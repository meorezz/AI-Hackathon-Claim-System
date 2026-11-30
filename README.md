# APAC Claims Platform

A motor and property claims platform for six APAC markets (SG, MY, TH, ID, HK, PH), built as a time-boxed engineering assessment.

> **Fictional and unbranded.** This is a demo. It contains no real insurer's data, material or branding, and the app is not publicly hosted: it runs locally. Only the database is a managed Postgres (Supabase).

| Folder | What |
|---|---|
| [`chubb-backend/`](chubb-backend/README.md) | .NET 9: Claims API (REST), Notification and Analytics services, Kafka events through a transactional outbox, PostgreSQL |
| [`chubb-frontend/`](chubb-frontend/README.md) | Angular 21 app for claimants, claims officers and managers |
| [`docs/`](docs/) | [Design decisions](docs/DESIGN_DECISIONS.md) and the [AI working journal](docs/AI_JOURNAL.md) |

## Run it locally

You need Docker Desktop (running), the .NET SDK (9 or 10) and Node.js 20 or newer.

```powershell
# 0. Database: Supabase Postgres. Schema already applied (chubb-backend/db/001_init.sql).
#    Store the DB password once per service with dotnet user-secrets (see chubb-backend/README.md, or the setup script prompts for it).

# 1. Kafka + Kafka UI
cd chubb-backend
docker compose up -d

# 2. Claims API (http://localhost:5080, docs at /scalar/v1)
dotnet run --project src/ClaimsPlatform.Api

# 3. (separate terminals, optional) Analytics (:5090) and Notifications
dotnet run --project src/ClaimsPlatform.AnalyticsService
dotnet run --project src/ClaimsPlatform.NotificationService

# 4. Frontend (http://localhost:4200)
cd ../chubb-frontend
npm install
npm start
```

Or run everything at once on Windows: `powershell -ExecutionPolicy Bypass -File .\setup-and-run.ps1`

Demo users are seeded on first start. The password for all is `Passw0rd!`:
- `claimant@example.com`
- `officer1.my@insurer.test`
- `manager.my@insurer.test` (one manager and two officers per market)

## Tests
```powershell
cd chubb-backend;  dotnet test          # unit + integration (integration tests need Docker)
cd chubb-frontend; npm test
```
