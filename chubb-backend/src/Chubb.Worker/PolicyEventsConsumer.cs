using System.Text;
using Chubb.Infrastructure.Persistence;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;

namespace Chubb.Worker;

/// <summary>
/// Example downstream consumer (e.g. notifications / billing / analytics).
/// Manual commit after processing + processed_messages table = effectively-once handling.
/// </summary>
public sealed class PolicyEventsConsumer(IConfiguration config, IServiceScopeFactory scopes, ILogger<PolicyEventsConsumer> log)
    : BackgroundService
{
    private const string ConsumerName = "policy-notifications";

    protected override Task ExecuteAsync(CancellationToken stop) => Task.Run(async () =>
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = config["Kafka:BootstrapServers"] ?? "localhost:9092",
            GroupId = ConsumerName,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false
        }).Build();

        consumer.Subscribe(Topics.PolicyEvents);

        while (!stop.IsCancellationRequested)
        {
            try
            {
                var cr = consumer.Consume(stop);
                var messageId = Guid.Parse(Encoding.UTF8.GetString(cr.Message.Headers.GetLastBytes("message-id")));
                var type = Encoding.UTF8.GetString(cr.Message.Headers.GetLastBytes("event-type"));

                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                if (!await db.ProcessedMessages.AnyAsync(x => x.MessageId == messageId && x.Consumer == ConsumerName, stop))
                {
                    // TODO: real side effect — send email, raise invoice, push to data lake...
                    log.LogInformation("Handling {Type} for policy {Key}: {Payload}", type, cr.Message.Key, cr.Message.Value);

                    db.ProcessedMessages.Add(new ProcessedMessage { MessageId = messageId, Consumer = ConsumerName, ProcessedAt = DateTimeOffset.UtcNow });
                    await db.SaveChangesAsync(stop);
                }
                consumer.Commit(cr);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                // TODO: route poison messages to a dead-letter topic (chubb.policy.events.v1.dlq)
                log.LogError(ex, "Failed to process message");
                await Task.Delay(1000, stop);
            }
        }
        consumer.Close();
    }, stop);
}
