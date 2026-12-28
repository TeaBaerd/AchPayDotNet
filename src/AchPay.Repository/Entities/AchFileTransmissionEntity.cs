using AchPay.Abstractions.Transmissions;

namespace AchPay.Repository.Entities;

internal sealed class AchFileTransmissionEntity : AuditableEntity
{
    private AchFileTransmissionEntity()
    {
    }

    public Guid AchGeneratedFileId { get; private set; }

    public Guid? AchDispatchRunId { get; private set; }

    public int AttemptNumber { get; private set; }

    public int MaxAttempts { get; private set; }

    public string TransportType { get; private set; } = OdfiTransportTypeValues.LocalMock;

    public string Status { get; private set; } = AchTransmissionStatusValues.InProgress;

    public string? OdfiReferenceId { get; private set; }

    public string? AcknowledgmentCode { get; private set; }

    public int? HttpStatusCode { get; private set; }

    public string? ErrorCode { get; private set; }

    public string? ErrorMessage { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset? AcknowledgedAt { get; private set; }

    public DateTimeOffset? NextRetryAt { get; private set; }

    public DateTimeOffset? LastAckPolledAt { get; private set; }

    public static AchFileTransmissionEntity CreateInProgress(
        Guid id,
        Guid achGeneratedFileId,
        Guid? achDispatchRunId,
        int attemptNumber,
        int maxAttempts,
        string transportType,
        DateTimeOffset startedAtUtc,
        string fileOwnerClientId,
        string actor)
    {
        if (achGeneratedFileId == Guid.Empty)
        {
            throw new ArgumentException("Generated file ID cannot be empty.", nameof(achGeneratedFileId));
        }

        if (achDispatchRunId == Guid.Empty)
        {
            throw new ArgumentException("Dispatch run ID cannot be empty GUID.", nameof(achDispatchRunId));
        }

        if (attemptNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(attemptNumber), attemptNumber, "Attempt number must be at least 1.");
        }

        if (maxAttempts < 1 || attemptNumber > maxAttempts)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), maxAttempts, "Max attempts must be >= attempt number and >= 1.");
        }

        DateTimeOffset startedAt = EnsureUtc(startedAtUtc, nameof(startedAtUtc));

        AchFileTransmissionEntity entity = new()
        {
            AchGeneratedFileId = achGeneratedFileId,
            AchDispatchRunId = achDispatchRunId,
            AttemptNumber = attemptNumber,
            MaxAttempts = maxAttempts,
            TransportType = OdfiTransportTypeValues.Normalize(transportType),
            Status = AchTransmissionStatusValues.InProgress,
            StartedAt = startedAt
        };

        entity.InitializeAudit(id, fileOwnerClientId, startedAt);
        entity.MarkUpdated(actor, startedAt);
        return entity;
    }

    public void MarkPendingAck(
        string? odfiReferenceId,
        string? acknowledgmentCode,
        int? httpStatusCode,
        DateTimeOffset completedAtUtc,
        string actor)
    {
        EnsureInProgress();
        ValidateHttpStatusCode(httpStatusCode);
        DateTimeOffset completedAt = EnsureValidCompletionTime(completedAtUtc);

        Status = AchTransmissionStatusValues.PendingAck;
        OdfiReferenceId = TruncateOptional(odfiReferenceId, PersistenceConstants.MaxOdfiReferenceIdLength);
        AcknowledgmentCode = TruncateOptional(acknowledgmentCode, PersistenceConstants.MaxAcknowledgmentCodeLength);
        HttpStatusCode = httpStatusCode;
        ErrorCode = null;
        ErrorMessage = null;
        NextRetryAt = null;
        CompletedAt = completedAt;
        MarkUpdated(actor, completedAt);
    }

    public void MarkAcknowledged(
        string? odfiReferenceId,
        string? acknowledgmentCode,
        int? httpStatusCode,
        DateTimeOffset acknowledgedAtUtc,
        string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchTransmissionStatusValues.InProgress, StringComparison.Ordinal)
            && !string.Equals(Status, AchTransmissionStatusValues.PendingAck, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only IN_PROGRESS or PENDING_ACK transmissions can transition to ACKNOWLEDGED.");
        }

        ValidateHttpStatusCode(httpStatusCode);
        DateTimeOffset ackAt = EnsureValidCompletionTime(acknowledgedAtUtc);

        Status = AchTransmissionStatusValues.Acknowledged;
        OdfiReferenceId = TruncateOptional(odfiReferenceId, PersistenceConstants.MaxOdfiReferenceIdLength) ?? OdfiReferenceId;
        AcknowledgmentCode = TruncateOptional(acknowledgmentCode, PersistenceConstants.MaxAcknowledgmentCodeLength) ?? AcknowledgmentCode;
        if (httpStatusCode.HasValue)
        {
            HttpStatusCode = httpStatusCode;
        }

        ErrorCode = null;
        ErrorMessage = null;
        NextRetryAt = null;
        CompletedAt ??= ackAt;
        AcknowledgedAt = ackAt;
        MarkUpdated(actor, ackAt);
    }

    public void MarkRetryScheduled(
        string? errorCode,
        string? errorMessage,
        int? httpStatusCode,
        DateTimeOffset nextRetryAtUtc,
        DateTimeOffset completedAtUtc,
        string actor)
    {
        EnsureInProgress();
        ValidateHttpStatusCode(httpStatusCode);
        DateTimeOffset completedAt = EnsureValidCompletionTime(completedAtUtc);
        DateTimeOffset nextRetryAt = EnsureUtc(nextRetryAtUtc, nameof(nextRetryAtUtc));
        if (nextRetryAt < completedAt)
        {
            throw new ArgumentException("NextRetryAt cannot precede CompletedAt.", nameof(nextRetryAtUtc));
        }

        Status = AchTransmissionStatusValues.RetryScheduled;
        HttpStatusCode = httpStatusCode;
        ErrorCode = TruncateOptional(errorCode, PersistenceConstants.MaxErrorCodeLength);
        ErrorMessage = TruncateOptional(errorMessage, PersistenceConstants.MaxErrorMessageLength);
        NextRetryAt = nextRetryAt;
        CompletedAt = completedAt;
        MarkUpdated(actor, completedAt);
    }

    public void MarkRejected(
        string? odfiReferenceId,
        string? acknowledgmentCode,
        string? errorCode,
        string? errorMessage,
        int? httpStatusCode,
        DateTimeOffset completedAtUtc,
        string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchTransmissionStatusValues.InProgress, StringComparison.Ordinal)
            && !string.Equals(Status, AchTransmissionStatusValues.PendingAck, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only IN_PROGRESS or PENDING_ACK transmissions can transition to REJECTED.");
        }

        ValidateHttpStatusCode(httpStatusCode);
        DateTimeOffset completedAt = EnsureValidCompletionTime(completedAtUtc);

        Status = AchTransmissionStatusValues.Rejected;
        OdfiReferenceId = TruncateOptional(odfiReferenceId, PersistenceConstants.MaxOdfiReferenceIdLength) ?? OdfiReferenceId;
        AcknowledgmentCode = TruncateOptional(acknowledgmentCode, PersistenceConstants.MaxAcknowledgmentCodeLength) ?? AcknowledgmentCode;
        if (httpStatusCode.HasValue)
        {
            HttpStatusCode = httpStatusCode;
        }

        ErrorCode = TruncateOptional(errorCode, PersistenceConstants.MaxErrorCodeLength);
        ErrorMessage = TruncateOptional(errorMessage, PersistenceConstants.MaxErrorMessageLength);
        NextRetryAt = null;
        CompletedAt ??= completedAt;
        MarkUpdated(actor, completedAt);
    }

    public void MarkFailed(
        string? errorCode,
        string? errorMessage,
        int? httpStatusCode,
        DateTimeOffset completedAtUtc,
        string actor)
    {
        EnsureInProgress();
        ValidateHttpStatusCode(httpStatusCode);
        DateTimeOffset completedAt = EnsureValidCompletionTime(completedAtUtc);

        Status = AchTransmissionStatusValues.Failed;
        HttpStatusCode = httpStatusCode;
        ErrorCode = TruncateOptional(errorCode, PersistenceConstants.MaxErrorCodeLength);
        ErrorMessage = TruncateOptional(errorMessage, PersistenceConstants.MaxErrorMessageLength);
        NextRetryAt = null;
        CompletedAt = completedAt;
        MarkUpdated(actor, completedAt);
    }

    public void TouchAckPolled(DateTimeOffset polledAtUtc, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchTransmissionStatusValues.PendingAck, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only PENDING_ACK transmissions can update LastAckPolledAt.");
        }

        DateTimeOffset polledAt = EnsureUtc(polledAtUtc, nameof(polledAtUtc));
        LastAckPolledAt = polledAt;
        MarkUpdated(actor, polledAt);
    }

    public AchFileTransmissionRecord ToRecord()
    {
        return new AchFileTransmissionRecord(
            Id,
            AchGeneratedFileId,
            AchDispatchRunId,
            AttemptNumber,
            MaxAttempts,
            TransportType,
            AchTransmissionStatusValues.FromStorageValue(Status),
            OdfiReferenceId,
            AcknowledgmentCode,
            HttpStatusCode,
            ErrorCode,
            ErrorMessage,
            StartedAt,
            CompletedAt,
            AcknowledgedAt,
            NextRetryAt,
            LastAckPolledAt,
            CreatedAt,
            CreatedBy,
            UpdatedAt,
            UpdatedBy);
    }

    private void EnsureInProgress()
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchTransmissionStatusValues.InProgress, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only IN_PROGRESS transmissions can be completed.");
        }
    }

    private DateTimeOffset EnsureValidCompletionTime(DateTimeOffset utcTime)
    {
        DateTimeOffset normalized = EnsureUtc(utcTime, nameof(utcTime));
        if (normalized < StartedAt)
        {
            throw new ArgumentException("Completion time cannot precede StartedAt.", nameof(utcTime));
        }

        return normalized;
    }

    private static void ValidateHttpStatusCode(int? statusCode)
    {
        if (statusCode.HasValue && (statusCode.Value < 100 || statusCode.Value > 599))
        {
            throw new ArgumentOutOfRangeException(nameof(statusCode), statusCode.Value, "HTTP status code must be between 100 and 599.");
        }
    }

    private static string? TruncateOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
