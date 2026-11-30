using ClaimsPlatform.Api.Auth;
using ClaimsPlatform.Application;
using ClaimsPlatform.Domain;

namespace ClaimsPlatform.Api.Endpoints;

public static class ClaimEndpoints
{
    public static void MapClaimEndpoints(this IEndpointRouteBuilder app)
    {
        var claims = app.MapGroup("/api/v1/claims").WithTags("Claims").RequireAuthorization();

        // ----- Claimant -----
        claims.MapPost("/", async (SubmitClaimRequest r, ClaimService svc, CancellationToken ct) =>
            {
                var dto = await svc.SubmitAsync(r, ct);
                return Results.Created($"/api/v1/claims/{dto.Id}", dto);
            })
            .Validate<SubmitClaimRequest>().RequireAuthorization(Policies.Claimant)
            .Produces<ClaimDetailDto>(StatusCodes.Status201Created).WithSummary("Report an incident");

        claims.MapPost("/{id:guid}/information-requests/{requestId:guid}/response",
                (Guid id, Guid requestId, ProvideInformationRequest r, ClaimService svc, CancellationToken ct) =>
                    svc.ProvideInformationAsync(id, requestId, r, ct))
            .RequireAuthorization(Policies.Claimant).WithSummary("Answer an officer's information request");

        // ----- Shared (results scoped to the caller) -----
        claims.MapGet("/", (ClaimStatus? status, Market? market, bool? unassigned, bool? mine, int? page, int? pageSize,
                    ClaimService svc, CancellationToken ct) =>
                svc.SearchAsync(status, market, unassigned ?? false, mine ?? false, page ?? 1, pageSize ?? 20, ct))
            .WithSummary("Claimant: my claims. Staff: market claims; ?unassigned=true is the intake queue, ?mine=true my claims");

        claims.MapGet("/{id:guid}", (Guid id, ClaimService svc, CancellationToken ct) => svc.GetAsync(id, ct))
            .WithSummary("Claim detail with timeline (staff-only fields hidden from claimants)");

        // ----- Staff: intake -----
        var staff = claims.MapGroup("/{id:guid}").RequireAuthorization(Policies.Staff);

        staff.MapPost("/assign", (Guid id, AssignClaimRequest r, ClaimService svc, CancellationToken ct) => svc.AssignAsync(id, r, ct))
            .WithTags("Claims – Staff").WithSummary("Pick up (officerId null) or reassign (manager)");

        staff.MapPost("/information-requests", (Guid id, RequestInformationRequest r, ClaimService svc, CancellationToken ct) =>
                svc.RequestInformationAsync(id, r, ct))
            .WithTags("Claims – Staff").WithSummary("Ask the claimant for more information");

        // ----- Staff: assessment -----
        staff.MapPost("/assessment", (Guid id, AssessClaimRequest r, ClaimService svc, CancellationToken ct) => svc.AssessAsync(id, r, ct))
            .Validate<AssessClaimRequest>().WithTags("Assessment").WithSummary("Record assessment and set the reserve (liability estimate)");

        staff.MapPost("/approve", (Guid id, ApproveClaimRequest r, ClaimService svc, CancellationToken ct) => svc.ApproveAsync(id, r, ct))
            .WithTags("Assessment").WithSummary("Approve. Subject to the officer's approval authority");

        staff.MapPost("/reject", (Guid id, RejectClaimRequest r, ClaimService svc, CancellationToken ct) => svc.RejectAsync(id, r, ct))
            .WithTags("Assessment");

        // ----- Staff: settlement -----
        staff.MapPost("/settle", (Guid id, SettleClaimRequest r, ClaimService svc, CancellationToken ct) => svc.SettleAsync(id, r, ct))
            .WithTags("Settlement").WithSummary("Record payment and close the claim");
    }
}
