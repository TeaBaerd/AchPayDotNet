namespace AchPay.Abstractions.Payments;

public enum CreateAchPaymentOutcome
{
    Created,
    IdempotentReplay
}
