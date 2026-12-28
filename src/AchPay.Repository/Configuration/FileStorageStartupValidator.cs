using System.Text.RegularExpressions;
using AchPay.Abstractions.Files;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AchPay.Repository.Configuration;

public sealed partial class FileStorageStartupValidator : IHostedService
{
    private readonly IOptions<FileStorageOptions> _options;
    private readonly IHostEnvironment _environment;

    public FileStorageStartupValidator(
        IOptions<FileStorageOptions> options,
        IHostEnvironment environment)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Validate(_options.Value, _environment.IsProduction());
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    internal static string Validate(FileStorageOptions options, bool isProduction)
    {
        ArgumentNullException.ThrowIfNull(options);

        string provider = options.Provider?.Trim() ?? string.Empty;
        bool isSqlServer = string.Equals(provider, AchFileGenerationConstants.StorageProviderSqlServer, StringComparison.OrdinalIgnoreCase);
        bool isAzureBlob = string.Equals(provider, AchFileGenerationConstants.StorageProviderAzureBlob, StringComparison.OrdinalIgnoreCase);

        if (!isSqlServer && !isAzureBlob)
        {
            throw new InvalidOperationException(
                "FileStorage:Provider must be either 'SqlServer' or 'AzureBlob'.");
        }

        if (isSqlServer)
        {
            if (isProduction && !options.AllowSqlFallbackInProduction)
            {
                throw new InvalidOperationException(
                    "FileStorage:Provider 'SqlServer' is blocked in Production unless FileStorage:AllowSqlFallbackInProduction is explicitly set to true. Configure 'AzureBlob' for production deployments.");
            }

            return AchFileGenerationConstants.StorageProviderSqlServer;
        }

        ValidateAzureBlob(options.AzureBlob ?? new AzureBlobFileStorageOptions(), isProduction);
        return AchFileGenerationConstants.StorageProviderAzureBlob;
    }

    private static void ValidateAzureBlob(AzureBlobFileStorageOptions blobOptions, bool isProduction)
    {
        string containerName = blobOptions.ContainerName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(containerName) || !ValidContainerNameRegex().IsMatch(containerName))
        {
            throw new InvalidOperationException(
                "FileStorage:AzureBlob:ContainerName must be 3 to 63 lowercase letters, digits, or single hyphens, starting and ending with a letter or digit.");
        }

        bool hasConnectionString = !string.IsNullOrWhiteSpace(blobOptions.ConnectionString);
        bool hasServiceUri = !string.IsNullOrWhiteSpace(blobOptions.ServiceUri);

        if (!hasConnectionString && !hasServiceUri)
        {
            throw new InvalidOperationException(
                "FileStorage:AzureBlob requires either ConnectionString or ServiceUri when Provider is 'AzureBlob'.");
        }

        if (hasServiceUri)
        {
            if (!Uri.TryCreate(blobOptions.ServiceUri.Trim(), UriKind.Absolute, out Uri? serviceUri))
            {
                throw new InvalidOperationException(
                    "FileStorage:AzureBlob:ServiceUri must be a valid absolute URI.");
            }

            if (isProduction && !string.Equals(serviceUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "FileStorage:AzureBlob:ServiceUri must use HTTPS in Production.");
            }

            if (!isProduction
                && !string.Equals(serviceUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(serviceUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "FileStorage:AzureBlob:ServiceUri must use HTTP or HTTPS.");
            }
        }

        string prefix = blobOptions.BlobPrefix ?? string.Empty;
        if (prefix.Length > 0)
        {
            if (prefix.Contains("..", StringComparison.Ordinal)
                || prefix.Contains('\\', StringComparison.Ordinal)
                || prefix.StartsWith('/')
                || prefix.EndsWith('/')
                || prefix.Contains("//", StringComparison.Ordinal)
                || prefix.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                throw new InvalidOperationException(
                    "FileStorage:AzureBlob:BlobPrefix must not contain '..', backslashes, whitespace, control characters, empty segments, or leading/trailing '/'.");
            }
        }
    }

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9]|-(?!-)){1,61}[a-z0-9]$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidContainerNameRegex();
}
