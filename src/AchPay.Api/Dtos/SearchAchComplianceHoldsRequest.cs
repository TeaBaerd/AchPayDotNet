namespace AchPay.Api.Dtos;

public sealed record SearchAchComplianceHoldsRequest(
    Guid AccountTokenId,
    string? HoldType,
    string? Status,
    int? PageSize,
    string? Cursor,
    string? Direction);
