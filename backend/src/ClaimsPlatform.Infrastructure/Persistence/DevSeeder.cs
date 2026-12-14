using ClaimsPlatform.Application;
using ClaimsPlatform.Domain;
using Microsoft.EntityFrameworkCore;

namespace ClaimsPlatform.Infrastructure.Persistence;

/// <summary>
/// Development only: one manager + two officers per market, and a demo claimant. Password: Passw0rd!
/// Each demo account is added if its email is missing, so a database that already holds other users
/// (a restored dump, or a claimant who registered before the first seeded start) still gets the demo logins.
/// Existing accounts are never changed.
/// </summary>
public static class DevSeeder
{
    public const string DemoPassword = "Passw0rd!";

    private static readonly Dictionary<Market, decimal> OfficerLimits = new()
    {
        [Market.SG] = 10_000, [Market.MY] = 30_000, [Market.TH] = 250_000,
        [Market.ID] = 100_000_000, [Market.HK] = 60_000, [Market.PH] = 400_000
    };

    /// <returns>The number of demo accounts added.</returns>
    public static async Task<int> SeedAsync(AppDbContext db, IPasswordHasher hasher, TimeProvider clock, CancellationToken ct = default)
    {
        var existing = (await db.Users.Select(u => u.Email).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var now = clock.GetUtcNow();
        var added = 0;

        void Add(string email, string name, UserRole role, Market? m, decimal? limit)
        {
            if (existing.Contains(email)) return;
            var u = User.Create(email, name, null, role, m, limit, now);
            u.SetPasswordHash(hasher.Hash(u, DemoPassword));
            db.Users.Add(u);
            added++;
        }

        foreach (var m in Enum.GetValues<Market>())
        {
            var code = m.ToString().ToLowerInvariant();
            Add($"manager.{code}@insurer.test", $"{m} Claims Manager", UserRole.ClaimsManager, m, null);
            Add($"officer1.{code}@insurer.test", $"{m} Officer One", UserRole.ClaimsOfficer, m, OfficerLimits[m]);
            Add($"officer2.{code}@insurer.test", $"{m} Officer Two", UserRole.ClaimsOfficer, m, OfficerLimits[m]);
        }
        Add("claimant@example.com", "Demo Claimant", UserRole.Claimant, null, null);
        if (added > 0) await db.SaveChangesAsync(ct);
        return added;
    }
}
