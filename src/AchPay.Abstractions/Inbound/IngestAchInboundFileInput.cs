namespace AchPay.Abstractions.Inbound;

public sealed record IngestAchInboundFileInput(
    string? FileName,
    string RawContent);
