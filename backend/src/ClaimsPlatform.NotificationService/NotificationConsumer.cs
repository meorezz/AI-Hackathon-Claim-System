using ClaimsPlatform.Contracts;
using ClaimsPlatform.Messaging;
using Microsoft.EntityFrameworkCore;

namespace ClaimsPlatform.NotificationService;

/// <summary>Schema "notifications": its own idempotency ledger and a log of what was sent.</summary>
public sealed class NotificationDbContext(DbContextOptions<NotificationDbContext> o) : DbContext(o)
{
    public DbSet<SentNotification> Sent => Set<SentNotification>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema("notifications");
        b.Entity<SentNotification>(e =>
        {
            e.ToTable("sent_notifications");
            e.HasKey(x => x.EventId);    // one notification per event = idempotency
            e.Property(x => x.EventId).ValueGeneratedNever();
        });
    }
}

public sealed class SentNotification
{
    public Guid EventId { get; set; }
    public Guid ClaimId { get; set; }
    public string Channel { get; set; } = default!;
    public string Recipient { get; set; } = default!;
    public string Subject { get; set; } = default!;
    public DateTimeOffset SentAt { get; set; }
}

public interface INotificationSender
{
    Task SendEmailAsync(string to, string subject, string body, CancellationToken ct);
    Task SendSmsAsync(string to, string body, CancellationToken ct);
}

public sealed class LoggingNotificationSender(ILogger<LoggingNotificationSender> log) : INotificationSender
{
    public Task SendEmailAsync(string to, string subject, string body, CancellationToken ct)
    {
        log.LogInformation("EMAIL to {To}: {Subject} | {Body}", to, subject, body);
        return Task.CompletedTask;
    }
    public Task SendSmsAsync(string to, string body, CancellationToken ct)
    {
        log.LogInformation("SMS to {To}: {Body}", to, body);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Tells claimants about the moments they care about. Internal steps (assignment, assessment) are not sent
/// to claimants. This consumer runs on its own: if it is down, claims still process, and the
/// notifications go out when it catches up.
/// </summary>
public sealed class NotificationConsumer(IConfiguration config, IServiceScopeFactory scopes, INotificationSender sender,
    TimeProvider clock, ILogger<NotificationConsumer> log) : ClaimEventConsumer(config, log)
{
    protected override string GroupId => "notification-service";

    protected override async Task HandleAsync(ClaimEvent e, CancellationToken ct)
    {
        var message = Compose(e);
        if (message is null || e.ClaimantEmail is null) return;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        if (await db.Sent.AnyAsync(s => s.EventId == e.EventId, ct)) return;   // duplicate delivery

        var (subject, body) = message.Value;
        await sender.SendEmailAsync(e.ClaimantEmail, subject, body, ct);
        if (e.ClaimantPhone is not null) await sender.SendSmsAsync(e.ClaimantPhone, $"{subject}. {body}", ct);

        db.Sent.Add(new SentNotification
        {
            EventId = e.EventId, ClaimId = e.ClaimId, Channel = e.ClaimantPhone is null ? "email" : "email+sms",
            Recipient = e.ClaimantEmail, Subject = subject, SentAt = clock.GetUtcNow()
        });
        await db.SaveChangesAsync(ct);
    }

    private static (string Subject, string Body)? Compose(ClaimEvent e) => e.EventType switch
    {
        "ClaimSubmitted" => ($"Claim {e.ClaimNumber} received",
            "We've received your claim. You can track its progress online at any time."),
        "InformationRequested" => ($"Action needed on claim {e.ClaimNumber}",
            $"Your claims officer needs more information: \"{e.Note}\". Please respond in the app."),
        "ClaimApproved" => ($"Claim {e.ClaimNumber} approved",
            $"Good news: your claim has been approved for {e.ApprovedAmount:N2} {e.Currency}. Payment will follow shortly."),
        "ClaimRejected" => ($"Decision on claim {e.ClaimNumber}",
            $"We're unable to accept your claim. Reason: {e.Note}"),
        "ClaimSettled" => ($"Payment issued for claim {e.ClaimNumber}",
            $"{e.SettledAmount:N2} {e.Currency} has been paid. Your claim is now closed."),
        _ => null
    };
}
