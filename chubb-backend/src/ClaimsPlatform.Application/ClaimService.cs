using ClaimsPlatform.Domain;
using Microsoft.Extensions.Options;

namespace ClaimsPlatform.Application;

/// <summary>
/// Claims, Assessment and Settlement use cases. Every command is synchronous and returns the updated
/// claim, so the UI gets an immediate success or failure. Side effects (emails, SMS, dashboards) go out
/// asynchronously through the outbox and Kafka.
/// </summary>
public sealed class ClaimService(
    IClaimRepository claims, IUserRepository users, IUnitOfWork uow, ICurrentUser me,
    IOptions<ClaimsOptions> options, TimeProvider clock)
{
    private DateTimeOffset Now => clock.GetUtcNow();

    // ======== Claimant ========
    public async Task<ClaimDetailDto> SubmitAsync(SubmitClaimRequest r, CancellationToken ct)
    {
        if (me.Role != UserRole.Claimant) throw new ForbiddenException("Only claimants can report incidents.");
        var claim = Claim.Submit(me.Id, r.Type, r.Market, r.PolicyNumber, r.IncidentDate, r.IncidentLocation,
            r.Description, r.EstimatedLoss, options.Value.ThresholdFor(r.Market), Now);
        claims.Add(claim);
        await uow.SaveChangesAsync(ct);
        return ClaimDetailDto.From(claim, forStaff: false);
    }

    public async Task<ClaimDetailDto> ProvideInformationAsync(Guid claimId, Guid requestId, ProvideInformationRequest r, CancellationToken ct)
    {
        var claim = await LoadVisibleAsync(claimId, ct);
        claim.ProvideInformation(me.Id, requestId, r.Response, Now);
        await uow.SaveChangesAsync(ct);
        return ClaimDetailDto.From(claim, me.IsStaff);
    }

    // ======== Shared reads ========
    public async Task<ClaimDetailDto> GetAsync(Guid id, CancellationToken ct) =>
        ClaimDetailDto.From(await LoadVisibleAsync(id, ct), me.IsStaff);

    /// <summary>Claimants see only their claims. Staff see their market (managers can filter further).</summary>
    public async Task<PagedResult<ClaimSummaryDto>> SearchAsync(ClaimStatus? status, Market? market, bool unassignedOnly,
        bool mine, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        ClaimFilter filter = me.Role switch
        {
            UserRole.Claimant => new(null, status, me.Id, null, false, page, pageSize),
            UserRole.ClaimsOfficer => new(me.Market, status, null, mine ? me.Id : null, unassignedOnly, page, pageSize),
            _ => new(market ?? me.Market, status, null, mine ? me.Id : null, unassignedOnly, page, pageSize)
        };
        var (items, total) = await claims.SearchAsync(filter, ct);
        var now = Now;
        return new(items.Select(c => ClaimSummaryDto.From(c, now)).ToList(), page, pageSize, total);
    }

    // ======== Staff: intake ========
    public Task<ClaimDetailDto> AssignAsync(Guid id, AssignClaimRequest r, CancellationToken ct) =>
        StaffActAsync(id, async (claim, actor) =>
        {
            var officerId = r.OfficerId ?? actor.Id;
            if (officerId != actor.Id)
            {
                var officer = await users.GetAsync(officerId, ct) ?? throw new NotFoundException("Officer not found.");
                if (!officer.IsStaff || officer.Market != claim.Market)
                    throw new DomainException("Target officer must be staff in the claim's market.");
            }
            claim.Assign(officerId, actor.Id, actor.Role == UserRole.ClaimsManager, Now);
        }, ct);

    public Task<ClaimDetailDto> RequestInformationAsync(Guid id, RequestInformationRequest r, CancellationToken ct) =>
        StaffActAsync(id, (c, a) => { c.RequestInformation(a.Id, IsMgr(a), r.Question, Now); return Task.CompletedTask; }, ct);

    // ======== Staff: assessment ========
    public Task<ClaimDetailDto> AssessAsync(Guid id, AssessClaimRequest r, CancellationToken ct) =>
        StaffActAsync(id, (c, a) => { c.Assess(a.Id, IsMgr(a), r.ReserveAmount, r.Notes, Now); return Task.CompletedTask; }, ct);

    public Task<ClaimDetailDto> ApproveAsync(Guid id, ApproveClaimRequest r, CancellationToken ct) =>
        StaffActAsync(id, (c, a) => { c.Approve(a.Id, IsMgr(a), a.ApprovalLimit, r.Amount, Now); return Task.CompletedTask; }, ct);

    public Task<ClaimDetailDto> RejectAsync(Guid id, RejectClaimRequest r, CancellationToken ct) =>
        StaffActAsync(id, (c, a) => { c.Reject(a.Id, IsMgr(a), r.Reason, Now); return Task.CompletedTask; }, ct);

    // ======== Staff: settlement ========
    public Task<ClaimDetailDto> SettleAsync(Guid id, SettleClaimRequest r, CancellationToken ct) =>
        StaffActAsync(id, (c, a) => { c.Settle(a.Id, IsMgr(a), r.PaymentReference, Now); return Task.CompletedTask; }, ct);

    // ======== helpers ========
    private static bool IsMgr(User u) => u.Role == UserRole.ClaimsManager;

    private async Task<ClaimDetailDto> StaffActAsync(Guid id, Func<Claim, User, Task> action, CancellationToken ct)
    {
        if (!me.IsStaff) throw new ForbiddenException("Staff only.");
        // Load the actor from the DB rather than trusting token claims for authority (approval limit, market).
        var actor = await users.GetAsync(me.Id, ct) ?? throw new ForbiddenException("Unknown user.");
        var claim = await LoadVisibleAsync(id, ct);
        await action(claim, actor);
        await uow.SaveChangesAsync(ct);   // concurrent edits → 409 via xmin
        return ClaimDetailDto.From(claim, forStaff: true);
    }

    private async Task<Claim> LoadVisibleAsync(Guid id, CancellationToken ct)
    {
        var claim = await claims.GetAsync(id, ct) ?? throw new NotFoundException("Claim not found.");
        var visible = me.Role == UserRole.Claimant ? claim.ClaimantId == me.Id : claim.Market == me.Market;
        // 404 rather than 403 so claim IDs from other users or markets can't be probed.
        return visible ? claim : throw new NotFoundException("Claim not found.");
    }
}
