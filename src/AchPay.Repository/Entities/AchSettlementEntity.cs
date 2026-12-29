using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Payments;

namespace AchPay.Repository.Entities;

internal sealed class AchSettlementEntity : AuditableEntity
{
    private AchSettlementEntity()
    {
    }

    public Guid? AchInboundFileId { get; private set; }

    public Guid? AchPaymentId { get; private set; }

    public Guid? AchBatchId { get; private set; }

    public Guid? AchGeneratedFileId { get; private set; }

    public string TraceNumber { get; private set; } = string.Empty;

    public long AmountCents { get; private set; }

    public DateOnly SettlementDate { get; private set; }

    public string Source { get; private set; } = AchSettlementSourceValues.InboundFile;

    public string? OdfiReferenceId { get; private set; }

    public string MatchStatus { get; private set; } = AchInboundMatchStatusValues.Unmatched;

    public static AchSettlementEntity Create(
        Guid id,
        Guid? achInboundFileId,
        Guid? achPaymentId,
        Guid? achBatchId,
        Guid? achGeneratedFileId,
        string traceNumber,
        long amountCents,
        DateOnly settlementDate,
        AchSettlementSource source,
        string? odfiReferenceId,
        AchInboundMatchStatus matchStatus,
        DateTimeOffset utcNow,
        string createdBy)
    {
        if (source == AchSettlementSource.InboundFile && !achInboundFileId.HasValue)
        {
            throw new ArgumentException("Inbound file settlement must reference AchInboundFileId.", nameof(achInboundFileId));
        }

        if (string.IsNullOrEmpty(traceNumber)
            || traceNumber.Length != PersistenceConstants.TraceNumberLength
            || !traceNumber.All(char.IsAsciiDigit))
        {
            throw new ArgumentException($"TraceNumber must be exactly {PersistenceConstants.TraceNumberLength} ASCII digits.", nameof(traceNumber));
        }

        if (amountCents < 0 || amountCents > AchPaymentLimits.MaxLiveAmountCents)
        {
            throw new ArgumentOutOfRangeException(nameof(amountCents));
        }

        string? normalizedRef = string.IsNullOrWhiteSpace(odfiReferenceId) ? null : odfiReferenceId.Trim();
        if (normalizedRef is not null && normalizedRef.Length > PersistenceConstants.MaxOdfiReferenceIdLength)
        {
            throw new ArgumentException($"OdfiReferenceId must be {PersistenceConstants.MaxOdfiReferenceIdLength} characters or fewer.", nameof(odfiReferenceId));
        }

        AchSettlementEntity entity = new()
        {
            AchInboundFileId = achInboundFileId,
            AchPaymentId = achPaymentId,
            AchBatchId = achBatchId,
            AchGeneratedFileId = achGeneratedFileId,
            TraceNumber = traceNumber,
            AmountCents = amountCents,
            SettlementDate = settlementDate,
            Source = AchSettlementSourceValues.ToStorageValue(source),
            OdfiReferenceId = normalizedRef,
            MatchStatus = AchInboundMatchStatusValues.ToStorageValue(matchStatus)
        };

        entity.InitializeAudit(id, createdBy, utcNow);
        return entity;
    }

    public AchSettlementRecord ToRecord()
    {
        return new AchSettlementRecord(
            Id,
            AchInboundFileId,
            AchPaymentId,
            AchBatchId,
            AchGeneratedFileId,
            TraceNumber,
            AmountCents,
            SettlementDate,
            AchSettlementSourceValues.FromStorageValue(Source),
            OdfiReferenceId,
            AchInboundMatchStatusValues.FromStorageValue(MatchStatus),
            CreatedAt,
            CreatedBy,
            UpdatedAt,
            UpdatedBy);
    }
}
