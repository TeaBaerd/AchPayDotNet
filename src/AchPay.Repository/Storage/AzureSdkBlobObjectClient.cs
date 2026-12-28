using AchPay.Repository.Configuration;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;

namespace AchPay.Repository.Storage;

internal sealed class AzureSdkBlobObjectClient : IAzureBlobObjectClient
{
    private readonly BlobContainerClient _containerClient;

    public AzureSdkBlobObjectClient(IOptions<FileStorageOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        AzureBlobFileStorageOptions blobOptions = options.Value.AzureBlob ?? new AzureBlobFileStorageOptions();

        string containerName = blobOptions.ContainerName.Trim();
        BlobServiceClient serviceClient;
        if (!string.IsNullOrWhiteSpace(blobOptions.ConnectionString))
        {
            serviceClient = new BlobServiceClient(blobOptions.ConnectionString.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(blobOptions.ServiceUri))
        {
            serviceClient = new BlobServiceClient(new Uri(blobOptions.ServiceUri.Trim(), UriKind.Absolute));
        }
        else
        {
            throw new InvalidOperationException(
                "FileStorage:AzureBlob requires either ConnectionString or ServiceUri when Provider is 'AzureBlob'.");
        }

        _containerClient = serviceClient.GetBlobContainerClient(containerName);
    }

    public async Task EnsureContainerExistsAsync(CancellationToken cancellationToken = default)
    {
        await _containerClient
            .CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task UploadImmutableAsync(
        string blobName,
        BinaryData content,
        string contentType,
        IReadOnlyDictionary<string, string> metadata,
        CancellationToken cancellationToken = default)
    {
        BlobClient blobClient = _containerClient.GetBlobClient(blobName);
        Dictionary<string, string> mutableMetadata = new(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> entry in metadata)
        {
            mutableMetadata[entry.Key] = entry.Value;
        }

        BlobUploadOptions uploadOptions = new()
        {
            HttpHeaders = new BlobHttpHeaders
            {
                ContentType = contentType
            },
            Metadata = mutableMetadata,
            Conditions = new BlobRequestConditions
            {
                IfNoneMatch = ETag.All
            }
        };

        await blobClient.UploadAsync(content, uploadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<BinaryData?> DownloadAsync(
        string blobName,
        CancellationToken cancellationToken = default)
    {
        BlobClient blobClient = _containerClient.GetBlobClient(blobName);
        try
        {
            Response<BlobDownloadResult> response = await blobClient
                .DownloadContentAsync(cancellationToken)
                .ConfigureAwait(false);
            return response.Value.Content;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteIfExistsAsync(
        string blobName,
        CancellationToken cancellationToken = default)
    {
        BlobClient blobClient = _containerClient.GetBlobClient(blobName);
        await blobClient
            .DeleteIfExistsAsync(cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }
}
