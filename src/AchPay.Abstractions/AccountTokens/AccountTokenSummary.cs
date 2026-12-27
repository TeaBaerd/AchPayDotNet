namespace AchPay.Abstractions.AccountTokens;

public sealed record AccountTokenSummary(
    Guid Id,
    string AccountNumberLastFour,
    string RoutingNumber,
    AccountType AccountType,
    string AccountHolderName,
    DateTimeOffset CreatedAtUtc);
