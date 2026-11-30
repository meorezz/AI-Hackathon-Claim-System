using ClaimsPlatform.Application;
using ClaimsPlatform.Domain;
using Microsoft.EntityFrameworkCore;

namespace ClaimsPlatform.Infrastructure.Persistence;

public sealed class UserRepository(AppDbContext db) : IUserRepository
{
    public Task<User?> GetAsync(Guid id, CancellationToken ct) => db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
    public Task<User?> GetByEmailAsync(string email, CancellationToken ct)
    {
        var e = email.Trim().ToLowerInvariant();
        return db.Users.FirstOrDefaultAsync(u => u.Email == e, ct);
    }
    public async Task<IReadOnlyList<User>> GetByIdsAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToListAsync(ct);
    }
    public void Add(User user) => db.Users.Add(user);
}

public sealed class ClaimRepository(AppDbContext db) : IClaimRepository
{
    private static readonly ClaimStatus[] Closed = [ClaimStatus.Rejected, ClaimStatus.Settled];

    public Task<Claim?> GetAsync(Guid id, CancellationToken ct) =>
        db.Claims.Include(c => c.InformationRequests).Include(c => c.Timeline)
            .AsSplitQuery().FirstOrDefaultAsync(c => c.Id == id, ct);

    public async Task<(IReadOnlyList<Claim> Items, int Total)> SearchAsync(ClaimFilter f, CancellationToken ct)
    {
        var q = db.Claims.AsNoTracking();
        if (f.Market is { } m) q = q.Where(c => c.Market == m);
        if (f.Status is { } s) q = q.Where(c => c.Status == s);
        if (f.ClaimantId is { } cid) q = q.Where(c => c.ClaimantId == cid);
        if (f.AssignedOfficerId is { } oid) q = q.Where(c => c.AssignedOfficerId == oid);
        if (f.UnassignedOnly) q = q.Where(c => c.AssignedOfficerId == null && c.Status == ClaimStatus.Submitted);

        var total = await q.CountAsync(ct);
        // Queue ordering: high priority first, then oldest first (FIFO within priority).
        var ordered = f.UnassignedOnly
            ? q.OrderByDescending(c => c.Priority == Priority.High).ThenBy(c => c.SubmittedAt)
            : q.OrderByDescending(c => c.UpdatedAt);
        var items = await ordered.Skip((f.Page - 1) * f.PageSize).Take(f.PageSize).ToListAsync(ct);
        return (items, total);
    }

    public async Task<IReadOnlyList<Claim>> OpenForOfficerAsync(Guid officerId, CancellationToken ct) =>
        await db.Claims.AsNoTracking().Where(c => c.AssignedOfficerId == officerId && !Closed.Contains(c.Status)).ToListAsync(ct);

    public async Task<IReadOnlyList<Claim>> OpenForMarketAsync(Market market, CancellationToken ct) =>
        await db.Claims.AsNoTracking().Where(c => c.Market == market && !Closed.Contains(c.Status)).ToListAsync(ct);

    public void Add(Claim claim) => db.Claims.Add(claim);
}
