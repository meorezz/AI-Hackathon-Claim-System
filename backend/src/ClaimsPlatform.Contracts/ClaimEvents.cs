namespace ClaimsPlatform.Contracts;

public static class Topics
{
    /// <summary>All claim lifecycle events. Key = ClaimId so a claim's events stay ordered in one partition.</summary>
    public const string ClaimEvents = "claims.events.v1";

    /// <summary>Messages a consumer could not process after its retries. Inspect, fix, then replay.</summary>
    public const string ClaimEventsDeadLetter = ClaimEvents + ".dlq";
}

public static class Headers
{
    public const string MessageId = "message-id";
    public const string EventType = "event-type";
    public const string SchemaVersion = "schema-version";
}

/// <summary>
/// Published contract for every claim lifecycle event (ClaimSubmitted, ClaimAssigned, InformationRequested,
/// InformationProvided, ClaimAssessed, ClaimApproved, ClaimRejected, ClaimSettled).
///
/// Event-carried state transfer: each event carries a snapshot of the claim's current state, so
/// consumers (Notifications, Analytics) never call back into the Claims API. Additive changes only;
/// breaking changes go to a new topic version (v2).
/// </summary>
public sealed record ClaimEvent
{
    public required Guid EventId { get; init; }
    public required string EventType { get; init; }
    public required DateTimeOffset OccurredAt { get; init; }
    public required Guid ActorId { get; init; }
    public string? Note { get; init; }
    public decimal? Amount { get; init; }

    // Snapshot
    public required Guid ClaimId { get; init; }
    public required string ClaimNumber { get; init; }
    public required string ClaimType { get; init; }
    public required string Market { get; init; }
    public required string Currency { get; init; }
    public required string Status { get; init; }
    public required string Priority { get; init; }
    public required Guid ClaimantId { get; init; }
    public Guid? AssignedOfficerId { get; init; }
    public required decimal ReserveAmount { get; init; }
    public decimal? ApprovedAmount { get; init; }
    public decimal? SettledAmount { get; init; }
    public required DateTimeOffset SubmittedAt { get; init; }
    public DateTimeOffset? AssignedAt { get; init; }
    public DateTimeOffset? DecidedAt { get; init; }
    public DateTimeOffset? SettledAt { get; init; }
    public required DateTimeOffset SlaDueAt { get; init; }

    // Contact details for notifications (minimal PII; see README)
    public string? ClaimantEmail { get; init; }
    public string? ClaimantPhone { get; init; }
}
