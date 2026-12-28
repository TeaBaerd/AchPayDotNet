using AchPay.Abstractions.Transmissions;

namespace AchPay.Repository.Entities;

internal static class AchDispatchRunTypeValues
{
    public const string Manual = "MANUAL";
    public const string ScheduledSameDay = "SCHEDULED_SAME_DAY";
    public const string ScheduledStandard = "SCHEDULED_STANDARD";
    public const string RetrySweep = "RETRY_SWEEP";
    public const string AckPollSweep = "ACK_POLL_SWEEP";
    public const string RecoverySweep = "RECOVERY_SWEEP";

    public static string ToStorageValue(AchDispatchRunType runType)
    {
        return runType switch
        {
            AchDispatchRunType.Manual => Manual,
            AchDispatchRunType.ScheduledSameDay => ScheduledSameDay,
            AchDispatchRunType.ScheduledStandard => ScheduledStandard,
            AchDispatchRunType.RetrySweep => RetrySweep,
            AchDispatchRunType.AckPollSweep => AckPollSweep,
            AchDispatchRunType.RecoverySweep => RecoverySweep,
            _ => throw new ArgumentOutOfRangeException(nameof(runType), runType, "Unsupported dispatch run type.")
        };
    }

    public static AchDispatchRunType FromStorageValue(string value)
    {
        return value switch
        {
            Manual => AchDispatchRunType.Manual,
            ScheduledSameDay => AchDispatchRunType.ScheduledSameDay,
            ScheduledStandard => AchDispatchRunType.ScheduledStandard,
            RetrySweep => AchDispatchRunType.RetrySweep,
            AckPollSweep => AchDispatchRunType.AckPollSweep,
            RecoverySweep => AchDispatchRunType.RecoverySweep,
            _ => throw new InvalidOperationException("Unsupported dispatch run type in database.")
        };
    }
}
