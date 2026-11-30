using ClaimsPlatform.Contracts;
using ClaimsPlatform.Messaging;
using Microsoft.EntityFrameworkCore;

namespace ClaimsPlatform.AnalyticsService;

/// <summary>
/// Upserts the claim snapshot carried by each event. This is idempotent by design: replaying an event
/// produces the same row, and an older event never overwrites a newer one (LastEventAt guard).
/// So the read model can be rebuilt at any time by resetting the consumer group offset.
/// </summary>
public sealed class ClaimFactProjector(IConfiguration config, IServiceScopeFactory scopes, ILogger<ClaimFactProjector> log)
    : ClaimEventConsumer(config, log)
{
    protected override string GroupId => "analytics-service";

    protected override async Task HandleAsync(ClaimEvent e, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();

        var fact = await db.Claims.FirstOrDefaultAsync(x => x.ClaimId == e.ClaimId, ct);
        if (fact is null)
        {
            fact = new ClaimFact { ClaimId = e.ClaimId };
            db.Claims.Add(fact);
        }
        else if (e.OccurredAt < fact.LastEventAt || e.EventId == fact.LastEventId)
        {
            return;   // stale or duplicate
        }

        fact.ClaimNumber = e.ClaimNumber;
        fact.Market = e.Market;
        fact.ClaimType = e.ClaimType;
        fact.Currency = e.Currency;
        fact.Status = e.Status;
        fact.Priority = e.Priority;
        fact.AssignedOfficerId = e.AssignedOfficerId;
        fact.ReserveAmount = e.ReserveAmount;
        fact.ApprovedAmount = e.ApprovedAmount;
        fact.SettledAmount = e.SettledAmount;
        fact.SubmittedAt = e.SubmittedAt;
        fact.AssignedAt = e.AssignedAt;
        fact.DecidedAt = e.DecidedAt;
        fact.SettledAt = e.SettledAt;
        fact.SlaDueAt = e.SlaDueAt;
        fact.LastEventAt = e.OccurredAt;
        fact.LastEventId = e.EventId;

        await db.SaveChangesAsync(ct);
    }
}
