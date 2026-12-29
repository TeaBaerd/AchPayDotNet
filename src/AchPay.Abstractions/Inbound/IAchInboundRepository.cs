using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Pagination;

namespace AchPay.Abstractions.Inbound;

public interface IAchInboundRepository
{
    Task<AchInboundFileRecord?> FindFileByContentSha256Async(
        string clientId,
        string contentSha256,
        CancellationToken cancellationToken = default);

    Task<AchInboundFileRecord> RecordFailedFileAsync(
        AchInboundFileRecord failedFile,
        CancellationToken cancellationToken = default);

    Task<IngestAchInboundFileResult> IngestProcessedFileAtomicAsync(
        IngestAchInboundFilePackage package,
        CancellationToken cancellationToken = default);

    Task<IngestAchInboundFileResult?> GetReplayResultByFileIdAsync(
        Guid inboundFileId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<ConfirmAchSettlementsResult> ConfirmSettlementsAtomicAsync(
        string clientId,
        ConfirmAchSettlementsInput input,
        DateOnly settlementDate,
        TimeSpan advisoryLockTimeout,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default);

    Task<AchInboundFileRecord?> FindFileByIdAsync(
        Guid inboundFileId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchInboundFileRecord>> ListFilesAsync(
        string clientId,
        AchInboundFileListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchSettlementRecord?> FindSettlementByIdAsync(
        Guid settlementId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchSettlementRecord>> ListSettlementsAsync(
        string clientId,
        AchSettlementListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchReturnRecord?> FindReturnByIdAsync(
        Guid returnId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchReturnRecord>> ListReturnsAsync(
        string clientId,
        AchReturnListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchReturnRecord> ResolveReturnAsync(
        Guid returnId,
        string? resolutionNotes,
        string clientId,
        DateTimeOffset resolvedAtUtc,
        CancellationToken cancellationToken = default);

    Task<AchNotificationOfChangeRecord?> FindNocByIdAsync(
        Guid nocId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchNotificationOfChangeEncryptedRecord?> FindEncryptedNocByIdAsync(
        Guid nocId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchNotificationOfChangeRecord>> ListNocsAsync(
        string clientId,
        AchNocListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<ApplyAchNocResult> ApplyNocAtomicAsync(
        Guid nocId,
        string clientId,
        AchNocTokenMutationCommand? tokenMutation,
        string? resolutionNotes,
        DateTimeOffset appliedAtUtc,
        CancellationToken cancellationToken = default);

    Task<AchNotificationOfChangeRecord> DismissNocAsync(
        Guid nocId,
        string reason,
        string clientId,
        DateTimeOffset dismissedAtUtc,
        CancellationToken cancellationToken = default);

    Task<AchComplianceHoldRecord?> FindHoldByIdAsync(
        Guid holdId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchComplianceHoldRecord>> ListHoldsAsync(
        string clientId,
        AchComplianceHoldListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchComplianceHoldRecord>> SearchHoldsByAccountTokenAsync(
        string clientId,
        SearchAchComplianceHoldsInput input,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchComplianceHoldRecord> ReleaseHoldAsync(
        Guid holdId,
        string releaseReason,
        string clientId,
        DateTimeOffset releasedAtUtc,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AccountComplianceHoldInfo>> GetActiveHoldsAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>>> GetActiveHoldsByAccountTokensAsync(
        IReadOnlyCollection<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AchReturnRateSnapshot> GetDebitReturnRateSnapshotAsync(
        string clientId,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        CancellationToken cancellationToken = default);
}
