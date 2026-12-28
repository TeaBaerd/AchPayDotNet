namespace AchPay.Repository.Entities;

internal sealed class AchGeneratedFileContentEntity : AuditableEntity
{
    private AchGeneratedFileContentEntity()
    {
    }

    public Guid FileId { get; private set; }

    public string Ciphertext { get; private set; } = string.Empty;

    public string EncryptionKeyVersion { get; private set; } = string.Empty;

    public string ContentSha256 { get; private set; } = string.Empty;

    public long PlaintextByteLength { get; private set; }

    public static AchGeneratedFileContentEntity Create(
        Guid id,
        Guid fileId,
        string ciphertext,
        string encryptionKeyVersion,
        string contentSha256,
        long plaintextByteLength,
        DateTimeOffset createdAtUtc,
        string createdBy)
    {
        if (fileId == Guid.Empty)
        {
            throw new ArgumentException("File ID cannot be empty.", nameof(fileId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(ciphertext);

        if (string.IsNullOrEmpty(contentSha256)
            || contentSha256.Length != PersistenceConstants.ContentSha256Length
            || !contentSha256.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("ContentSha256 must be a 64-character hex string.", nameof(contentSha256));
        }

        if (plaintextByteLength <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(plaintextByteLength), plaintextByteLength, "Plaintext byte length must be positive.");
        }

        AchGeneratedFileContentEntity entity = new()
        {
            FileId = fileId,
            Ciphertext = ciphertext,
            EncryptionKeyVersion = NormalizeRequiredText(
                encryptionKeyVersion,
                PersistenceConstants.MaxEncryptionKeyVersionLength,
                nameof(encryptionKeyVersion)),
            ContentSha256 = contentSha256.ToLowerInvariant(),
            PlaintextByteLength = plaintextByteLength
        };

        entity.InitializeAudit(id, createdBy, createdAtUtc);
        return entity;
    }
}
