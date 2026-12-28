namespace AchPay.Abstractions.Transmissions;

public enum AchTransmissionStatus
{
    InProgress,
    PendingAck,
    Acknowledged,
    Rejected,
    RetryScheduled,
    Failed
}
