namespace AchPay.Abstractions.Transmissions;

public enum OdfiTransmissionOutcome
{
    Accepted,
    PendingAcknowledgment,
    Rejected,
    TransientFailure,
    PermanentFailure
}
