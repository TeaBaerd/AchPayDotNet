using AchPay.Abstractions.Payments;

namespace AchPay.Repository.Entities;

internal sealed class AchPaymentAddendaEntity : AuditableEntity
{
    private AchPaymentAddendaEntity()
    {
    }

    public Guid AchPaymentId { get; private set; }

    public int SequenceNumber { get; private set; }

    public string AddendaTypeCode { get; private set; } = AchPaymentLimits.DefaultAddendaTypeCode;

    public string PaymentRelatedInformation { get; private set; } = string.Empty;

    public static AchPaymentAddendaEntity Create(
        Guid id,
        Guid achPaymentId,
        int sequenceNumber,
        string addendaTypeCode,
        string paymentRelatedInformation,
        DateTimeOffset utcNow,
        string createdBy)
    {
        if (achPaymentId == Guid.Empty)
        {
            throw new ArgumentException("Payment ID cannot be empty.", nameof(achPaymentId));
        }

        if (sequenceNumber < AchPaymentLimits.MinAddendaSequenceNumber
            || sequenceNumber > AchPaymentLimits.MaxAddendaSequenceNumber)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sequenceNumber),
                sequenceNumber,
                $"Sequence number must be between {AchPaymentLimits.MinAddendaSequenceNumber} and {AchPaymentLimits.MaxAddendaSequenceNumber}.");
        }

        if (!string.Equals(addendaTypeCode, AchPaymentLimits.DefaultAddendaTypeCode, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"Addenda type code must be '{AchPaymentLimits.DefaultAddendaTypeCode}'.",
                nameof(addendaTypeCode));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(paymentRelatedInformation, nameof(paymentRelatedInformation));
        if (paymentRelatedInformation.Length > PersistenceConstants.MaxPaymentRelatedInformationLength)
        {
            throw new ArgumentException(
                $"Payment-related information must be {PersistenceConstants.MaxPaymentRelatedInformationLength} characters or fewer.",
                nameof(paymentRelatedInformation));
        }

        AchPaymentAddendaEntity entity = new()
        {
            AchPaymentId = achPaymentId,
            SequenceNumber = sequenceNumber,
            AddendaTypeCode = addendaTypeCode,
            // Preserve exact NACHA addenda characters/spacing.
            PaymentRelatedInformation = paymentRelatedInformation
        };

        entity.InitializeAudit(id, createdBy, utcNow);
        return entity;
    }
}
