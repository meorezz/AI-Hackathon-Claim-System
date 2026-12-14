using System.Text;
using System.Text.Json.Serialization;
using ClaimsPlatform.Api.Auth;
using ClaimsPlatform.Api.Endpoints;
using ClaimsPlatform.Application;
using ClaimsPlatform.Domain;
using ClaimsPlatform.Infrastructure;
using ClaimsPlatform.Infrastructure.Auth;
using ClaimsPlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.Host.UseSerilog((ctx, cfg) => cfg.ReadFrom.Configuration(ctx.Configuration).WriteTo.Console());

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddApplication(config);
builder.Services.AddInfrastructure(config);
builder.Services.AddHealthChecks().AddNpgSql(config.GetConnectionString("Postgres")!, name: "supabase-postgres");

var jwt = config.GetSection("Jwt").Get<JwtOptions>() ?? throw new InvalidOperationException("Jwt settings missing.");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer,
        ValidAudience = jwt.Audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
        RoleClaimType = System.Security.Claims.ClaimTypes.Role,
        NameClaimType = "name"
    };
});
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.Claimant, p => p.RequireRole(nameof(UserRole.Claimant)))
    .AddPolicy(Policies.Staff, p => p.RequireRole(nameof(UserRole.ClaimsOfficer), nameof(UserRole.ClaimsManager)))
    .AddPolicy(Policies.Manager, p => p.RequireRole(nameof(UserRole.ClaimsManager)));

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(config.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:4200"])
    .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

// Say where the Supabase connection string came from and whether a real password is set (never the password itself).
var (dbSummary, dbPasswordUnset) = ConnectionStringDiagnostics.Describe(config);
if (dbPasswordUnset)
    app.Logger.LogWarning("{DbConfig} Set it with: dotnet user-secrets set \"ConnectionStrings:Postgres\" \"...\" --project src/ClaimsPlatform.Api", dbSummary);
else
    app.Logger.LogInformation("{DbConfig}", dbSummary);

// Domain/application exceptions → RFC 7807 problem details with the right status code.
app.UseExceptionHandler(e => e.Run(async ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (status, title) = ex switch
    {
        DomainException => (StatusCodes.Status422UnprocessableEntity, ex.Message),
        ForbiddenException => (StatusCodes.Status403Forbidden, ex.Message),
        NotFoundException => (StatusCodes.Status404NotFound, ex.Message),
        DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "This claim was changed by someone else. Reload and try again."),
        _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred.")
    };
    if (status == StatusCodes.Status500InternalServerError)
        app.Logger.LogError(ex, "Unhandled exception on {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
    // Development only: show the real cause in the UI to speed up debugging. Never in production.
    var detail = status == StatusCodes.Status500InternalServerError && app.Environment.IsDevelopment()
        ? $"{ex?.GetType().Name}: {ex?.GetBaseException().Message}"
        : null;
    await Results.Problem(title: title, detail: detail, statusCode: status).ExecuteAsync(ctx);
}));

app.UseSerilogRequestLogging();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();                 // contract: /openapi/v1.json → Angular client is generated from this
app.MapScalarApiReference();      // interactive docs: /scalar/v1
app.MapHealthChecks("/health");
app.MapAuthEndpoints();
app.MapClaimEndpoints();
app.MapWorkloadEndpoints();

if (app.Environment.IsDevelopment() && config.GetValue("Database:SeedDemoData", false))
{
    await using var scope = app.Services.CreateAsyncScope();
    var sp = scope.ServiceProvider;
    int added;
    try
    {
        added = await DevSeeder.SeedAsync(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<IPasswordHasher>(), sp.GetRequiredService<TimeProvider>());
    }
    catch (Npgsql.PostgresException ex) when (ex.SqlState == "28P01")
    {
        app.Logger.LogCritical("Supabase rejected the database password (28P01). {DbConfig} If the source above is not the one you edited, " +
            "a higher-priority source is overriding it (environment variables beat user-secrets, which beat appsettings).", dbSummary);
        throw;
    }
    app.Logger.LogInformation("Dev seed: {Added} demo account(s) added (password {Password}).", added, DevSeeder.DemoPassword);
}
else
{
    app.Logger.LogInformation("Dev seed skipped (environment {Env}). Demo logins exist only if seeded earlier.", app.Environment.EnvironmentName);
}

app.Run();

public partial class Program;   // for WebApplicationFactory
