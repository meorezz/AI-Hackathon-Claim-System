namespace Chubb.Domain;

public enum PolicyStatus { Draft, Active, Cancelled }

public sealed class Policy
{
    private readonly List<IDomainEvent> _events = new();

    public Guid Id { get; private set; }
    public string PolicyNumber { get; private set; } = default!;
    public string HolderName { get; private set; } = default!;
    public string ProductCode { get; private set; } = default!;
    public string Country { get; private set; } = default!;   // APAC market, ISO-3166 alpha-2
    public decimal Premium { get; private set; }
    public string Currency { get; private set; } = default!;
    public PolicyStatus Status { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public uint Version { get; private set; }                   // optimistic concurrency (xmin)

    public IReadOnlyList<IDomainEvent> DomainEvents => _events;
    public void ClearEvents() => _events.Clear();

    private Policy() { }

    public static Policy Issue(string holderName, string productCode, string country,
        decimal premium, string currency, DateOnly start, DateOnly end, TimeProvider clock)
    {
        if (string.IsNullOrWhiteSpace(holderName)) throw new DomainException("Holder name is required.");
        if (premium <= 0) throw new DomainException("Premium must be positive.");
        if (end <= start) throw new DomainException("End date must be after start date.");

        var p = new Policy
        {
            Id = Guid.CreateVersion7(),
            PolicyNumber = $"{country.ToUpperInvariant()}-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(100000, 999999)}",
            HolderName = holderName.Trim(),
            ProductCode = productCode.ToUpperInvariant(),
            Country = country.ToUpperInvariant(),
            Premium = premium,
            Currency = currency.ToUpperInvariant(),
            Status = PolicyStatus.Active,
            StartDate = start,
            EndDate = end,
            CreatedAt = clock.GetUtcNow()
        };
        p._events.Add(new PolicyIssued(p.Id, p.PolicyNumber, p.Country, p.Premium, p.Currency, p.CreatedAt));
        return p;
    }

    public void Cancel(string reason, TimeProvider clock)
    {
        if (Status == PolicyStatus.Cancelled) throw new DomainException("Policy already cancelled.");
        Status = PolicyStatus.Cancelled;
        _events.Add(new PolicyCancelled(Id, PolicyNumber, reason, clock.GetUtcNow()));
    }
}

public sealed class DomainException(string message) : Exception(message);
