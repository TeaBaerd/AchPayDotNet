using AchPay.Abstractions.Exceptions;

namespace AchPay.Abstractions.Validation;

public sealed record AchPaymentValidationWarningRecord(
    Guid PaymentId,
    IReadOnlyList<BusinessRuleViolation> Warnings);
