using Chubb.Application;
using Chubb.Domain;
using Microsoft.EntityFrameworkCore;

namespace Chubb.Infrastructure.Persistence;

public sealed class PolicyRepository(AppDbContext db) : IPolicyRepository
{
    public Task<Policy?> GetAsync(Guid id, CancellationToken ct) =>
        db.Policies.FirstOrDefaultAsync(p => p.Id == id, ct);

    public async Task<(IReadOnlyList<Policy> Items, int Total)> ListAsync(string? country, int page, int pageSize, CancellationToken ct)
    {
        var q = db.Policies.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(country)) q = q.Where(p => p.Country == country.ToUpper());
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(p => p.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return (items, total);
    }

    public void Add(Policy policy) => db.Policies.Add(policy);
}
