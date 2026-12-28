namespace AchPay.Api.Dtos;

public sealed record SkippedAchPaymentResponse(
    Guid PaymentId,
    IReadOnlyList<AchValidationIssueResponse> Violations);
