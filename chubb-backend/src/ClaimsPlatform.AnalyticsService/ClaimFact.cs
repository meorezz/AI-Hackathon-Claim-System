using Microsoft.EntityFrameworkCore;

namespace ClaimsPlatform.AnalyticsService;

/// <summary>
/// Denormalised read model: one row per claim, kept current from Kafka events.
/// Schema "analytics" is owned only by this service; the Claims API never reads it.
/// </summary>
public sealed class ClaimFact
{
    public Guid ClaimId { get; set; }
    public string ClaimNumber { get; set; } = default!;
    public string Market { get; set; } = default!;
    public string ClaimType { get; set; } = default!;
    public string Currency { get; set; } = default!;
    public string Status { get; set; } = default!;
    public string Priority { get; set; } = default!;
    public Guid? AssignedOfficerId { get; set; }
    public decimal ReserveAmount { get; set; }
    public decimal? ApprovedAmount { get; set; }
    public decimal? SettledAmount { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public DateTimeOffset? AssignedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public DateTimeOffset? SettledAt { get; set; }
    public DateTimeOffset SlaDueAt { get; set; }
    public DateTimeOffset LastEventAt { get; set; }
    public Guid LastEventId { get; set; }

    public static readonly string[] ClosedStatuses = ["Rejected", "Settled"];
}

public sealed class AnalyticsDbContext(DbContextOptions<AnalyticsDbContext> o) : DbContext(o)
{
    public DbSet<ClaimFact> Claims => Set<ClaimFact>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema("analytics");
        b.Entity<ClaimFact>(e =>
        {
            e.ToTable("claim_facts");
            e.HasKey(x => x.ClaimId);
            e.Property(x => x.ClaimId).ValueGeneratedNever();
            e.HasIndex(x => new { x.Market, x.Status });
            e.HasIndex(x => new { x.AssignedOfficerId, x.DecidedAt });
            e.Property(x => x.ReserveAmount).HasPrecision(18, 2);
            e.Property(x => x.ApprovedAmount).HasPrecision(18, 2);
            e.Property(x => x.SettledAmount).HasPrecision(18, 2);
        });
    }
}
