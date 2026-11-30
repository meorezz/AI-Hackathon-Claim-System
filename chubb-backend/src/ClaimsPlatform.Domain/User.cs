namespace ClaimsPlatform.Domain;

public sealed class User
{
    public Guid Id { get; private set; }
    public string Email { get; private set; } = default!;
    public string FullName { get; private set; } = default!;
    public string? Phone { get; private set; }
    public UserRole Role { get; private set; }
    /// <summary>Staff only: the market team they belong to.</summary>
    public Market? Market { get; private set; }
    /// <summary>Staff only: max amount they may approve (local currency). Managers are unlimited.</summary>
    public decimal? ApprovalLimit { get; private set; }
    public string PasswordHash { get; private set; } = default!;
    public DateTimeOffset CreatedAt { get; private set; }

    private User() { }

    public static User Create(string email, string fullName, string? phone, UserRole role,
        Market? market, decimal? approvalLimit, DateTimeOffset now)
    {
        if (role != UserRole.Claimant && market is null)
            throw new DomainException("Staff must belong to a market.");
        return new User
        {
            Id = Guid.CreateVersion7(),
            Email = email.Trim().ToLowerInvariant(),
            FullName = fullName.Trim(),
            Phone = phone,
            Role = role,
            Market = market,
            ApprovalLimit = role == UserRole.ClaimsManager ? null : approvalLimit,
            CreatedAt = now
        };
    }

    public void SetPasswordHash(string hash) => PasswordHash = hash;
    public bool IsStaff => Role is UserRole.ClaimsOfficer or UserRole.ClaimsManager;
}
