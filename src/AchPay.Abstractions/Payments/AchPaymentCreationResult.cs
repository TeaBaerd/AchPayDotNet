using AchPay.Abstractions.Exceptions;

namespace AchPay.Abstractions.Payments;

public sealed record AchPaymentCreationResult(
    AchPaymentCreationOutcome Outcome,
    AchPaymentRecord? Payment,
    IReadOnlyList<BusinessRuleViolation>? Violations = null,
    Guid? DuplicateOfPaymentId = null);
