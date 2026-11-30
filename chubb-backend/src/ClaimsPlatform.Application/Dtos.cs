using ClaimsPlatform.Domain;

namespace ClaimsPlatform.Application;

// ---------- Auth ----------
public sealed record RegisterRequest(string Email, string Password, string FullName, string? Phone);
public sealed record LoginRequest(string Email, string Password);
public sealed record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt, UserDto User);
public sealed record UserDto(Guid Id, string Email, string FullName, UserRole Role, Market? Market, decimal? ApprovalLimit)
{
    public static UserDto From(User u) => new(u.Id, u.Email, u.FullName, u.Role, u.Market, u.ApprovalLimit);
}

// ---------- Claimant commands ----------
public sealed record SubmitClaimRequest(ClaimType Type, Market Market, string PolicyNumber, DateOnly IncidentDate,
    string IncidentLocation, string Description, decimal EstimatedLoss);
public sealed record ProvideInformationRequest(string Response);

// ---------- Staff commands ----------
public sealed record AssignClaimRequest(Guid? OfficerId);   // null = assign to me
public sealed record RequestInformationRequest(string Question);
public sealed record AssessClaimRequest(decimal ReserveAmount, string Notes);
public sealed record ApproveClaimRequest(decimal Amount);
public sealed record RejectClaimRequest(string Reason);
public sealed record SettleClaimRequest(string PaymentReference);

// ---------- Read models ----------
public sealed record ClaimSummaryDto(Guid Id, string ClaimNumber, ClaimType Type, Market Market, ClaimStatus Status,
    Priority Priority, decimal EstimatedLoss, decimal ReserveAmount, string Currency, Guid? AssignedOfficerId,
    DateTimeOffset SubmittedAt, DateTimeOffset SlaDueAt, bool SlaBreached, DateTimeOffset UpdatedAt)
{
    public static ClaimSummaryDto From(Claim c, DateTimeOffset now) => new(c.Id, c.ClaimNumber, c.Type, c.Market, c.Status,
        c.Priority, c.EstimatedLoss, c.ReserveAmount, c.Currency, c.AssignedOfficerId, c.SubmittedAt, c.SlaDueAt,
        c.IsOpen && c.Status != ClaimStatus.AwaitingInformation && now > c.SlaDueAt && c.DecidedAt is null, c.UpdatedAt);
}

public sealed record InformationRequestDto(Guid Id, string Question, DateTimeOffset RequestedAt, string? Response, DateTimeOffset? RespondedAt);
public sealed record TimelineEntryDto(string EventType, string? Note, DateTimeOffset OccurredAt);

/// <summary>
/// One DTO for both audiences; staff-only fields are null for claimants
/// (internal assessment notes and reserve figures are not shown to the claimant).
/// </summary>
public sealed record ClaimDetailDto(
    Guid Id, string ClaimNumber, ClaimType Type, Market Market, string Currency, ClaimStatus Status, Priority Priority,
    string PolicyNumber, DateOnly IncidentDate, string IncidentLocation, string Description, decimal EstimatedLoss,
    decimal? ApprovedAmount, decimal? SettledAmount, string? DecisionReason, string? PaymentReference,
    DateTimeOffset SubmittedAt, DateTimeOffset? DecidedAt, DateTimeOffset? SettledAt,
    IReadOnlyList<InformationRequestDto> InformationRequests, IReadOnlyList<TimelineEntryDto> Timeline,
    // staff-only
    Guid? AssignedOfficerId, decimal? ReserveAmount, string? AssessmentNotes, DateTimeOffset? SlaDueAt, uint Version)
{
    public static ClaimDetailDto From(Claim c, bool forStaff) => new(
        c.Id, c.ClaimNumber, c.Type, c.Market, c.Currency, c.Status, c.Priority,
        c.PolicyNumber, c.IncidentDate, c.IncidentLocation, c.Description, c.EstimatedLoss,
        c.ApprovedAmount, c.SettledAmount, c.DecisionReason, c.PaymentReference,
        c.SubmittedAt, c.DecidedAt, c.SettledAt,
        c.InformationRequests.OrderBy(r => r.RequestedAt)
            .Select(r => new InformationRequestDto(r.Id, r.Question, r.RequestedAt, r.Response, r.RespondedAt)).ToList(),
        c.Timeline.Where(t => forStaff || t.VisibleToClaimant).OrderBy(t => t.OccurredAt)
            .Select(t => new TimelineEntryDto(t.EventType, t.Note, t.OccurredAt)).ToList(),
        forStaff ? c.AssignedOfficerId : null,
        forStaff ? c.ReserveAmount : null,
        forStaff ? c.AssessmentNotes : null,
        forStaff ? c.SlaDueAt : null,
        c.Version);
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

// ---------- Workload (operational, strongly consistent) ----------
public sealed record MyWorkloadDto(
    int OpenClaims, IReadOnlyDictionary<ClaimStatus, int> ByStatus, int SlaBreached, int DueWithin24h,
    int AwaitingClaimant, int ReadyForDecision, IReadOnlyList<ClaimSummaryDto> Claims);

public sealed record OfficerLoadDto(Guid OfficerId, string OfficerName, int OpenClaims, int SlaBreached, int HighPriority,
    IReadOnlyDictionary<string, decimal> ReserveByCurrency);

public sealed record TeamWorkloadDto(Market Market, int Unassigned, int UnassignedHighPriority,
    DateTimeOffset? OldestUnassignedSubmittedAt, IReadOnlyList<OfficerLoadDto> Officers);
