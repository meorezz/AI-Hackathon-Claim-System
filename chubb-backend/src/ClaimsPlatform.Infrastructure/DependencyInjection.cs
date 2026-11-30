using ClaimsPlatform.Application;
using ClaimsPlatform.Infrastructure.Auth;
using ClaimsPlatform.Infrastructure.Messaging;
using ClaimsPlatform.Infrastructure.Persistence;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ClaimsPlatform.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var pg = config.GetConnectionString("Postgres")
                 ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured (Supabase).");

        // No EnableRetryOnFailure: the outbox relay uses explicit transactions, which the retrying strategy rejects.
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(pg, n => n.MigrationsHistoryTable("__ef_migrations", "claims")));
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IClaimRepository, ClaimRepository>();

        services.Configure<JwtOptions>(config.GetSection("Jwt"));
        services.AddSingleton<IPasswordHasher, PasswordHasherAdapter>();
        services.AddSingleton<ITokenService, JwtTokenService>();

        services.AddSingleton<IProducer<string, string>>(_ => new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = config["Kafka:BootstrapServers"] ?? "localhost:9092",
            EnableIdempotence = true,
            Acks = Acks.All
        }).Build());
        services.AddHostedService<OutboxPublisher>();
        return services;
    }
}
