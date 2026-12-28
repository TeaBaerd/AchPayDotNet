namespace AchPay.Abstractions.Transmissions;

public sealed record AchFileTransmissionRecord(
    Guid Id,
    Guid AchGeneratedFileId,
    Guid? AchDispatchRunId,
    int AttemptNumber,
    int MaxAttempts,
    string TransportType,
    AchTransmissionStatus Status,
    string? OdfiReferenceId,
    string? AcknowledgmentCode,
    int? HttpStatusCode,
    string? ErrorCode,
    string? ErrorMessage,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    DateTimeOffset? AcknowledgedAtUtc,
    DateTimeOffset? NextRetryAtUtc,
    DateTimeOffset? LastAckPolledAtUtc,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy,
    DateTimeOffset UpdatedAtUtc,
    string UpdatedBy);
