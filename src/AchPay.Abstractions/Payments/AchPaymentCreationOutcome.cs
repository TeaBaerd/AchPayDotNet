namespace AchPay.Abstractions.Payments;

public enum AchPaymentCreationOutcome
{
    Created,
    IdempotentReplay,
    IdempotencyConflict,
    VelocityViolation,
    DuplicateRejected
}
