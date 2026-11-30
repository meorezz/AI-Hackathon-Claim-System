using Chubb.Api.Endpoints;
using Chubb.Application;
using Chubb.Domain;
using Chubb.Infrastructure;
using Chubb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((ctx, cfg) => cfg.ReadFrom.Configuration(ctx.Configuration).WriteTo.Console());

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, publishOutbox: true);
builder.Services.AddHealthChecks()
    .AddNpgSql(builder.Configuration.GetConnectionString("Postgres")!, name: "supabase-postgres");

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:3000", "http://localhost:5173"])
    .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

app.UseExceptionHandler(e => e.Run(async ctx =>
{
    var ex = ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    var (status, title) = ex switch
    {
        DomainException => (StatusCodes.Status422UnprocessableEntity, ex.Message),
        DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "The resource was modified concurrently."),
        _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred.")
    };
    await Results.Problem(title: title, statusCode: status).ExecuteAsync(ctx);
}));

app.UseSerilogRequestLogging();
app.UseCors();

app.MapOpenApi();
app.MapScalarApiReference();   // interactive docs at /scalar/v1
app.MapHealthChecks("/health");
app.MapPolicyEndpoints();

if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

app.Run();

public partial class Program;   // for WebApplicationFactory in integration tests
