# Chubb APAC: Backend Template (.NET 9)

A layered ASP.NET Core backend: a REST API for synchronous work and Kafka for domain events. It uses Supabase Postgres as the system of record.

```
src/
  Chubb.Domain          Entities, invariants, domain events (no dependencies)
  Chubb.Application     Use cases (PolicyService), DTOs, validation, ports
  Chubb.Infrastructure  EF Core/Npgsql (Supabase), Redis cache, Kafka producer, outbox publisher
  Chubb.Api             Minimal-API REST endpoints, OpenAPI + Scalar docs, health checks
  Chubb.Worker          Kafka consumer (example downstream service)
tests/
  Chubb.UnitTests        xUnit + FluentAssertions, domain and validation
  Chubb.IntegrationTests WebApplicationFactory + Testcontainers (Postgres, Kafka)
db/001_init.sql          Schema to run in Supabase SQL editor
```

## REST vs Kafka: what uses which

| Concern | Transport | Why |
|---|---|---|
| Frontend → backend (issue, get, list, cancel policy) | **REST/HTTP** | The user waits for an answer. The call needs an immediate result: success, a validation error (400), a business-rule error (422) or a conflict (409). REST is also simple to consume from a browser, cache, secure and document (OpenAPI). |
| "Something happened" notifications (`PolicyIssued`, `PolicyCancelled`) → notifications, billing, analytics, other APAC systems | **Kafka** | These are fire-and-forget facts with many possible consumers. The API should not know about or wait on them. Kafka gives decoupling, replay, back-pressure and ordering per policy (the message key is the policyId, so each policy's events stay in one partition and arrive in order). |
| Service → service queries that need an answer now | **REST** | Using Kafka for request/reply adds latency and complexity without any benefit. |

Rule of thumb: **commands and queries that need an answer go over REST. Facts that others react to go over Kafka.**

### Reliability: transactional outbox
Writing to the database and then publishing to Kafka are two separate steps. If the second step fails after the first succeeds, the system ends up inconsistent. Instead:
1. `PolicyService` saves the policy **and** an `outbox` row in one Postgres transaction.
2. `OutboxPublisher` (hosted in the API) polls with `FOR UPDATE SKIP LOCKED`, so several instances can run safely, and publishes with an idempotent producer (`acks=all`).
3. Delivery is at-least-once. The `Worker` records each `message-id` in `processed_messages` and commits the offset only after processing. The result is effectively-once handling.

## Other decisions
- **Database: Supabase Postgres.** It is managed, relational (policies are relational data that need transactions) and supports `jsonb` for event payloads. Optimistic concurrency uses Postgres `xmin`.
- **Cache: Redis** (`IDistributedCache`), using cache-aside on `GET /policies/{id}` with a 5-minute TTL. The cache entry is invalidated on cancel. If no Redis connection string is set, an in-memory cache is used instead.
- **API style:** Minimal APIs, versioned routes (`/api/v1`), RFC 7807 ProblemDetails, FluentValidation, OpenAPI with Scalar UI at `/scalar/v1`.
- **Testing:** unit tests for the domain. Integration tests run against **throwaway containers, never Supabase**.
- **Observability:** Serilog request logging and `/health` (which checks the Supabase connection).

## Run it
Prerequisites: .NET 9 SDK and Docker.

```bash
# 1. Create the schema in Supabase: Dashboard > SQL Editor > paste db/001_init.sql > Run
# 2. Set the DB password (from Supabase > Project Settings > Database). Do not commit it.
cd src/Chubb.Api
dotnet user-secrets init
dotnet user-secrets set "ConnectionStrings:Postgres" "Host=db.aacvcpzzhfhfuwefupyu.supabase.co;Port=5432;Database=postgres;Username=postgres;Password=<PASSWORD>;SSL Mode=Require;Trust Server Certificate=true"
cd ../..
# (do the same for src/Chubb.Worker, or export ConnectionStrings__Postgres as an env var — see .env.example)

# 3. Local Kafka + Redis
docker compose up -d          # Kafka UI at http://localhost:8080

# 4. Run
dotnet run --project src/Chubb.Api --urls http://localhost:5080    # docs: http://localhost:5080/scalar/v1
dotnet run --project src/Chubb.Worker

# 5. Test
dotnet test
```

> If your network blocks IPv6 (Supabase's direct host is IPv6-only on some plans), use the **Session pooler** string from Supabase > Connect instead: `Host=aws-0-<region>.pooler.supabase.com;Port=5432;Username=postgres.aacvcpzzhfhfuwefupyu;...`

## Endpoints
| Method | Route | Notes |
|---|---|---|
| POST | `/api/v1/policies` | Issue a policy → 201, and emits `PolicyIssued` |
| GET | `/api/v1/policies/{id}` | Cached |
| GET | `/api/v1/policies?country=MY&page=1&pageSize=20` | Paged |
| POST | `/api/v1/policies/{id}/cancel` | Emits `PolicyCancelled` |
| GET | `/health` | Liveness and DB check |

Kafka topic: `chubb.policy.events.v1` (headers: `message-id`, `event-type`; key: policyId).

## Next steps
Add JWT auth (Supabase Auth or Entra ID), a dead-letter topic for poison messages, a schema registry (Avro/Protobuf) for event contracts, OpenTelemetry tracing across HTTP and Kafka, and rate limiting.
