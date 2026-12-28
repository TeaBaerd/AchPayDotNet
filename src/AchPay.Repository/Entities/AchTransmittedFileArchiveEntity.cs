using AchPay.Abstractions.Transmissions;

namespace AchPay.Repository.Entities;

internal sealed class AchTransmittedFileArchiveEntity : AuditableEntity
{
    private AchTransmittedFileArchiveEntity()
    {
    }

    public Guid AchGeneratedFileId { get; private set; }

    public Guid AchFileTransmissionId { get; private set; }

    public string FileName { get; private set; } = string.Empty;

    public string TransportType { get; private set; } = OdfiTransportTypeValues.LocalMock;

    public string StorageProvider { get; private set; } = string.Empty;

    public string StorageReference { get; private set; } = string.Empty;

    public string EncryptionKeyVersion { get; private set; } = string.Empty;

    public string ContentSha256 { get; private set; } = string.Empty;

    public long ContentByteLength { get; private set; }

    public DateTimeOffset ArchivedAt { get; private set; }

    public static AchTransmittedFileArchiveEntity Create(AchTransmittedFileArchiveRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.AchGeneratedFileId == Guid.Empty)
        {
            throw new ArgumentException("Generated file ID cannot be empty.", nameof(record));
        }

        if (record.AchFileTransmissionId == Guid.Empty)
        {
            throw new ArgumentException("Transmission ID cannot be empty.", nameof(record));
        }

        if (record.ContentByteLength <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(record), record.ContentByteLength, "Content byte length must be positive.");
        }

        if (string.IsNullOrEmpty(record.ContentSha256)
            || record.ContentSha256.Length != PersistenceConstants.ContentSha256Length
            || !record.ContentSha256.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("ContentSha256 must be a 64-character hex string.", nameof(record));
        }

        DateTimeOffset archivedAt = EnsureUtc(record.ArchivedAtUtc, nameof(record));

        AchTransmittedFileArchiveEntity entity = new()
        {
            AchGeneratedFileId = record.AchGeneratedFileId,
            AchFileTransmissionId = record.AchFileTransmissionId,
            FileName = NormalizeRequiredText(record.FileName, PersistenceConstants.MaxFileNameLength, nameof(record.FileName)),
            TransportType = OdfiTransportTypeValues.Normalize(record.TransportType),
            StorageProvider = NormalizeRequiredText(record.StorageProvider, PersistenceConstants.MaxStorageProviderLength, nameof(record.StorageProvider)),
            StorageReference = NormalizeRequiredText(record.StorageReference, PersistenceConstants.MaxStorageReferenceLength, nameof(record.StorageReference)),
            EncryptionKeyVersion = NormalizeRequiredText(record.EncryptionKeyVersion, PersistenceConstants.MaxEncryptionKeyVersionLength, nameof(record.EncryptionKeyVersion)),
            ContentSha256 = record.ContentSha256.ToLowerInvariant(),
            ContentByteLength = record.ContentByteLength,
            ArchivedAt = archivedAt
        };

        entity.InitializeAudit(record.Id, record.CreatedBy, record.CreatedAtUtc);
        return entity;
    }

    public AchTransmittedFileArchiveRecord ToRecord()
    {
        return new AchTransmittedFileArchiveRecord(
            Id,
            AchGeneratedFileId,
            AchFileTransmissionId,
            FileName,
            TransportType,
            StorageProvider,
            StorageReference,
            EncryptionKeyVersion,
            ContentSha256,
            ContentByteLength,
            ArchivedAt,
            CreatedAt,
            CreatedBy,
            UpdatedAt,
            UpdatedBy);
    }
}
