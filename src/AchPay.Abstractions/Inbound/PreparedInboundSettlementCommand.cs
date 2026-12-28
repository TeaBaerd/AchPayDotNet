namespace AchPay.Abstractions.Inbound;

public sealed record PreparedInboundSettlementCommand(
    Guid Id,
    string TraceNumber,
    long AmountCents,
    DateOnly SettlementDate);
