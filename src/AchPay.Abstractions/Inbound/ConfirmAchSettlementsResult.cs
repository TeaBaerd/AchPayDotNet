namespace AchPay.Abstractions.Inbound;

public sealed record ConfirmAchSettlementsResult(
    int SettledCount,
    int AlreadySettledCount,
    int SkippedCount,
    IReadOnlyList<Guid> SettledBatchIds,
    IReadOnlyList<AchSettlementRecord> Settlements);
