namespace AchPay.Api.Dtos;

public sealed record AchValidationIssueResponse(
    string Field,
    string Code,
    string Message);
