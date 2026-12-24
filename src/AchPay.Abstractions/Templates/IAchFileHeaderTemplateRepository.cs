using AchPay.Abstractions.Pagination;

namespace AchPay.Abstractions.Templates;

public interface IAchFileHeaderTemplateRepository
{
    Task CreateAsync(
        AchFileHeaderTemplateRecord record,
        CancellationToken cancellationToken = default);

    Task<AchFileHeaderTemplateRecord?> FindByIdAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsActiveForClientAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchFileHeaderTemplateRecord>> ListAsync(
        string clientId,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<bool> TrySoftDeleteAsync(
        Guid templateId,
        string clientId,
        DateTimeOffset removedAtUtc,
        CancellationToken cancellationToken = default);
}
