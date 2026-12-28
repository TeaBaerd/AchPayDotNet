namespace AchPay.Abstractions.Inbound;

public sealed record ParsedInboundNocEntry(
    int BatchNumber,
    string TransactionCode,
    string ChangeCode,
    string OriginalTraceNumber,
    string NocTraceNumber,
    string OriginalRdfiIdentification,
    string RawCorrectedData);
