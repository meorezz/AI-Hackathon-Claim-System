using System.Text.Json;
using Chubb.Application;
using Chubb.Domain;
using Microsoft.EntityFrameworkCore;

namespace Chubb.Infrastructure.Persistence;

public sealed class OutboxMessage
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Topic { get; set; } = default!;
    public string Key { get; set; } = default!;
    public string Type { get; set; } = default!;
    public string Payload { get; set; } = default!;
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

public sealed class ProcessedMessage   // consumer-side idempotency
{
    public Guid MessageId { get; set; }
    public string Consumer { get; set; } = default!;
    public DateTimeOffset ProcessedAt { get; set; }
}

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IUnitOfWork
{
    public DbSet<Policy> Policies => Set<Policy>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema("chubb");

        b.Entity<Policy>(e =>
        {
            e.ToTable("policies");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.PolicyNumber).IsUnique();
            e.HasIndex(x => x.Country);
            e.Property(x => x.PolicyNumber).HasMaxLength(40);
            e.Property(x => x.HolderName).HasMaxLength(200);
            e.Property(x => x.ProductCode).HasMaxLength(20);
            e.Property(x => x.Country).HasMaxLength(2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Premium).HasPrecision(18, 2);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Version).IsRowVersion();          // maps to Postgres xmin
            e.Ignore(x => x.DomainEvents);
        });

        b.Entity<OutboxMessage>(e =>
        {
            e.ToTable("outbox");
            e.HasKey(x => x.Id);
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasIndex(x => x.PublishedAt).HasFilter("\"PublishedAt\" IS NULL");
        });

        b.Entity<ProcessedMessage>(e =>
        {
            e.ToTable("processed_messages");
            e.HasKey(x => new { x.MessageId, x.Consumer });
        });
    }

    async Task IUnitOfWork.SaveChangesAsync(CancellationToken ct)
    {
        // Transactional outbox: convert domain events into outbox rows in the SAME transaction.
        var aggregates = ChangeTracker.Entries<Policy>().Select(e => e.Entity).Where(p => p.DomainEvents.Count > 0).ToList();
        foreach (var agg in aggregates)
        {
            foreach (var evt in agg.DomainEvents)
            {
                Outbox.Add(new OutboxMessage
                {
                    Topic = Topics.PolicyEvents,
                    Key = evt.AggregateId.ToString(),        // same key => same partition => ordered per policy
                    Type = evt.GetType().Name,
                    Payload = JsonSerializer.Serialize(evt, evt.GetType()),
                    OccurredAt = evt.OccurredAt
                });
            }
            agg.ClearEvents();
        }
        await base.SaveChangesAsync(ct);
    }
}

public static class Topics
{
    public const string PolicyEvents = "chubb.policy.events.v1";
}
