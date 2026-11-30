using ClaimsPlatform.Application;

namespace ClaimsPlatform.Api.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/auth").WithTags("Authentication");

        g.MapPost("/register", (RegisterRequest r, AuthService svc, CancellationToken ct) => svc.RegisterClaimantAsync(r, ct))
            .Validate<RegisterRequest>().AllowAnonymous()
            .WithSummary("Claimant self-registration (staff accounts are provisioned)");

        g.MapPost("/login", async (LoginRequest r, AuthService svc, CancellationToken ct) =>
                await svc.LoginAsync(r, ct) is { } res ? Results.Ok(res) : Results.Unauthorized())
            .AllowAnonymous().Produces<AuthResponse>();

        g.MapGet("/me", async (ICurrentUser me, IUserRepository users, CancellationToken ct) =>
                await users.GetAsync(me.Id, ct) is { } u ? Results.Ok(UserDto.From(u)) : Results.NotFound())
            .RequireAuthorization().Produces<UserDto>();
    }
}
