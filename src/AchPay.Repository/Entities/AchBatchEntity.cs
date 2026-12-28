using AchPay.Abstractions.Files;
using AchPay.Abstractions.VelocityLimits;

namespace AchPay.Repository.Entities;

internal sealed class AchBatchEntity : AuditableEntity
{
    private AchBatchEntity()
    {
    }

    public Guid AchGeneratedFileId { get; private set; }

    public Guid AchBatchHeaderTemplateId { get; private set; }

    public int BatchNumber { get; private set; }

    public string ServiceClassCode { get; private set; } = string.Empty;

    public string CompanyName { get; private set; } = string.Empty;

    public string? CompanyDiscretionaryData { get; private set; }

    public string CompanyIdentification { get; private set; } = string.Empty;

    public string StandardEntryClassCode { get; private set; } = string.Empty;

    public string CompanyEntryDescription { get; private set; } = string.Empty;

    public string? CompanyDescriptiveDate { get; private set; }

    public DateOnly EffectiveEntryDate { get; private set; }

    public string OriginatingDfiIdentification { get; private set; } = string.Empty;

    public int PaymentCount { get; private set; }

    public int EntryAddendaCount { get; private set; }

    public string EntryHash { get; private set; } = string.Empty;

    public long TotalDebitCents { get; private set; }

    public long TotalCreditCents { get; private set; }

    public string Status { get; private set; } = AchBatchStatusValues.FileGenerated;

    public static AchBatchEntity Create(AchBatchRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.AchGeneratedFileId == Guid.Empty)
        {
            throw new ArgumentException("Generated file ID cannot be empty.", nameof(record));
        }

        if (record.AchBatchHeaderTemplateId == Guid.Empty)
        {
            throw new ArgumentException("Batch header template ID cannot be empty.", nameof(record));
        }

        if (record.BatchNumber < 1 || record.BatchNumber > 9_999_999)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.BatchNumber, "Batch number must be between 1 and 9,999,999.");
        }

        if (record.PaymentCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.PaymentCount, "Payment count must be at least 1.");
        }

        if (record.EntryAddendaCount < 1 || record.EntryAddendaCount > AchVelocityLimitConstants.NachaMaxBatchEntryAndAddendaCount)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.EntryAddendaCount, "Entry/addenda count is out of NACHA batch range.");
        }

        if (record.TotalDebitCents < 0 || record.TotalDebitCents > AchVelocityLimitConstants.NachaMaxBatchControlTotalCents)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.TotalDebitCents, "Total debit cents is out of NACHA batch range.");
        }

        if (record.TotalCreditCents < 0 || record.TotalCreditCents > AchVelocityLimitConstants.NachaMaxBatchControlTotalCents)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.TotalCreditCents, "Total credit cents is out of NACHA batch range.");
        }

        ValidateExactDigits(record.OriginatingDfiIdentification, PersistenceConstants.OriginatingDfiIdentificationLength, nameof(record.OriginatingDfiIdentification));
        ValidateExactDigits(record.EntryHash, PersistenceConstants.EntryHashLength, nameof(record.EntryHash));

        AchBatchEntity entity = new()
        {
            AchGeneratedFileId = record.AchGeneratedFileId,
            AchBatchHeaderTemplateId = record.AchBatchHeaderTemplateId,
            BatchNumber = record.BatchNumber,
            ServiceClassCode = ValidateExactLength(record.ServiceClassCode, PersistenceConstants.ServiceClassCodeLength, nameof(record.ServiceClassCode)),
            CompanyName = ValidateRequiredPreservingSpaces(record.CompanyName, PersistenceConstants.MaxCompanyNameLength, nameof(record.CompanyName)),
            CompanyDiscretionaryData = ValidateOptionalPreservingSpaces(record.CompanyDiscretionaryData, PersistenceConstants.MaxCompanyDiscretionaryDataLength, nameof(record.CompanyDiscretionaryData)),
            CompanyIdentification = ValidateRequiredPreservingSpaces(record.CompanyIdentification, PersistenceConstants.MaxCompanyIdentificationLength, nameof(record.CompanyIdentification)),
            StandardEntryClassCode = ValidateExactLength(record.StandardEntryClassCode, PersistenceConstants.StandardEntryClassCodeLength, nameof(record.StandardEntryClassCode)),
            CompanyEntryDescription = ValidateRequiredPreservingSpaces(record.CompanyEntryDescription, PersistenceConstants.MaxCompanyEntryDescriptionLength, nameof(record.CompanyEntryDescription)),
            CompanyDescriptiveDate = ValidateOptionalPreservingSpaces(record.CompanyDescriptiveDate, PersistenceConstants.MaxCompanyDescriptiveDateLength, nameof(record.CompanyDescriptiveDate)),
            EffectiveEntryDate = record.EffectiveEntryDate,
            OriginatingDfiIdentification = record.OriginatingDfiIdentification,
            PaymentCount = record.PaymentCount,
            EntryAddendaCount = record.EntryAddendaCount,
            EntryHash = record.EntryHash,
            TotalDebitCents = record.TotalDebitCents,
            TotalCreditCents = record.TotalCreditCents,
            Status = AchBatchStatusValues.ToStorageValue(record.Status)
        };

        entity.InitializeAudit(record.Id, record.CreatedBy, record.CreatedAtUtc);
        return entity;
    }

    public void MarkTransmitted(DateTimeOffset utcNow, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchBatchStatusValues.FileGenerated, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only FILE_GENERATED batches can transition to TRANSMITTED.");
        }

        Status = AchBatchStatusValues.Transmitted;
        MarkUpdated(actor, EnsureUtc(utcNow, nameof(utcNow)));
    }

    public void MarkSettled(DateTimeOffset utcNow, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchBatchStatusValues.Transmitted, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only TRANSMITTED batches can transition to SETTLED.");
        }

        Status = AchBatchStatusValues.Settled;
        MarkUpdated(actor, EnsureUtc(utcNow, nameof(utcNow)));
    }

    public void MarkFailed(DateTimeOffset utcNow, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchBatchStatusValues.FileGenerated, StringComparison.Ordinal)
            && !string.Equals(Status, AchBatchStatusValues.Transmitted, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only FILE_GENERATED or TRANSMITTED batches can transition to FAILED.");
        }

        Status = AchBatchStatusValues.Failed;
        MarkUpdated(actor, EnsureUtc(utcNow, nameof(utcNow)));
    }

    private static void ValidateExactDigits(string value, int expectedLength, string paramName)
    {
        if (string.IsNullOrEmpty(value) || value.Length != expectedLength || !value.All(char.IsAsciiDigit))
        {
            throw new ArgumentException($"{paramName} must be exactly {expectedLength} ASCII digits.", paramName);
        }
    }

    private static string ValidateExactLength(string value, int expectedLength, string paramName)
    {
        ArgumentException.ThrowIfNullOrEmpty(value, paramName);
        if (value.Length != expectedLength)
        {
            throw new ArgumentException($"Value length must be {expectedLength}.", paramName);
        }

        return value;
    }

    private static string ValidateRequiredPreservingSpaces(string value, int maxLength, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        if (value.Length > maxLength)
        {
            throw new ArgumentException($"Value must be {maxLength} characters or fewer.", paramName);
        }

        return value;
    }

    private static string? ValidateOptionalPreservingSpaces(string? value, int maxLength, string paramName)
    {
        if (value is null)
        {
            return null;
        }

        if (value.Length > maxLength)
        {
            throw new ArgumentException($"Value must be {maxLength} characters or fewer.", paramName);
        }

        return value;
    }
}
