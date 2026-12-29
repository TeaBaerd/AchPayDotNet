namespace AchPay.Abstractions.Inbound;

public sealed record IngestAchInboundFilePackage(
    AchInboundFileRecord File,
    IReadOnlyList<PreparedInboundReturnCommand> Returns,
    IReadOnlyList<PreparedInboundNocCommand> Nocs,
    IReadOnlyList<PreparedInboundSettlementCommand> Settlements,
    TimeSpan AdvisoryLockTimeout,
    DateTimeOffset ProcessedAtUtc,
    string Actor);
