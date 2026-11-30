namespace Chubb.Domain;

public interface IDomainEvent
{
    Guid AggregateId { get; }
    DateTimeOffset OccurredAt { get; }
}

public sealed record PolicyIssued(Guid AggregateId, string PolicyNumber, string Country,
    decimal Premium, string Currency, DateTimeOffset OccurredAt) : IDomainEvent;

public sealed record PolicyCancelled(Guid AggregateId, string PolicyNumber, string Reason,
    DateTimeOffset OccurredAt) : IDomainEvent;
