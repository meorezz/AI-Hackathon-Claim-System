# APAC Claims: Angular frontend

One Angular 21 app (standalone components, signals, lazy routes) serves both audiences against the .NET backend in `../chubb-backend`.

| Audience | Screens |
|---|---|
| **Claimant** | Sign in / register · My claims · Report an incident · Claim detail (progress tracker, answer information requests, decision and payment) |
| **Claims officer** | My workload (SLA breaches, due in 24h, ready for decision, waiting on claimant) · Intake queue (pick up) · Claim review (request info, assess, approve, reject, record payment) · Team |
| **Claims manager** | Everything an officer has, plus team load by market, 30-day performance and **liability exposure** (by market × line, with ageing) |

## How it connects to the backend

```
Angular (4200) ──/api/v1/analytics──▶ Analytics Service (5090)
               └─/api/*────────────▶ Claims API (5080)
```

- **Proxy, not CORS.** `ng serve` uses `proxy.conf.json`, so the app calls relative `/api/...` URLs. In production, one gateway or ingress routes the same paths, so no URLs change between environments (`src/environments/`).
- **The backend owns the contract.** The types in `src/app/core/api/models.ts` mirror the backend DTOs. Regenerate them from the OpenAPI spec once the API is running:
  `npx openapi-typescript http://localhost:5080/openapi/v1.json -o src/app/core/api/schema.d.ts`
- **Auth.** `AuthService` stores the JWT from `/api/v1/auth/login` in sessionStorage. `authInterceptor` adds the `Bearer` header and signs the user out on a 401. Route guards (`core/auth/auth.guards.ts`) only shape the UI; the API enforces the same rules on the server.
- **Errors.** Every backend error is an RFC 7807 ProblemDetails. `core/api/api-error.ts` turns it into one message (field validation, 403 authority limit, 409 concurrent edit, 422 business rule).
- **Async claims.** The claim page re-fetches every 30 s (`environment.claimRefreshMs`), so a decision made by the other party appears without a manual refresh. On a 409 it reloads the latest version. Claimants are also told about each step by email/SMS through the Notification Service.
- **Role-shaped data.** The server hides staff-only fields (reserve, assessment notes, SLA) from claimants. The UI also uses claimant-friendly status wording (`shared/labels.ts`).

## Structure

```
src/app/
  core/api/        models.ts (contract), claims-api.service.ts (ClaimsApi, WorkloadApi, AnalyticsApi), api-error.ts
  core/auth/       auth.service.ts, auth.interceptor.ts, auth.guards.ts
  layout/shell.ts  top bar with role-based navigation
  shared/          status badge, alert, labels
  features/
    auth/          login, register
    claimant/      my-claims, new-claim
    claims/        claim-detail (shared: claimant view + staff actions)
    staff/         workload, queue, team, claim-table
    manager/       exposure
```

## Run

```bash
# Backend first (see ../chubb-backend/README.md): Claims API on :5080, Analytics on :5090, Kafka via docker compose
npm install
npm start            # http://localhost:4200
npm test             # Vitest
npm run build
```

Demo accounts (seeded by the backend in Development), password `Passw0rd!`:
- `claimant@example.com`
- `officer1.my@insurer.test`
- `manager.my@insurer.test` (one officer pair and one manager per market: sg, my, th, id, hk, ph)

The login page has one-click fill buttons for these.

**Try the full flow:**
1. As the claimant: report an incident in MY.
2. As the officer: open Queue → Pick up → Assess → Approve → Record payment.
3. As the claimant: open the claim again and watch it move to Paid.
4. As the manager: open Exposure and Team.

## Not built yet
Document and photo upload on claims and information responses, manager reassignment UI (the API supports it), i18n for local languages, and push updates (SSE/SignalR) instead of polling.
