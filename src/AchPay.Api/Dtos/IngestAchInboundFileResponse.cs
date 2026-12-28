namespace AchPay.Api.Dtos;

public sealed record IngestAchInboundFileResponse(
    AchInboundFileResponse File,
    bool IsReplay,
    IReadOnlyList<AchReturnResponse> Returns,
    IReadOnlyList<AchNotificationOfChangeResponse> Nocs,
    IReadOnlyList<AchSettlementResponse> Settlements,
    int HoldsCreatedCount,
    IReadOnlyList<Guid> SettledBatchIds);
