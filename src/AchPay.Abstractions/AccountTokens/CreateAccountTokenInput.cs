namespace AchPay.Abstractions.AccountTokens;

public sealed record CreateAccountTokenInput(
    string AccountNumber,
    string RoutingNumber,
    string AccountType,
    string AccountHolderName);
