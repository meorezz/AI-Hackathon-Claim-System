-- Run once in Supabase: Dashboard > SQL Editor (project aacvcpzzhfhfuwefupyu).
-- Alternatively: dotnet ef migrations add Initial -p src/Chubb.Infrastructure -s src/Chubb.Api && dotnet ef database update ...
create schema if not exists chubb;

create table if not exists chubb.policies (
  "Id"           uuid primary key,
  "PolicyNumber" varchar(40)  not null unique,
  "HolderName"   varchar(200) not null,
  "ProductCode"  varchar(20)  not null,
  "Country"      varchar(2)   not null,
  "Premium"      numeric(18,2) not null,
  "Currency"     varchar(3)   not null,
  "Status"       varchar(20)  not null,
  "StartDate"    date not null,
  "EndDate"      date not null,
  "CreatedAt"    timestamptz not null
);
create index if not exists ix_policies_country on chubb.policies ("Country");

create table if not exists chubb.outbox (
  "Id"          uuid primary key,
  "Topic"       text not null,
  "Key"         text not null,
  "Type"        text not null,
  "Payload"     jsonb not null,
  "OccurredAt"  timestamptz not null,
  "PublishedAt" timestamptz null,
  "Attempts"    int not null default 0,
  "LastError"   text null
);
create index if not exists ix_outbox_unpublished on chubb.outbox ("OccurredAt") where "PublishedAt" is null;

create table if not exists chubb.processed_messages (
  "MessageId"   uuid not null,
  "Consumer"    text not null,
  "ProcessedAt" timestamptz not null,
  primary key ("MessageId", "Consumer")
);

-- Backend connects as the postgres role; keep these tables away from the public anon API.
alter table chubb.policies enable row level security;
alter table chubb.outbox enable row level security;
alter table chubb.processed_messages enable row level security;
