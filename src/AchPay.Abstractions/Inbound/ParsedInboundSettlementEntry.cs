using AchPay.Abstractions.Payments;

namespace AchPay.Abstractions.Inbound;

public sealed record ParsedInboundSettlementEntry(
    int BatchNumber,
    string StandardEntryClassCode,
    string TransactionCode,
    AchPaymentDirection PaymentDirection,
    long AmountCents,
    string TraceNumber,
    DateOnly EffectiveEntryDate);
