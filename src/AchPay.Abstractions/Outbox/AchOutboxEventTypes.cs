namespace AchPay.Abstractions.Outbox;

public static class AchOutboxEventTypes
{
    public const string PaymentSubmitted = "PAYMENT_SUBMITTED";
    public const string PaymentCanceled = "PAYMENT_CANCELED";
    public const string PaymentBatched = "PAYMENT_BATCHED";
    public const string PaymentFileGenerated = "PAYMENT_FILE_GENERATED";
    public const string AchFileGenerated = "ACH_FILE_GENERATED";
    public const string AchFileTransmitted = "ACH_FILE_TRANSMITTED";
    public const string AchFileAcknowledged = "ACH_FILE_ACKNOWLEDGED";
    public const string AchFileTransmissionFailed = "ACH_FILE_TRANSMISSION_FAILED";
    public const string AchFileTransmissionRejected = "ACH_FILE_TRANSMISSION_REJECTED";
    public const string PaymentTransmitted = "PAYMENT_TRANSMITTED";
    public const string PaymentSettled = "PAYMENT_SETTLED";
    public const string PaymentReturned = "PAYMENT_RETURNED";
    public const string PaymentFailed = "PAYMENT_FAILED";
    public const string AccountNocReceived = "ACCOUNT_NOC_RECEIVED";
}
