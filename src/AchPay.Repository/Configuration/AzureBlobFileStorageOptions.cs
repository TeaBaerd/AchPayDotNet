namespace AchPay.Repository.Configuration;

public sealed class AzureBlobFileStorageOptions
{
    public string ConnectionString { get; set; } = string.Empty;

    public string ServiceUri { get; set; } = string.Empty;

    public string ContainerName { get; set; } = "ach-generated-files";

    public string BlobPrefix { get; set; } = "ach-files";

    public bool CreateContainerIfNotExists { get; set; }
}
