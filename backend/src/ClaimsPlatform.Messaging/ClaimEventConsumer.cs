using System.Text;
using System.Text.Json;
using ClaimsPlatform.Contracts;
using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ClaimsPlatform.Messaging;

/// <summary>
/// Shared consumer loop for downstream services.
/// - Manual offset commit after the handler succeeds (at-least-once).
/// - Handlers must be idempotent: Notifications keys its sent log on EventId; Analytics keeps
///   LastEventId/LastEventAt per claim and ignores duplicate or older events.
/// - After MaxAttempts failures a message is parked on the dead-letter topic so one bad
///   message cannot block its partition. If the dead-letter topic itself cannot be reached, the
///   offset is NOT committed and the consumer seeks back, so the message is retried rather than lost.
/// </summary>
public abstract class ClaimEventConsumer(IConfiguration config, ILogger logger) : BackgroundService
{
    private const int MaxAttempts = 5;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected abstract string GroupId { get; }
    protected abstract Task HandleAsync(ClaimEvent evt, CancellationToken ct);

    /// <summary>Runs the handler for one event, outside the Kafka loop. Used by tests and manual replays.</summary>
    public Task ProcessAsync(ClaimEvent evt, CancellationToken ct = default) => HandleAsync(evt, ct);

    protected override Task ExecuteAsync(CancellationToken stop) => Task.Run(() => RunAsync(stop), stop);

    private async Task RunAsync(CancellationToken stop)
    {
        var bootstrap = config["Kafka:BootstrapServers"] ?? "localhost:9092";
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = bootstrap,
            GroupId = GroupId,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            AllowAutoCreateTopics = false   // topics are created by kafka-init (docker-compose.yml)
        }).Build();
        using var dlq = new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = bootstrap }).Build();

        consumer.Subscribe(Topics.ClaimEvents);
        logger.LogInformation("{Group} consuming {Topic}", GroupId, Topics.ClaimEvents);

        while (!stop.IsCancellationRequested)
        {
            ConsumeResult<string, string>? cr = null;
            try
            {
                cr = consumer.Consume(stop);
                if (cr?.Message is null) continue;

                var evt = JsonSerializer.Deserialize<ClaimEvent>(cr.Message.Value, Json)
                          ?? throw new InvalidOperationException("Empty event payload");

                for (var attempt = 1; ; attempt++)
                {
                    try { await HandleAsync(evt, stop); break; }
                    catch (Exception ex) when (attempt < MaxAttempts && !stop.IsCancellationRequested)
                    {
                        logger.LogWarning(ex, "Attempt {Attempt} failed for {EventId}", attempt, evt.EventId);
                        await Task.Delay(TimeSpan.FromMilliseconds(200 * Math.Pow(2, attempt)), stop);
                    }
                }
                consumer.Commit(cr);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) when (cr?.Message is not null && !stop.IsCancellationRequested)
            {
                logger.LogError(ex, "Parking message at offset {Offset} on DLQ", cr.TopicPartitionOffset);
                try
                {
                    var headers = cr.Message.Headers ?? new Confluent.Kafka.Headers();
                    headers.Add("dlq-reason", Encoding.UTF8.GetBytes(ex.Message));
                    headers.Add("dlq-consumer", Encoding.UTF8.GetBytes(GroupId));
                    await dlq.ProduceAsync(Topics.ClaimEventsDeadLetter,
                        new Message<string, string> { Key = cr.Message.Key, Value = cr.Message.Value, Headers = headers }, stop);
                    consumer.Commit(cr);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception dlqEx)
                {
                    // Could not park it: do not commit, rewind to this offset and try again shortly.
                    logger.LogError(dlqEx, "DLQ publish failed; will retry offset {Offset}", cr.TopicPartitionOffset);
                    try { consumer.Seek(cr.TopicPartitionOffset); } catch (Exception seekEx) { logger.LogError(seekEx, "Seek failed"); }
                    try { await Task.Delay(2000, stop); } catch (OperationCanceledException) { break; }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Consumer error");
                try { await Task.Delay(1000, stop); } catch (OperationCanceledException) { break; }
            }
        }
        consumer.Close();
    }
}
