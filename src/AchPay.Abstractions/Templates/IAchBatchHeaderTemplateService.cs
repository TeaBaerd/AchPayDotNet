using AchPay.Abstractions.Pagination;

namespace AchPay.Abstractions.Templates;

public interface IAchBatchHeaderTemplateService
{
    Task<AchBatchHeaderTemplateRecord> CreateAsync(
        CreateAchBatchHeaderTemplateInput input,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchBatchHeaderTemplateRecord> GetByIdAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchBatchHeaderTemplateRecord>> ListAsync(
        string clientId,
        Guid? fileHeaderTemplateId,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task SoftDeleteAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default);
}
