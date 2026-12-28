using AchPay.Abstractions.Inbound;

namespace AchPay.Repository.Entities;

internal sealed class AchInboundFileEntity : AuditableEntity
{
    private AchInboundFileEntity()
    {
    }

    public string? FileName { get; private set; }

    public string ContentSha256 { get; private set; } = string.Empty;

    public string FileType { get; private set; } = AchInboundFileTypeValues.Unknown;

    public string Status { get; private set; } = AchInboundFileStatusValues.Processed;

    public string? ImmediateDestination { get; private set; }

    public string? ImmediateOrigin { get; private set; }

    public DateOnly? FileCreationDate { get; private set; }

    public string? FileCreationTime { get; private set; }

    public string? FileIdModifier { get; private set; }

    public int BatchCount { get; private set; }

    public int BlockCount { get; private set; }

    public int EntryAddendaCount { get; private set; }

    public string? EntryHash { get; private set; }

    public long TotalDebitCents { get; private set; }

    public long TotalCreditCents { get; private set; }

    public int ReturnCount { get; private set; }

    public int NocCount { get; private set; }

    public int SettlementCount { get; private set; }

    public int MatchedEntryCount { get; private set; }

    public int UnmatchedEntryCount { get; private set; }

    public string? ErrorCode { get; private set; }

    public string? ErrorMessage { get; private set; }

    public DateTimeOffset ProcessedAt { get; private set; }

    public static AchInboundFileEntity Create(AchInboundFileRecord record, int matchedEntryCount, int unmatchedEntryCount)
    {
        ArgumentNullException.ThrowIfNull(record);

        ArgumentOutOfRangeException.ThrowIfNegative(matchedEntryCount);
        ArgumentOutOfRangeException.ThrowIfNegative(unmatchedEntryCount);

        string sha256 = record.ContentSha256?.Trim().ToLowerInvariant() ?? string.Empty;
        if (sha256.Length != PersistenceConstants.ContentSha256Length)
        {
            throw new ArgumentException($"ContentSha256 must be exactly {PersistenceConstants.ContentSha256Length} characters.", nameof(record));
        }

        DateTimeOffset processedAt = EnsureUtc(record.ProcessedAtUtc, nameof(record));
        AchInboundFileEntity entity = new()
        {
            FileName = ValidateOptionalTrimmed(record.FileName, PersistenceConstants.MaxFileNameLength, nameof(record)),
            ContentSha256 = sha256,
            FileType = AchInboundFileTypeValues.ToStorageValue(record.FileType),
            Status = AchInboundFileStatusValues.ToStorageValue(record.Status),
            ImmediateDestination = ValidateOptionalPreservingSpaces(record.ImmediateDestination, PersistenceConstants.ImmediateDestinationLength, nameof(record)),
            ImmediateOrigin = ValidateOptionalPreservingSpaces(record.ImmediateOrigin, PersistenceConstants.ImmediateOriginLength, nameof(record)),
            FileCreationDate = record.FileCreationDate,
            FileCreationTime = ValidateOptionalExactLength(record.FileCreationTime, PersistenceConstants.FileCreationTimeLength, nameof(record)),
            FileIdModifier = ValidateOptionalExactLength(record.FileIdModifier, PersistenceConstants.FileIdModifierLength, nameof(record)),
            BatchCount = record.BatchCount,
            BlockCount = record.BlockCount,
            EntryAddendaCount = record.EntryAddendaCount,
            EntryHash = ValidateOptionalExactLength(record.EntryHash, PersistenceConstants.EntryHashLength, nameof(record)),
            TotalDebitCents = record.TotalDebitCents,
            TotalCreditCents = record.TotalCreditCents,
            ReturnCount = record.ReturnCount,
            NocCount = record.NocCount,
            SettlementCount = record.SettlementCount,
            MatchedEntryCount = matchedEntryCount,
            UnmatchedEntryCount = unmatchedEntryCount,
            ErrorCode = ValidateOptionalTrimmed(record.ErrorCode, PersistenceConstants.MaxErrorCodeLength, nameof(record)),
            ErrorMessage = ValidateOptionalTrimmed(record.ErrorMessage, PersistenceConstants.MaxErrorMessageLength, nameof(record)),
            ProcessedAt = processedAt
        };

        entity.InitializeAudit(record.Id, record.CreatedBy, record.CreatedAtUtc);
        return entity;
    }

    public AchInboundFileRecord ToRecord()
    {
        return new AchInboundFileRecord(
            Id,
            FileName,
            ContentSha256,
            AchInboundFileTypeValues.FromStorageValue(FileType),
            AchInboundFileStatusValues.FromStorageValue(Status),
            ImmediateDestination,
            ImmediateOrigin,
            FileCreationDate,
            FileCreationTime,
            FileIdModifier,
            BatchCount,
            BlockCount,
            EntryAddendaCount,
            EntryHash,
            TotalDebitCents,
            TotalCreditCents,
            ReturnCount,
            NocCount,
            SettlementCount,
            MatchedEntryCount,
            UnmatchedEntryCount,
            ErrorCode,
            ErrorMessage,
            ProcessedAt,
            CreatedAt,
            CreatedBy,
            UpdatedAt,
            UpdatedBy);
    }

    private static string? ValidateOptionalTrimmed(string? value, int maxLength, string paramName)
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

    private static string? ValidateOptionalExactLength(string? value, int expectedLength, string paramName)
    {
        if (value is null)
        {
            return null;
        }

        if (value.Length != expectedLength)
        {
            throw new ArgumentException($"Value length must be {expectedLength}.", paramName);
        }

        return value;
    }

    private static string? ValidateOptionalPreservingSpaces(string? value, int expectedLength, string paramName)
    {
        if (value is null)
        {
            return null;
        }

        if (value.Length != expectedLength)
        {
            throw new ArgumentException($"Value length must be {expectedLength}.", paramName);
        }

        return value;
    }
}
