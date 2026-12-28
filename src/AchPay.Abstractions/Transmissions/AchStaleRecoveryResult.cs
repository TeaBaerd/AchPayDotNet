namespace AchPay.Abstractions.Transmissions;

public sealed record AchStaleRecoveryResult(
    int RecoveredFilesCount,
    int RecoveredTransmissionsCount,
    int RecoveredDispatchRunsCount,
    int CascadedFailedFilesCount,
    DateTimeOffset RecoveredAtUtc);
