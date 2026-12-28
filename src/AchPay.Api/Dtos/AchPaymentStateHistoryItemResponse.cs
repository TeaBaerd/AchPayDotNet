namespace AchPay.Api.Dtos;

public sealed record AchPaymentStateHistoryItemResponse(
    Guid Id,
    int SequenceNumber,
    string? FromStatus,
    string ToStatus,
    string? Reason,
    DateTimeOffset OccurredAtUtc,
    string Actor);
