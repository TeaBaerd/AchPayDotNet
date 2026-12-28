namespace AchPay.Abstractions.Outbox;

public static class AchOutboxEventTypes
{
    public const string PaymentSubmitted = "PAYMENT_SUBMITTED";
    public const string PaymentCanceled = "PAYMENT_CANCELED";
    public const string PaymentBatched = "PAYMENT_BATCHED";
    public const string PaymentFileGenerated = "PAYMENT_FILE_GENERATED";
    public const string AchFileGenerated = "ACH_FILE_GENERATED";
}
