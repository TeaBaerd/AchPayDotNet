using System.Text;
using System.Text.Json;
using AchPay.Abstractions.Files;
using AchPay.Repository.Configuration;
using AchPay.Repository.Storage;
using Microsoft.Extensions.Options;

namespace AchPay.Repository.Tests;

public sealed class AzureBlobAndFileStorageValidatorTests
{
    [Fact]
    public async Task AzureBlobStore_UploadsImmutableCamelCaseEnvelopeAndHandlesRoundTripAndDelete()
    {
        FakeAzureBlobObjectClient fakeClient = new();
        IOptions<FileStorageOptions> options = Options.Create(new FileStorageOptions
        {
            Provider = AchFileGenerationConstants.StorageProviderAzureBlob,
            AzureBlob = new AzureBlobFileStorageOptions
            {
                ContainerName = "ach-generated-files",
                BlobPrefix = "prod/ach",
                CreateContainerIfNotExists = true
            }
        });

        AzureBlobAchFileEncryptedBlobStore store = new(fakeClient, options);
        Guid fileId = Guid.NewGuid();
        string sha256 = new('a', 64);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        string blobName = await store.PutAsync(
            fileId,
            "BASE64_CIPHERTEXT_ONLY",
            "v2",
            sha256,
            940,
            "client-a",
            now);

        Assert.Equal(1, fakeClient.EnsureContainerCalls);
        Assert.Equal($"prod/ach/{fileId:D}.enc", blobName);
        Assert.Equal("application/octet-stream", fakeClient.LastContentType);

        string json = Encoding.UTF8.GetString(fakeClient.Blobs[blobName].ToMemory().Span);
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.Equal("BASE64_CIPHERTEXT_ONLY", doc.RootElement.GetProperty("ciphertext").GetString());
        Assert.Equal("v2", doc.RootElement.GetProperty("keyVersion").GetString());
        Assert.Equal(sha256, doc.RootElement.GetProperty("contentSha256").GetString());
        Assert.Equal(940L, doc.RootElement.GetProperty("plaintextByteLength").GetInt64());
        Assert.Equal("v1", doc.RootElement.GetProperty("schemaVersion").GetString());
        Assert.Equal("v2", fakeClient.LastMetadata["keyVersion"]);
        Assert.Equal(sha256, fakeClient.LastMetadata["contentSha256"]);

        StoredEncryptedFileBlob? loaded = await store.GetAsync(fileId, blobName);
        Assert.NotNull(loaded);
        Assert.Equal(AchFileGenerationConstants.StorageProviderAzureBlob, loaded.StorageProvider);
        Assert.Equal("BASE64_CIPHERTEXT_ONLY", loaded.Ciphertext);
        Assert.Equal("v2", loaded.EncryptionKeyVersion);
        Assert.Equal(sha256, loaded.ContentSha256);
        Assert.Equal(940L, loaded.PlaintextByteLength);

        await store.DeleteAsync(fileId, blobName, "client-a", now.AddMinutes(1));
        Assert.Null(await store.GetAsync(fileId, blobName));
    }

    [Fact]
    public void FileStorageStartupValidator_EnforcesProviderProductionAndAzureBlobRules()
    {
        // Invalid provider
        Assert.Throws<InvalidOperationException>(() =>
            FileStorageStartupValidator.Validate(new FileStorageOptions { Provider = "LocalDisk" }, isProduction: false));

        // Production blocks SqlServer fallback by default
        Assert.Throws<InvalidOperationException>(() =>
            FileStorageStartupValidator.Validate(new FileStorageOptions { Provider = "SqlServer", AllowSqlFallbackInProduction = false }, isProduction: true));

        // Production allows SqlServer when explicitly opted in
        Assert.Equal("SqlServer", FileStorageStartupValidator.Validate(
            new FileStorageOptions { Provider = "sqlserver", AllowSqlFallbackInProduction = true }, isProduction: true));

        // Non-production allows SqlServer
        Assert.Equal("SqlServer", FileStorageStartupValidator.Validate(
            new FileStorageOptions { Provider = "SqlServer" }, isProduction: false));

        // AzureBlob missing both ConnectionString and ServiceUri
        Assert.Throws<InvalidOperationException>(() =>
            FileStorageStartupValidator.Validate(new FileStorageOptions
            {
                Provider = "AzureBlob",
                AzureBlob = new AzureBlobFileStorageOptions { ContainerName = "ach-files" }
            }, isProduction: false));

        // AzureBlob invalid container names
        foreach (string badContainer in new[] { "ab", "UPPER", "bad--name", "-leading", "trailing-" })
        {
            Assert.Throws<InvalidOperationException>(() =>
                FileStorageStartupValidator.Validate(new FileStorageOptions
                {
                    Provider = "AzureBlob",
                    AzureBlob = new AzureBlobFileStorageOptions
                    {
                        ContainerName = badContainer,
                        ConnectionString = "UseDevelopmentStorage=true"
                    }
                }, isProduction: false));
        }

        // AzureBlob ServiceUri HTTPS rule in Production vs HTTP in non-Prod
        Assert.Throws<InvalidOperationException>(() =>
            FileStorageStartupValidator.Validate(new FileStorageOptions
            {
                Provider = "AzureBlob",
                AzureBlob = new AzureBlobFileStorageOptions
                {
                    ContainerName = "ach-files",
                    ServiceUri = "http://localhost:10000/devstoreaccount1"
                }
            }, isProduction: true));

        Assert.Equal("AzureBlob", FileStorageStartupValidator.Validate(
            new FileStorageOptions
            {
                Provider = "AzureBlob",
                AzureBlob = new AzureBlobFileStorageOptions
                {
                    ContainerName = "ach-files",
                    ServiceUri = "http://localhost:10000/devstoreaccount1"
                }
            }, isProduction: false));

        Assert.Equal("AzureBlob", FileStorageStartupValidator.Validate(
            new FileStorageOptions
            {
                Provider = "AzureBlob",
                AzureBlob = new AzureBlobFileStorageOptions
                {
                    ContainerName = "ach-files",
                    ServiceUri = "https://acct.blob.core.windows.net/?sv=2024"
                }
            }, isProduction: true));

        // AzureBlob path traversal / invalid prefix rejection
        foreach (string badPrefix in new[] { "../escape", "a/../b", "/leading", "trailing/", "a//b", "a\\b", "has space" })
        {
            Assert.Throws<InvalidOperationException>(() =>
                FileStorageStartupValidator.Validate(new FileStorageOptions
                {
                    Provider = "AzureBlob",
                    AzureBlob = new AzureBlobFileStorageOptions
                    {
                        ContainerName = "ach-files",
                        ConnectionString = "UseDevelopmentStorage=true",
                        BlobPrefix = badPrefix
                    }
                }, isProduction: false));
        }
    }

    private sealed class FakeAzureBlobObjectClient : IAzureBlobObjectClient
    {
        public Dictionary<string, BinaryData> Blobs { get; } = [];
        public int EnsureContainerCalls { get; private set; }
        public string? LastContentType { get; private set; }
        public IReadOnlyDictionary<string, string> LastMetadata { get; private set; } = new Dictionary<string, string>();

        public Task EnsureContainerExistsAsync(CancellationToken cancellationToken = default)
        {
            EnsureContainerCalls++;
            return Task.CompletedTask;
        }

        public Task UploadImmutableAsync(
            string blobName,
            BinaryData content,
            string contentType,
            IReadOnlyDictionary<string, string> metadata,
            CancellationToken cancellationToken = default)
        {
            if (Blobs.ContainsKey(blobName))
            {
                throw new InvalidOperationException("Blob already exists.");
            }

            Blobs[blobName] = content;
            LastContentType = contentType;
            LastMetadata = metadata;
            return Task.CompletedTask;
        }

        public Task<BinaryData?> DownloadAsync(string blobName, CancellationToken cancellationToken = default)
        {
            Blobs.TryGetValue(blobName, out BinaryData? data);
            return Task.FromResult(data);
        }

        public Task DeleteIfExistsAsync(string blobName, CancellationToken cancellationToken = default)
        {
            Blobs.Remove(blobName);
            return Task.CompletedTask;
        }
    }
}
