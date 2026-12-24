using AchPay.Abstractions.Pagination;

namespace AchPay.Abstractions.Templates;

public interface IAchFileHeaderTemplateService
{
    Task<AchFileHeaderTemplateRecord> CreateAsync(
        CreateAchFileHeaderTemplateInput input,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchFileHeaderTemplateRecord> GetByIdAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchFileHeaderTemplateRecord>> ListAsync(
        string clientId,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task SoftDeleteAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default);
}
