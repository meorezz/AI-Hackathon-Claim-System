using ClaimsPlatform.Domain;

namespace ClaimsPlatform.Application;

/// <summary>
/// Operational workload views, read straight from the transactional store so they are always current.
/// "What should I work on next" must never be stale. Historical, cross-market reporting (exposure trends,
/// performance) lives in the Analytics service, which is eventually consistent.
/// </summary>
public sealed class WorkloadService(IClaimRepository claims, IUserRepository users, ICurrentUser me, TimeProvider clock)
{
    public async Task<MyWorkloadDto> MineAsync(CancellationToken ct)
    {
        if (!me.IsStaff) throw new ForbiddenException("Staff only.");
        var now = clock.GetUtcNow();
        var open = await claims.OpenForOfficerAsync(me.Id, ct);
        var summaries = open.Select(c => ClaimSummaryDto.From(c, now))
            .OrderByDescending(s => s.SlaBreached).ThenByDescending(s => s.Priority).ThenBy(s => s.SlaDueAt).ToList();

        return new MyWorkloadDto(
            OpenClaims: open.Count,
            ByStatus: open.GroupBy(c => c.Status).ToDictionary(g => g.Key, g => g.Count()),
            SlaBreached: summaries.Count(s => s.SlaBreached),
            DueWithin24h: summaries.Count(s => !s.SlaBreached && s.SlaDueAt <= now.AddHours(24) && s.Status != ClaimStatus.AwaitingInformation),
            AwaitingClaimant: open.Count(c => c.Status == ClaimStatus.AwaitingInformation),
            ReadyForDecision: open.Count(c => c.Status == ClaimStatus.Assessed),
            Claims: summaries);
    }

    public async Task<TeamWorkloadDto> TeamAsync(Market? market, CancellationToken ct)
    {
        if (!me.IsStaff) throw new ForbiddenException("Staff only.");
        var m = (me.IsManager ? market : null) ?? me.Market ?? throw new DomainException("Market required.");
        if (!me.IsManager && m != me.Market) throw new ForbiddenException("Not your market.");

        var now = clock.GetUtcNow();
        var open = await claims.OpenForMarketAsync(m, ct);
        var unassigned = open.Where(c => c.AssignedOfficerId is null).ToList();
        var byOfficer = open.Where(c => c.AssignedOfficerId is not null).GroupBy(c => c.AssignedOfficerId!.Value).ToList();
        var names = (await users.GetByIdsAsync(byOfficer.Select(g => g.Key), ct)).ToDictionary(u => u.Id, u => u.FullName);

        var officers = byOfficer.Select(g => new OfficerLoadDto(
                g.Key, names.GetValueOrDefault(g.Key, "Unknown"), g.Count(),
                g.Count(c => ClaimSummaryDto.From(c, now).SlaBreached),
                g.Count(c => c.Priority == Priority.High),
                g.GroupBy(c => c.Currency).ToDictionary(x => x.Key, x => x.Sum(c => c.ReserveAmount))))
            .OrderByDescending(o => o.OpenClaims).ToList();

        return new TeamWorkloadDto(m, unassigned.Count, unassigned.Count(c => c.Priority == Priority.High),
            unassigned.MinBy(c => c.SubmittedAt)?.SubmittedAt, officers);
    }
}
