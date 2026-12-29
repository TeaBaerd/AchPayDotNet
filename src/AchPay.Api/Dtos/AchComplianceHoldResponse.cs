namespace AchPay.Api.Dtos;

public sealed record AchComplianceHoldResponse(
    Guid Id,
    Guid AccountTokenId,
    string HoldType,
    string ReasonCode,
    bool BlocksDebits,
    bool BlocksCredits,
    string Status,
    Guid? SourceReturnId,
    Guid? SourceNocId,
    DateTimeOffset? ReleasedAtUtc,
    string? ReleasedBy,
    string? ReleaseReason,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy,
    DateTimeOffset UpdatedAtUtc,
    string UpdatedBy);
