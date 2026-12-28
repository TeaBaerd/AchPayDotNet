namespace AchPay.Repository.Storage;

internal interface IAzureBlobObjectClient
{
    Task EnsureContainerExistsAsync(CancellationToken cancellationToken = default);

    Task UploadImmutableAsync(
        string blobName,
        BinaryData content,
        string contentType,
        IReadOnlyDictionary<string, string> metadata,
        CancellationToken cancellationToken = default);

    Task<BinaryData?> DownloadAsync(
        string blobName,
        CancellationToken cancellationToken = default);

    Task DeleteIfExistsAsync(
        string blobName,
        CancellationToken cancellationToken = default);
}
