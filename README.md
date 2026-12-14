# AI-Hackathon-Claim-System

A motor and property claims platform for six APAC markets (SG, MY, TH, ID, HK, PH), built as a time-boxed engineering assessment.

> **Fictional and unbranded.** This is a demo. It contains no real insurer's data, material or branding, and the app is not publicly hosted: it runs locally. Only the database is a managed Postgres (Supabase).

| Folder | What |
|---|---|
| [`backend/`](backend/README.md) | .NET 9: Claims API (REST), Notification and Analytics services, Kafka events through a transactional outbox, PostgreSQL |
| [`frontend/`](frontend/README.md) | Angular 21 app for claimants, claims officers and managers |
| [`docs/`](docs/) | [Design decisions](docs/DESIGN_DECISIONS.md) and the [AI working journal](docs/AI_JOURNAL.md) |

## System Claim Architecture

![System architecture: Angular app calls the .NET backend over REST; the backend publishes claim events to Kafka, consumed by the Notification and Analytics services](frontend/src/system%20claim%20architecture.png)

_The diagram is simplified: it shows the four headline events. All eight lifecycle events go on the one topic `claims.events.v1`, listed in the table below. In Kafka UI you should see only `claims.events.v1` and its dead-letter topic `claims.events.v1.dlq`._

| Layer | Component | Responsibility |
|---|---|---|
| **REST/HTTP**: user-facing, synchronous | **Angular application** (`frontend/`) | One app for claimants and claims staff. Each user sees only the screens for their role |
| | **.NET backend**: Claims API (`ClaimsPlatform.Api`) | Authentication, Claims, Assessment and Settlement as modules of one service. Every user action is a REST call that returns its result immediately |
| **Kafka**: asynchronous, background | **Kafka event broker**, topic `claims.events.v1` | Carries `ClaimSubmitted`, `ClaimAssigned`, `InformationRequested`, `InformationProvided`, `ClaimAssessed`, `ClaimApproved`, `ClaimRejected`, `ClaimSettled`. Keyed by claim ID, so each claim's events stay in order |
| | **Notification Service** (`ClaimsPlatform.NotificationService`) | Email and SMS updates to claimants (stub senders that write to the log) |
| | **Analytics Service** (`ClaimsPlatform.AnalyticsService`) | Builds a reporting read model from events and serves the workload, performance and liability-exposure dashboards |
| **Data** | **PostgreSQL** (Supabase) | One database, one schema per service: `claims`, `notifications`, `analytics` |

**Why REST here and Kafka there?** If a user is waiting for the answer (submit a claim, approve, settle), it goes over REST. If something else only needs to react (send a notification, update a dashboard), it's a Kafka event.

The backend never publishes to Kafka directly from a request. It writes the event to an **outbox table in the same database transaction** as the claim change, and a background relay then publishes it. So an event is never lost, and never published for a change that was rolled back. The consumers ignore duplicate deliveries, so if Notification, Analytics or Kafka is down, claims still get processed, and the consumers catch up when they recover.

Details: [docs/DESIGN_DECISIONS.md](docs/DESIGN_DECISIONS.md). New to Kafka? [docs/KAFKA.md](docs/KAFKA.md) explains what it is, how this system uses it, and how to watch events in Kafka UI.

## Run it locally

You need Docker Desktop (running), the .NET SDK (9 or 10) and Node.js 20 or newer.

```powershell
# 0. Database: Supabase Postgres. Schema already applied (backend/db/001_init.sql).
#    Store the DB password once per service with dotnet user-secrets (see backend/README.md).

# 1. Kafka (creates topics claims.events.v1 and claims.events.v1.dlq) + Kafka UI on http://localhost:8080
cd backend
docker compose up -d

# 2. Claims API (http://localhost:5080, docs at /scalar/v1)
dotnet run --project src/ClaimsPlatform.Api

# 3. (separate terminals, optional) Analytics (:5090) and Notifications
dotnet run --project src/ClaimsPlatform.AnalyticsService
dotnet run --project src/ClaimsPlatform.NotificationService

# 4. Frontend (http://localhost:4200)
cd ../frontend
npm install
npm start
```

Demo users are seeded on first start. The password for all is `Passw0rd!`:
- `claimant@example.com`
- `officer1.my@insurer.test`
- `manager.my@insurer.test` (one manager and two officers per market)

## Tests
```powershell
cd backend;  dotnet test          # unit + integration (integration tests need Docker)
cd frontend; npm test
```
