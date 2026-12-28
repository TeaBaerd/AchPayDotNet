namespace AchPay.Api.Dtos;

public sealed record AchPaymentValidationResponse(
    Guid PaymentId,
    string Status,
    bool Valid,
    DateTimeOffset EvaluatedAtUtc,
    IReadOnlyList<AchValidationIssueResponse> Violations,
    IReadOnlyList<AchValidationIssueResponse> Warnings);
