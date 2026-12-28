using AchPay.Abstractions.Exceptions;

namespace AchPay.Abstractions.Validation;

public sealed record SkippedAchPaymentRecord(
    Guid PaymentId,
    IReadOnlyList<BusinessRuleViolation> Violations);
