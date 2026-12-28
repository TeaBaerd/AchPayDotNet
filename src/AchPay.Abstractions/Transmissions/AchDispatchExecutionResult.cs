namespace AchPay.Abstractions.Transmissions;

public sealed record AchDispatchExecutionResult(
    AchDispatchRunRecord Run,
    IReadOnlyList<AchFileTransmissionRecord> Transmissions);
