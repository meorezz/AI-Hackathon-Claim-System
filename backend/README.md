# APAC Claims Platform: Backend

Motor and property claims across six APAC markets (SG, MY, TH, ID, HK, PH). Claimants report and track claims. Claims staff pick up, assess, decide and settle claims. Managers see workload and outstanding liability.

```mermaid
flowchart TB
  NG[Angular app<br/>claimants + claims staff] -- REST /api/v1 + JWT --> API
  NG -- REST (managers) --> AN
  subgraph API[Claims API (.NET)]
    AUTH[Authentication] --- CL[Claims] --- AS[Assessment] --- ST[Settlement]
  end
  API -- same transaction --> DB[(Supabase Postgres<br/>schema: claims + outbox)]
  API -- outbox relay --> K{{Kafka: claims.events.v1}}
  K --> NS[Notification Service<br/>email / SMS]
  K --> AN[Analytics Service<br/>exposure, ageing, performance]
  NS --> DBN[(schema: notifications)]
  AN --> DBA[(schema: analytics)]
```

## 1. Where the time went, and why

The brief says to start with the backend, so the time was split roughly as follows:

| Priority | Area | Status |
|---|---|---|
| 1 | **Domain model and claim lifecycle** (state machine, reserves, SLA, authority limits) | Done, unit-tested |
| 2 | **Claims API**: auth, claimant flows, staff flows, workload | Done |
| 3 | **Reliable events**: transactional outbox → Kafka, idempotent consumers, DLQ | Done |
| 4 | **Analytics**: liability exposure, ageing, team performance | Done |
| 5 | **Notifications** | Done; the senders are logging stubs |
| 6 | Angular frontend | Not started. The contract is ready: OpenAPI at `/openapi/v1.json` |

Not built (on purpose): document and photo upload, payments integration, FX conversion across currencies, multi-language, full audit and admin UI. See §9.

## 2. Core entities

```
User (Claimant | ClaimsOfficer | ClaimsManager, Market, ApprovalLimit)
  └─< Claim  (aggregate root)
        ├─< InformationRequest   officer question → claimant answer
        └─< TimelineEntry        every transition, flagged visible/hidden to claimant
```

The fields on **Claim** that drive the business:
- `Status` follows the lifecycle below. Every change goes through a method on the aggregate, so the rules live in one place.
- `ReserveAmount` is the **outstanding liability** estimate. It starts at the claimant's estimate. Assessment replaces it with the officer's figure. Approval replaces it with the approved amount, because the claim is still owed until paid. Rejection or settlement brings it to 0. Summing reserves on open claims gives liability exposure.
- `Market` and `Currency` are fixed per market. Amounts are never mixed across currencies.
- `Priority` is High when the loss is at or above a market threshold, which is configurable.
- `SlaDueAt` is the first-decision SLA (5 days). The clock pauses while the claim waits on the claimant.
- `AssignedOfficerId` records ownership. Officers can only pick up unowned claims. Only managers reassign.
- `Version` uses Postgres `xmin` for optimistic concurrency. If two officers pick up the same claim, the loser gets **409**.

### Lifecycle
```
Submitted ──assign──▶ UnderReview ──assess──▶ Assessed ──approve──▶ Approved ──settle──▶ Settled
                         │  ▲                    │  │
          request info   ▼  │ answered           │  └─request info─▶ AwaitingInformation
                   AwaitingInformation           └──reject──▶ Rejected
         (UnderReview can also be rejected directly, e.g. no valid policy)
```
Business rules enforced in the domain, with unit tests:
- Only the assigned officer (or a manager) can act on a claim.
- An officer cannot approve above their `ApprovalLimit`; the claim must go to a manager.
- Claims cannot be approved without an assessment.
- Rejection requires a reason.
- Closed claims cannot be changed.

## 3. Service boundaries: one service or several?

There are **three deployables**, matching the reference architecture:

| Service | Owns | Why it's separate |
|---|---|---|
| **Claims API** (Auth, Claims, Assessment, Settlement) | `claims` schema: users, claims, info requests, timeline, outbox | Claims, assessment and settlement are **one transactional boundary**. They all change the same aggregate, and a decision has to be consistent with its reserve. Splitting them would create distributed transactions for no gain. They are modules (folders and use cases) inside one service, which keeps the option to split later. |
| **Notification Service** | `notifications` schema | It talks to unreliable third parties (email/SMS). It must not slow down or break claim processing. It scales and fails on its own. |
| **Analytics Service** | `analytics` schema (read model) | Reporting queries (group-bys across markets, rolling windows) must not compete with operational writes. Its model is derived from events and **can be rebuilt** by replaying Kafka. |

All three use the same Supabase Postgres database but **separate schemas**. No service reads another's schema. This gives cheap separation now, and moving to separate databases later only means changing a connection string.

Auth sits inside the Claims API for now: it issues JWTs, and Analytics validates the same token. In production this would be replaced by an IdP (Entra ID / Cognito / Supabase Auth). The services only depend on standard JWT claims (`sub`, `role`, `market`).

## 4. REST vs Kafka: what uses which

**Rule: if a user is waiting for the answer, use REST. If something else needs to react, publish to Kafka.**

| Operation | Transport | Reasoning |
|---|---|---|
| Register / login | REST | Needs an immediate token |
| Submit claim, answer info request | REST, sync | The claimant needs a claim number and confirmation **now**, and validation errors must come back inline |
| Assign, request info, assess, approve, reject, settle | REST, sync | Every staff action is a state transition with business rules (ownership, authority limit, valid state). The officer must see success or the precise reason it failed (403/409/422) right away |
| Claim detail, timeline, queues, my workload | REST, sync, **from the transactional store** | "What do I work on next" must never be stale |
| ClaimSubmitted … ClaimSettled → **notify claimant** | Kafka | Side effect with slow, unreliable third parties. Claims still progress if email is down |
| Same events → **exposure / performance dashboards** | Kafka | Many readers, heavy queries, eventual consistency (seconds) is fine for management reporting |
| Future: fraud scoring, finance/GL posting, regulators, data lake | Kafka | Add a consumer group; the Claims API doesn't change |

### Making the events reliable
1. **Transactional outbox.** The claim change, its timeline entry and the event row are committed in **one** Postgres transaction. An event is never lost, and none is ever published for a change that rolled back.
2. **Relay.** `OutboxPublisher` takes a Postgres advisory lock each pass, so only one API replica relays at a time and per-claim order holds. The producer is idempotent with `acks=all`. On a failure the batch stops, which keeps each claim's events in order.
3. **Ordering.** The message key is `ClaimId`, so all events for one claim land in the same partition, in order.
4. **Consumers** commit offsets manually after handling, so delivery is at-least-once and handlers are idempotent:
   - Notifications keep a ledger keyed by EventId.
   - Analytics upserts a snapshot and ignores events older than what it already has.
   - After 5 failures a message goes to the dead-letter topic `claims.events.v1.dlq`, so one bad message can't block its partition.
5. **Event-carried state.** Each event carries a full claim snapshot (see `ClaimsPlatform.Contracts/ClaimEvents.cs`). Consumers never call back into the API, so the services stay decoupled at runtime.

## 5. Contract between frontend and backend

- **The backend owns the contract** and publishes it as OpenAPI (`/openapi/v1.json`, browsable at `/scalar/v1`). The Angular app **generates** its typed client from this (e.g. `ng-openapi-gen`), so the frontend and backend can't silently drift apart.
- Routes are versioned (`/api/v1`). Changes are additive only; breaking changes go to `/v2`.
- Errors are RFC 7807 ProblemDetails, so the UI handles them in one consistent way:

  | Status | Meaning |
  |---|---|
  | 400 | Validation error, with field errors |
  | 401 / 403 | Not signed in / not allowed |
  | 404 | Not found, or not yours. The API returns 404 rather than 403 so other users' claim IDs can't be probed |
  | 409 | Someone else changed the claim; reload |
  | 422 | Business rule broken, e.g. "Action not allowed while claim is Approved" |

- One Angular app serves two audiences, so **the same endpoints return role-scoped data**:
  - Claimants only ever see their own claims.
  - Staff see their market.
  - `ClaimDetailDto` nulls staff-only fields (reserve, assessment notes, SLA, assignee) for claimants.
  - Internal timeline entries are filtered out for claimants.
- Kafka event schemas are a **separate** contract (`ClaimsPlatform.Contracts`), versioned by topic name (`.v1`).

## 6. Handling the async nature of claims across both tiers

Claims take days or weeks and involve waiting on both sides. The design handles that as follows:
- **Commands are synchronous; the process is asynchronous.** Each step returns the updated claim immediately. The long-running part lives in the state machine, not in HTTP calls.
- **The claimant always sees where the claim stands.** `GET /claims/{id}` returns the status and the claimant-visible timeline, including open information requests the claimant needs to answer. Proactive email/SMS goes out via the Notification Service, so claimants don't need to poll.
- **Waiting on the claimant is a first-class state** (`AwaitingInformation`). The SLA clock pauses during the wait and is extended when the claimant answers.
- **Eventually consistent views say so.** Analytics responses include `DataFreshAsOf`, so the UI can show "as of 14:02". Operational views read the live store and are never stale.
- **Concurrency:** if two officers act on the same claim at once, `xmin` catches the clash, the second gets 409, and the UI reloads.
- **Frontend (planned):** poll the claim detail every 30–60 s while the page is open, or refetch on focus. SignalR/SSE push can be added later by consuming the same Kafka topic; no API change is needed.

## 7. What a claims officer needs to manage their workload

| Endpoint | What it gives them |
|---|---|
| `GET /claims?unassigned=true` | **Intake queue** for the officer's market. High priority first, then oldest first |
| `GET /workload/me` | Their open claims, sorted by **SLA breached → high priority → due soonest**. Counts by status, SLA breached, due within 24h, waiting on the claimant (not their move), and **ready for decision** (assessed, so they can close it out) |
| `GET /workload/team` (staff; managers can choose a market) | Unassigned backlog with its oldest item, plus per-officer open load, SLA breaches, high-priority count and reserve held. Managers use this to rebalance via `assign` |
| `GET /analytics/performance?days=30` (managers) | Per-officer decisions, approval rate, average hours to decision and SLA attainment |

## 8. What the system needs to know about liability exposure

- **Reserve per claim** is the best current estimate of what will be paid. It is kept up to date through the whole lifecycle (§2).
- `GET /analytics/exposure` returns open claims by **market × line (motor/property) × currency** with these figures:

  | Field | Meaning |
  |---|---|
  | `TotalReserve` | All outstanding reserve on open claims |
  | `ApprovedUnpaid` | Committed liability: approved but not yet paid |
  | `UnassessedEstimate` | Exposure still based on the claimant's own estimate (lower confidence) |
  | `HighPriority` | Number of high-priority open claims |

- `GET /analytics/ageing` gives reserve by age bucket (0–7, 8–30, 31–90, 90+ days). Old open claims are where reserve risk builds up.
- Currencies are **never summed together**. A regional total needs an FX source; that is listed as a next step.

## 9. Next steps (in priority order)
1. Angular app: claimant portal (report, track, answer requests) and staff workspace (queue, my workload, claim review), using the generated client.
2. Document uploads via Supabase Storage pre-signed URLs, referenced from the claim and from information responses.
3. External IdP + MFA for staff. Refresh tokens.
4. Reserve history table and daily exposure snapshots, to show trends.
5. FX rates for a regional SGD/USD exposure total.
6. Idempotency-Key header on `POST /claims`, so a double-click doesn't create a duplicate claim.
7. Schema registry (Avro/Protobuf) for event contracts; OpenTelemetry tracing across HTTP → outbox → Kafka.
8. PII: move contact details out of events into a notification contact projection, once the PDPA/PDP requirements are confirmed per market.

## 10. Project layout
```
src/
  ClaimsPlatform.Domain               Claim aggregate + state machine, User, enums (no dependencies)
  ClaimsPlatform.Contracts            Kafka event contract (ClaimEvent), topic names
  ClaimsPlatform.Application          Use cases: AuthService, ClaimService, WorkloadService; DTOs; validators
  ClaimsPlatform.Infrastructure       EF Core/Npgsql (Supabase), repositories, outbox + relay, JWT, password hashing, dev seed
  ClaimsPlatform.Messaging            Shared Kafka consumer loop (manual commit, retry, DLQ)
  ClaimsPlatform.Api                  Claims API: minimal-API endpoints, auth policies, ProblemDetails, OpenAPI
  ClaimsPlatform.NotificationService  Kafka consumer → email/SMS (stub senders)
  ClaimsPlatform.AnalyticsService     Kafka projector → claim_facts; exposure/ageing/performance REST
tests/
  ClaimsPlatform.UnitTests            Domain lifecycle and rules (no I/O)
  ClaimsPlatform.IntegrationTests     HTTP → Postgres → outbox, via WebApplicationFactory + Testcontainers
db/001_init.sql              Schema for Supabase
```

## 11. Run it
You need the .NET 9 SDK and Docker.

```bash
# 1. Schema: Supabase dashboard > SQL Editor > paste db/001_init.sql > Run

# 2. Secrets (never commit): create appsettings.Local.json in each service. See "Local database password" below.

# 3. Local Kafka (+ UI at http://localhost:8080)
docker compose up -d

# 4. Run the three services
dotnet run --project src/ClaimsPlatform.Api --urls http://localhost:5080                # docs: /scalar/v1
dotnet run --project src/ClaimsPlatform.NotificationService
dotnet run --project src/ClaimsPlatform.AnalyticsService --urls http://localhost:5090

# 5. Walk the happy path: src/ClaimsPlatform.Api/ClaimsPlatform.Api.http
# 6. Tests (integration tests need Docker)
dotnet test
```

In Development, demo users are seeded with the password `Passw0rd!`:
- `claimant@example.com`
- `officer1.my@insurer.test`, `officer2.my@insurer.test` (one pair per market: sg, my, th, id, hk, ph)
- `manager.my@insurer.test` (one per market)

> If your network has no IPv6, use the **Session pooler** connection string from Supabase > Connect: `Host=aws-1-ap-northeast-1.pooler.supabase.com;Username=postgres.ganlqnmyyernjpeldrbf;...`

## Local database password (Windows / PowerShell)

Each service reads an optional, **gitignored** `appsettings.Local.json` from its project folder. It is loaded last, so it wins over `appsettings.json`, user-secrets and environment variables. A stale user-secret or env var can no longer hide the password you set.

```powershell
# From the backend folder: create the three local files from the committed examples
foreach ($p in "Api","NotificationService","AnalyticsService") {
  Copy-Item "src\ClaimsPlatform.$p\appsettings.Local.example.json" "src\ClaimsPlatform.$p\appsettings.Local.json"
}
notepad src\ClaimsPlatform.Api\appsettings.Local.json   # replace YOUR_SUPABASE_DB_PASSWORD, save
# Copy the edited API file to the other two services
Copy-Item src\ClaimsPlatform.Api\appsettings.Local.json src\ClaimsPlatform.NotificationService\
Copy-Item src\ClaimsPlatform.Api\appsettings.Local.json src\ClaimsPlatform.AnalyticsService\

git status   # appsettings.Local.json must NOT be listed
dotnet run --project src/ClaimsPlatform.Api
```

Password tips (most `28P01 password authentication failed` errors come from one of these):
- Get it from Supabase > Project Settings > Database > **Reset database password**. Wait a minute after a reset before retrying; the pooler takes a moment to pick it up.
- Use the **Session pooler** host (port 5432) with the username `postgres.<project-ref>`, in the `Key=Value;` format shown in the example. Do not paste the `postgresql://...` URI, and do not URL-encode the password (`%40` etc. is only for URIs).
- Easiest: reset to a password of letters and digits only. If it contains `;` or `'`, wrap it in single quotes (`Password='p;ss'`, doubling any `'` inside). If it contains `"` or `\`, escape it for JSON (`\"`, `\\`).
- To clear old values you set earlier: `dotnet user-secrets clear --project src/ClaimsPlatform.Api` and `Remove-Item Env:ConnectionStrings__Postgres -ErrorAction SilentlyContinue` (they are overridden anyway, but this avoids confusion).

If a real password or key was ever committed, rotate it in Supabase; deleting the file does not remove it from git history.

## API summary

| Method | Route | Who |
|---|---|---|
| POST | `/api/v1/auth/register`, `/auth/login`; GET `/auth/me` | anyone / signed in |
| POST | `/api/v1/claims` | Claimant: report incident |
| GET | `/api/v1/claims` (`?status&market&unassigned&mine&page&pageSize`) | Claimant: own; staff: market |
| GET | `/api/v1/claims/{id}` | Role-scoped detail + timeline |
| POST | `/api/v1/claims/{id}/information-requests/{reqId}/response` | Claimant |
| POST | `/api/v1/claims/{id}/assign` | Staff (pick up) / manager (reassign) |
| POST | `/api/v1/claims/{id}/information-requests` | Staff |
| POST | `/api/v1/claims/{id}/assessment` · `/approve` · `/reject` | Staff (Assessment) |
| POST | `/api/v1/claims/{id}/settle` | Staff (Settlement) |
| GET | `/api/v1/workload/me` · `/workload/team` | Staff |
| GET | `:5090/api/v1/analytics/exposure` · `/ageing` · `/performance` | Managers |
