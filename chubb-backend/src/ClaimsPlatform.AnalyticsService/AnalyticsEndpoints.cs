using Microsoft.EntityFrameworkCore;

namespace ClaimsPlatform.AnalyticsService;

public sealed record ExposureRow(string Market, string ClaimType, string Currency, int OpenClaims, int HighPriority,
    decimal TotalReserve, decimal ApprovedUnpaid, decimal UnassessedEstimate);

public sealed record ExposureReport(DateTimeOffset AsOf, DateTimeOffset? DataFreshAsOf, IReadOnlyList<ExposureRow> Rows);

public sealed record AgeingBucket(string Market, string Bucket, int Count, decimal Reserve, string Currency);

public sealed record OfficerPerformance(Guid OfficerId, int Decided, int Approved, int Rejected, double ApprovalRate,
    double AvgHoursToDecision, double SlaMetRate, decimal SettledAmount, string? Currency);

public static class AnalyticsEndpoints
{
    public static void MapAnalyticsEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/analytics").WithTags("Analytics").RequireAuthorization("Manager");

        // Outstanding liability: reserves on every open claim, by market, line and currency.
        api.MapGet("/exposure", async (string? market, AnalyticsDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var open = db.Claims.AsNoTracking().Where(c => !ClaimFact.ClosedStatuses.Contains(c.Status));
            if (market is not null) open = open.Where(c => c.Market == market);

            var rows = await open
                .GroupBy(c => new { c.Market, c.ClaimType, c.Currency })
                .Select(g => new ExposureRow(g.Key.Market, g.Key.ClaimType, g.Key.Currency, g.Count(),
                    g.Count(c => c.Priority == "High"),
                    g.Sum(c => c.ReserveAmount),
                    g.Where(c => c.Status == "Approved").Sum(c => c.ReserveAmount),
                    g.Where(c => c.Status == "Submitted" || c.Status == "UnderReview" || c.Status == "AwaitingInformation").Sum(c => c.ReserveAmount)))
                .OrderBy(r => r.Market).ThenBy(r => r.ClaimType)
                .ToListAsync(ct);

            var fresh = await db.Claims.MaxAsync(c => (DateTimeOffset?)c.LastEventAt, ct);
            return new ExposureReport(clock.GetUtcNow(), fresh, rows);
        }).WithSummary("Outstanding liability (reserves) on open claims. Eventually consistent: see DataFreshAsOf");

        // How old is the open book? Old claims carry more reserve risk.
        api.MapGet("/ageing", async (string? market, AnalyticsDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var now = clock.GetUtcNow();
            var q = db.Claims.AsNoTracking().Where(c => !ClaimFact.ClosedStatuses.Contains(c.Status));
            if (market is not null) q = q.Where(c => c.Market == market);
            var open = await q.Select(c => new { c.Market, c.Currency, c.ReserveAmount, c.SubmittedAt }).ToListAsync(ct);

            static string Bucket(TimeSpan age) => age.TotalDays switch
            {
                < 7 => "0-7d", < 30 => "8-30d", < 90 => "31-90d", _ => "90d+"
            };
            return open.GroupBy(c => new { c.Market, c.Currency, B = Bucket(now - c.SubmittedAt) })
                .Select(g => new AgeingBucket(g.Key.Market, g.Key.B, g.Count(), g.Sum(x => x.ReserveAmount), g.Key.Currency))
                .OrderBy(a => a.Market).ThenBy(a => a.Bucket).ToList();
        });

        // Team performance over a rolling window.
        api.MapGet("/performance", async (string? market, int? days, AnalyticsDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var since = clock.GetUtcNow().AddDays(-Math.Clamp(days ?? 30, 1, 365));
            var q = db.Claims.AsNoTracking().Where(c => c.DecidedAt != null && c.DecidedAt >= since && c.AssignedOfficerId != null);
            if (market is not null) q = q.Where(c => c.Market == market);
            var decided = await q.ToListAsync(ct);

            return decided.GroupBy(c => c.AssignedOfficerId!.Value).Select(g =>
            {
                var approved = g.Count(c => c.Status is "Approved" or "Settled");
                var rejected = g.Count(c => c.Status == "Rejected");
                return new OfficerPerformance(g.Key, g.Count(), approved, rejected,
                    Math.Round((double)approved / g.Count(), 3),
                    Math.Round(g.Average(c => (c.DecidedAt!.Value - c.SubmittedAt).TotalHours), 1),
                    Math.Round((double)g.Count(c => c.DecidedAt <= c.SlaDueAt) / g.Count(), 3),
                    g.Sum(c => c.SettledAmount ?? 0),
                    g.Select(c => c.Currency).Distinct().Count() == 1 ? g.First().Currency : null);
            }).OrderByDescending(p => p.Decided).ToList();
        }).WithSummary("Per-officer throughput, approval rate, time to decision and SLA attainment");
    }
}
