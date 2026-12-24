namespace AchPay.Abstractions.Templates;

public sealed record AchFileHeaderTemplateRecord(
    Guid Id,
    string ImmediateDestination,
    string ImmediateOrigin,
    string ImmediateDestinationName,
    string ImmediateOriginName,
    string? ReferenceCode,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy);
