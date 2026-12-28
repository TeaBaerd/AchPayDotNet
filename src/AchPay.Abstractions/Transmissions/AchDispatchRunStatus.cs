namespace AchPay.Abstractions.Transmissions;

public enum AchDispatchRunStatus
{
    InProgress,
    Completed,
    CompletedWithErrors,
    SkippedLockUnavailable,
    Failed
}
