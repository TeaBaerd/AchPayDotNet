using AchPay.Abstractions.Exceptions;

namespace AchPay.Abstractions.Payments;

public sealed record AchPaymentOriginationDecision(
    AchPaymentOriginationDecisionKind Kind,
    NewAchPaymentCommand? Command,
    IReadOnlyList<BusinessRuleViolation>? Violations,
    Guid? DuplicateOfPaymentId);
