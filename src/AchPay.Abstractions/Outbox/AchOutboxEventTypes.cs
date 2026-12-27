namespace AchPay.Abstractions.Outbox;

public static class AchOutboxEventTypes
{
    public const string PaymentSubmitted = "PAYMENT_SUBMITTED";
    public const string PaymentCanceled = "PAYMENT_CANCELED";
}
