namespace AchPay.Abstractions.Outbox;

public static class AchOutboxAggregateTypes
{
    public const string AchPayment = "AchPayment";
    public const string AchGeneratedFile = "AchGeneratedFile";
    public const string AchBatch = "AchBatch";
    public const string AchFileTransmission = "AchFileTransmission";
    public const string AchDispatchRun = "AchDispatchRun";
    public const string AchNotificationOfChange = "AchNotificationOfChange";
}
