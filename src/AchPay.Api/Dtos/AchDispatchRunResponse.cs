namespace AchPay.Api.Dtos;

public sealed record AchDispatchRunResponse(
    Guid Id,
    string RunType,
    string Scope,
    string? TargetClientId,
    string? CutoffWindowKey,
    string Status,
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
