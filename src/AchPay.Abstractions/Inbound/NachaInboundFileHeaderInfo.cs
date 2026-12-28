namespace AchPay.Abstractions.Inbound;

public sealed record NachaInboundFileHeaderInfo(
    string ImmediateDestination,
    string ImmediateOrigin,
    DateOnly FileCreationDate,
    string? FileCreationTime,
    string FileIdModifier);
