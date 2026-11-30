using ClaimsPlatform.Domain;

namespace ClaimsPlatform.Application;

public interface ICurrentUser
{
    Guid Id { get; }
    UserRole Role { get; }
    Market? Market { get; }
    bool IsStaff => Role is UserRole.ClaimsOfficer or UserRole.ClaimsManager;
    bool IsManager => Role == UserRole.ClaimsManager;
}

public interface IUserRepository
{
    Task<User?> GetAsync(Guid id, CancellationToken ct);
    Task<User?> GetByEmailAsync(string email, CancellationToken ct);
    Task<IReadOnlyList<User>> GetByIdsAsync(IEnumerable<Guid> ids, CancellationToken ct);
    void Add(User user);
}

public sealed record ClaimFilter(Market? Market, ClaimStatus? Status, Guid? ClaimantId, Guid? AssignedOfficerId,
    bool UnassignedOnly, int Page, int PageSize);

public interface IClaimRepository
{
    Task<Claim?> GetAsync(Guid id, CancellationToken ct);   // includes info requests + timeline
    Task<(IReadOnlyList<Claim> Items, int Total)> SearchAsync(ClaimFilter filter, CancellationToken ct);
    Task<IReadOnlyList<Claim>> OpenForOfficerAsync(Guid officerId, CancellationToken ct);
    Task<IReadOnlyList<Claim>> OpenForMarketAsync(Market market, CancellationToken ct);
    void Add(Claim claim);
}

/// <summary>Commits aggregate changes and their outbox messages in one transaction.</summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken ct);
}

public interface IPasswordHasher
{
    string Hash(User user, string password);
    bool Verify(User user, string password);
}

public interface ITokenService
{
    (string Token, DateTimeOffset ExpiresAt) Issue(User user);
}

public sealed class NotFoundException(string message) : Exception(message);

public sealed class ClaimsOptions
{
    /// <summary>Estimated loss at/above which a claim is flagged High priority, per market (local currency).</summary>
    public Dictionary<string, decimal> HighPriorityThresholds { get; set; } = new()
    {
        ["SG"] = 20_000, ["MY"] = 60_000, ["TH"] = 500_000, ["ID"] = 200_000_000, ["HK"] = 120_000, ["PH"] = 800_000
    };

    public decimal ThresholdFor(Market m) => HighPriorityThresholds.TryGetValue(m.ToString(), out var v) ? v : decimal.MaxValue;
}
