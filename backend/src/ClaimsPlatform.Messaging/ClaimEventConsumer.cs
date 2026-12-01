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
/// - Handlers must be idempotent (each service keeps a processed_messages table).
/// - After MaxAttempts failures a message is parked on the dead-letter topic so one bad
///   message cannot block its partition.
/// </summary>
public abstract class ClaimEventConsumer(IConfiguration config, ILogger logger) : BackgroundService
{
    private const int MaxAttempts = 5;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected abstract string GroupId { get; }
    protected abstract Task HandleAsync(ClaimEvent evt, CancellationToken ct);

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
            AllowAutoCreateTopics = true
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
            catch (Exception ex) when (cr?.Message is not null)
            {
                logger.LogError(ex, "Parking message at offset {Offset} on DLQ", cr.TopicPartitionOffset);
                var headers = cr.Message.Headers ?? new Confluent.Kafka.Headers();
                headers.Add("dlq-reason", Encoding.UTF8.GetBytes(ex.Message));
                headers.Add("dlq-consumer", Encoding.UTF8.GetBytes(GroupId));
                await dlq.ProduceAsync(Topics.ClaimEvents + ".dlq",
                    new Message<string, string> { Key = cr.Message.Key, Value = cr.Message.Value, Headers = headers }, stop);
                consumer.Commit(cr);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Consumer error");
                await Task.Delay(1000, stop);
            }
        }
        consumer.Close();
    }
}
