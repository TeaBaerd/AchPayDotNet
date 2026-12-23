namespace AchPay.Repository.Entities;

internal sealed class AchOutboxEventEntity : AuditableEntity
{
    private AchOutboxEventEntity()
    {
    }

    public string ClientId { get; private set; } = string.Empty;

    public string EventType { get; private set; } = string.Empty;

    public string AggregateType { get; private set; } = string.Empty;

    public Guid AggregateId { get; private set; }

    public string IdempotencyKey { get; private set; } = string.Empty;

    public string PayloadJson { get; private set; } = string.Empty;

    public string Status { get; private set; } = OutboxStatuses.Pending;

    public int AttemptCount { get; private set; }

    public DateTimeOffset NextAttemptAt { get; private set; }

    public DateTimeOffset? LockedUntil { get; private set; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    public static AchOutboxEventEntity Create(
        Guid id,
        string clientId,
        string eventType,
        string aggregateType,
        Guid aggregateId,
        string idempotencyKey,
        string payloadJson,
        DateTimeOffset utcNow,
        string createdBy,
        DateTimeOffset? nextAttemptAtUtc = null)
    {
        if (aggregateId == Guid.Empty)
        {
            throw new ArgumentException("Aggregate ID cannot be empty.", nameof(aggregateId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson, nameof(payloadJson));

        DateTimeOffset now = EnsureUtc(utcNow, nameof(utcNow));
        DateTimeOffset nextAttempt = nextAttemptAtUtc.HasValue
            ? EnsureUtc(nextAttemptAtUtc.Value, nameof(nextAttemptAtUtc))
            : now;

        AchOutboxEventEntity entity = new()
        {
            ClientId = NormalizeRequiredText(clientId, PersistenceConstants.MaxClientIdLength, nameof(clientId)),
            EventType = NormalizeRequiredText(eventType, PersistenceConstants.MaxEventTypeLength, nameof(eventType)),
            AggregateType = NormalizeRequiredText(aggregateType, PersistenceConstants.MaxAggregateTypeLength, nameof(aggregateType)),
            AggregateId = aggregateId,
            IdempotencyKey = NormalizeRequiredText(idempotencyKey, PersistenceConstants.MaxIdempotencyKeyLength, nameof(idempotencyKey)),
            PayloadJson = payloadJson,
            Status = OutboxStatuses.Pending,
            AttemptCount = 0,
            NextAttemptAt = nextAttempt,
            LockedUntil = null,
            ProcessedAt = null
        };

        entity.InitializeAudit(id, createdBy, now);
        return entity;
    }

    public void MarkInProgress(DateTimeOffset lockedUntilUtc, DateTimeOffset utcNow, string updatedBy)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, OutboxStatuses.Pending, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only PENDING outbox events can transition to IN_PROGRESS.");
        }

        DateTimeOffset now = EnsureUtc(utcNow, nameof(utcNow));
        DateTimeOffset lockedUntil = EnsureUtc(lockedUntilUtc, nameof(lockedUntilUtc));
        if (lockedUntil < now)
        {
            throw new ArgumentException("Lock expiration cannot be earlier than current time.", nameof(lockedUntilUtc));
        }

        Status = OutboxStatuses.InProgress;
        AttemptCount++;
        LockedUntil = lockedUntil;
        MarkUpdated(updatedBy, now);
    }

    public void MarkProcessed(DateTimeOffset utcNow, string updatedBy)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, OutboxStatuses.InProgress, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only IN_PROGRESS outbox events can transition to PROCESSED.");
        }

        DateTimeOffset now = EnsureUtc(utcNow, nameof(utcNow));
        Status = OutboxStatuses.Processed;
        LockedUntil = null;
        ProcessedAt = now;
        MarkUpdated(updatedBy, now);
    }

    public void MarkFailedForRetry(DateTimeOffset nextAttemptAtUtc, DateTimeOffset utcNow, string updatedBy)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, OutboxStatuses.InProgress, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only IN_PROGRESS outbox events can be scheduled for retry.");
        }

        DateTimeOffset now = EnsureUtc(utcNow, nameof(utcNow));
        DateTimeOffset nextAttempt = EnsureUtc(nextAttemptAtUtc, nameof(nextAttemptAtUtc));
        if (nextAttempt < now)
        {
            throw new ArgumentException("Next attempt time cannot be earlier than current time.", nameof(nextAttemptAtUtc));
        }

        Status = OutboxStatuses.Pending;
        LockedUntil = null;
        NextAttemptAt = nextAttempt;
        MarkUpdated(updatedBy, now);
    }

    public void MarkDeadLettered(DateTimeOffset utcNow, string updatedBy)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, OutboxStatuses.InProgress, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only IN_PROGRESS outbox events can transition to DEAD_LETTERED.");
        }

        DateTimeOffset now = EnsureUtc(utcNow, nameof(utcNow));
        Status = OutboxStatuses.DeadLettered;
        LockedUntil = null;
        MarkUpdated(updatedBy, now);
    }
}
