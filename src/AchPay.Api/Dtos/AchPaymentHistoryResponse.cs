namespace AchPay.Api.Dtos;

public sealed record AchPaymentHistoryResponse(
    Guid PaymentId,
    IReadOnlyList<AchPaymentStateHistoryItemResponse> Items);
