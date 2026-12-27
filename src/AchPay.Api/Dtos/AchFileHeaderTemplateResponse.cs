namespace AchPay.Api.Dtos;

public sealed record AchFileHeaderTemplateResponse(
    Guid Id,
    string ImmediateDestination,
    string ImmediateOrigin,
    string ImmediateDestinationName,
    string ImmediateOriginName,
    string? ReferenceCode,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy);
