using AchPay.Abstractions.Files;

namespace AchPay.Repository.Configuration;

public sealed class FileStorageOptions
{
    public const string SectionName = "FileStorage";

    public string Provider { get; set; } = AchFileGenerationConstants.StorageProviderSqlServer;

    public bool AllowSqlFallbackInProduction { get; set; }

    public AzureBlobFileStorageOptions AzureBlob { get; set; } = new();
}
