using System.Collections.Concurrent;
using AchPay.Abstractions.Files;

namespace AchPay.Api.Tests.Fakes;

internal sealed class InMemoryAchFileEncryptedBlobStore : IAchFileEncryptedBlobStore
{
    private readonly ConcurrentDictionary<Guid, StoredEncryptedFileBlob> _blobs = new();

    public string ProviderName => AchFileGenerationConstants.StorageProviderSqlServer;

    public IReadOnlyDictionary<Guid, StoredEncryptedFileBlob> GetAll() => _blobs;

    public Task<string> PutAsync(
        Guid fileId,
        string ciphertext,
        string encryptionKeyVersion,
        string contentSha256,
        long plaintextByteLength,
        string actor,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default)
    {
        string reference = $"sql://dbo.AchGeneratedFileContent/{fileId:D}";
        _blobs[fileId] = new StoredEncryptedFileBlob(
            fileId,
            ciphertext,
            encryptionKeyVersion,
            contentSha256,
            plaintextByteLength,
            ProviderName,
            reference);
        return Task.FromResult(reference);
    }

    public Task<StoredEncryptedFileBlob?> GetAsync(
        Guid fileId,
        string storageReference,
        CancellationToken cancellationToken = default)
    {
        _blobs.TryGetValue(fileId, out StoredEncryptedFileBlob? blob);
        return Task.FromResult(blob);
    }

    public Task DeleteAsync(
        Guid fileId,
        string storageReference,
        string actor,
        DateTimeOffset removedAtUtc,
        CancellationToken cancellationToken = default)
    {
        _blobs.TryRemove(fileId, out _);
        return Task.CompletedTask;
    }
}
