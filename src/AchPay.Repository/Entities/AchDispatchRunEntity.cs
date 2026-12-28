using AchPay.Abstractions.Transmissions;

namespace AchPay.Repository.Entities;

internal sealed class AchDispatchRunEntity : AuditableEntity
{
    private AchDispatchRunEntity()
    {
    }

    public string RunType { get; private set; } = AchDispatchRunTypeValues.Manual;

    public string Scope { get; private set; } = AchTransmissionConstants.ScopeClient;

    public string? TargetClientId { get; private set; }

    public string? CutoffWindowKey { get; private set; }

    public string Status { get; private set; } = AchDispatchRunStatusValues.InProgress;

    public string? LockOwnerId { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public int FilesAttempted { get; private set; }

    public int FilesTransmitted { get; private set; }

    public int FilesAcknowledged { get; private set; }

    public int FilesRetryScheduled { get; private set; }

    public int FilesFailed { get; private set; }

    public string? ErrorMessage { get; private set; }

    public static AchDispatchRunEntity Create(AchDispatchRunRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        string scope = NormalizeScope(record.Scope);
        string? targetClientId = NormalizeOptionalText(record.TargetClientId, PersistenceConstants.MaxClientIdLength, nameof(record));
        if (string.Equals(scope, AchTransmissionConstants.ScopeClient, StringComparison.Ordinal) && targetClientId is null)
        {
            throw new ArgumentException("TargetClientId is required for CLIENT-scoped dispatch runs.", nameof(record));
        }

        if (string.Equals(scope, AchTransmissionConstants.ScopeAllClients, StringComparison.Ordinal) && targetClientId is not null)
        {
            throw new ArgumentException("TargetClientId must be null for ALL_CLIENTS dispatch runs.", nameof(record));
        }

        DateTimeOffset startedAt = EnsureUtc(record.StartedAtUtc, nameof(record));
        DateTimeOffset? completedAt = record.CompletedAtUtc.HasValue
            ? EnsureUtc(record.CompletedAtUtc.Value, nameof(record))
            : null;
        if (completedAt.HasValue && completedAt.Value < startedAt)
        {
            throw new ArgumentException("CompletedAt cannot precede StartedAt.", nameof(record));
        }

        ValidateNonNegative(record.FilesAttempted, nameof(record.FilesAttempted));
        ValidateNonNegative(record.FilesTransmitted, nameof(record.FilesTransmitted));
        ValidateNonNegative(record.FilesAcknowledged, nameof(record.FilesAcknowledged));
        ValidateNonNegative(record.FilesRetryScheduled, nameof(record.FilesRetryScheduled));
        ValidateNonNegative(record.FilesFailed, nameof(record.FilesFailed));

        string status = AchDispatchRunStatusValues.ToStorageValue(record.Status);
        string? cutoffWindowKey = NormalizeOptionalText(record.CutoffWindowKey, PersistenceConstants.MaxCutoffWindowKeyLength, nameof(record));
        if (string.Equals(status, AchDispatchRunStatusValues.SkippedLockUnavailable, StringComparison.Ordinal)
            && cutoffWindowKey is not null)
        {
            throw new ArgumentException("CutoffWindowKey must be null for SKIPPED_LOCK_UNAVAILABLE runs.", nameof(record));
        }

        AchDispatchRunEntity entity = new()
        {
            RunType = AchDispatchRunTypeValues.ToStorageValue(record.RunType),
            Scope = scope,
            TargetClientId = targetClientId,
            CutoffWindowKey = cutoffWindowKey,
            Status = status,
            LockOwnerId = NormalizeOptionalText(record.LockOwnerId, PersistenceConstants.MaxOwnerIdLength, nameof(record)),
            StartedAt = startedAt,
            CompletedAt = completedAt,
            FilesAttempted = record.FilesAttempted,
            FilesTransmitted = record.FilesTransmitted,
            FilesAcknowledged = record.FilesAcknowledged,
            FilesRetryScheduled = record.FilesRetryScheduled,
            FilesFailed = record.FilesFailed,
            ErrorMessage = NormalizeOptionalText(record.ErrorMessage, PersistenceConstants.MaxErrorMessageLength, nameof(record))
        };

        entity.InitializeAudit(record.Id, record.CreatedBy, record.CreatedAtUtc);
        return entity;
    }

    public void MarkCompleted(
        AchDispatchRunStatus status,
        int filesAttempted,
        int filesTransmitted,
        int filesAcknowledged,
        int filesRetryScheduled,
        int filesFailed,
        string? errorMessage,
        DateTimeOffset completedAtUtc,
        string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchDispatchRunStatusValues.InProgress, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only IN_PROGRESS dispatch runs can be completed.");
        }

        if (status is not (AchDispatchRunStatus.Completed or AchDispatchRunStatus.CompletedWithErrors or AchDispatchRunStatus.Failed))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Invalid terminal dispatch run status.");
        }

        DateTimeOffset completedAt = EnsureUtc(completedAtUtc, nameof(completedAtUtc));
        if (completedAt < StartedAt)
        {
            throw new ArgumentException("CompletedAt cannot precede StartedAt.", nameof(completedAtUtc));
        }

        ValidateNonNegative(filesAttempted, nameof(filesAttempted));
        ValidateNonNegative(filesTransmitted, nameof(filesTransmitted));
        ValidateNonNegative(filesAcknowledged, nameof(filesAcknowledged));
        ValidateNonNegative(filesRetryScheduled, nameof(filesRetryScheduled));
        ValidateNonNegative(filesFailed, nameof(filesFailed));

        Status = AchDispatchRunStatusValues.ToStorageValue(status);
        FilesAttempted = filesAttempted;
        FilesTransmitted = filesTransmitted;
        FilesAcknowledged = filesAcknowledged;
        FilesRetryScheduled = filesRetryScheduled;
        FilesFailed = filesFailed;
        ErrorMessage = NormalizeOptionalText(errorMessage, PersistenceConstants.MaxErrorMessageLength, nameof(errorMessage));
        CompletedAt = completedAt;
        MarkUpdated(actor, completedAt);
    }

    public void MarkSkippedLockUnavailable(string? errorMessage, DateTimeOffset completedAtUtc, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchDispatchRunStatusValues.InProgress, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only IN_PROGRESS dispatch runs can be marked skipped.");
        }

        DateTimeOffset completedAt = EnsureUtc(completedAtUtc, nameof(completedAtUtc));
        if (completedAt < StartedAt)
        {
            throw new ArgumentException("CompletedAt cannot precede StartedAt.", nameof(completedAtUtc));
        }

        CutoffWindowKey = null;
        Status = AchDispatchRunStatusValues.SkippedLockUnavailable;
        ErrorMessage = NormalizeOptionalText(errorMessage, PersistenceConstants.MaxErrorMessageLength, nameof(errorMessage));
        CompletedAt = completedAt;
        MarkUpdated(actor, completedAt);
    }

    public void MarkFailed(string? errorMessage, DateTimeOffset completedAtUtc, string actor)
    {
        MarkCompleted(
            AchDispatchRunStatus.Failed,
            FilesAttempted,
            FilesTransmitted,
            FilesAcknowledged,
            FilesRetryScheduled,
            FilesFailed,
            errorMessage,
            completedAtUtc,
            actor);
    }

    public AchDispatchRunRecord ToRecord()
    {
        return new AchDispatchRunRecord(
            Id,
            AchDispatchRunTypeValues.FromStorageValue(RunType),
            Scope,
            TargetClientId,
            CutoffWindowKey,
            AchDispatchRunStatusValues.FromStorageValue(Status),
            LockOwnerId,
            StartedAt,
            CompletedAt,
            FilesAttempted,
            FilesTransmitted,
            FilesAcknowledged,
            FilesRetryScheduled,
            FilesFailed,
            ErrorMessage,
            CreatedAt,
            CreatedBy,
            UpdatedAt,
            UpdatedBy);
    }

    private static string NormalizeScope(string scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        string normalized = scope.Trim().ToUpperInvariant();
        if (!string.Equals(normalized, AchTransmissionConstants.ScopeClient, StringComparison.Ordinal)
            && !string.Equals(normalized, AchTransmissionConstants.ScopeAllClients, StringComparison.Ordinal))
        {
            throw new ArgumentException("Dispatch scope must be CLIENT or ALL_CLIENTS.", nameof(scope));
        }

        return normalized;
    }

    private static string? NormalizeOptionalText(string? value, int maxLength, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return trimmed.Length <= maxLength
            ? trimmed
            : trimmed[..maxLength];
    }

    private static void ValidateNonNegative(int value, string paramName)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Count cannot be negative.");
        }
    }
}
