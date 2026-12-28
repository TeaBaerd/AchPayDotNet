namespace AchPay.Api.Dtos;

public sealed record CancelAchPaymentRequest(
    string? Reason);
