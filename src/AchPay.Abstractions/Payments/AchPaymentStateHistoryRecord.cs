namespace AchPay.Abstractions.Payments;

public sealed record AchPaymentStateHistoryRecord(
    Guid Id,
    Guid AchPaymentId,
    int SequenceNumber,
    AchPaymentStatus? FromStatus,
    AchPaymentStatus ToStatus,
    string? Reason,
    DateTimeOffset OccurredAtUtc,
    string Actor);
