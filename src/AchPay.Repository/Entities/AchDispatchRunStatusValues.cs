using AchPay.Abstractions.Transmissions;

namespace AchPay.Repository.Entities;

internal static class AchDispatchRunStatusValues
{
    public const string InProgress = "IN_PROGRESS";
    public const string Completed = "COMPLETED";
    public const string CompletedWithErrors = "COMPLETED_WITH_ERRORS";
    public const string SkippedLockUnavailable = "SKIPPED_LOCK_UNAVAILABLE";
    public const string Failed = "FAILED";

    public static string ToStorageValue(AchDispatchRunStatus status)
    {
        return status switch
        {
            AchDispatchRunStatus.InProgress => InProgress,
            AchDispatchRunStatus.Completed => Completed,
            AchDispatchRunStatus.CompletedWithErrors => CompletedWithErrors,
            AchDispatchRunStatus.SkippedLockUnavailable => SkippedLockUnavailable,
            AchDispatchRunStatus.Failed => Failed,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported dispatch run status.")
        };
    }

    public static AchDispatchRunStatus FromStorageValue(string value)
    {
        return value switch
        {
            InProgress => AchDispatchRunStatus.InProgress,
            Completed => AchDispatchRunStatus.Completed,
            CompletedWithErrors => AchDispatchRunStatus.CompletedWithErrors,
            SkippedLockUnavailable => AchDispatchRunStatus.SkippedLockUnavailable,
            Failed => AchDispatchRunStatus.Failed,
            _ => throw new InvalidOperationException("Unsupported dispatch run status in database.")
        };
    }
}
