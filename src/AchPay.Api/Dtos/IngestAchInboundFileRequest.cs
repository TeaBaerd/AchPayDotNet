namespace AchPay.Api.Dtos;

public sealed record IngestAchInboundFileRequest(
    string? FileName,
    string RawContent);
