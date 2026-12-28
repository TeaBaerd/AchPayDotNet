using AchPay.Abstractions.Outbox;

namespace AchPay.Abstractions.Payments;

public sealed record NewAchPaymentCommand(
    AchPaymentRecord Payment,
    AchPaymentStateHistoryRecord InitialHistory,
    AchOutboxEventDraft OutboxEvent);
