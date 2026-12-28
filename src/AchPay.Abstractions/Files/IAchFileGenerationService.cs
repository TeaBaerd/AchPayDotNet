using AchPay.Abstractions.Pagination;

namespace AchPay.Abstractions.Files;

public interface IAchFileGenerationService
{
    Task<GenerateAchFilesResult> GenerateAsync(
        GenerateAchFilesInput input,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchGeneratedFileDetailRecord> GetFileByIdAsync(
        Guid fileId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchGeneratedFileRecord>> ListFilesAsync(
        string clientId,
        AchFileListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchFileTraceMappingRecord>> ListTraceMappingsAsync(
        Guid fileId,
        string clientId,
        AchFileTraceMappingListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchBatchRecord> GetBatchByIdAsync(
        Guid batchId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchBatchRecord>> ListBatchesAsync(
        string clientId,
        AchBatchListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);
}
