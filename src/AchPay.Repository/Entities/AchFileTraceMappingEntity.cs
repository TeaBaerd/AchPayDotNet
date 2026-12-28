using AchPay.Abstractions.Files;
using AchPay.Abstractions.Payments;

namespace AchPay.Repository.Entities;

internal sealed class AchFileTraceMappingEntity : AuditableEntity
{
    private AchFileTraceMappingEntity()
    {
    }

    public Guid AchGeneratedFileId { get; private set; }

    public Guid AchBatchId { get; private set; }

    public Guid AchPaymentId { get; private set; }

    public string TraceNumber { get; private set; } = string.Empty;

    public int BatchNumber { get; private set; }

    public int EntrySequenceNumber { get; private set; }

    public string TransactionCode { get; private set; } = string.Empty;

    public string Direction { get; private set; } = AchPaymentDirectionValues.Debit;

    public long AmountCents { get; private set; }

    public DateOnly EffectiveEntryDate { get; private set; }

    public int AddendaCount { get; private set; }

    public static AchFileTraceMappingEntity Create(AchFileTraceMappingRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.AchGeneratedFileId == Guid.Empty)
        {
            throw new ArgumentException("Generated file ID cannot be empty.", nameof(record));
        }

        if (record.AchBatchId == Guid.Empty)
        {
            throw new ArgumentException("Batch ID cannot be empty.", nameof(record));
        }

        if (record.AchPaymentId == Guid.Empty)
        {
            throw new ArgumentException("Payment ID cannot be empty.", nameof(record));
        }

        if (string.IsNullOrEmpty(record.TraceNumber)
            || record.TraceNumber.Length != PersistenceConstants.TraceNumberLength
            || !record.TraceNumber.All(char.IsAsciiDigit))
        {
            throw new ArgumentException("TraceNumber must be exactly 15 ASCII digits.", nameof(record));
        }

        if (record.BatchNumber < 1 || record.BatchNumber > 9_999_999)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.BatchNumber, "Batch number must be between 1 and 9,999,999.");
        }

        if (record.EntrySequenceNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.EntrySequenceNumber, "Entry sequence number must be at least 1.");
        }

        if (record.AmountCents < 0 || record.AmountCents > AchPaymentLimits.MaxLiveAmountCents)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.AmountCents, "Amount cents is out of NACHA entry range.");
        }

        if (record.AddendaCount < 0 || record.AddendaCount > AchPaymentLimits.MaxAddendaCount)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.AddendaCount, "Addenda count is out of NACHA entry range.");
        }

        if (string.IsNullOrEmpty(record.TransactionCode) || record.TransactionCode.Length != PersistenceConstants.TransactionCodeLength)
        {
            throw new ArgumentException("TransactionCode must be exactly 2 characters.", nameof(record));
        }

        AchFileTraceMappingEntity entity = new()
        {
            AchGeneratedFileId = record.AchGeneratedFileId,
            AchBatchId = record.AchBatchId,
            AchPaymentId = record.AchPaymentId,
            TraceNumber = record.TraceNumber,
            BatchNumber = record.BatchNumber,
            EntrySequenceNumber = record.EntrySequenceNumber,
            TransactionCode = record.TransactionCode,
            Direction = AchPaymentDirectionValues.ToStorageValue(record.Direction),
            AmountCents = record.AmountCents,
            EffectiveEntryDate = record.EffectiveEntryDate,
            AddendaCount = record.AddendaCount
        };

        entity.InitializeAudit(record.Id, record.CreatedBy, record.CreatedAtUtc);
        return entity;
    }
}
