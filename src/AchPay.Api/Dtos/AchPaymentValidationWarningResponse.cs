namespace AchPay.Api.Dtos;

public sealed record AchPaymentValidationWarningResponse(
    Guid PaymentId,
    IReadOnlyList<AchValidationIssueResponse> Warnings);
