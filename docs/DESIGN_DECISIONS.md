# Design Decisions: APAC Claims Platform

How the build answers each question in the brief, and which files implement each answer. Paths are relative to `chubb-backend/` unless stated.

## 1. Core entities and how they relate

```
User (Claimant | ClaimsOfficer | ClaimsManager)
  └─< Claim  ← aggregate root
        ├─< InformationRequest   (officer asks, claimant answers)
        └─< TimelineEntry        (one per state change, marked visible or hidden to the claimant)
```

- **Claim** is the centre of the domain. Every change to it goes through its own methods (`Submit`, `Assign`, `RequestInformation`, `ProvideInformation`, `Assess`, `Approve`, `Reject`, `Settle`). Each change records one timeline entry and one domain event.
- **User** has a role. Staff also have a `Market` and an `ApprovalLimit`, which is how authority to approve is modelled.
- Files:
  - `src/ClaimsPlatform.Domain/Claim.cs`: the state machine and its rules
  - `User.cs` and `Enums.cs`: roles, the six markets, and the currency for each market

## 2. One service or several?

There are three services, split by consistency needs and by how each one fails:

| Service | Why it is separate (or not) |
|---|---|
| **Claims API**: Auth, Claims, Assessment, Settlement | These stay together. They all change the same claim, and a decision has to be consistent with its reserve, so splitting them would mean distributed transactions for no gain. |
| **Notification Service** | It depends on unreliable third parties (email/SMS). If it is down, claims still get processed. |
| **Analytics Service** | Heavy reporting queries must not compete with day-to-day writes, and its data can be rebuilt by replaying Kafka. |

There is one PostgreSQL database with a **schema per service** (`claims`, `notifications`, `analytics`). No service reads another's schema. See `db/001_init.sql`.

## 3. Synchronous vs event-driven

**Rule: if a user is waiting for the answer, use REST; if something else just needs to react, publish to Kafka.**

- **REST:** login, submitting a claim, every staff action, queues and workload. The user needs success or the exact failure straight away: 400, 403, 404, 409 or 422.
- **Kafka:** the eight claim lifecycle events feed notifications and dashboards.
- **No lost events (transactional outbox):** the claim change, its timeline entry and the event are written in one database transaction. A relay then publishes them to Kafka, keyed by `ClaimId` so each claim's events stay in order. Consumers handle duplicates, retry, and park poison messages on a dead-letter topic.
  - `src/ClaimsPlatform.Infrastructure/Persistence/AppDbContext.cs`
  - `src/ClaimsPlatform.Infrastructure/Messaging/OutboxPublisher.cs`
  - `src/ClaimsPlatform.Messaging/ClaimEventConsumer.cs`

## 4. Frontend–backend contract, and who defines it

- **The backend defines it.** The code produces an OpenAPI spec at `/openapi/v1.json`, and the frontend types in `chubb-frontend/src/app/core/api/models.ts` mirror it (they can be regenerated from the spec).
- **Versioning:** routes live under `/api/v1`, and changes are additive only. All errors use one RFC 7807 ProblemDetails format.
- **Two audiences, same endpoints:** the data returned depends on the caller's role. Claimants never see reserves, internal notes or the SLA. See `ClaimDetailDto.From(claim, forStaff)` in `src/ClaimsPlatform.Application/Dtos.cs`.
- **Events:** they have a separate, versioned contract (`src/ClaimsPlatform.Contracts/ClaimEvents.cs`, topic `claims.events.v1`). Each event carries the claim's current state, so consumers never call back into the API.

## 5. Async nature of claims across both tiers

- The long-running process lives in the claim's **status**, not in HTTP calls. Each action returns the updated claim immediately.
- `AwaitingInformation` is a real status. The SLA clock pauses while the claim waits on the claimant.
- Claimants see their status and a filtered timeline, and get email/SMS updates through the Notification Service. The UI refreshes an open claim every 30 seconds.
- Two officers acting on the same claim: the database's version stamp (`xmin`) turns the second edit into a 409, and the UI reloads the latest version.
- Analytics responses include `DataFreshAsOf`, because analytics is eventually consistent. Operational views read live data.

## 6. What a claims officer needs

| View | Content |
|---|---|
| Intake queue (`GET /claims?unassigned=true`) | High priority first, then oldest first |
| My workload (`GET /workload/me`) | SLA breached → high priority → due soonest; counts for breached, due in 24h, waiting on the claimant, ready for decision |
| Team (`GET /workload/team`) | Unassigned backlog and per-officer load, for managers to rebalance work |
| Performance (`GET /analytics/performance`) | Decisions, approval rate, hours to decision, SLA hit rate |

Files: `src/ClaimsPlatform.Application/WorkloadService.cs`, `src/ClaimsPlatform.Infrastructure/Persistence/Repositories.cs`.

## 7. Outstanding liability exposure

The **reserve** is the best current estimate of what will be paid. It changes through the claim's life: the claimant's estimate → the assessed figure → the approved amount → 0 once rejected or settled.

`GET /analytics/exposure` reports the sum of reserves on open claims by market × line × currency, with these columns:
- `TotalReserve`
- `ApprovedUnpaid`: committed money
- `UnassessedEstimate`: still based on the claimant's figure, so low confidence
- `HighPriority`

`/analytics/ageing` adds age buckets. Currencies are never added together; a regional total needs exchange rates, which are out of scope.

## Prioritisation

The backend came first: the domain rules, then reliable events, then the workload and exposure views. The frontend followed, covering the main journeys.

Deliberately left out:
- document uploads
- a payments integration
- exchange rates
- a real identity provider (the API issues its own JWTs)
- push updates (the UI polls instead)
- public hosting, which the brief forbids
