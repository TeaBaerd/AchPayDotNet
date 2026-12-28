using AchPay.Abstractions.Files;

namespace AchPay.Repository.Entities;

internal sealed class AchGeneratedFileEntity : AuditableEntity
{
    private AchGeneratedFileEntity()
    {
    }

    public Guid AchFileHeaderTemplateId { get; private set; }

    public string FileName { get; private set; } = string.Empty;

    public string ImmediateDestination { get; private set; } = string.Empty;

    public string ImmediateOrigin { get; private set; } = string.Empty;

    public string ImmediateDestinationName { get; private set; } = string.Empty;

    public string ImmediateOriginName { get; private set; } = string.Empty;

    public string? ReferenceCode { get; private set; }

    public DateOnly FileCreationDate { get; private set; }

    public string FileCreationTime { get; private set; } = string.Empty;

    public string FileIdModifier { get; private set; } = string.Empty;

    public int BatchCount { get; private set; }

    public int BlockCount { get; private set; }

    public int EntryAddendaCount { get; private set; }

    public string EntryHash { get; private set; } = string.Empty;

    public long TotalDebitCents { get; private set; }

    public long TotalCreditCents { get; private set; }

    public int TotalLineCount { get; private set; }

    public string Status { get; private set; } = AchFileStatusValues.Generated;

    public string StorageProvider { get; private set; } = string.Empty;

    public string StorageReference { get; private set; } = string.Empty;

    public string EncryptionKeyVersion { get; private set; } = string.Empty;

    public string ContentSha256 { get; private set; } = string.Empty;

    public long ContentByteLength { get; private set; }

    public DateTimeOffset GeneratedAt { get; private set; }

    public static AchGeneratedFileEntity Create(AchGeneratedFileRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.AchFileHeaderTemplateId == Guid.Empty)
        {
            throw new ArgumentException("File header template ID cannot be empty.", nameof(record));
        }

        if (record.BatchCount < 1 || record.BatchCount > AchFileGenerationConstants.MaxBatchCountPerFile)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.BatchCount, "Batch count is out of NACHA range.");
        }

        if (record.BlockCount < 1 || record.BlockCount > AchFileGenerationConstants.MaxBlockCountPerFile)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.BlockCount, "Block count is out of NACHA range.");
        }

        if (record.EntryAddendaCount < 1 || record.EntryAddendaCount > AchFileGenerationConstants.MaxFileEntryAddendaCount)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.EntryAddendaCount, "Entry/addenda count is out of NACHA range.");
        }

        if (record.TotalLineCount < AchFileGenerationConstants.NachaBlockingFactor
            || record.TotalLineCount % AchFileGenerationConstants.NachaBlockingFactor != 0
            || record.TotalLineCount != record.BlockCount * AchFileGenerationConstants.NachaBlockingFactor)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.TotalLineCount, "Total line count must equal block count multiplied by blocking factor.");
        }

        if (record.TotalDebitCents < 0 || record.TotalDebitCents > AchFileGenerationConstants.MaxFileControlTotalCents)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.TotalDebitCents, "Total debit cents is out of NACHA range.");
        }

        if (record.TotalCreditCents < 0 || record.TotalCreditCents > AchFileGenerationConstants.MaxFileControlTotalCents)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.TotalCreditCents, "Total credit cents is out of NACHA range.");
        }

        if (record.ContentByteLength <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.ContentByteLength, "Content byte length must be positive.");
        }

        ValidateFileIdModifier(record.FileIdModifier);
        ValidateExactDigits(record.FileCreationTime, PersistenceConstants.FileCreationTimeLength, nameof(record.FileCreationTime));
        ValidateExactDigits(record.EntryHash, PersistenceConstants.EntryHashLength, nameof(record.EntryHash));
        ValidateSha256Hex(record.ContentSha256);

        DateTimeOffset generatedAt = EnsureUtc(record.GeneratedAtUtc, nameof(record));

        AchGeneratedFileEntity entity = new()
        {
            AchFileHeaderTemplateId = record.AchFileHeaderTemplateId,
            FileName = NormalizeRequiredText(record.FileName, PersistenceConstants.MaxFileNameLength, nameof(record.FileName)),
            ImmediateDestination = ValidateExactLength(record.ImmediateDestination, PersistenceConstants.ImmediateDestinationLength, nameof(record.ImmediateDestination)),
            ImmediateOrigin = ValidateExactLength(record.ImmediateOrigin, PersistenceConstants.ImmediateOriginLength, nameof(record.ImmediateOrigin)),
            ImmediateDestinationName = ValidateRequiredPreservingSpaces(record.ImmediateDestinationName, PersistenceConstants.MaxImmediateDestinationNameLength, nameof(record.ImmediateDestinationName)),
            ImmediateOriginName = ValidateRequiredPreservingSpaces(record.ImmediateOriginName, PersistenceConstants.MaxImmediateOriginNameLength, nameof(record.ImmediateOriginName)),
            ReferenceCode = ValidateOptionalPreservingSpaces(record.ReferenceCode, PersistenceConstants.MaxReferenceCodeLength, nameof(record.ReferenceCode)),
            FileCreationDate = record.FileCreationDate,
            FileCreationTime = record.FileCreationTime,
            FileIdModifier = record.FileIdModifier,
            BatchCount = record.BatchCount,
            BlockCount = record.BlockCount,
            EntryAddendaCount = record.EntryAddendaCount,
            EntryHash = record.EntryHash,
            TotalDebitCents = record.TotalDebitCents,
            TotalCreditCents = record.TotalCreditCents,
            TotalLineCount = record.TotalLineCount,
            Status = AchFileStatusValues.ToStorageValue(record.Status),
            StorageProvider = NormalizeRequiredText(record.StorageProvider, PersistenceConstants.MaxStorageProviderLength, nameof(record.StorageProvider)),
            StorageReference = NormalizeRequiredText(record.StorageReference, PersistenceConstants.MaxStorageReferenceLength, nameof(record.StorageReference)),
            EncryptionKeyVersion = NormalizeRequiredText(record.EncryptionKeyVersion, PersistenceConstants.MaxEncryptionKeyVersionLength, nameof(record.EncryptionKeyVersion)),
            ContentSha256 = record.ContentSha256.ToLowerInvariant(),
            ContentByteLength = record.ContentByteLength,
            GeneratedAt = generatedAt
        };

        entity.InitializeAudit(record.Id, record.CreatedBy, record.CreatedAtUtc);
        return entity;
    }

    public void MarkTransmitting(DateTimeOffset utcNow, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchFileStatusValues.Generated, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only GENERATED files can transition to TRANSMITTING.");
        }

        Status = AchFileStatusValues.Transmitting;
        MarkUpdated(actor, EnsureUtc(utcNow, nameof(utcNow)));
    }

    public void ReturnToGenerated(DateTimeOffset utcNow, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchFileStatusValues.Transmitting, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only TRANSMITTING files can return to GENERATED.");
        }

        Status = AchFileStatusValues.Generated;
        MarkUpdated(actor, EnsureUtc(utcNow, nameof(utcNow)));
    }

    public void MarkTransmitted(DateTimeOffset utcNow, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchFileStatusValues.Transmitting, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only TRANSMITTING files can transition to TRANSMITTED.");
        }

        Status = AchFileStatusValues.Transmitted;
        MarkUpdated(actor, EnsureUtc(utcNow, nameof(utcNow)));
    }

    public void MarkAcknowledged(DateTimeOffset utcNow, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchFileStatusValues.Transmitting, StringComparison.Ordinal)
            && !string.Equals(Status, AchFileStatusValues.Transmitted, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only TRANSMITTING or TRANSMITTED files can transition to ACKNOWLEDGED.");
        }

        Status = AchFileStatusValues.Acknowledged;
        MarkUpdated(actor, EnsureUtc(utcNow, nameof(utcNow)));
    }

    public void MarkFailed(DateTimeOffset utcNow, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchFileStatusValues.Transmitting, StringComparison.Ordinal)
            && !string.Equals(Status, AchFileStatusValues.Transmitted, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only TRANSMITTING or TRANSMITTED files can transition to FAILED.");
        }

        Status = AchFileStatusValues.Failed;
        MarkUpdated(actor, EnsureUtc(utcNow, nameof(utcNow)));
    }

    private static void ValidateFileIdModifier(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != PersistenceConstants.FileIdModifierLength)
        {
            throw new ArgumentException("FileIdModifier must be exactly 1 uppercase ASCII letter or digit.", nameof(value));
        }

        char c = value[0];
        if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
        {
            throw new ArgumentException("FileIdModifier must be an uppercase ASCII letter (A-Z) or digit (0-9).", nameof(value));
        }
    }

    private static void ValidateExactDigits(string value, int expectedLength, string paramName)
    {
        if (string.IsNullOrEmpty(value) || value.Length != expectedLength || !value.All(char.IsAsciiDigit))
        {
            throw new ArgumentException($"{paramName} must be exactly {expectedLength} ASCII digits.", paramName);
        }
    }

    private static void ValidateSha256Hex(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != PersistenceConstants.ContentSha256Length || !value.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("ContentSha256 must be a 64-character hex string.", nameof(value));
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
