namespace AchPay.Api.Dtos;

public sealed record CreateAccountTokensRequest(
    IReadOnlyList<CreateAccountTokenItemRequest> Accounts);
