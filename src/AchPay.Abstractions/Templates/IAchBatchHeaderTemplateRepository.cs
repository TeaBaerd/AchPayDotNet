using AchPay.Abstractions.Pagination;

namespace AchPay.Abstractions.Templates;

public interface IAchBatchHeaderTemplateRepository
{
    Task CreateAsync(
        AchBatchHeaderTemplateRecord record,
        CancellationToken cancellationToken = default);

    Task<AchBatchHeaderTemplateRecord?> FindByIdAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<bool> HasActiveForFileHeaderTemplateAsync(
        Guid fileHeaderTemplateId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchBatchHeaderTemplateRecord>> ListAsync(
        string clientId,
        Guid? fileHeaderTemplateId,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<bool> TrySoftDeleteAsync(
        Guid templateId,
        string clientId,
        DateTimeOffset removedAtUtc,
        CancellationToken cancellationToken = default);
}
