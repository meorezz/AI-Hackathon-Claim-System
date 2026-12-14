using ClaimsPlatform.AnalyticsService;
using ClaimsPlatform.Contracts;
using ClaimsPlatform.NotificationService;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ClaimsPlatform.UnitTests;

/// <summary>
/// Kafka delivers at-least-once, so every consumer must be safe to run twice on the same event.
/// These tests call the handlers directly (no broker) with in-memory databases.
/// </summary>
public sealed class ConsumerIdempotencyTests
{
    private static readonly IConfiguration NoConfig = new ConfigurationBuilder().Build();
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static ClaimEvent Event(Guid claimId, string type, string status, DateTimeOffset at, decimal reserve = 8_500) => new()
    {
        EventId = Guid.NewGuid(), EventType = type, OccurredAt = at, ActorId = Guid.NewGuid(),
        ClaimId = claimId, ClaimNumber = "MY-MOT-0001", ClaimType = "Motor", Market = "MY", Currency = "MYR",
        Status = status, Priority = "Normal", ClaimantId = Guid.NewGuid(), ReserveAmount = reserve,
        SubmittedAt = T0, SlaDueAt = T0.AddDays(5), ClaimantEmail = "claimant@example.com"
    };

    private static ServiceProvider Services<TDb>() where TDb : DbContext
    {
        var name = Guid.NewGuid().ToString();
        return new ServiceCollection().AddDbContext<TDb>(o => o.UseInMemoryDatabase(name)).BuildServiceProvider();
    }

    [Fact]
    public async Task Analytics_replaying_the_same_event_leaves_one_unchanged_row()
    {
        await using var sp = Services<AnalyticsDbContext>();
        var projector = new ClaimFactProjector(NoConfig, sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<ClaimFactProjector>.Instance);
        var submitted = Event(Guid.NewGuid(), "ClaimSubmitted", "Submitted", T0);

        await projector.ProcessAsync(submitted);
        await projector.ProcessAsync(submitted);

        using var scope = sp.CreateScope();
        var facts = await scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>().Claims.ToListAsync();
        facts.Should().ContainSingle().Which.LastEventId.Should().Be(submitted.EventId);
    }

    [Fact]
    public async Task Analytics_ignores_an_older_event_that_arrives_late()
    {
        await using var sp = Services<AnalyticsDbContext>();
        var projector = new ClaimFactProjector(NoConfig, sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<ClaimFactProjector>.Instance);
        var claimId = Guid.NewGuid();
        var submitted = Event(claimId, "ClaimSubmitted", "Submitted", T0);
        var approved = Event(claimId, "ClaimApproved", "Approved", T0.AddHours(2), reserve: 7_800);

        await projector.ProcessAsync(submitted);
        await projector.ProcessAsync(approved);
        await projector.ProcessAsync(submitted);   // redelivered after a rebalance

        using var scope = sp.CreateScope();
        var fact = await scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>().Claims.SingleAsync();
        fact.Status.Should().Be("Approved");
        fact.ReserveAmount.Should().Be(7_800);
    }

    [Fact]
    public async Task Notification_is_sent_once_even_if_the_event_is_delivered_twice()
    {
        await using var sp = Services<NotificationDbContext>();
        var sender = new CountingSender();
        var consumer = new NotificationConsumer(NoConfig, sp.GetRequiredService<IServiceScopeFactory>(), sender,
            TimeProvider.System, NullLogger<NotificationConsumer>.Instance);
        var approved = Event(Guid.NewGuid(), "ClaimApproved", "Approved", T0) with { ApprovedAmount = 7_800 };

        await consumer.ProcessAsync(approved);
        await consumer.ProcessAsync(approved);

        sender.Emails.Should().Be(1);
        using var scope = sp.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<NotificationDbContext>().Sent.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Internal_events_do_not_notify_the_claimant()
    {
        await using var sp = Services<NotificationDbContext>();
        var sender = new CountingSender();
        var consumer = new NotificationConsumer(NoConfig, sp.GetRequiredService<IServiceScopeFactory>(), sender,
            TimeProvider.System, NullLogger<NotificationConsumer>.Instance);

        await consumer.ProcessAsync(Event(Guid.NewGuid(), "ClaimAssigned", "UnderReview", T0));
        await consumer.ProcessAsync(Event(Guid.NewGuid(), "ClaimAssessed", "Assessed", T0));

        sender.Emails.Should().Be(0);
    }

    private sealed class CountingSender : INotificationSender
    {
        public int Emails { get; private set; }
        public Task SendEmailAsync(string to, string subject, string body, CancellationToken ct) { Emails++; return Task.CompletedTask; }
        public Task SendSmsAsync(string to, string body, CancellationToken ct) => Task.CompletedTask;
    }
}
