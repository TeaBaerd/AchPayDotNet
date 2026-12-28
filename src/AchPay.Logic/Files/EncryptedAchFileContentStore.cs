using System.Security.Cryptography;
using System.Text;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using Microsoft.Extensions.Logging;

namespace AchPay.Logic.Files;

internal sealed partial class EncryptedAchFileContentStore : IAchFileContentStore
{
    private const string SchemaVersion = "v1";
    private const int Sha256ByteLength = 32;

    private readonly IAeadEncryptionService _encryptionService;
    private readonly IAchFileEncryptedBlobStore _blobStore;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<EncryptedAchFileContentStore> _logger;

    public EncryptedAchFileContentStore(
        IAeadEncryptionService encryptionService,
        IAchFileEncryptedBlobStore blobStore,
        TimeProvider timeProvider,
        ILogger<EncryptedAchFileContentStore> logger)
    {
        _encryptionService = encryptionService ?? throw new ArgumentNullException(nameof(encryptionService));
        _blobStore = blobStore ?? throw new ArgumentNullException(nameof(blobStore));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<StoredAchFileContentMetadata> StoreAsync(
        Guid fileId,
        ReadOnlyMemory<byte> plaintextNachaBytes,
        string actor,
        CancellationToken cancellationToken = default)
    {
        if (fileId == Guid.Empty)
        {
            throw new ArgumentException("File ID cannot be empty.", nameof(fileId));
        }

        if (plaintextNachaBytes.IsEmpty)
        {
            throw new ArgumentException("Plaintext NACHA payload cannot be empty.", nameof(plaintextNachaBytes));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        byte[] sha256Bytes = SHA256.HashData(plaintextNachaBytes.Span);
        string contentSha256 = Convert.ToHexStringLower(sha256Bytes);

        AeadContext context = new(AeadDomains.AchGeneratedFileContent, fileId.ToString("D"), SchemaVersion);
        EncryptedPayload encrypted = await _encryptionService
            .EncryptAsync(plaintextNachaBytes, context, cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string storageReference = await _blobStore
            .PutAsync(
                fileId,
                encrypted.Ciphertext,
                encrypted.KeyVersion,
                contentSha256,
                plaintextNachaBytes.Length,
                actor,
                now,
                cancellationToken)
            .ConfigureAwait(false);

        LogFileContentStored(_logger, fileId, _blobStore.ProviderName, encrypted.KeyVersion, plaintextNachaBytes.Length);

        return new StoredAchFileContentMetadata(
            _blobStore.ProviderName,
            storageReference,
            encrypted.KeyVersion,
            contentSha256,
            plaintextNachaBytes.Length);
    }

    public async Task<byte[]> RetrievePlaintextBytesAsync(
        Guid fileId,
        string storageReference,
        string encryptionKeyVersion,
        string expectedSha256Hex,
        CancellationToken cancellationToken = default)
    {
        if (fileId == Guid.Empty)
        {
            throw new ArgumentException("File ID cannot be empty.", nameof(fileId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(encryptionKeyVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSha256Hex);

        StoredEncryptedFileBlob blob = await _blobStore
            .GetAsync(fileId, storageReference, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("Encrypted ACH file content was not found.");

        if (!string.Equals(blob.EncryptionKeyVersion, encryptionKeyVersion, StringComparison.Ordinal))
        {
            throw new AeadEncryptionException("Encrypted ACH file content metadata mismatch.");
        }

        if (!string.Equals(blob.ContentSha256, expectedSha256Hex, StringComparison.OrdinalIgnoreCase))
        {
            throw new AeadEncryptionException("Encrypted ACH file content integrity verification failed.");
        }

        AeadContext context = new(AeadDomains.AchGeneratedFileContent, fileId.ToString("D"), SchemaVersion);
        EncryptedPayload payload = new(blob.Ciphertext, blob.EncryptionKeyVersion);
        byte[] plaintextBytes = await _encryptionService
            .DecryptAsync(payload, context, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            if (blob.PlaintextByteLength != plaintextBytes.Length)
            {
                CryptographicOperations.ZeroMemory(plaintextBytes);
                throw new AeadEncryptionException("Encrypted ACH file content integrity verification failed.");
            }

            byte[] expectedHash;
            try
            {
                expectedHash = Convert.FromHexString(expectedSha256Hex);
            }
            catch (FormatException)
            {
                CryptographicOperations.ZeroMemory(plaintextBytes);
                throw new AeadEncryptionException("Encrypted ACH file content integrity verification failed.");
            }

            if (expectedHash.Length != Sha256ByteLength)
            {
                CryptographicOperations.ZeroMemory(plaintextBytes);
                throw new AeadEncryptionException("Encrypted ACH file content integrity verification failed.");
            }

            byte[] actualHash = SHA256.HashData(plaintextBytes);
            if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
            {
                CryptographicOperations.ZeroMemory(plaintextBytes);
                throw new AeadEncryptionException("Encrypted ACH file content integrity verification failed.");
            }

            LogFileContentRetrieved(_logger, fileId, blob.StorageProvider, blob.EncryptionKeyVersion, plaintextBytes.Length);
            return plaintextBytes;
        }
        catch (AeadEncryptionException)
        {
            throw;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
            throw;
        }
    }

    public async Task<string> RetrievePlaintextStringAsync(
        Guid fileId,
        string storageReference,
        string encryptionKeyVersion,
        string expectedSha256Hex,
        CancellationToken cancellationToken = default)
    {
        byte[] plaintextBytes = await RetrievePlaintextBytesAsync(
            fileId,
            storageReference,
            encryptionKeyVersion,
            expectedSha256Hex,
            cancellationToken).ConfigureAwait(false);

        try
        {
            return Encoding.ASCII.GetString(plaintextBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    public Task DeleteAsync(
        Guid fileId,
        string storageReference,
        string actor,
        CancellationToken cancellationToken = default)
    {
        return _blobStore.DeleteAsync(fileId, storageReference, actor, _timeProvider.GetUtcNow(), cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Stored encrypted ACH file content (fileId={FileId}, storageProvider={StorageProvider}, keyVersion={KeyVersion}, byteLength={ByteLength}).")]
    private static partial void LogFileContentStored(ILogger logger, Guid fileId, string storageProvider, string keyVersion, long byteLength);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retrieved and verified encrypted ACH file content (fileId={FileId}, storageProvider={StorageProvider}, keyVersion={KeyVersion}, byteLength={ByteLength}).")]
    private static partial void LogFileContentRetrieved(ILogger logger, Guid fileId, string storageProvider, string keyVersion, long byteLength);
}
