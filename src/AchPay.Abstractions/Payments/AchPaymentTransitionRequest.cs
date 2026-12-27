using AchPay.Abstractions.Outbox;

namespace AchPay.Abstractions.Payments;

public sealed record AchPaymentTransitionRequest(
    Guid PaymentId,
    string? RequiredClientId,
    AchPaymentStatus ExpectedFromStatus,
    AchPaymentStatus ToStatus,
    string Actor,
    DateTimeOffset OccurredAtUtc,
    string? Reason,
    AchOutboxEventDraft? OutboxEvent);
