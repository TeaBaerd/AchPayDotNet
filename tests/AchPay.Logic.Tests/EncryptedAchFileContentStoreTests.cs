using System.Security.Cryptography;
using System.Text;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Logic.Cryptography;
using AchPay.Logic.Files;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Tests;

public sealed class EncryptedAchFileContentStoreTests
{
    private static (EncryptedAchFileContentStore Store, InMemoryBlobStore BlobStore, AesGcmAeadEncryptionService Crypto) CreateHarness()
    {
        string keyV1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string keyV2 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        AesGcmAeadEncryptionService crypto = new(new EnvironmentKeyRingProvider(Options.Create(new AeadEncryptionOptions
        {
            ActiveKeyVersion = "v1",
            Keys = $"v1:{keyV1},v2:{keyV2}"
        })));
        InMemoryBlobStore blobStore = new();
        EncryptedAchFileContentStore store = new(crypto, blobStore, TimeProvider.System, NullLogger<EncryptedAchFileContentStore>.Instance);
        return (store, blobStore, crypto);
    }

    [Fact]
    public async Task StoreAndRetrieve_EncryptsWithDomainSeparatedAadAndVerifiesSha256()
    {
        (EncryptedAchFileContentStore store, InMemoryBlobStore blobStore, AesGcmAeadEncryptionService crypto) = CreateHarness();
        Guid fileId = Guid.NewGuid();
        string nachaPlaintext = new string('1', 94) + "\n" + new string('9', 94);
        byte[] plaintextBytes = Encoding.ASCII.GetBytes(nachaPlaintext);

        StoredAchFileContentMetadata meta = await store.StoreAsync(fileId, plaintextBytes, "client-a");

        StoredEncryptedFileBlob stored = Assert.Single(blobStore.Blobs.Values);
        Assert.DoesNotContain("1111111111", stored.Ciphertext, StringComparison.Ordinal);
        Assert.Equal("v1", meta.EncryptionKeyVersion);
        Assert.Equal(plaintextBytes.Length, meta.PlaintextByteLength);

        // Verify decryption with the exact expected AAD succeeds, while a mismatched fileId fails.
        byte[] directDecrypt = await crypto.DecryptAsync(
            new EncryptedPayload(stored.Ciphertext, stored.EncryptionKeyVersion),
            new AeadContext(AeadDomains.AchGeneratedFileContent, fileId.ToString("D"), "v1"));
        Assert.Equal(plaintextBytes, directDecrypt);

        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            crypto.DecryptAsync(
                new EncryptedPayload(stored.Ciphertext, stored.EncryptionKeyVersion),
                new AeadContext(AeadDomains.AchGeneratedFileContent, Guid.NewGuid().ToString("D"), "v1")));

        string roundTrip = await store.RetrievePlaintextStringAsync(
            fileId,
            meta.StorageReference,
            meta.EncryptionKeyVersion,
            meta.ContentSha256);
        Assert.Equal(nachaPlaintext, roundTrip);
    }

    [Fact]
    public async Task Retrieve_FailsOnTamperedHashKeyVersionByteLengthOrMissingBlob()
    {
        (EncryptedAchFileContentStore store, InMemoryBlobStore blobStore, _) = CreateHarness();
        Guid fileId = Guid.NewGuid();
        byte[] plaintextBytes = Encoding.ASCII.GetBytes(new string('A', 94));
        StoredAchFileContentMetadata meta = await store.StoreAsync(fileId, plaintextBytes, "client-a");

        // Wrong expected SHA-256
        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            store.RetrievePlaintextBytesAsync(fileId, meta.StorageReference, meta.EncryptionKeyVersion, new string('0', 64)));

        // Wrong key version
        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            store.RetrievePlaintextBytesAsync(fileId, meta.StorageReference, "v2", meta.ContentSha256));

        // Wrong fileId with same blob reference -> AAD mismatch
        blobStore.Blobs[Guid.NewGuid()] = blobStore.Blobs[fileId];
        Guid otherFileId = blobStore.Blobs.Keys.First(id => id != fileId);
        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            store.RetrievePlaintextBytesAsync(otherFileId, meta.StorageReference, meta.EncryptionKeyVersion, meta.ContentSha256));

        // Tampered blob plaintext byte length
        StoredEncryptedFileBlob original = blobStore.Blobs[fileId];
        blobStore.Blobs[fileId] = original with { PlaintextByteLength = original.PlaintextByteLength + 1 };
        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            store.RetrievePlaintextBytesAsync(fileId, meta.StorageReference, meta.EncryptionKeyVersion, meta.ContentSha256));

        // Missing blob
        await store.DeleteAsync(fileId, meta.StorageReference, "client-a");
        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            store.RetrievePlaintextBytesAsync(fileId, meta.StorageReference, meta.EncryptionKeyVersion, meta.ContentSha256));
    }

    [Fact]
    public async Task StoreAndRetrieveArchive_UsesSeparateAeadDomainFromGeneratedFileContent()
    {
        (EncryptedAchFileContentStore store, InMemoryBlobStore blobStore, AesGcmAeadEncryptionService crypto) = CreateHarness();
        Guid archiveId = Guid.NewGuid();
        byte[] plaintextBytes = Encoding.ASCII.GetBytes(new string('6', 94) + "\n" + new string('8', 94));

        StoredAchFileContentMetadata meta = await store.StoreArchiveAsync(archiveId, plaintextBytes, "client-a");
        StoredEncryptedFileBlob stored = Assert.Single(blobStore.Blobs.Values);

        Assert.DoesNotContain("6666666666", stored.Ciphertext, StringComparison.Ordinal);

        // Decryption using archive domain succeeds.
        byte[] roundTrip = await store.RetrieveArchivePlaintextBytesAsync(
            archiveId,
            meta.StorageReference,
            meta.EncryptionKeyVersion,
            meta.ContentSha256);
        Assert.Equal(plaintextBytes, roundTrip);

        // Decryption using generated-file domain must fail due to AAD domain separation.
        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            crypto.DecryptAsync(
                new EncryptedPayload(stored.Ciphertext, stored.EncryptionKeyVersion),
                new AeadContext(AeadDomains.AchGeneratedFileContent, archiveId.ToString("D"), "v1")));

        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            store.RetrievePlaintextBytesAsync(
                archiveId,
                meta.StorageReference,
                meta.EncryptionKeyVersion,
                meta.ContentSha256));

        await store.DeleteArchiveAsync(archiveId, meta.StorageReference, "client-a");
        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            store.RetrieveArchivePlaintextBytesAsync(
                archiveId,
                meta.StorageReference,
                meta.EncryptionKeyVersion,
                meta.ContentSha256));
    }

    private sealed class InMemoryBlobStore : IAchFileEncryptedBlobStore
    {
        public Dictionary<Guid, StoredEncryptedFileBlob> Blobs { get; } = [];
        public string ProviderName => "InMemory";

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
            string reference = $"mem://{fileId:D}";
            Blobs[fileId] = new StoredEncryptedFileBlob(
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
            Blobs.TryGetValue(fileId, out StoredEncryptedFileBlob? blob);
            return Task.FromResult(blob);
        }

        public Task DeleteAsync(
            Guid fileId,
            string storageReference,
            string actor,
            DateTimeOffset removedAtUtc,
            CancellationToken cancellationToken = default)
        {
            Blobs.Remove(fileId);
            return Task.CompletedTask;
        }
    }
}
