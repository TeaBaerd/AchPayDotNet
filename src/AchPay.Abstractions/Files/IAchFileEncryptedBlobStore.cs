namespace AchPay.Abstractions.Files;

public interface IAchFileEncryptedBlobStore
{
    string ProviderName { get; }

    Task<string> PutAsync(
        Guid fileId,
        string ciphertext,
        string encryptionKeyVersion,
        string contentSha256,
        long plaintextByteLength,
        string actor,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default);

    Task<StoredEncryptedFileBlob?> GetAsync(
        Guid fileId,
        string storageReference,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        Guid fileId,
        string storageReference,
        string actor,
        DateTimeOffset removedAtUtc,
        CancellationToken cancellationToken = default);
}
