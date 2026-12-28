namespace AchPay.Abstractions.Files;

public interface IAchFileContentStore
{
    Task<StoredAchFileContentMetadata> StoreAsync(
        Guid fileId,
        ReadOnlyMemory<byte> plaintextNachaBytes,
        string actor,
        CancellationToken cancellationToken = default);

    Task<byte[]> RetrievePlaintextBytesAsync(
        Guid fileId,
        string storageReference,
        string encryptionKeyVersion,
        string expectedSha256Hex,
        CancellationToken cancellationToken = default);

    Task<string> RetrievePlaintextStringAsync(
        Guid fileId,
        string storageReference,
        string encryptionKeyVersion,
        string expectedSha256Hex,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        Guid fileId,
        string storageReference,
        string actor,
        CancellationToken cancellationToken = default);

    Task<StoredAchFileContentMetadata> StoreArchiveAsync(
        Guid archiveId,
        ReadOnlyMemory<byte> plaintextNachaBytes,
        string actor,
        CancellationToken cancellationToken = default);

    Task<byte[]> RetrieveArchivePlaintextBytesAsync(
        Guid archiveId,
        string storageReference,
        string encryptionKeyVersion,
        string expectedSha256Hex,
        CancellationToken cancellationToken = default);

    Task DeleteArchiveAsync(
        Guid archiveId,
        string storageReference,
        string actor,
        CancellationToken cancellationToken = default);
}
