using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using ClaimsPlatform.Application;
using ClaimsPlatform.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace ClaimsPlatform.Infrastructure.Auth;

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "claims-platform";
    public string Audience { get; set; } = "claims-platform-app";
    /// <summary>HS256 key shared with downstream services that validate tokens. ≥ 32 chars. Use a secret store in prod.</summary>
    public string SigningKey { get; set; } = default!;
    public int LifetimeMinutes { get; set; } = 60;
}

public static class AppClaimTypes
{
    public const string Market = "market";
}

public sealed class PasswordHasherAdapter : IPasswordHasher
{
    private readonly PasswordHasher<User> _inner = new();
    public string Hash(User user, string password) => _inner.HashPassword(user, password);
    public bool Verify(User user, string password) =>
        _inner.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed;
}

public sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider clock) : ITokenService
{
    public (string Token, DateTimeOffset ExpiresAt) Issue(User user)
    {
        var o = options.Value;
        var exp = clock.GetUtcNow().AddMinutes(o.LifetimeMinutes);
        var claims = new List<System.Security.Claims.Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(JwtRegisteredClaimNames.Name, user.FullName),
            new(ClaimTypes.Role, user.Role.ToString())
        };
        if (user.Market is { } m) claims.Add(new(AppClaimTypes.Market, m.ToString()));

        var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(o.SigningKey)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(o.Issuer, o.Audience, claims, clock.GetUtcNow().UtcDateTime, exp.UtcDateTime, creds);
        return (new JwtSecurityTokenHandler().WriteToken(token), exp);
    }
}
