namespace ClaimsPlatform.Domain;

/// <summary>
/// Aggregate root. All state transitions go through methods here so the lifecycle rules
/// live in one place and every transition emits exactly one domain event + timeline entry.
/// </summary>
public sealed class Claim
{
    public static readonly TimeSpan FirstDecisionSla = TimeSpan.FromDays(5);

    private readonly List<ClaimDomainEvent> _events = new();
    private readonly List<InformationRequest> _informationRequests = new();
    private readonly List<TimelineEntry> _timeline = new();

    public Guid Id { get; private set; }
    public string ClaimNumber { get; private set; } = default!;
    public Guid ClaimantId { get; private set; }
    public ClaimType Type { get; private set; }
    public Market Market { get; private set; }
    public string Currency { get; private set; } = default!;
    public string PolicyNumber { get; private set; } = default!;
    public DateOnly IncidentDate { get; private set; }
    public string IncidentLocation { get; private set; } = default!;
    public string Description { get; private set; } = default!;
    public decimal EstimatedLoss { get; private set; }

    public ClaimStatus Status { get; private set; }
    public Priority Priority { get; private set; }
    public Guid? AssignedOfficerId { get; private set; }

    /// <summary>Outstanding liability estimate. Drives exposure reporting. Zero once closed.</summary>
    public decimal ReserveAmount { get; private set; }
    public decimal? ApprovedAmount { get; private set; }
    public decimal? SettledAmount { get; private set; }
    public string? AssessmentNotes { get; private set; }
    public string? DecisionReason { get; private set; }
    public string? PaymentReference { get; private set; }

    public DateTimeOffset SubmittedAt { get; private set; }
    public DateTimeOffset? AssignedAt { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public DateTimeOffset? SettledAt { get; private set; }
    public DateTimeOffset SlaDueAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint Version { get; private set; }   // Postgres xmin → optimistic concurrency

    public IReadOnlyList<InformationRequest> InformationRequests => _informationRequests;
    public IReadOnlyList<TimelineEntry> Timeline => _timeline;
    public IReadOnlyList<ClaimDomainEvent> DomainEvents => _events;
    public void ClearEvents() => _events.Clear();

    public bool IsOpen => Status is not (ClaimStatus.Rejected or ClaimStatus.Settled);

    private Claim() { }

    // ---------- Claimant: report incident ----------
    public static Claim Submit(Guid claimantId, ClaimType type, Market market, string policyNumber,
        DateOnly incidentDate, string location, string description, decimal estimatedLoss,
        decimal highPriorityThreshold, DateTimeOffset now)
    {
        if (estimatedLoss <= 0) throw new DomainException("Estimated loss must be positive.");
        if (incidentDate > DateOnly.FromDateTime(now.UtcDateTime)) throw new DomainException("Incident date cannot be in the future.");

        var c = new Claim
        {
            Id = Guid.CreateVersion7(),
            ClaimNumber = $"{market}-{type.ToString()[0]}-{now:yyMMdd}-{Random.Shared.Next(10000, 99999)}",
            ClaimantId = claimantId,
            Type = type,
            Market = market,
            Currency = Markets.CurrencyOf(market),
            PolicyNumber = policyNumber.Trim().ToUpperInvariant(),
            IncidentDate = incidentDate,
            IncidentLocation = location.Trim(),
            Description = description.Trim(),
            EstimatedLoss = estimatedLoss,
            ReserveAmount = estimatedLoss,            // initial reserve = claimant's estimate until assessed
            Priority = estimatedLoss >= highPriorityThreshold ? Priority.High : Priority.Normal,
            Status = ClaimStatus.Submitted,
            SubmittedAt = now,
            SlaDueAt = now + FirstDecisionSla,
            UpdatedAt = now
        };
        c.Record(ClaimEventTypes.Submitted, claimantId, "Claim reported.", visibleToClaimant: true, now);
        return c;
    }

    // ---------- Staff: pick up / reassign ----------
    public void Assign(Guid officerId, Guid actorId, bool actorIsManager, DateTimeOffset now)
    {
        EnsureOpen();
        if (Status == ClaimStatus.Approved) throw new DomainException("Approved claims cannot be reassigned.");
        if (AssignedOfficerId is not null && !actorIsManager)
            throw new ForbiddenException("Only a manager can reassign a claim that is already owned.");
        if (!actorIsManager && officerId != actorId)
            throw new ForbiddenException("Officers can only pick up claims for themselves.");

        AssignedOfficerId = officerId;
        AssignedAt ??= now;
        if (Status == ClaimStatus.Submitted) Status = ClaimStatus.UnderReview;
        Record(ClaimEventTypes.Assigned, actorId, "A claims officer is reviewing your claim.", true, now);
    }

    // ---------- Staff: ask claimant for more info ----------
    public InformationRequest RequestInformation(Guid actorId, bool actorIsManager, string question, DateTimeOffset now)
    {
        EnsureHandler(actorId, actorIsManager);
        EnsureStatus(ClaimStatus.UnderReview, ClaimStatus.Assessed, ClaimStatus.AwaitingInformation);
        if (string.IsNullOrWhiteSpace(question)) throw new DomainException("Question is required.");

        var req = InformationRequest.Create(Id, actorId, question.Trim(), now);
        _informationRequests.Add(req);
        Status = ClaimStatus.AwaitingInformation;
        Record(ClaimEventTypes.InformationRequested, actorId, question.Trim(), true, now);
        return req;
    }

    // ---------- Claimant: respond ----------
    public void ProvideInformation(Guid claimantId, Guid requestId, string response, DateTimeOffset now)
    {
        if (claimantId != ClaimantId) throw new ForbiddenException("Not your claim.");
        var req = _informationRequests.FirstOrDefault(r => r.Id == requestId)
                  ?? throw new DomainException("Information request not found.");
        req.Answer(response, now);

        if (Status == ClaimStatus.AwaitingInformation && _informationRequests.All(r => !r.IsOpen))
        {
            Status = ClaimStatus.UnderReview;
            // SLA clock was paused while waiting on the claimant — extend it by the wait.
            SlaDueAt += now - req.RequestedAt;
        }
        Record(ClaimEventTypes.InformationProvided, claimantId, "Additional information received.", true, now);
    }

    // ---------- Staff: assessment ----------
    public void Assess(Guid actorId, bool actorIsManager, decimal reserveAmount, string notes, DateTimeOffset now)
    {
        EnsureHandler(actorId, actorIsManager);
        EnsureStatus(ClaimStatus.UnderReview, ClaimStatus.Assessed);
        if (reserveAmount < 0) throw new DomainException("Reserve cannot be negative.");

        ReserveAmount = reserveAmount;
        AssessmentNotes = notes;
        Status = ClaimStatus.Assessed;
        Record(ClaimEventTypes.Assessed, actorId, notes, visibleToClaimant: false, now, amount: reserveAmount);
    }

    // ---------- Staff: decisions ----------
    public void Approve(Guid actorId, bool actorIsManager, decimal? actorApprovalLimit, decimal amount, DateTimeOffset now)
    {
        EnsureHandler(actorId, actorIsManager);
        EnsureStatus(ClaimStatus.Assessed);
        if (amount <= 0) throw new DomainException("Approved amount must be positive.");
        if (!actorIsManager && actorApprovalLimit is { } limit && amount > limit)
            throw new ForbiddenException($"Amount exceeds your approval authority ({limit:N0} {Currency}). Escalate to a manager.");

        ApprovedAmount = amount;
        ReserveAmount = amount;            // still a liability until paid
        DecidedAt = now;
        Status = ClaimStatus.Approved;
        Record(ClaimEventTypes.Approved, actorId, $"Claim approved for {amount:N2} {Currency}.", true, now, amount);
    }

    public void Reject(Guid actorId, bool actorIsManager, string reason, DateTimeOffset now)
    {
        EnsureHandler(actorId, actorIsManager);
        EnsureStatus(ClaimStatus.UnderReview, ClaimStatus.Assessed);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException("A rejection reason is required.");

        DecisionReason = reason.Trim();
        ReserveAmount = 0;
        DecidedAt = now;
        Status = ClaimStatus.Rejected;
        Record(ClaimEventTypes.Rejected, actorId, DecisionReason, true, now);
    }

    // ---------- Staff: settlement ----------
    public void Settle(Guid actorId, bool actorIsManager, string paymentReference, DateTimeOffset now)
    {
        EnsureHandler(actorId, actorIsManager);
        EnsureStatus(ClaimStatus.Approved);
        if (string.IsNullOrWhiteSpace(paymentReference)) throw new DomainException("Payment reference is required.");

        PaymentReference = paymentReference.Trim();
        SettledAmount = ApprovedAmount;
        ReserveAmount = 0;
        SettledAt = now;
        Status = ClaimStatus.Settled;
        Record(ClaimEventTypes.Settled, actorId, $"Payment of {SettledAmount:N2} {Currency} issued.", true, now, SettledAmount);
    }

    // ---------- helpers ----------
    private void EnsureOpen()
    {
        if (!IsOpen) throw new DomainException($"Claim is {Status} and closed.");
    }

    private void EnsureStatus(params ClaimStatus[] allowed)
    {
        if (!allowed.Contains(Status))
            throw new DomainException($"Action not allowed while claim is {Status}.");
    }

    private void EnsureHandler(Guid actorId, bool actorIsManager)
    {
        EnsureOpen();
        if (!actorIsManager && AssignedOfficerId != actorId)
            throw new ForbiddenException("Only the assigned officer or a manager can act on this claim.");
    }

    private void Record(string type, Guid actorId, string? note, bool visibleToClaimant, DateTimeOffset now, decimal? amount = null)
    {
        UpdatedAt = now;
        _timeline.Add(TimelineEntry.Create(Id, type, actorId, note, visibleToClaimant, now));
        _events.Add(new ClaimDomainEvent(Guid.CreateVersion7(), type, actorId, note, amount, now));
    }
}

public sealed class InformationRequest
{
    public Guid Id { get; private set; }
    public Guid ClaimId { get; private set; }
    public Guid RequestedBy { get; private set; }
    public string Question { get; private set; } = default!;
    public DateTimeOffset RequestedAt { get; private set; }
    public string? Response { get; private set; }
    public DateTimeOffset? RespondedAt { get; private set; }
    public bool IsOpen => RespondedAt is null;

    private InformationRequest() { }

    internal static InformationRequest Create(Guid claimId, Guid by, string q, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), ClaimId = claimId, RequestedBy = by, Question = q, RequestedAt = now };

    internal void Answer(string response, DateTimeOffset now)
    {
        if (!IsOpen) throw new DomainException("This request has already been answered.");
        if (string.IsNullOrWhiteSpace(response)) throw new DomainException("Response is required.");
        Response = response.Trim();
        RespondedAt = now;
    }
}

public sealed class TimelineEntry
{
    public Guid Id { get; private set; }
    public Guid ClaimId { get; private set; }
    public string EventType { get; private set; } = default!;
    public Guid ActorId { get; private set; }
    public string? Note { get; private set; }
    public bool VisibleToClaimant { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }

    private TimelineEntry() { }

    internal static TimelineEntry Create(Guid claimId, string type, Guid actor, string? note, bool visible, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), ClaimId = claimId, EventType = type, ActorId = actor, Note = note, VisibleToClaimant = visible, OccurredAt = now };
}

public sealed record ClaimDomainEvent(Guid EventId, string EventType, Guid ActorId, string? Note, decimal? Amount, DateTimeOffset OccurredAt);

public static class ClaimEventTypes
{
    public const string Submitted = "ClaimSubmitted";
    public const string Assigned = "ClaimAssigned";
    public const string InformationRequested = "InformationRequested";
    public const string InformationProvided = "InformationProvided";
    public const string Assessed = "ClaimAssessed";
    public const string Approved = "ClaimApproved";
    public const string Rejected = "ClaimRejected";
    public const string Settled = "ClaimSettled";
}
