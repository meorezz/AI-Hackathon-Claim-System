using Chubb.Application;
using FluentValidation;

namespace Chubb.Api.Endpoints;

public static class PolicyEndpoints
{
    public static void MapPolicyEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/policies").WithTags("Policies");

        g.MapPost("/", async (IssuePolicyRequest req, IValidator<IssuePolicyRequest> v, PolicyService svc, CancellationToken ct) =>
        {
            var result = await v.ValidateAsync(req, ct);
            if (!result.IsValid) return Results.ValidationProblem(result.ToDictionary());
            var dto = await svc.IssueAsync(req, ct);
            return Results.Created($"/api/v1/policies/{dto.Id}", dto);
        });

        g.MapGet("/{id:guid}", async (Guid id, PolicyService svc, CancellationToken ct) =>
            await svc.GetAsync(id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());

        g.MapGet("/", async (string? country, int? page, int? pageSize, PolicyService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAsync(country, page ?? 1, pageSize ?? 20, ct)));

        g.MapPost("/{id:guid}/cancel", async (Guid id, CancelPolicyRequest req, PolicyService svc, CancellationToken ct) =>
            await svc.CancelAsync(id, req.Reason, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());
    }
}
