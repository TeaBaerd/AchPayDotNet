namespace AchPay.Api.Dtos;

public sealed record StatusResponse(string Status, string Service, DateTimeOffset TimestampUtc);
