namespace AchPay.Abstractions.Inbound;

public sealed record ConfirmAchSettlementsInput(
    Guid? AchGeneratedFileId,
    Guid? AchBatchId,
    IReadOnlyList<Guid>? PaymentIds,
    IReadOnlyList<string>? TraceNumbers,
    DateOnly? SettlementDate,
    string? OdfiReferenceId);
