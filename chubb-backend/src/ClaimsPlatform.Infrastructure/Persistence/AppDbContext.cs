using System.Text.Json;
using ClaimsPlatform.Application;
using ClaimsPlatform.Contracts;
using ClaimsPlatform.Domain;
using Microsoft.EntityFrameworkCore;

namespace ClaimsPlatform.Infrastructure.Persistence;

public sealed class OutboxMessage
{
    public Guid Id { get; set; }
    public string Topic { get; set; } = default!;
    public string Key { get; set; } = default!;
    public string Type { get; set; } = default!;
    public string Payload { get; set; } = default!;
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

/// <summary>Core Claims service store. Schema "claims". Other services own their own schemas.</summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IUnitOfWork
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public DbSet<User> Users => Set<User>();
    public DbSet<Claim> Claims => Set<Claim>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema("claims");

        b.Entity<User>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.FullName).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(40);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Market).HasConversion<string>().HasMaxLength(2);
            e.Property(x => x.ApprovalLimit).HasPrecision(18, 2);
            e.Ignore(x => x.IsStaff);
        });

        b.Entity<Claim>(e =>
        {
            e.ToTable("claims");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => x.ClaimNumber).IsUnique();
            e.HasIndex(x => new { x.Market, x.Status });            // queues and team views
            e.HasIndex(x => new { x.AssignedOfficerId, x.Status });  // "my workload"
            e.HasIndex(x => x.ClaimantId);
            e.Property(x => x.ClaimNumber).HasMaxLength(40);
            e.Property(x => x.PolicyNumber).HasMaxLength(40);
            e.Property(x => x.IncidentLocation).HasMaxLength(300);
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Market).HasConversion<string>().HasMaxLength(2);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(10);
            foreach (var p in new[] { nameof(Claim.EstimatedLoss), nameof(Claim.ReserveAmount), nameof(Claim.ApprovedAmount), nameof(Claim.SettledAmount) })
                e.Property(p).HasPrecision(18, 2);
            e.Property(x => x.Version).IsRowVersion();             // xmin
            e.Ignore(x => x.DomainEvents);
            e.Ignore(x => x.IsOpen);

            e.HasOne<User>().WithMany().HasForeignKey(x => x.ClaimantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AssignedOfficerId).OnDelete(DeleteBehavior.Restrict);

            e.HasMany(x => x.InformationRequests).WithOne().HasForeignKey(r => r.ClaimId);
            e.Navigation(x => x.InformationRequests).UsePropertyAccessMode(PropertyAccessMode.Field);
            e.HasMany(x => x.Timeline).WithOne().HasForeignKey(t => t.ClaimId);
            e.Navigation(x => x.Timeline).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        b.Entity<InformationRequest>(e =>
        {
            e.ToTable("information_requests");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Question).HasMaxLength(2000);
            e.Property(x => x.Response).HasMaxLength(4000);
            e.Ignore(x => x.IsOpen);
        });

        b.Entity<TimelineEntry>(e =>
        {
            e.ToTable("claim_timeline");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.EventType).HasMaxLength(50);
            e.HasIndex(x => new { x.ClaimId, x.OccurredAt });
        });

        b.Entity<OutboxMessage>(e =>
        {
            e.ToTable("outbox");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasIndex(x => x.OccurredAt).HasFilter("\"PublishedAt\" IS NULL");
        });
    }

    /// <summary>
    /// Transactional outbox: claim state, timeline and integration events are committed atomically.
    /// The event is never lost (unlike publishing after commit) and never sent for a rolled-back change
    /// (unlike publishing before commit).
    /// </summary>
    async Task IUnitOfWork.SaveChangesAsync(CancellationToken ct)
    {
        var changed = ChangeTracker.Entries<Claim>().Select(e => e.Entity).Where(c => c.DomainEvents.Count > 0).ToList();
        foreach (var claim in changed)
        {
            var claimant = Users.Local.FirstOrDefault(u => u.Id == claim.ClaimantId)
                           ?? await Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == claim.ClaimantId, ct);
            foreach (var d in claim.DomainEvents)
            {
                var evt = new ClaimEvent
                {
                    EventId = d.EventId, EventType = d.EventType, OccurredAt = d.OccurredAt, ActorId = d.ActorId,
                    Note = d.Note, Amount = d.Amount,
                    ClaimId = claim.Id, ClaimNumber = claim.ClaimNumber, ClaimType = claim.Type.ToString(),
                    Market = claim.Market.ToString(), Currency = claim.Currency, Status = claim.Status.ToString(),
                    Priority = claim.Priority.ToString(), ClaimantId = claim.ClaimantId,
                    AssignedOfficerId = claim.AssignedOfficerId, ReserveAmount = claim.ReserveAmount,
                    ApprovedAmount = claim.ApprovedAmount, SettledAmount = claim.SettledAmount,
                    SubmittedAt = claim.SubmittedAt, AssignedAt = claim.AssignedAt, DecidedAt = claim.DecidedAt,
                    SettledAt = claim.SettledAt, SlaDueAt = claim.SlaDueAt,
                    ClaimantEmail = claimant?.Email, ClaimantPhone = claimant?.Phone
                };
                Outbox.Add(new OutboxMessage
                {
                    Id = d.EventId, Topic = Topics.ClaimEvents, Key = claim.Id.ToString(), Type = d.EventType,
                    Payload = JsonSerializer.Serialize(evt, Json), OccurredAt = d.OccurredAt
                });
            }
            claim.ClearEvents();
        }
        await base.SaveChangesAsync(ct);
    }
}
