using AchPay.Abstractions.Transmissions;

namespace AchPay.Repository.Entities;

internal static class AchTransmissionStatusValues
{
    public const string InProgress = "IN_PROGRESS";
    public const string PendingAck = "PENDING_ACK";
    public const string Acknowledged = "ACKNOWLEDGED";
    public const string Rejected = "REJECTED";
    public const string RetryScheduled = "RETRY_SCHEDULED";
    public const string Failed = "FAILED";

    public static string ToStorageValue(AchTransmissionStatus status)
    {
        return status switch
        {
            AchTransmissionStatus.InProgress => InProgress,
            AchTransmissionStatus.PendingAck => PendingAck,
            AchTransmissionStatus.Acknowledged => Acknowledged,
            AchTransmissionStatus.Rejected => Rejected,
            AchTransmissionStatus.RetryScheduled => RetryScheduled,
            AchTransmissionStatus.Failed => Failed,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported transmission status.")
        };
    }

    public static AchTransmissionStatus FromStorageValue(string value)
    {
        return value switch
        {
            InProgress => AchTransmissionStatus.InProgress,
            PendingAck => AchTransmissionStatus.PendingAck,
            Acknowledged => AchTransmissionStatus.Acknowledged,
            Rejected => AchTransmissionStatus.Rejected,
            RetryScheduled => AchTransmissionStatus.RetryScheduled,
            Failed => AchTransmissionStatus.Failed,
            _ => throw new InvalidOperationException("Unsupported transmission status in database.")
        };
    }
}
