namespace AchPay.Abstractions.Transmissions;

public enum AchDispatchRunType
{
    Manual,
    ScheduledSameDay,
    ScheduledStandard,
    RetrySweep,
    AckPollSweep,
    RecoverySweep
}
