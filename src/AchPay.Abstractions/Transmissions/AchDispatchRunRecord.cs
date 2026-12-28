namespace AchPay.Abstractions.Transmissions;

public sealed record AchDispatchRunRecord(
    Guid Id,
    AchDispatchRunType RunType,
    string Scope,
    string? TargetClientId,
    string? CutoffWindowKey,
    AchDispatchRunStatus Status,
    string? LockOwnerId,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    int FilesAttempted,
    int FilesTransmitted,
    int FilesAcknowledged,
    int FilesRetryScheduled,
    int FilesFailed,
    string? ErrorMessage,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy,
    DateTimeOffset UpdatedAtUtc,
    string UpdatedBy);
