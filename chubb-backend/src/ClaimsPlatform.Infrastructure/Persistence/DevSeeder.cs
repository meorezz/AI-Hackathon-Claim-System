using ClaimsPlatform.Application;
using ClaimsPlatform.Domain;
using Microsoft.EntityFrameworkCore;

namespace ClaimsPlatform.Infrastructure.Persistence;

/// <summary>Development only: one manager + two officers per market, and a demo claimant. Password: Passw0rd!</summary>
public static class DevSeeder
{
    public const string DemoPassword = "Passw0rd!";

    private static readonly Dictionary<Market, decimal> OfficerLimits = new()
    {
        [Market.SG] = 10_000, [Market.MY] = 30_000, [Market.TH] = 250_000,
        [Market.ID] = 100_000_000, [Market.HK] = 60_000, [Market.PH] = 400_000
    };

    public static async Task SeedAsync(AppDbContext db, IPasswordHasher hasher, TimeProvider clock, CancellationToken ct = default)
    {
        if (await db.Users.AnyAsync(ct)) return;
        var now = clock.GetUtcNow();

        void Add(string email, string name, UserRole role, Market? m, decimal? limit)
        {
            var u = User.Create(email, name, null, role, m, limit, now);
            u.SetPasswordHash(hasher.Hash(u, DemoPassword));
            db.Users.Add(u);
        }

        foreach (var m in Enum.GetValues<Market>())
        {
            var code = m.ToString().ToLowerInvariant();
            Add($"manager.{code}@insurer.test", $"{m} Claims Manager", UserRole.ClaimsManager, m, null);
            Add($"officer1.{code}@insurer.test", $"{m} Officer One", UserRole.ClaimsOfficer, m, OfficerLimits[m]);
            Add($"officer2.{code}@insurer.test", $"{m} Officer Two", UserRole.ClaimsOfficer, m, OfficerLimits[m]);
        }
        Add("claimant@example.com", "Demo Claimant", UserRole.Claimant, null, null);
        await db.SaveChangesAsync(ct);
    }
}
