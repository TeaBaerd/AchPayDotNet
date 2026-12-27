namespace AchPay.Api.Dtos;

public sealed record DeleteAccountTokensRequest(
    IReadOnlyList<Guid> AccountTokenIds);
