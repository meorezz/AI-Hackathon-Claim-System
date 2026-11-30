-- Dialect: PostgreSQL. Not T-SQL: SQL Server linters will report false errors.
-- APAC Claims Platform schema. Applied automatically by docker-compose (postgres service) on first start;
-- for a hosted Postgres (e.g. Supabase) run it once in that database's SQL editor.
-- One Postgres database, one schema per service. Each service only touches its own schema.
--   claims         → Claims API (system of record + outbox)
--   notifications  → Notification Service
--   analytics      → Analytics Service (read model, rebuildable from Kafka)

create schema if not exists claims;
create schema if not exists notifications;
create schema if not exists analytics;

-- ================= claims =================
create table if not exists claims.users (
  "Id" uuid primary key,
  "Email" varchar(256) not null unique,
  "FullName" varchar(200) not null,
  "Phone" varchar(40),
  "Role" varchar(20) not null check ("Role" in ('Claimant','ClaimsOfficer','ClaimsManager')),
  "Market" varchar(2),
  "ApprovalLimit" numeric(18,2),
  "PasswordHash" text not null,
  "CreatedAt" timestamptz not null
);

create table if not exists claims.claims (
  "Id" uuid primary key,
  "ClaimNumber" varchar(40) not null unique,
  "ClaimantId" uuid not null references claims.users("Id"),
  "Type" varchar(20) not null,
  "Market" varchar(2) not null,
  "Currency" varchar(3) not null,
  "PolicyNumber" varchar(40) not null,
  "IncidentDate" date not null,
  "IncidentLocation" varchar(300) not null,
  "Description" varchar(4000) not null,
  "EstimatedLoss" numeric(18,2) not null,
  "Status" varchar(30) not null,
  "Priority" varchar(10) not null,
  "AssignedOfficerId" uuid references claims.users("Id"),
  "ReserveAmount" numeric(18,2) not null,
  "ApprovedAmount" numeric(18,2),
  "SettledAmount" numeric(18,2),
  "AssessmentNotes" text,
  "DecisionReason" text,
  "PaymentReference" text,
  "SubmittedAt" timestamptz not null,
  "AssignedAt" timestamptz,
  "DecidedAt" timestamptz,
  "SettledAt" timestamptz,
  "SlaDueAt" timestamptz not null,
  "UpdatedAt" timestamptz not null
  -- concurrency token = Postgres system column xmin (no column needed)
);
create index if not exists ix_claims_market_status on claims.claims ("Market","Status");
create index if not exists ix_claims_officer_status on claims.claims ("AssignedOfficerId","Status");
create index if not exists ix_claims_claimant on claims.claims ("ClaimantId");

create table if not exists claims.information_requests (
  "Id" uuid primary key,
  "ClaimId" uuid not null references claims.claims("Id") on delete cascade,
  "RequestedBy" uuid not null,
  "Question" varchar(2000) not null,
  "RequestedAt" timestamptz not null,
  "Response" varchar(4000),
  "RespondedAt" timestamptz
);
create index if not exists ix_info_claim on claims.information_requests ("ClaimId");

create table if not exists claims.claim_timeline (
  "Id" uuid primary key,
  "ClaimId" uuid not null references claims.claims("Id") on delete cascade,
  "EventType" varchar(50) not null,
  "ActorId" uuid not null,
  "Note" text,
  "VisibleToClaimant" boolean not null,
  "OccurredAt" timestamptz not null
);
create index if not exists ix_timeline_claim on claims.claim_timeline ("ClaimId","OccurredAt");

create table if not exists claims.outbox (
  "Id" uuid primary key,
  "Topic" text not null,
  "Key" text not null,
  "Type" text not null,
  "Payload" jsonb not null,
  "OccurredAt" timestamptz not null,
  "PublishedAt" timestamptz,
  "Attempts" int not null default 0,
  "LastError" text
);
create index if not exists ix_outbox_pending on claims.outbox ("OccurredAt") where "PublishedAt" is null;

-- ================= notifications =================
create table if not exists notifications.sent_notifications (
  "EventId" uuid primary key,
  "ClaimId" uuid not null,
  "Channel" text not null,
  "Recipient" text not null,
  "Subject" text not null,
  "SentAt" timestamptz not null
);

-- ================= analytics =================
create table if not exists analytics.claim_facts (
  "ClaimId" uuid primary key,
  "ClaimNumber" text not null,
  "Market" text not null,
  "ClaimType" text not null,
  "Currency" text not null,
  "Status" text not null,
  "Priority" text not null,
  "AssignedOfficerId" uuid,
  "ReserveAmount" numeric(18,2) not null,
  "ApprovedAmount" numeric(18,2),
  "SettledAmount" numeric(18,2),
  "SubmittedAt" timestamptz not null,
  "AssignedAt" timestamptz,
  "DecidedAt" timestamptz,
  "SettledAt" timestamptz,
  "SlaDueAt" timestamptz not null,
  "LastEventAt" timestamptz not null,
  "LastEventId" uuid not null
);
create index if not exists ix_facts_market_status on analytics.claim_facts ("Market","Status");
create index if not exists ix_facts_officer_decided on analytics.claim_facts ("AssignedOfficerId","DecidedAt");

-- These schemas are not exposed through Supabase's PostgREST API (only "public" is by default).
-- RLS is enabled as defence in depth; the services connect as the postgres role, which bypasses it.
alter table claims.users enable row level security;
alter table claims.claims enable row level security;
alter table claims.information_requests enable row level security;
alter table claims.claim_timeline enable row level security;
alter table claims.outbox enable row level security;
alter table notifications.sent_notifications enable row level security;
alter table analytics.claim_facts enable row level security;
