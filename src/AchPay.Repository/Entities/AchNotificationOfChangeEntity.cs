using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Inbound;

namespace AchPay.Repository.Entities;

internal sealed class AchNotificationOfChangeEntity : AuditableEntity
{
    private AchNotificationOfChangeEntity()
    {
    }

    public Guid AchInboundFileId { get; private set; }

    public Guid? AchPaymentId { get; private set; }

    public Guid? AccountTokenId { get; private set; }

    public string OriginalTraceNumber { get; private set; } = string.Empty;

    public string NocTraceNumber { get; private set; } = string.Empty;

    public string ChangeCode { get; private set; } = string.Empty;

    public string OriginalRdfiIdentification { get; private set; } = string.Empty;

    public string CorrectedDataEncrypted { get; private set; } = string.Empty;

    public string EncryptionKeyVersion { get; private set; } = string.Empty;

    public string? MaskedCorrectedAccountNumber { get; private set; }

    public string? CorrectedRoutingNumber { get; private set; }

    public string? CorrectedAccountType { get; private set; }

    public string? CorrectedTransactionCode { get; private set; }

    public string MaskedCorrectedDataSummary { get; private set; } = string.Empty;

    public DateOnly ComplianceDeadlineDate { get; private set; }

    public string MatchStatus { get; private set; } = AchInboundMatchStatusValues.Unmatched;

    public string Status { get; private set; } = AchNocStatusValues.Pending;

    public DateTimeOffset? AppliedAt { get; private set; }

    public string? AppliedBy { get; private set; }

    public DateTimeOffset? DismissedAt { get; private set; }

    public string? DismissedBy { get; private set; }

    public string? ResolutionNotes { get; private set; }

    public static AchNotificationOfChangeEntity Create(
        Guid id,
        Guid achInboundFileId,
        Guid? achPaymentId,
        Guid? accountTokenId,
        string originalTraceNumber,
        string nocTraceNumber,
        string changeCode,
        string originalRdfiIdentification,
        string correctedDataEncrypted,
        string encryptionKeyVersion,
        string? maskedCorrectedAccountNumber,
        string? correctedRoutingNumber,
        AccountType? correctedAccountType,
        string? correctedTransactionCode,
        string maskedCorrectedDataSummary,
        DateOnly complianceDeadlineDate,
        AchInboundMatchStatus matchStatus,
        DateTimeOffset utcNow,
        string createdBy)
    {
        if (achInboundFileId == Guid.Empty)
        {
            throw new ArgumentException("Inbound file ID cannot be empty.", nameof(achInboundFileId));
        }

        ValidateExactDigits(originalTraceNumber, PersistenceConstants.TraceNumberLength, nameof(originalTraceNumber));
        ValidateExactDigits(nocTraceNumber, PersistenceConstants.TraceNumberLength, nameof(nocTraceNumber));
        ValidateExactDigits(originalRdfiIdentification, PersistenceConstants.OriginatingDfiIdentificationLength, nameof(originalRdfiIdentification));

        if (string.IsNullOrEmpty(changeCode) || changeCode.Length != PersistenceConstants.NocChangeCodeLength)
        {
            throw new ArgumentException($"ChangeCode must be exactly {PersistenceConstants.NocChangeCodeLength} characters.", nameof(changeCode));
        }

        if (correctedRoutingNumber is not null)
        {
            ValidateExactDigits(correctedRoutingNumber, PersistenceConstants.RoutingNumberLength, nameof(correctedRoutingNumber));
        }

        if (correctedTransactionCode is not null && correctedTransactionCode.Length != PersistenceConstants.TransactionCodeLength)
        {
            throw new ArgumentException($"CorrectedTransactionCode must be {PersistenceConstants.TransactionCodeLength} characters.", nameof(correctedTransactionCode));
        }

        AchNotificationOfChangeEntity entity = new()
        {
            AchInboundFileId = achInboundFileId,
            AchPaymentId = achPaymentId,
            AccountTokenId = accountTokenId,
            OriginalTraceNumber = originalTraceNumber,
            NocTraceNumber = nocTraceNumber,
            ChangeCode = changeCode.ToUpperInvariant(),
            OriginalRdfiIdentification = originalRdfiIdentification,
            CorrectedDataEncrypted = NormalizeRequiredText(correctedDataEncrypted, PersistenceConstants.MaxEncryptedNocCorrectedDataLength, nameof(correctedDataEncrypted)),
            EncryptionKeyVersion = NormalizeRequiredText(encryptionKeyVersion, PersistenceConstants.MaxEncryptionKeyVersionLength, nameof(encryptionKeyVersion)),
            MaskedCorrectedAccountNumber = NormalizeOptional(maskedCorrectedAccountNumber, PersistenceConstants.MaxMaskedAccountNumberLength, nameof(maskedCorrectedAccountNumber)),
            CorrectedRoutingNumber = correctedRoutingNumber,
            CorrectedAccountType = correctedAccountType.HasValue ? AccountTypeValues.ToStorageValue(correctedAccountType.Value) : null,
            CorrectedTransactionCode = correctedTransactionCode,
            MaskedCorrectedDataSummary = NormalizeRequiredText(maskedCorrectedDataSummary, PersistenceConstants.MaxMaskedCorrectedDataSummaryLength, nameof(maskedCorrectedDataSummary)),
            ComplianceDeadlineDate = complianceDeadlineDate,
            MatchStatus = AchInboundMatchStatusValues.ToStorageValue(matchStatus),
            Status = AchNocStatusValues.Pending,
            AppliedAt = null,
            AppliedBy = null,
            DismissedAt = null,
            DismissedBy = null,
            ResolutionNotes = null
        };

        entity.InitializeAudit(id, createdBy, utcNow);
        return entity;
    }

    public void MarkApplied(string? resolutionNotes, DateTimeOffset utcNow, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchNocStatusValues.Pending, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only PENDING NOC records can be applied.");
        }

        DateTimeOffset now = EnsureUtc(utcNow, nameof(utcNow));
        string normalizedActor = NormalizeActor(actor, nameof(actor));
        Status = AchNocStatusValues.Applied;
        AppliedAt = now;
        AppliedBy = normalizedActor;
        ResolutionNotes = NormalizeOptional(resolutionNotes, PersistenceConstants.MaxResolutionNotesLength, nameof(resolutionNotes));
        MarkUpdated(normalizedActor, now);
    }

    public void MarkDismissed(string reason, DateTimeOffset utcNow, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchNocStatusValues.Pending, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only PENDING NOC records can be dismissed.");
        }

        DateTimeOffset now = EnsureUtc(utcNow, nameof(utcNow));
        string normalizedActor = NormalizeActor(actor, nameof(actor));
        Status = AchNocStatusValues.Dismissed;
        DismissedAt = now;
        DismissedBy = normalizedActor;
        ResolutionNotes = NormalizeRequiredText(reason, PersistenceConstants.MaxResolutionNotesLength, nameof(reason));
        MarkUpdated(normalizedActor, now);
    }

    public AchNotificationOfChangeRecord ToRecord()
    {
        return new AchNotificationOfChangeRecord(
            Id,
            AchInboundFileId,
            AchPaymentId,
            AccountTokenId,
            OriginalTraceNumber,
            NocTraceNumber,
            ChangeCode,
            OriginalRdfiIdentification,
            MaskedCorrectedAccountNumber,
            CorrectedRoutingNumber,
            CorrectedAccountType is null ? null : AccountTypeValues.FromStorageValue(CorrectedAccountType),
            CorrectedTransactionCode,
            MaskedCorrectedDataSummary,
            ComplianceDeadlineDate,
            AchInboundMatchStatusValues.FromStorageValue(MatchStatus),
            AchNocStatusValues.FromStorageValue(Status),
            AppliedAt,
            AppliedBy,
            DismissedAt,
            DismissedBy,
            ResolutionNotes,
            CreatedAt,
            CreatedBy,
            UpdatedAt,
            UpdatedBy);
    }

    public AchNotificationOfChangeEncryptedRecord ToEncryptedRecord()
    {
        return new AchNotificationOfChangeEncryptedRecord(
            Id,
            AchInboundFileId,
            AchPaymentId,
            AccountTokenId,
            ChangeCode,
            CorrectedDataEncrypted,
            EncryptionKeyVersion,
            AchInboundMatchStatusValues.FromStorageValue(MatchStatus),
            AchNocStatusValues.FromStorageValue(Status),
            CreatedBy);
    }

    private static void ValidateExactDigits(string value, int expectedLength, string paramName)
    {
        if (string.IsNullOrEmpty(value) || value.Length != expectedLength || !value.All(char.IsAsciiDigit))
        {
            throw new ArgumentException($"Value must be exactly {expectedLength} ASCII digits.", paramName);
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
