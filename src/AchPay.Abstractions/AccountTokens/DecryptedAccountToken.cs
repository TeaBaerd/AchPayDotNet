namespace AchPay.Abstractions.AccountTokens;

public sealed record DecryptedAccountToken(
    Guid Id,
    string AccountNumber,
    string RoutingNumber,
    AccountType AccountType,
    string AccountHolderName,
    string AccountNumberLastFour);
