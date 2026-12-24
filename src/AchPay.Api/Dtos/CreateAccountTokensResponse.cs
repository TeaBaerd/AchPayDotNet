namespace AchPay.Api.Dtos;

public sealed record CreateAccountTokensResponse(
    IReadOnlyList<Guid> AccountTokenIds);
