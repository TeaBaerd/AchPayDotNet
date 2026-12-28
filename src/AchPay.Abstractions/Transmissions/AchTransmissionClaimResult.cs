using AchPay.Abstractions.Files;

namespace AchPay.Abstractions.Transmissions;

public sealed record AchTransmissionClaimResult(
    AchFileTransmissionRecord Transmission,
    AchGeneratedFileRecord File);
