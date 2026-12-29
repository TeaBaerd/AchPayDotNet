namespace AchPay.Abstractions.Inbound;

public sealed record IngestAchInboundFileResult(
    AchInboundFileRecord File,
    bool IsReplay,
    IReadOnlyList<AchReturnRecord> Returns,
    IReadOnlyList<AchNotificationOfChangeRecord> Nocs,
    IReadOnlyList<AchSettlementRecord> Settlements,
    int HoldsCreatedCount,
    IReadOnlyList<Guid> SettledBatchIds);
