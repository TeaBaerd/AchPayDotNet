namespace AchPay.Abstractions.Transmissions;

public static class AchTransmissionConstants
{
    public const string TransportLocalMock = "LocalMock";
    public const string TransportBankApi = "BankApi";
    public const string TransportSftp = "Sftp";

    public const string ClientDispatchLockPrefix = "achpay:dispatch:client:";
    public const string CutoffDispatchLockName = "achpay:dispatch:cutoff";
    public const string RetrySweepLockName = "achpay:dispatch:retries";
    public const string AckPollSweepLockName = "achpay:dispatch:ack-poll";
    public const string StaleRecoveryLockName = "achpay:dispatch:recovery";

    public const string SchedulerActor = "system:scheduler";
    public const string RecoveryActor = "system:recovery";

    public const string ScopeClient = "CLIENT";
    public const string ScopeAllClients = "ALL_CLIENTS";

    public const int MaxOdfiReferenceIdLength = 128;
    public const int MaxAcknowledgmentCodeLength = 32;
    public const int MaxErrorCodeLength = 64;
    public const int MaxErrorMessageLength = 500;
    public const int MaxCutoffWindowKeyLength = 64;
}
