namespace AchPay.Api.Dtos;

public sealed record CreateAccountTokenItemRequest(
    string AccountNumber,
    string RoutingNumber,
    string AccountType,
    string AccountHolderName);
