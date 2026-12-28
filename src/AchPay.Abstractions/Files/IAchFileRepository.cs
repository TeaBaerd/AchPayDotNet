using AchPay.Abstractions.Pagination;

namespace AchPay.Abstractions.Files;

public interface IAchFileRepository
{
    Task<GenerateAchFilesResult> GenerateAtomicAsync(
        string clientId,
        DateOnly fileCreationDateEastern,
        DateOnly? effectiveEntryDateFilter,
        bool? sameDayFilter,
        Guid? achFileHeaderTemplateIdFilter,
        TimeSpan advisoryLockTimeout,
        Func<AchFileGenerationSnapshot, CancellationToken, Task<AchFileGenerationPlan>> planBuilder,
        Func<IReadOnlyList<AchGeneratedFileRecord>, CancellationToken, Task> onRollbackCleanupAsync,
        CancellationToken cancellationToken = default);

    Task<AchGeneratedFileDetailRecord?> FindFileByIdAsync(
        Guid fileId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchGeneratedFileRecord>> ListFilesAsync(
        string clientId,
        AchFileListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchFileTraceMappingRecord>?> ListTraceMappingsAsync(
        Guid fileId,
        string clientId,
        AchFileTraceMappingListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchBatchRecord?> FindBatchByIdAsync(
        Guid batchId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchBatchRecord>> ListBatchesAsync(
        string clientId,
        AchBatchListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);
}
