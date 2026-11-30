using System.Text;
using Chubb.Infrastructure.Persistence;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Chubb.Infrastructure.Messaging;

/// <summary>Polls the outbox and publishes to Kafka. At-least-once; consumers dedupe by message id.</summary>
public sealed class OutboxPublisher(IServiceScopeFactory scopes, IProducer<string, string> producer, ILogger<OutboxPublisher> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                // FOR UPDATE SKIP LOCKED lets multiple API instances publish without double-sending.
                await using var tx = await db.Database.BeginTransactionAsync(stop);
                var batch = await db.Outbox
                    .FromSqlRaw("""SELECT * FROM chubb.outbox WHERE "PublishedAt" IS NULL ORDER BY "OccurredAt" LIMIT 50 FOR UPDATE SKIP LOCKED""")
                    .ToListAsync(stop);

                foreach (var m in batch)
                {
                    try
                    {
                        await producer.ProduceAsync(m.Topic, new Message<string, string>
                        {
                            Key = m.Key,
                            Value = m.Payload,
                            Headers = new Headers
                            {
                                { "message-id", Encoding.UTF8.GetBytes(m.Id.ToString()) },
                                { "event-type", Encoding.UTF8.GetBytes(m.Type) }
                            }
                        }, stop);
                        m.PublishedAt = DateTimeOffset.UtcNow;
                    }
                    catch (ProduceException<string, string> ex)
                    {
                        m.Attempts++;
                        m.LastError = ex.Error.Reason;
                        log.LogWarning(ex, "Failed to publish outbox message {Id}", m.Id);
                    }
                }
                await db.SaveChangesAsync(stop);
                await tx.CommitAsync(stop);

                if (batch.Count == 0) await Task.Delay(TimeSpan.FromSeconds(1), stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                log.LogError(ex, "Outbox publisher loop failed");
                await Task.Delay(TimeSpan.FromSeconds(5), stop);
            }
        }
    }
}
