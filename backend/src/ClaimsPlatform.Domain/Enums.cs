namespace ClaimsPlatform.Domain;

public enum ClaimType { Motor, Property }

/// <summary>The six APAC markets in scope.</summary>
public enum Market { SG, MY, TH, ID, HK, PH }

public enum ClaimStatus
{
    Submitted,            // reported by claimant, sitting in the market queue
    UnderReview,          // picked up by an officer
    AwaitingInformation,  // officer asked claimant for more info; SLA clock paused
    Assessed,             // officer set reserve + recommendation
    Approved,             // liability accepted, payment pending
    Rejected,             // terminal
    Settled               // paid, terminal
}

public enum UserRole { Claimant, ClaimsOfficer, ClaimsManager }

public enum Priority { Normal, High }

public static class Markets
{
    public static string CurrencyOf(Market m) => m switch
    {
        Market.SG => "SGD", Market.MY => "MYR", Market.TH => "THB",
        Market.ID => "IDR", Market.HK => "HKD", Market.PH => "PHP",
        _ => throw new ArgumentOutOfRangeException(nameof(m))
    };
}

public sealed class DomainException(string message) : Exception(message);
public sealed class ForbiddenException(string message) : Exception(message);
