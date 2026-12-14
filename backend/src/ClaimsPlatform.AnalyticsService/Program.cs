using System.Security.Claims;
using System.Text;
using ClaimsPlatform.AnalyticsService;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Optional, gitignored per-developer overrides (see appsettings.Local.example.json).
// Added last, so it wins over appsettings*.json, user-secrets and environment variables.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
var config = builder.Configuration;

builder.Services.AddDbContext<AnalyticsDbContext>(o => o.UseNpgsql(config.GetConnectionString("Postgres")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<ClaimFactProjector>();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

// Validates tokens issued by the Claims API (same issuer/audience/key). No user DB here.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = config["Jwt:Issuer"],
        ValidAudience = config["Jwt:Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:SigningKey"]!)),
        RoleClaimType = ClaimTypes.Role
    };
});
builder.Services.AddAuthorizationBuilder().AddPolicy("Manager", p => p.RequireRole("ClaimsManager"));
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(config.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:4200"])
    .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapOpenApi();
app.MapScalarApiReference();
app.MapGet("/health", () => Results.Ok("ok"));
app.MapAnalyticsEndpoints();
app.Run();
