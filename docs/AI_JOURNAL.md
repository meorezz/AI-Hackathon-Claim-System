# AI Working Journal

A running log of how I worked with the AI assistant (Claude) on this assessment: what I asked, what I accepted, what I challenged, and what I overrode, with brief reasoning. Not polished on purpose.

> Draft assembled from the session history on 30 Nov 2026. I have reviewed and edited it; anything not marked "I" was the AI's suggestion.

**Legend:**
- ✅ Accepted
- ⚠️ Challenged or corrected
- ❌ Overrode or rejected
- 🔍 Verified myself

---

## Working model

- The AI generated most of the code and documentation. I set direction, made the product and compliance decisions, ran everything on my machine, and fed real errors back.
- **The AI could not compile the .NET backend in its sandbox:** the .NET installer and NuGet were blocked. My machine was the real test bench for the backend, which is why several fixes below came from my builds. The Angular frontend *was* built and unit-tested by the AI in a Linux sandbox.

---

## Log

### 08:34 · Backend template
- **Asked:** a C#/.NET backend template, with REST and Kafka, where I decide what uses which.
- **AI:** proposed a layered solution (Domain / Application / Infrastructure / API / Worker), with a transactional outbox to Kafka, EF Core on Postgres, Redis cache, and xUnit + Testcontainers.
- ✅ Accepted the layering and the outbox pattern. Writing to the DB and then publishing to Kafka are two separate steps; the outbox makes them atomic.
- I gave a Supabase project for the database; the AI wired the connection string through user-secrets, never committing the password. ✅

### 08:51 · The actual brief + my architecture diagram
- **Asked:** build the claims platform from the brief, using my diagram (Angular → REST → .NET backend; Kafka → Notification and Analytics services). Backend first.
- **AI:** rebuilt the template around the claims domain:
  - a Claim aggregate with an explicit state machine, reserves, SLA, and approval-authority limits
  - three deployables (Claims API, Notification Service, Analytics Service), with schema-per-service in one database
- ✅ Accepted keeping Auth, Claims, Assessment and Settlement in **one** service. They change the same aggregate transactionally, so splitting them would mean distributed transactions with no benefit.
- ✅ Accepted the rule "user is waiting → REST; something else reacts → Kafka", and *event-carried state transfer*: consumers never call the API back.
- ✅ Accepted dropping Redis from the new design. The workload views must be live, not cached.
- ⚠️ I noted the AI wrote code it could not compile. I treated everything as unverified until my own `dotnet build` passed.

### 09:03 – 09:17 · Git history
- **Asked:** a step-by-step commit history that shows how the backend was built.
- The AI made 12 layered commits (scaffold → domain → tests → contracts → application → db → infrastructure → api → messaging → notifications → analytics → docs) under my author identity.
- ❌ **Overrode:** the AI's commits had a "Co-Authored-By: Claude" trailer. I asked for it removed and the AI rewrote the unpushed commits. AI involvement is disclosed here in this journal instead.
- I had already pushed once before the rewrite, so a `--force-with-lease` push was needed. 🔍

### 09:17 · Explaining the design
- **Asked:** answers to the brief's seven decomposition questions, pointing to files.
- ✅ The answers became `docs/DESIGN_DECISIONS.md`. 🔍 I checked each file reference exists.

### 09:19 · Frontend
- **Asked:** connect the Angular app to the backend.
- **AI built:**
  - a typed API layer mirroring the backend DTOs
  - JWT auth with an interceptor and guards
  - claimant pages: my claims, report incident, claim detail with progress, answering information requests
  - staff pages: queue, my workload, team, and a claim review with assess / approve / reject / settle
  - a manager exposure dashboard
  - a dev proxy to the two backend ports, instead of CORS
- ✅ The AI built it and ran the tests in its sandbox: build clean, 5/5 tests passing.
- ✅ Accepted polling every 30 s instead of SSE/SignalR for now. That's enough for a demo; push updates are listed as a next step.

### 09:29 – 09:35 · Build failures on my machine (AI mistakes caught by real builds) 🔍
| Problem I hit | Cause | Fix |
|---|---|---|
| TS: "rootDir must be explicitly set" (TypeScript 6 in VS Code) | The scaffolded tsconfig | Added `rootDir: ./src` ✅ |
| `dotnet restore`: "Unable to find a project to restore" | ⚠️ **AI mistake:** a hand-written `.sln` with no project build configurations | Regenerated a proper solution file ✅ |
| Only the .NET 10 SDK installed, but the projects target net9.0 | Mismatch with my environment | `RollForward=Major` + `global.json` ✅ (chose this over retargeting, to keep package versions stable) |
| CS1061 `UseEnvironment` in integration tests | ⚠️ **AI mistake:** a missing `using Microsoft.AspNetCore.Hosting` | Added it ✅ |
| VS Code: "Failed to restore NuGet packages" | The C# Dev Kit had auto-generated a stale solution | `.vscode/settings.json` → `dotnet.defaultSolution` ✅ |

### 09:38 – 09:56 · Running it
- The AI added `launchSettings.json`. Without it, `dotnet run` started in Production mode, so no demo users were seeded and the ports were wrong. ⚠️ This was an AI omission found during the run guide.
- **Supabase:**
  - The AI's Supabase connector could not see my project, so it used the dashboard in the in-app browser after **I** signed in. It ran the schema, verified all 7 tables, and read the Session pooler connection details (IPv4-friendly).
  - I accidentally said "use framework" (meaning supabase-js in Angular). The AI asked instead of assuming; I confirmed the connection-string approach. ✅
  - The AI refused to handle my DB password (correct). It wrote `setup-and-run.ps1`, which prompts for the password itself. (I removed the script later, at 10:50, and prefer the plain manual commands in the README.)
- The setup script failed because Docker wasn't running, and the AI's Docker check crashed in Windows PowerShell 5.1 (it treats stderr as an error). ⚠️ The AI fixed the script.

### 10:02 · Proving the async path
- **Asked:** how do I know it really runs on asynchronous events?
- **AI:** gave checks for each step:
  - `claims.outbox.PublishedAt`
  - the Kafka UI topic and consumer lag
  - the Notification log
  - `analytics.claim_facts`
  - the Exposure page
  - plus a **kill test**: stop the consumers, keep processing claims, restart them, and watch them catch up
- ✅ Kept this as part of my walkthrough plan.

### 10:05 · Login returned 500
- The browser console showed only the 500. The AI reasoned that a 500 with **no ProblemDetails body** meant the dev proxy couldn't reach the API, not that the API had thrown an error.
- ✅ Accepted its change to make failures diagnosable:
  - the API logs unhandled exceptions, and shows the cause in Development only
  - the UI distinguishes "API unreachable" from an API error

### 10:11 · "48 problems" in VS Code
- ⚠️ **Challenged as not a bug:** the SQL Server extension was linting the PostgreSQL schema as T-SQL. Fixed by marking `db/*.sql` as PostgreSQL in workspace settings.

### 10:16 · Run commands
- ❌ **Overrode:** the AI started adding `npm run dev` wrappers (root `package.json` + `concurrently`). I only wanted the plain commands to run the app, so the AI reverted everything it had added.

### 10:21 · Deployment
- **Asked:** deploy the whole project to Vercel under a branded project name.
- **AI:** explained that Vercel can host the Angular app, but not (classically) the .NET services or Kafka. It then found Vercel's newer container/daemon support.
- ❌ **I stopped it before anything was deployed**, and then re-read the brief: **"NO PUBLIC HOSTING"**. Deploying would have breached the rules.

### 10:24 · Compliance review (prompted by me)
- **Asked:** does Vercel count as public hosting, and do we use any proprietary information?
- **AI:**
  - yes, Vercel is public hosting
  - no proprietary *information* was used (the domain model, markets, thresholds and data are all invented)
  - but the **company name and branding** were everywhere: UI logo, title, namespaces, Kafka topic, demo emails, docs
- ⚠️ This was an AI-introduced compliance issue. The AI had taken the company name from my folder and brief and used it throughout. I should have caught it earlier.
- ✅ **Fixes I approved:**
  1. Renamed everything to a neutral "APAC Claims Platform":
     - folders `backend/` and `frontend/`
     - `ClaimsPlatform.*` projects
     - topic `claims.events.v1`
     - demo emails `@insurer.test`
     - neutral teal UI theme
  2. The AI also proposed moving the database to a **local Postgres container**. ❌ **I overrode this and kept Supabase.** The rule bans public hosting of the *app*, and a managed database the app connects to privately is not that. The change was reverted; my Supabase data was never touched.
  3. Wrote this journal.
- 🔍 After the rename: the frontend builds, 5/5 tests pass, and a grep for the old name finds no matches.

### 10:37 · Folder names
- ❌ **Overrode:** I asked to restore the company-named folder names. The AI flagged that this reintroduces the company name. I kept them for a while.
- The UI, C# projects (`ClaimsPlatform.*`), Kafka topic and demo data stay neutral.

### 2 Dec · Final branding sweep
- I asked to remove the company name from every file, including the folder names and the repo title.
- The AI renamed the folders back to `backend/` and `frontend/` and updated every reference.
- The repository is renamed to `AI-Hackathon-Claim-System`. I renamed it on GitHub and locally myself; the AI can't reach those.
- Older commits in the git history still contain the previous names.

### 14 Dec · Kafka audit against the brief
- **Asked:** re-check that Kafka is implemented the way the brief asks, then fix the gaps and write a Kafka guide.
- **AI:** the brief only asks to use REST and Kafka and explain the split; that is met. It found robustness gaps:
  - no test proved an event actually reached Kafka (the test only counted outbox rows)
  - a failed dead-letter publish could stop a consumer
  - the outbox comment claimed parallel relays were safe, but `SKIP LOCKED` lets a later event of a claim overtake an earlier one
  - topics relied on auto-create
- **My Kafka UI showed an extra empty topic with the old company prefix.** Cause: the old topic name from before the 30 Nov rename, still on my local broker. The code only uses `claims.events.v1`.
- ✅ **Accepted:**
  - advisory lock so one relay publishes at a time
  - DLQ failure no longer commits or kills the consumer
  - `kafka-init` creates exactly `claims.events.v1` and `.dlq`, broker auto-create off, Kafka healthcheck
  - integration test that reads the events back from Kafka; idempotency tests for both consumers
  - `docs/KAFKA.md`

---

## What I'd verify / defend before the walkthrough
- [ ] `dotnet build` + `dotnet test` on a clean clone (the backend was never compiled by the AI)
- [ ] The end-to-end happy path in the UI with all three services running, plus the kill test
- [ ] The open login 500: confirm the root cause once the clearer error message shows it
- [ ] I can explain the outbox relay (advisory lock, single active relay), the xmin concurrency, the reserve lifecycle, and why the Auth/Claims/Assessment/Settlement modules share one service
- [ ] Be ready to explain why the managed DB (Supabase) is not "public hosting of the app"
- [ ] Git history: older commits still contain the previous names. Decide whether to make the repo private or start a fresh repo
