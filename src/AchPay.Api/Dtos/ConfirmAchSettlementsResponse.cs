namespace AchPay.Api.Dtos;

public sealed record ConfirmAchSettlementsResponse(
    int SettledCount,
    int AlreadySettledCount,
    int SkippedCount,
    IReadOnlyList<Guid> SettledBatchIds,
    IReadOnlyList<AchSettlementResponse> Settlements);
