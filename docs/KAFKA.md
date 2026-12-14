# Kafka in the AI Hackathon Claim System

This guide explains what Kafka is, why this system uses it, and how to run, watch and troubleshoot it locally. No prior Kafka knowledge is assumed.

- [1. Kafka in plain language](#1-kafka-in-plain-language)
- [2. Why this system uses Kafka (and where it doesn't)](#2-why-this-system-uses-kafka-and-where-it-doesnt)
- [3. How it fits together](#3-how-it-fits-together)
- [4. One claim, step by step](#4-one-claim-step-by-step)
- [5. The event contract](#5-the-event-contract)
- [6. Reliability: what happens when things fail](#6-reliability-what-happens-when-things-fail)
- [7. What the UI sees](#7-what-the-ui-sees)
- [8. Run it locally](#8-run-it-locally)
- [9. Watch events in Kafka UI](#9-watch-events-in-kafka-ui)
- [10. Replay and rebuild analytics](#10-replay-and-rebuild-analytics)
- [11. Dead-letter topic](#11-dead-letter-topic)
- [12. Troubleshooting](#12-troubleshooting)

---

## 1. Kafka in plain language

Kafka is a **durable, ordered log of messages** that many programs can read independently. Think of it as a shared notice board: one program pins a note saying "claim MY-MOT-0001 was approved", and any program that cares reads it in its own time.

| Term | Meaning | In this system |
|---|---|---|
| **Event** (message) | A fact that already happened, with a key and a value | `ClaimApproved` for claim X, as JSON |
| **Topic** | A named log that events are written to | `claims.events.v1` |
| **Producer** | A program that writes events | The Claims API (through its outbox relay) |
| **Consumer** | A program that reads events | Notification Service and Analytics Service |
| **Partition** | A topic is split into partitions so it can be read in parallel. Order is guaranteed **within** a partition | 6 partitions. The key is the claim ID, so all events of one claim land in the same partition and stay in order |
| **Offset** | An event's position in its partition (0, 1, 2…) | Each consumer remembers the last offset it finished |
| **Consumer group** | A name a consumer uses. Each group gets **every** event once, independently of other groups | `notification-service`, `analytics-service` |
| **Broker** | The Kafka server | One local broker in Docker (`localhost:9092`) |

Two things make Kafka different from a simple queue:
1. **Reading does not delete.** Events stay for the retention period (7 days by default), so a new or repaired consumer can re-read history.
2. **Each group reads independently.** Notifications and Analytics both get every event, and one being slow or down does not affect the other.

## 2. Why this system uses Kafka (and where it doesn't)

**Rule: if a user is waiting for the answer, use REST. If something else only needs to react, publish a Kafka event.**

| Operation | Transport | Why |
|---|---|---|
| Login, submit a claim, assign, request info, assess, approve, reject, settle | REST | The user needs to know immediately whether it worked (400/403/404/409/422) |
| Queues, workload, claim detail | REST | Live reads from the system of record |
| Email/SMS to the claimant | Kafka → Notification Service | Email providers are slow and unreliable. A claim must still be approved even if email is down |
| Exposure, ageing and team performance dashboards | Kafka → Analytics Service | Heavy reporting queries must not slow down claim processing, and the read model can be rebuilt from events |

The Angular app **never talks to Kafka**. Kafka is purely backend-to-backend. The UI sees its effects indirectly (section 7).

## 3. How it fits together

```mermaid
flowchart LR
  UI[Angular app<br/>:4200] -- REST --> API[Claims API<br/>:5080]
  API -- "1 transaction:<br/>claim + timeline + outbox row" --> DB[(Postgres<br/>schema claims)]
  DB -- "outbox relay<br/>(background)" --> K{{Kafka topic<br/>claims.events.v1<br/>key = ClaimId}}
  K -- "group notification-service" --> NS[Notification Service]
  K -- "group analytics-service" --> AN[Analytics Service<br/>:5090]
  NS --> DBN[(schema notifications)]
  AN --> DBA[(schema analytics)]
  UI -- "REST (dashboards)" --> AN
  K -. "poison messages" .-> DLQ{{claims.events.v1.dlq}}
```

Plain text version:

```
Angular ──REST──▶ Claims API ──(same DB transaction)──▶ claims.outbox
                                                            │ outbox relay
                                                            ▼
                                         Kafka: claims.events.v1 (key = ClaimId)
                                           │                        │
                              notification-service          analytics-service
                                           ▼                        ▼
                                  email / SMS (logged)     analytics.claim_facts ◀──REST── Angular dashboards
```

| Piece | Code |
|---|---|
| Topic names and event contract | `backend/src/ClaimsPlatform.Contracts/ClaimEvents.cs` |
| Outbox row written with the claim change | `backend/src/ClaimsPlatform.Infrastructure/Persistence/AppDbContext.cs` |
| Outbox relay (producer) | `backend/src/ClaimsPlatform.Infrastructure/Messaging/OutboxPublisher.cs` |
| Shared consumer loop (retry, commit, DLQ) | `backend/src/ClaimsPlatform.Messaging/ClaimEventConsumer.cs` |
| Notification consumer | `backend/src/ClaimsPlatform.NotificationService/NotificationConsumer.cs` |
| Analytics consumer | `backend/src/ClaimsPlatform.AnalyticsService/ClaimFactProjector.cs` |
| Broker, topic creation, Kafka UI | `backend/docker-compose.yml` |

## 4. One claim, step by step

| # | What the user does | REST call | Kafka event | Who reacts |
|---|---|---|---|---|
| 1 | Claimant reports an incident | `POST /api/v1/claims` → 201 with the claim | `ClaimSubmitted` | Notification: "Claim received" email. Analytics: new row, reserve counted in exposure |
| 2 | Officer picks it up | `POST /claims/{id}/assign` | `ClaimAssigned` | Analytics: officer workload. (No email: internal step) |
| 3 | Officer needs more information (e.g. a police report number) | `POST /claims/{id}/information-requests` | `InformationRequested` | Notification: "Action needed" email. SLA clock pauses |
| 4 | Claimant answers in the app | `POST /claims/{id}/information-requests/{requestId}/response` | `InformationProvided` | Analytics: status back to review |
| 5 | Officer assesses the loss | `POST /claims/{id}/assessment` | `ClaimAssessed` | Analytics: reserve updated to the assessed amount |
| 6 | Officer approves | `POST /claims/{id}/approve` | `ClaimApproved` | Notification: "Approved" email. Analytics: decision time, performance |
| 6b | …or rejects | `POST /claims/{id}/reject` | `ClaimRejected` | Notification: "Decision" email. Analytics: reserve released |
| 7 | Payment is made | `POST /claims/{id}/settle` | `ClaimSettled` | Notification: "Payment issued". Analytics: claim closed, removed from exposure |

What happens inside step 6, in order:
1. The API checks the rules (assigned officer, within approval limit) and returns the updated claim **immediately**.
2. In the same database transaction it wrote the claim, a timeline entry and one **outbox row**. Nothing has touched Kafka yet.
3. Within about half a second the **outbox relay** reads the row, publishes it to `claims.events.v1` with key = claim ID and headers `message-id`, `event-type`, `schema-version`, then marks the row published.
4. Each consumer group receives the event, handles it, and only then **commits its offset**.

## 5. The event contract

- Topic `claims.events.v1`, 6 partitions, key = `ClaimId` (string), value = JSON `ClaimEvent`.
- Headers: `message-id` (= `EventId`), `event-type`, `schema-version` (`1`).
- **Event-carried state transfer:** every event carries a snapshot of the claim (status, amounts, officer, dates, SLA), so consumers never call back into the API.
- Versioning: only additive changes on `v1`. A breaking change goes to a new topic, `claims.events.v2`.

Example value (trimmed):

```json
{
  "eventId": "0193b5c2-…", "eventType": "ClaimApproved", "occurredAt": "2026-12-14T09:12:03Z",
  "claimId": "0193b5a0-…", "claimNumber": "MY-MOT-0001", "market": "MY", "currency": "MYR",
  "status": "Approved", "reserveAmount": 7800, "approvedAmount": 7800,
  "assignedOfficerId": "…", "slaDueAt": "2026-12-19T09:00:00Z", "claimantEmail": "claimant@example.com"
}
```

## 6. Reliability: what happens when things fail

| Failure | What happens |
|---|---|
| Kafka is down when a claim is approved | The approval still succeeds. The outbox row waits and is published when Kafka is back |
| The API crashes right after saving | The outbox row is in the same transaction as the claim, so the event is never lost and never sent for a rolled-back change |
| Several API replicas | Only one relay publishes at a time (Postgres advisory lock), so each claim's events stay in order |
| An event is delivered twice | Consumers are idempotent: Notifications keys its sent log on `EventId`; Analytics ignores an event it already applied or one older than the last applied |
| A consumer is down | Its offset stays where it was. On restart it catches up. The other consumer is unaffected |
| A handler keeps failing | 5 attempts with exponential backoff, then the message is copied to `claims.events.v1.dlq` and the consumer moves on. If the DLQ itself can't be written, the offset is not committed and the message is retried |

Delivery is **at-least-once** end to end. Tests: `tests/ClaimsPlatform.IntegrationTests` (`Outbox_relay_publishes_claim_events_to_kafka_in_order_with_headers`) and `tests/ClaimsPlatform.UnitTests/ConsumerIdempotencyTests.cs`.

## 7. What the UI sees

The Angular app only ever calls REST. Kafka shows up in three ways:

- **Notifications:** emails/SMS the claimant receives. Here they are logging stubs: look in the Notification Service console for `EMAIL to …`.
- **Dashboards are eventually consistent.** Exposure and team performance come from the Analytics Service, which is updated from events within about a second. The exposure page shows **"Data as of …"** (`dataFreshAsOf`: the time of the last event applied). If the Analytics Service is stopped, those pages show an error but everything else still works.
- **Operational screens are live.** Queues, workload and claim detail read the Claims API directly. An open claim page re-fetches every 30 s (`claimRefreshMs`) so a decision made by the other party appears.

## 8. Run it locally

You need Docker Desktop running and the .NET SDK (9 or 10).

```powershell
cd backend
docker compose up -d          # kafka (healthchecked), kafka-init (creates topics, then exits), kafka-ui
docker compose ps -a          # kafka: healthy, kafka-init: Exited (0), kafka-ui: Up

# separate terminals
dotnet run --project src/ClaimsPlatform.Api                  # producer, http://localhost:5080
dotnet run --project src/ClaimsPlatform.AnalyticsService     # consumer group analytics-service, :5090
dotnet run --project src/ClaimsPlatform.NotificationService  # consumer group notification-service
```

`kafka-init` creates exactly two topics: `claims.events.v1` (6 partitions) and `claims.events.v1.dlq` (1 partition). Automatic topic creation is **off**, so a typo or an old topic name can't silently create a new topic.

| Setting | Value |
|---|---|
| Bootstrap server (from your machine) | `localhost:9092` (config key `Kafka:BootstrapServers`, env `Kafka__BootstrapServers`) |
| Bootstrap server (from other containers) | `kafka:29092` |
| Kafka UI | http://localhost:8080 |

Stop with `docker compose down`. There is no volume, so this **deletes all topics and messages**; the next `up -d` starts clean.

## 9. Watch events in Kafka UI

1. Open http://localhost:8080 → **Topics**. You should see `claims.events.v1` and `claims.events.v1.dlq` (plus `__consumer_offsets` if "Show Internal Topics" is on).
2. Submit or approve a claim in the app.
3. Open `claims.events.v1` → **Messages**. Each message shows the key (claim ID), the headers (`event-type`, `message-id`) and the JSON value.
4. **Consumers** shows `notification-service` and `analytics-service`. **Lag 0** means they have processed everything.

CLI alternative:

```powershell
docker compose exec kafka /opt/kafka/bin/kafka-console-consumer.sh --bootstrap-server localhost:9092 `
  --topic claims.events.v1 --from-beginning --property print.key=true --property print.headers=true
docker compose exec kafka /opt/kafka/bin/kafka-consumer-groups.sh --bootstrap-server localhost:9092 --describe --all-groups
```

**"Number of messages" counts events, not claims.** One claim produces 3 to 8 events (submit, assign, …, settle), so 14 messages can be just 3 or 4 claims.

## 10. Replay and rebuild analytics

Because Kafka keeps events (7 days by default here), the analytics read model can be rebuilt from them.

```powershell
# 1. stop the Analytics Service (a group can't be reset while it is running)
# 2. optional, for a clean rebuild: empty the read model (Supabase SQL editor)
#      truncate analytics.claim_facts;
# 3. rewind the group to the start
docker compose exec kafka /opt/kafka/bin/kafka-consumer-groups.sh --bootstrap-server localhost:9092 `
  --group analytics-service --topic claims.events.v1 --reset-offsets --to-earliest --execute
# 4. start the Analytics Service again; it re-applies every event in order
```

Replaying without step 2 is also safe: events that are already applied, or older than the latest, are ignored. Do **not** reset `notification-service` unless you mean it: notifications already sent are skipped, but any event that never got a notification would be sent now.

## 11. Dead-letter topic

`claims.events.v1.dlq` holds messages a consumer gave up on after 5 attempts. Each one keeps the original key, value and headers, plus `dlq-reason` (the error) and `dlq-consumer` (which group failed).

To handle one:
1. Open it in Kafka UI and read `dlq-reason`.
2. Fix the cause (bad data, a bug, a database that was down).
3. Replay it: in Kafka UI, open `claims.events.v1` → **Produce Message**, paste the same key and value. This is safe because consumers are idempotent; the consumer that already handled it will ignore it.

## 12. Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `docker compose up` fails: *cannot connect to the Docker daemon* / *pipe/dockerDesktopLinuxEngine* | Docker Desktop isn't running. Start it, wait for "Engine running", retry |
| *port is already allocated* on **9092** | Another Kafka (or an old container) is running. `docker ps` to find it, then `docker stop <id>`. Or change the left side of `ports: ["9092:9092"]` **and** `KAFKA_ADVERTISED_LISTENERS` `HOST://localhost:<new>` **and** `Kafka:BootstrapServers` in all three services |
| *port is already allocated* on **8080** | Something else uses 8080. Change kafka-ui to `ports: ["8081:8080"]` and open http://localhost:8081 |
| `kafka-init` shows `Exited (1)` | Kafka wasn't ready. `docker compose up -d kafka-init` to run it again |
| API logs `Kafka publish failed for outbox …; will retry` | Kafka isn't reachable. Claims still work; events are sent once Kafka is up |
| Consumer logs `Unknown topic or partition` | The topics don't exist (kafka-init didn't run). `docker compose up -d` |
| Exposure page: *Is the Analytics service running on :5090?* | Start `ClaimsPlatform.AnalyticsService` |
| Dashboard numbers lag behind | Check consumer lag in Kafka UI → Consumers. Lag > 0 means the Analytics Service is behind or stopped |
| An extra, empty topic with a prefix, e.g. `<old-name>.claims.events.v1` | Left over from an earlier version that used a prefixed topic name. The code only uses `claims.events.v1`. Delete it in Kafka UI (tick it → **Delete selected topics**), or `docker compose down` then `docker compose up -d` to start clean |
