namespace AchPay.Abstractions.Templates;

public sealed record CreateAchFileHeaderTemplateInput(
    string ImmediateDestination,
    string ImmediateOrigin,
    string ImmediateDestinationName,
    string ImmediateOriginName,
    string? ReferenceCode);
