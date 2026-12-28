using System.Text.Json;
using AchPay.Abstractions.Files;
using AchPay.Repository.Configuration;
using Microsoft.Extensions.Options;

namespace AchPay.Repository.Storage;

internal sealed class AzureBlobAchFileEncryptedBlobStore : IAchFileEncryptedBlobStore
{
    private const string EnvelopeSchemaVersion = "v1";
    private const string EnvelopeContentType = "application/octet-stream";
    private static readonly JsonSerializerOptions EnvelopeJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IAzureBlobObjectClient _blobClient;
    private readonly AzureBlobFileStorageOptions _options;
    private bool _containerEnsured;

    public AzureBlobAchFileEncryptedBlobStore(
        IAzureBlobObjectClient blobClient,
        IOptions<FileStorageOptions> options)
    {
        _blobClient = blobClient ?? throw new ArgumentNullException(nameof(blobClient));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.AzureBlob ?? new AzureBlobFileStorageOptions();
    }

    public string ProviderName => AchFileGenerationConstants.StorageProviderAzureBlob;

    public async Task<string> PutAsync(
        Guid fileId,
        string ciphertext,
        string encryptionKeyVersion,
        string contentSha256,
        long plaintextByteLength,
        string actor,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (fileId == Guid.Empty)
        {
            throw new ArgumentException("File ID cannot be empty.", nameof(fileId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(ciphertext);
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptionKeyVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentSha256);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (plaintextByteLength <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(plaintextByteLength), plaintextByteLength, "Plaintext byte length must be positive.");
        }

        if (_options.CreateContainerIfNotExists && !_containerEnsured)
        {
            await _blobClient.EnsureContainerExistsAsync(cancellationToken).ConfigureAwait(false);
            _containerEnsured = true;
        }

        string blobName = BuildBlobName(fileId);
        EncryptedBlobEnvelope envelope = new(
            ciphertext,
            encryptionKeyVersion,
            contentSha256.ToLowerInvariant(),
            plaintextByteLength,
            EnvelopeSchemaVersion);

        BinaryData data = BinaryData.FromObjectAsJson(envelope, EnvelopeJsonOptions);
        Dictionary<string, string> metadata = new(StringComparer.Ordinal)
        {
            ["keyVersion"] = encryptionKeyVersion,
            ["contentSha256"] = envelope.ContentSha256
        };

        await _blobClient
            .UploadImmutableAsync(blobName, data, EnvelopeContentType, metadata, cancellationToken)
            .ConfigureAwait(false);

        return blobName;
    }

    public async Task<StoredEncryptedFileBlob?> GetAsync(
        Guid fileId,
        string storageReference,
        CancellationToken cancellationToken = default)
    {
        if (fileId == Guid.Empty)
        {
            throw new ArgumentException("File ID cannot be empty.", nameof(fileId));
        }

        string blobName = string.IsNullOrWhiteSpace(storageReference)
            ? BuildBlobName(fileId)
            : storageReference.Trim();

        BinaryData? data = await _blobClient.DownloadAsync(blobName, cancellationToken).ConfigureAwait(false);
        if (data is null)
        {
            return null;
        }

        EncryptedBlobEnvelope envelope = JsonSerializer.Deserialize<EncryptedBlobEnvelope>(data.ToMemory().Span, EnvelopeJsonOptions)
            ?? throw new InvalidOperationException("Stored encrypted file envelope could not be deserialized.");

        if (string.IsNullOrWhiteSpace(envelope.Ciphertext)
            || string.IsNullOrWhiteSpace(envelope.KeyVersion)
            || string.IsNullOrWhiteSpace(envelope.ContentSha256)
            || envelope.PlaintextByteLength <= 0)
        {
            throw new InvalidOperationException("Stored encrypted file envelope is incomplete.");
        }

        return new StoredEncryptedFileBlob(
            fileId,
            envelope.Ciphertext,
            envelope.KeyVersion,
            envelope.ContentSha256,
            envelope.PlaintextByteLength,
            ProviderName,
            blobName);
    }

    public async Task DeleteAsync(
        Guid fileId,
        string storageReference,
        string actor,
        DateTimeOffset removedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (fileId == Guid.Empty)
        {
            return;
        }

        string blobName = string.IsNullOrWhiteSpace(storageReference)
            ? BuildBlobName(fileId)
            : storageReference.Trim();

        await _blobClient.DeleteIfExistsAsync(blobName, cancellationToken).ConfigureAwait(false);
    }

    private string BuildBlobName(Guid fileId)
    {
        string prefix = _options.BlobPrefix?.Trim() ?? string.Empty;
        return string.IsNullOrEmpty(prefix)
            ? $"{fileId:D}.enc"
            : $"{prefix}/{fileId:D}.enc";
    }

    private sealed record EncryptedBlobEnvelope(
        string Ciphertext,
        string KeyVersion,
        string ContentSha256,
        long PlaintextByteLength,
        string SchemaVersion);
}
