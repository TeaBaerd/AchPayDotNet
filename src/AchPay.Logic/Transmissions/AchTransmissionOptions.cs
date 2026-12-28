namespace AchPay.Logic.Transmissions;

public sealed class AchTransmissionOptions
{
    public const string SectionName = "AchTransmission";

    public string Transport { get; set; } = string.Empty;

    public int MaxAttempts { get; set; } = 3;

    public int InitialRetryDelaySeconds { get; set; } = 30;

    public int MaxRetryDelaySeconds { get; set; } = 3600;

    public double RetryBackoffMultiplier { get; set; } = 2.0;

    public int LockLeaseSeconds { get; set; } = 60;

    public int LockRenewIntervalSeconds { get; set; } = 20;

    public int StaleTransmissionThresholdSeconds { get; set; } = 300;

    public int StaleDispatchRunThresholdSeconds { get; set; } = 600;

    public bool EnableBackgroundSchedulers { get; set; } = true;

    public int CutoffDispatchLeadMinutes { get; set; } = 15;

    public int CutoffDispatchGraceMinutes { get; set; } = 5;

    public int CutoffSchedulerPollIntervalSeconds { get; set; } = 30;

    public int RetrySchedulerPollIntervalSeconds { get; set; } = 30;

    public int AckPollSchedulerIntervalSeconds { get; set; } = 60;

    public int RecoverySweeperIntervalSeconds { get; set; } = 60;

    public int MaxFilesPerDispatchBatch { get; set; } = 100;

    public int MaxPendingAckPollsPerSweep { get; set; } = 100;

    public LocalMockOdfiOptions LocalMock { get; set; } = new();

    public BankApiOdfiOptions BankApi { get; set; } = new();

    public SftpOdfiOptions Sftp { get; set; } = new();
}

public sealed class LocalMockOdfiOptions
{
    public string Mode { get; set; } = "Accept";

    public string AckPollResolution { get; set; } = "Acknowledged";
}

public sealed class BankApiOdfiOptions
{
    public string BaseUri { get; set; } = string.Empty;

    public string UploadPath { get; set; } = "/api/v1/ach-files";

    public string AcknowledgmentPathTemplate { get; set; } = "/api/v1/ach-files/{referenceId}/acknowledgment";

    public string? BearerToken { get; set; }

    public string? ApiKeyHeaderName { get; set; }

    public string? ApiKeyValue { get; set; }

    public int TimeoutSeconds { get; set; } = 30;

    public int MaxTransportRetries { get; set; } = 2;
}

public sealed class SftpOdfiOptions
{
    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 22;

    public string Username { get; set; } = string.Empty;

    public string? Password { get; set; }

    public string? PrivateKeyPem { get; set; }

    public string? PrivateKeyPath { get; set; }

    public string? PrivateKeyPassphrase { get; set; }

    public string ExpectedHostKeySha256 { get; set; } = string.Empty;

    public string RemoteUploadDirectory { get; set; } = "/inbound";

    public string? RemoteAckDirectory { get; set; }

    public int TimeoutSeconds { get; set; } = 30;
}
