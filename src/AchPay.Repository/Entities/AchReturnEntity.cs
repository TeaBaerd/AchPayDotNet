using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Payments;

namespace AchPay.Repository.Entities;

internal sealed class AchReturnEntity : AuditableEntity
{
    private AchReturnEntity()
    {
    }

    public Guid AchInboundFileId { get; private set; }

    public Guid? AchPaymentId { get; private set; }

    public Guid? AccountTokenId { get; private set; }

    public Guid? AchBatchId { get; private set; }

    public Guid? AchGeneratedFileId { get; private set; }

    public string OriginalTraceNumber { get; private set; } = string.Empty;

    public string ReturnTraceNumber { get; private set; } = string.Empty;

    public string ReturnReasonCode { get; private set; } = string.Empty;

    public string ReturnCategory { get; private set; } = AchReturnCategoryValues.Other;

    public string TransactionCode { get; private set; } = string.Empty;

    public string PaymentDirection { get; private set; } = AchPaymentDirectionValues.Debit;

    public long AmountCents { get; private set; }

    public DateOnly? DateOfDeath { get; private set; }

    public string OriginalRdfiIdentification { get; private set; } = string.Empty;

    public string? AddendaInformation { get; private set; }

    public string MatchStatus { get; private set; } = AchInboundMatchStatusValues.Unmatched;

    public string Status { get; private set; } = AchReturnStatusValues.Open;

    public DateTimeOffset? ResolvedAt { get; private set; }

    public string? ResolvedBy { get; private set; }

    public string? ResolutionNotes { get; private set; }

    public static AchReturnEntity Create(
        Guid id,
        Guid achInboundFileId,
        Guid? achPaymentId,
        Guid? accountTokenId,
        Guid? achBatchId,
        Guid? achGeneratedFileId,
        string originalTraceNumber,
        string returnTraceNumber,
        string returnReasonCode,
        AchReturnCategory returnCategory,
        string transactionCode,
        AchPaymentDirection paymentDirection,
        long amountCents,
        DateOnly? dateOfDeath,
        string originalRdfiIdentification,
        string? addendaInformation,
        AchInboundMatchStatus matchStatus,
        DateTimeOffset utcNow,
        string createdBy)
    {
        if (achInboundFileId == Guid.Empty)
        {
            throw new ArgumentException("Inbound file ID cannot be empty.", nameof(achInboundFileId));
        }

        ValidateExactDigits(originalTraceNumber, PersistenceConstants.TraceNumberLength, nameof(originalTraceNumber));
        ValidateExactDigits(returnTraceNumber, PersistenceConstants.TraceNumberLength, nameof(returnTraceNumber));
        ValidateExactDigits(originalRdfiIdentification, PersistenceConstants.OriginatingDfiIdentificationLength, nameof(originalRdfiIdentification));
        ValidateExactLength(returnReasonCode, PersistenceConstants.ReturnReasonCodeLength, nameof(returnReasonCode));
        ValidateExactLength(transactionCode, PersistenceConstants.TransactionCodeLength, nameof(transactionCode));

        if (amountCents < 0 || amountCents > AchPaymentLimits.MaxLiveAmountCents)
        {
            throw new ArgumentOutOfRangeException(nameof(amountCents));
        }

        AchReturnEntity entity = new()
        {
            AchInboundFileId = achInboundFileId,
            AchPaymentId = achPaymentId,
            AccountTokenId = accountTokenId,
            AchBatchId = achBatchId,
            AchGeneratedFileId = achGeneratedFileId,
            OriginalTraceNumber = originalTraceNumber,
            ReturnTraceNumber = returnTraceNumber,
            ReturnReasonCode = returnReasonCode.ToUpperInvariant(),
            ReturnCategory = AchReturnCategoryValues.ToStorageValue(returnCategory),
            TransactionCode = transactionCode,
            PaymentDirection = AchPaymentDirectionValues.ToStorageValue(paymentDirection),
            AmountCents = amountCents,
            DateOfDeath = dateOfDeath,
            OriginalRdfiIdentification = originalRdfiIdentification,
            AddendaInformation = NormalizeOptional(addendaInformation, PersistenceConstants.MaxAddendaInformationLength, nameof(addendaInformation)),
            MatchStatus = AchInboundMatchStatusValues.ToStorageValue(matchStatus),
            Status = AchReturnStatusValues.Open,
            ResolvedAt = null,
            ResolvedBy = null,
            ResolutionNotes = null
        };

        entity.InitializeAudit(id, createdBy, utcNow);
        return entity;
    }

    public void Resolve(string? resolutionNotes, DateTimeOffset utcNow, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchReturnStatusValues.Open, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only OPEN returns can be resolved.");
        }

        DateTimeOffset now = EnsureUtc(utcNow, nameof(utcNow));
        string normalizedActor = NormalizeActor(actor, nameof(actor));
        Status = AchReturnStatusValues.Resolved;
        ResolvedAt = now;
        ResolvedBy = normalizedActor;
        ResolutionNotes = NormalizeOptional(resolutionNotes, PersistenceConstants.MaxResolutionNotesLength, nameof(resolutionNotes));
        MarkUpdated(normalizedActor, now);
    }

    public AchReturnRecord ToRecord()
    {
        return new AchReturnRecord(
            Id,
            AchInboundFileId,
            AchPaymentId,
            AccountTokenId,
            AchBatchId,
            AchGeneratedFileId,
            OriginalTraceNumber,
            ReturnTraceNumber,
            ReturnReasonCode,
            AchReturnCategoryValues.FromStorageValue(ReturnCategory),
            TransactionCode,
            AchPaymentDirectionValues.FromStorageValue(PaymentDirection),
            AmountCents,
            DateOfDeath,
            OriginalRdfiIdentification,
            AddendaInformation,
            AchInboundMatchStatusValues.FromStorageValue(MatchStatus),
            AchReturnStatusValues.FromStorageValue(Status),
            ResolvedAt,
            ResolvedBy,
            ResolutionNotes,
            CreatedAt,
            CreatedBy,
            UpdatedAt,
            UpdatedBy);
    }

    private static void ValidateExactDigits(string value, int expectedLength, string paramName)
    {
        if (string.IsNullOrEmpty(value) || value.Length != expectedLength || !value.All(char.IsAsciiDigit))
        {
            throw new ArgumentException($"Value must be exactly {expectedLength} ASCII digits.", paramName);
        }
    }

    private static void ValidateExactLength(string value, int expectedLength, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        if (value.Length != expectedLength)
        {
            throw new ArgumentException($"Value length must be {expectedLength}.", paramName);
        }
    }

    private static string? NormalizeOptional(string? value, int maxLength, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"Value must be {maxLength} characters or fewer.", paramName);
        }

        return trimmed;
    }
}
