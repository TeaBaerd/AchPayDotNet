namespace AchPay.Api.Dtos;

public sealed record DispatchAchTransmissionsRequest(
    bool AllClients = false,
    Guid? AchFileHeaderTemplateId = null,
    int? MaxFiles = null);
