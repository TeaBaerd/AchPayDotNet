namespace AchPay.Abstractions.Payments;

public enum AchPaymentStatus
{
    Pending,
    Batched,
    FileGenerated,
    Transmitted,
    Settled,
    Returned,
    Canceled,
    Failed
}
