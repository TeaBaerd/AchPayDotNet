using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Payments;

namespace AchPay.Abstractions.Validation;

public sealed record AchPaymentValidationResult(
    Guid PaymentId,
    AchPaymentStatus Status,
    bool Valid,
    DateTimeOffset EvaluatedAtUtc,
    IReadOnlyList<BusinessRuleViolation> Violations,
    IReadOnlyList<BusinessRuleViolation> Warnings);
