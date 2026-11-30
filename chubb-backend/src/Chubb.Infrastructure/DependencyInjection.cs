using Chubb.Application;
using Chubb.Infrastructure.Messaging;
using Chubb.Infrastructure.Persistence;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Chubb.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config, bool publishOutbox)
    {
        var pg = config.GetConnectionString("Postgres")
                 ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured (Supabase).");

        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(pg, n => n.EnableRetryOnFailure(3)));
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IPolicyRepository, PolicyRepository>();

        var redis = config.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(redis)) services.AddDistributedMemoryCache();
        else services.AddStackExchangeRedisCache(o => o.Configuration = redis);

        services.AddSingleton<IProducer<string, string>>(_ => new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = config["Kafka:BootstrapServers"] ?? "localhost:9092",
            EnableIdempotence = true,
            Acks = Acks.All
        }).Build());

        if (publishOutbox) services.AddHostedService<OutboxPublisher>();
        return services;
    }
}
