using System.Text;
using ClaimsPlatform.Contracts;
using ClaimsPlatform.Infrastructure.Persistence;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ClaimsPlatform.Infrastructure.Messaging;

/// <summary>
/// Relays committed outbox rows to Kafka. Runs inside the Claims API process.
/// FOR UPDATE SKIP LOCKED lets several API replicas relay in parallel without double-sending a row.
/// Delivery is at-least-once; consumers dedupe on message-id (= EventId).
/// </summary>
public sealed class OutboxPublisher(IServiceScopeFactory scopes, IProducer<string, string> producer, ILogger<OutboxPublisher> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var published = 0;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await using var tx = await db.Database.BeginTransactionAsync(stop);

                var batch = await db.Outbox
                    .FromSqlRaw("""SELECT * FROM claims.outbox WHERE "PublishedAt" IS NULL ORDER BY "OccurredAt" LIMIT 100 FOR UPDATE SKIP LOCKED""")
                    .ToListAsync(stop);

                foreach (var m in batch)
                {
                    try
                    {
                        await producer.ProduceAsync(m.Topic, new Message<string, string>
                        {
                            Key = m.Key,
                            Value = m.Payload,
                            Headers = new Confluent.Kafka.Headers
                            {
                                { Contracts.Headers.MessageId, Encoding.UTF8.GetBytes(m.Id.ToString()) },
                                { Contracts.Headers.EventType, Encoding.UTF8.GetBytes(m.Type) },
                                { Contracts.Headers.SchemaVersion, "1"u8.ToArray() }
                            }
                        }, stop);
                        m.PublishedAt = DateTimeOffset.UtcNow;
                        published++;
                    }
                    catch (ProduceException<string, string> ex)
                    {
                        m.Attempts++;
                        m.LastError = ex.Error.Reason;
                        log.LogWarning(ex, "Kafka publish failed for outbox {Id}; will retry", m.Id);
                        break;   // stop the batch to preserve per-claim ordering
                    }
                }
                await db.SaveChangesAsync(stop);
                await tx.CommitAsync(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                log.LogError(ex, "Outbox relay loop failed");
                await Task.Delay(TimeSpan.FromSeconds(5), stop);
            }

            if (published == 0) await Task.Delay(TimeSpan.FromMilliseconds(500), stop);
        }
    }
}
