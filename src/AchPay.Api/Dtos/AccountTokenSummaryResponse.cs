namespace AchPay.Api.Dtos;

public sealed record AccountTokenSummaryResponse(
    string AccountNumberLastFour,
    string RoutingNumber,
    string AccountType,
    string AccountHolderName);
