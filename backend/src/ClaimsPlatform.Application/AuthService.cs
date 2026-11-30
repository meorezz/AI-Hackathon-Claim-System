using ClaimsPlatform.Domain;

namespace ClaimsPlatform.Application;

public sealed class AuthService(IUserRepository users, IUnitOfWork uow, IPasswordHasher hasher, ITokenService tokens, TimeProvider clock)
{
    /// <summary>Self-registration is for claimants only. Staff accounts are provisioned (seeded / admin).</summary>
    public async Task<AuthResponse> RegisterClaimantAsync(RegisterRequest r, CancellationToken ct)
    {
        if (await users.GetByEmailAsync(r.Email, ct) is not null)
            throw new DomainException("An account with this email already exists.");

        var user = User.Create(r.Email, r.FullName, r.Phone, UserRole.Claimant, null, null, clock.GetUtcNow());
        user.SetPasswordHash(hasher.Hash(user, r.Password));
        users.Add(user);
        await uow.SaveChangesAsync(ct);
        return Token(user);
    }

    public async Task<AuthResponse?> LoginAsync(LoginRequest r, CancellationToken ct)
    {
        var user = await users.GetByEmailAsync(r.Email, ct);
        return user is not null && hasher.Verify(user, r.Password) ? Token(user) : null;
    }

    private AuthResponse Token(User u)
    {
        var (token, exp) = tokens.Issue(u);
        return new AuthResponse(token, exp, UserDto.From(u));
    }
}
