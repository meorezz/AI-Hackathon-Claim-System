using Chubb.Domain;

namespace Chubb.Application;

public interface IPolicyRepository
{
    Task<Policy?> GetAsync(Guid id, CancellationToken ct);
    Task<(IReadOnlyList<Policy> Items, int Total)> ListAsync(string? country, int page, int pageSize, CancellationToken ct);
    void Add(Policy policy);
}

/// <summary>Commits aggregate changes AND their domain events (outbox) in one transaction.</summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken ct);
}
