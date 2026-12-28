namespace AchPay.Api.Dtos;

public sealed record DispatchAchTransmissionsResponse(
    AchDispatchRunResponse Run,
    IReadOnlyList<AchFileTransmissionResponse> Transmissions);
