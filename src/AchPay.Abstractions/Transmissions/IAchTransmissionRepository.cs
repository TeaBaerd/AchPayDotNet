using AchPay.Abstractions.Pagination;

namespace AchPay.Abstractions.Transmissions;

public interface IAchTransmissionRepository
{
    Task<AchDispatchRunRecord> CreateDispatchRunAsync(
        AchDispatchRunRecord run,
        CancellationToken cancellationToken = default);

    Task<AchDispatchRunRecord> CompleteDispatchRunAsync(
        Guid dispatchRunId,
        AchDispatchRunStatus status,
        int filesAttempted,
        int filesTransmitted,
        int filesAcknowledged,
        int filesRetryScheduled,
        int filesFailed,
        string? errorMessage,
        DateTimeOffset completedAtUtc,
        string actor,
        CancellationToken cancellationToken = default);

    Task<bool> HasCutoffWindowExecutedAsync(
        string cutoffWindowKey,
        CancellationToken cancellationToken = default);

    Task<AchDispatchRunRecord?> FindDispatchRunByIdAsync(
        Guid dispatchRunId,
        string? requiredClientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchDispatchRunRecord>> ListDispatchRunsAsync(
        string? requiredClientId,
        AchDispatchRunListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> ListEligibleGeneratedFileIdsAsync(
        string? clientIdFilter,
        Guid? fileHeaderTemplateIdFilter,
        DateOnly? maxEffectiveEntryDateInclusive,
        int maxCount,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> ListDueRetryFileIdsAsync(
        DateTimeOffset asOfUtc,
        int maxCount,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AchFileTransmissionRecord>> ListPendingAcknowledgmentTransmissionsAsync(
        int maxCount,
        CancellationToken cancellationToken = default);

    Task<AchTransmissionClaimResult> ClaimFileForTransmissionAsync(
        Guid fileId,
        Guid? dispatchRunId,
        string transportType,
        int maxAttempts,
        bool requireRetryScheduled,
        string? requiredClientId,
        string actor,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default);

    Task<AchFileTransmissionRecord> CompleteTransmissionAttemptAsync(
        AchTransmissionCompletionCommand command,
        CancellationToken cancellationToken = default);

    Task<AchFileTransmissionRecord> ApplyAcknowledgmentDecisionAsync(
        Guid transmissionId,
        string? requiredClientId,
        AchAcknowledgmentDecisionCommand command,
        CancellationToken cancellationToken = default);

    Task TouchAcknowledgmentPolledAsync(
        Guid transmissionId,
        DateTimeOffset polledAtUtc,
        string actor,
        CancellationToken cancellationToken = default);

    Task<AchStaleRecoveryResult> RecoverStaleWorkAsync(
        DateTimeOffset staleTransmissionBeforeUtc,
        DateTimeOffset staleDispatchRunBeforeUtc,
        DateTimeOffset utcNow,
        string actor,
        CancellationToken cancellationToken = default);

    Task<AchFileTransmissionRecord?> FindTransmissionByIdAsync(
        Guid transmissionId,
        string? requiredClientId,
        CancellationToken cancellationToken = default);

    Task<string?> FindFileNameAsync(
        Guid fileId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchFileTransmissionRecord>> ListTransmissionsAsync(
        string? requiredClientId,
        AchTransmissionListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);

    Task<AchTransmittedFileArchiveRecord?> FindArchiveByIdAsync(
        Guid archiveId,
        string? requiredClientId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AchTransmittedFileArchiveRecord>> ListArchivesAsync(
        string? requiredClientId,
        AchTransmittedFileArchiveListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default);
}
