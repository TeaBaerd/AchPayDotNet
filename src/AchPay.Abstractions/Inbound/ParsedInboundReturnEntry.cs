using AchPay.Abstractions.Payments;

namespace AchPay.Abstractions.Inbound;

public sealed record ParsedInboundReturnEntry(
    int BatchNumber,
    string StandardEntryClassCode,
    string TransactionCode,
    AchPaymentDirection PaymentDirection,
    long AmountCents,
    string ReturnReasonCode,
    AchReturnCategory ReturnCategory,
    string OriginalTraceNumber,
    string ReturnTraceNumber,
    DateOnly? DateOfDeath,
    string OriginalRdfiIdentification,
    string? AddendaInformation);
