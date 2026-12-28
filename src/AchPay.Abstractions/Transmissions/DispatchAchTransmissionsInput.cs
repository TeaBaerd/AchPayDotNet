namespace AchPay.Abstractions.Transmissions;

public sealed record DispatchAchTransmissionsInput(
    bool AllClients = false,
    Guid? AchFileHeaderTemplateId = null,
    int? MaxFiles = null);
