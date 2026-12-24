namespace AchPay.Api.Dtos;

public sealed record CreateAchFileHeaderTemplateRequest(
    string ImmediateDestination,
    string ImmediateOrigin,
    string ImmediateDestinationName,
    string ImmediateOriginName,
    string? ReferenceCode = null);
