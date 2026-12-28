using AchPay.Abstractions.Transmissions;
using AchPay.Logic.Transmissions.Transports;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Transmissions;

public sealed class AchTransmissionStartupValidator : IHostedService
{
    private readonly IOptions<AchTransmissionOptions> _options;
    private readonly IHostEnvironment _environment;

    public AchTransmissionStartupValidator(
        IOptions<AchTransmissionOptions> options,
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

    internal static string Validate(AchTransmissionOptions options, bool isProduction)
    {
        ArgumentNullException.ThrowIfNull(options);

        ValidateCommonBounds(options);

        string rawTransport = options.Transport?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(rawTransport))
        {
            if (isProduction)
            {
                throw new InvalidOperationException(
                    "AchTransmission:Transport must be explicitly configured as 'BankApi' or 'Sftp' in Production.");
            }

            rawTransport = AchTransmissionConstants.TransportLocalMock;
        }

        if (string.Equals(rawTransport, AchTransmissionConstants.TransportLocalMock, StringComparison.OrdinalIgnoreCase))
        {
            if (isProduction)
            {
                throw new InvalidOperationException(
                    "AchTransmission:Transport 'LocalMock' is blocked in Production. Configure 'BankApi' or 'Sftp'.");
            }

            ValidateLocalMock(options.LocalMock ?? new LocalMockOdfiOptions());
            return AchTransmissionConstants.TransportLocalMock;
        }

        if (string.Equals(rawTransport, AchTransmissionConstants.TransportBankApi, StringComparison.OrdinalIgnoreCase))
        {
            ValidateBankApi(options.BankApi ?? new BankApiOdfiOptions());
            return AchTransmissionConstants.TransportBankApi;
        }

        if (string.Equals(rawTransport, AchTransmissionConstants.TransportSftp, StringComparison.OrdinalIgnoreCase))
        {
            ValidateSftp(options.Sftp ?? new SftpOdfiOptions());
            return AchTransmissionConstants.TransportSftp;
        }

        throw new InvalidOperationException(
            "AchTransmission:Transport must be one of: 'LocalMock', 'BankApi', 'Sftp'.");
    }

    internal static bool IsAllowedBankApiUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && uri.IsLoopback;
    }

    private static void ValidateCommonBounds(AchTransmissionOptions options)
    {
        if (options.MaxAttempts < 1 || options.MaxAttempts > 20)
        {
            throw new InvalidOperationException("AchTransmission:MaxAttempts must be between 1 and 20.");
        }

        if (options.InitialRetryDelaySeconds < 1)
        {
            throw new InvalidOperationException("AchTransmission:InitialRetryDelaySeconds must be at least 1.");
        }

        if (options.MaxRetryDelaySeconds < options.InitialRetryDelaySeconds)
        {
            throw new InvalidOperationException("AchTransmission:MaxRetryDelaySeconds must be >= InitialRetryDelaySeconds.");
        }

        if (options.RetryBackoffMultiplier < 1.0 || options.RetryBackoffMultiplier > 10.0 || double.IsNaN(options.RetryBackoffMultiplier))
        {
            throw new InvalidOperationException("AchTransmission:RetryBackoffMultiplier must be between 1.0 and 10.0.");
        }

        if (options.LockLeaseSeconds < 5)
        {
            throw new InvalidOperationException("AchTransmission:LockLeaseSeconds must be at least 5.");
        }

        if (options.LockRenewIntervalSeconds < 1 || options.LockRenewIntervalSeconds >= options.LockLeaseSeconds)
        {
            throw new InvalidOperationException("AchTransmission:LockRenewIntervalSeconds must be between 1 and LockLeaseSeconds - 1.");
        }

        if (options.StaleTransmissionThresholdSeconds < 30)
        {
            throw new InvalidOperationException("AchTransmission:StaleTransmissionThresholdSeconds must be at least 30.");
        }

        if (options.StaleDispatchRunThresholdSeconds < 30)
        {
            throw new InvalidOperationException("AchTransmission:StaleDispatchRunThresholdSeconds must be at least 30.");
        }

        if (options.CutoffDispatchLeadMinutes < 0 || options.CutoffDispatchGraceMinutes < 0)
        {
            throw new InvalidOperationException("AchTransmission cutoff lead and grace minutes cannot be negative.");
        }

        if (options.CutoffSchedulerPollIntervalSeconds < 1
            || options.RetrySchedulerPollIntervalSeconds < 1
            || options.AckPollSchedulerIntervalSeconds < 1
            || options.RecoverySweeperIntervalSeconds < 1)
        {
            throw new InvalidOperationException("AchTransmission scheduler poll intervals must be at least 1 second.");
        }

        if (options.MaxFilesPerDispatchBatch < 1 || options.MaxFilesPerDispatchBatch > 1000)
        {
            throw new InvalidOperationException("AchTransmission:MaxFilesPerDispatchBatch must be between 1 and 1000.");
        }

        if (options.MaxPendingAckPollsPerSweep < 1 || options.MaxPendingAckPollsPerSweep > 1000)
        {
            throw new InvalidOperationException("AchTransmission:MaxPendingAckPollsPerSweep must be between 1 and 1000.");
        }
    }

    private static void ValidateLocalMock(LocalMockOdfiOptions mock)
    {
        string mode = mock.Mode?.Trim() ?? string.Empty;
        if (!string.Equals(mode, "Accept", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(mode, "PendingAck", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(mode, "Reject", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(mode, "TransientFailure", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(mode, "PermanentFailure", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "AchTransmission:LocalMock:Mode must be one of: Accept, PendingAck, Reject, TransientFailure, PermanentFailure.");
        }

        string ackResolution = mock.AckPollResolution?.Trim() ?? string.Empty;
        if (!string.Equals(ackResolution, "Acknowledged", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(ackResolution, "Rejected", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(ackResolution, "Pending", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "AchTransmission:LocalMock:AckPollResolution must be one of: Acknowledged, Rejected, Pending.");
        }
    }

    private static void ValidateBankApi(BankApiOdfiOptions bankApi)
    {
        if (string.IsNullOrWhiteSpace(bankApi.BaseUri)
            || !Uri.TryCreate(bankApi.BaseUri.Trim(), UriKind.Absolute, out Uri? baseUri))
        {
            throw new InvalidOperationException("AchTransmission:BankApi:BaseUri must be a valid absolute URI.");
        }

        if (!IsAllowedBankApiUri(baseUri))
        {
            throw new InvalidOperationException(
                "AchTransmission:BankApi:BaseUri must use HTTPS (HTTP is allowed only for localhost/loopback).");
        }

        if (string.IsNullOrWhiteSpace(bankApi.UploadPath) || !bankApi.UploadPath.Trim().StartsWith('/'))
        {
            throw new InvalidOperationException("AchTransmission:BankApi:UploadPath must start with '/'.");
        }

        if (string.IsNullOrWhiteSpace(bankApi.AcknowledgmentPathTemplate)
            || !bankApi.AcknowledgmentPathTemplate.Contains("{referenceId}", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "AchTransmission:BankApi:AcknowledgmentPathTemplate must contain '{referenceId}'.");
        }

        if (bankApi.TimeoutSeconds < 1 || bankApi.TimeoutSeconds > 300)
        {
            throw new InvalidOperationException("AchTransmission:BankApi:TimeoutSeconds must be between 1 and 300.");
        }

        if (bankApi.MaxTransportRetries < 0 || bankApi.MaxTransportRetries > 5)
        {
            throw new InvalidOperationException("AchTransmission:BankApi:MaxTransportRetries must be between 0 and 5.");
        }

        if (!string.IsNullOrWhiteSpace(bankApi.ApiKeyValue) && string.IsNullOrWhiteSpace(bankApi.ApiKeyHeaderName))
        {
            throw new InvalidOperationException(
                "AchTransmission:BankApi:ApiKeyHeaderName is required when ApiKeyValue is configured.");
        }
    }

    private static void ValidateSftp(SftpOdfiOptions sftp)
    {
        if (string.IsNullOrWhiteSpace(sftp.Host))
        {
            throw new InvalidOperationException("AchTransmission:Sftp:Host is required.");
        }

        if (sftp.Port < 1 || sftp.Port > 65535)
        {
            throw new InvalidOperationException("AchTransmission:Sftp:Port must be between 1 and 65535.");
        }

        if (string.IsNullOrWhiteSpace(sftp.Username))
        {
            throw new InvalidOperationException("AchTransmission:Sftp:Username is required.");
        }

        bool hasPassword = !string.IsNullOrWhiteSpace(sftp.Password);
        bool hasPem = !string.IsNullOrWhiteSpace(sftp.PrivateKeyPem);
        bool hasPath = !string.IsNullOrWhiteSpace(sftp.PrivateKeyPath);
        if (!hasPassword && !hasPem && !hasPath)
        {
            throw new InvalidOperationException(
                "AchTransmission:Sftp requires Password, PrivateKeyPem, or PrivateKeyPath.");
        }

        if (string.IsNullOrWhiteSpace(sftp.RemoteUploadDirectory)
            || ContainsInvalidDirectoryChars(sftp.RemoteUploadDirectory))
        {
            throw new InvalidOperationException(
                "AchTransmission:Sftp:RemoteUploadDirectory must be non-empty and must not contain '..' or control characters.");
        }

        if (!string.IsNullOrWhiteSpace(sftp.RemoteAckDirectory)
            && ContainsInvalidDirectoryChars(sftp.RemoteAckDirectory))
        {
            throw new InvalidOperationException(
                "AchTransmission:Sftp:RemoteAckDirectory must not contain '..' or control characters.");
        }

        _ = SftpHostKeyVerifier.ParseExpectedSha256(sftp.ExpectedHostKeySha256);

        if (sftp.TimeoutSeconds < 1 || sftp.TimeoutSeconds > 300)
        {
            throw new InvalidOperationException("AchTransmission:Sftp:TimeoutSeconds must be between 1 and 300.");
        }
    }

    private static bool ContainsInvalidDirectoryChars(string path)
    {
        return path.Contains("..", StringComparison.Ordinal)
            || path.Contains('\\', StringComparison.Ordinal)
            || path.Any(static c => char.IsControl(c));
    }
}
