using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ClaimsPlatform.Application;
using ClaimsPlatform.Domain;
using ClaimsPlatform.Infrastructure.Auth;

namespace ClaimsPlatform.Api.Auth;

public sealed class HttpCurrentUser(IHttpContextAccessor http) : ICurrentUser
{
    private ClaimsPrincipal P => http.HttpContext?.User ?? throw new InvalidOperationException("No HTTP context.");

    public Guid Id => Guid.Parse(P.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? P.FindFirstValue(ClaimTypes.NameIdentifier)
                                 ?? throw new UnauthorizedAccessException());
    public UserRole Role => Enum.Parse<UserRole>(P.FindFirstValue(ClaimTypes.Role) ?? throw new UnauthorizedAccessException());
    public Market? Market => Enum.TryParse<Market>(P.FindFirstValue(AppClaimTypes.Market), out var m) ? m : null;
}

public static class Policies
{
    public const string Claimant = nameof(Claimant);
    public const string Staff = nameof(Staff);
    public const string Manager = nameof(Manager);
}
