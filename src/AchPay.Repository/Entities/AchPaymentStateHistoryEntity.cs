namespace AchPay.Repository.Entities;

internal sealed class AchPaymentStateHistoryEntity : AuditableEntity
{
    private AchPaymentStateHistoryEntity()
    {
    }

    public Guid AchPaymentId { get; private set; }

    public int SequenceNumber { get; private set; }

    public string? FromStatus { get; private set; }

    public string ToStatus { get; private set; } = AchPaymentStatusValues.Pending;

    public string? Reason { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public string Actor { get; private set; } = string.Empty;

    public static AchPaymentStateHistoryEntity Create(
        Guid id,
        Guid achPaymentId,
        int sequenceNumber,
        string? fromStatus,
        string toStatus,
        string? reason,
        DateTimeOffset occurredAtUtc,
        string actor,
        string createdBy)
    {
        if (achPaymentId == Guid.Empty)
        {
            throw new ArgumentException("Payment ID cannot be empty.", nameof(achPaymentId));
        }

        if (sequenceNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sequenceNumber), sequenceNumber, "Sequence number must be at least 1.");
        }

        string? normalizedFromStatus = fromStatus is null
            ? null
            : NormalizeRequiredText(fromStatus, PersistenceConstants.MaxStatusLength, nameof(fromStatus));

        string normalizedToStatus = NormalizeRequiredText(toStatus, PersistenceConstants.MaxStatusLength, nameof(toStatus));

        if (normalizedFromStatus is not null
            && string.Equals(normalizedFromStatus, normalizedToStatus, StringComparison.Ordinal))
        {
            throw new ArgumentException("FromStatus and ToStatus must differ.", nameof(toStatus));
        }

        if (reason is not null && reason.Length > PersistenceConstants.MaxCancellationReasonLength)
        {
            throw new ArgumentException(
                $"Reason must be {PersistenceConstants.MaxCancellationReasonLength} characters or fewer.",
                nameof(reason));
        }

        DateTimeOffset occurredAt = EnsureUtc(occurredAtUtc, nameof(occurredAtUtc));
        string normalizedActor = NormalizeActor(actor, nameof(actor));

        AchPaymentStateHistoryEntity entity = new()
        {
            AchPaymentId = achPaymentId,
            SequenceNumber = sequenceNumber,
            FromStatus = normalizedFromStatus,
            ToStatus = normalizedToStatus,
            Reason = reason,
            OccurredAt = occurredAt,
            Actor = normalizedActor
        };

        entity.InitializeAudit(id, createdBy, occurredAt);
        return entity;
    }
}
