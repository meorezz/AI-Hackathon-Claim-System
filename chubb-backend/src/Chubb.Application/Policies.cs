using System.Text.Json;
using Chubb.Domain;
using FluentValidation;
using Microsoft.Extensions.Caching.Distributed;

namespace Chubb.Application;

public sealed record IssuePolicyRequest(string HolderName, string ProductCode, string Country,
    decimal Premium, string Currency, DateOnly StartDate, DateOnly EndDate);

public sealed record CancelPolicyRequest(string Reason);

public sealed record PolicyDto(Guid Id, string PolicyNumber, string HolderName, string ProductCode,
    string Country, decimal Premium, string Currency, string Status, DateOnly StartDate, DateOnly EndDate)
{
    public static PolicyDto From(Policy p) => new(p.Id, p.PolicyNumber, p.HolderName, p.ProductCode,
        p.Country, p.Premium, p.Currency, p.Status.ToString(), p.StartDate, p.EndDate);
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

public sealed class IssuePolicyValidator : AbstractValidator<IssuePolicyRequest>
{
    private static readonly HashSet<string> ApacMarkets =
        ["AU", "NZ", "SG", "MY", "TH", "ID", "PH", "VN", "HK", "TW", "KR", "JP", "IN", "CN"];

    public IssuePolicyValidator()
    {
        RuleFor(x => x.HolderName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ProductCode).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Country).Must(c => ApacMarkets.Contains(c.ToUpperInvariant()))
            .WithMessage("Country must be a supported APAC market.");
        RuleFor(x => x.Premium).GreaterThan(0);
        RuleFor(x => x.Currency).Length(3);
        RuleFor(x => x.EndDate).GreaterThan(x => x.StartDate);
    }
}

public sealed class PolicyService(IPolicyRepository repo, IUnitOfWork uow, IDistributedCache cache, TimeProvider clock)
{
    private static string Key(Guid id) => $"policy:{id}";
    private static readonly DistributedCacheEntryOptions CacheTtl = new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5) };

    public async Task<PolicyDto> IssueAsync(IssuePolicyRequest r, CancellationToken ct)
    {
        var policy = Policy.Issue(r.HolderName, r.ProductCode, r.Country, r.Premium, r.Currency, r.StartDate, r.EndDate, clock);
        repo.Add(policy);
        await uow.SaveChangesAsync(ct);   // policy row + outbox row, atomically
        return PolicyDto.From(policy);
    }

    public async Task<PolicyDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var cached = await cache.GetStringAsync(Key(id), ct);
        if (cached is not null) return JsonSerializer.Deserialize<PolicyDto>(cached);

        var policy = await repo.GetAsync(id, ct);
        if (policy is null) return null;
        var dto = PolicyDto.From(policy);
        await cache.SetStringAsync(Key(id), JsonSerializer.Serialize(dto), CacheTtl, ct);
        return dto;
    }

    public async Task<PagedResult<PolicyDto>> ListAsync(string? country, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var (items, total) = await repo.ListAsync(country, page, pageSize, ct);
        return new(items.Select(PolicyDto.From).ToList(), page, pageSize, total);
    }

    public async Task<PolicyDto?> CancelAsync(Guid id, string reason, CancellationToken ct)
    {
        var policy = await repo.GetAsync(id, ct);
        if (policy is null) return null;
        policy.Cancel(reason, clock);
        await uow.SaveChangesAsync(ct);
        await cache.RemoveAsync(Key(id), ct);
        return PolicyDto.From(policy);
    }
}
