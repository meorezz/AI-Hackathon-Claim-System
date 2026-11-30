using Chubb.Api.Auth;
using Chubb.Application;
using Chubb.Domain;

namespace Chubb.Api.Endpoints;

public static class WorkloadEndpoints
{
    public static void MapWorkloadEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/workload").WithTags("Workload").RequireAuthorization(Policies.Staff);

        g.MapGet("/me", (WorkloadService svc, CancellationToken ct) => svc.MineAsync(ct))
            .WithSummary("My open claims, SLA breaches, items awaiting claimant or ready for decision");

        g.MapGet("/team", (Market? market, WorkloadService svc, CancellationToken ct) => svc.TeamAsync(market, ct))
            .WithSummary("Market team view: unassigned backlog and load per officer");
    }
}
