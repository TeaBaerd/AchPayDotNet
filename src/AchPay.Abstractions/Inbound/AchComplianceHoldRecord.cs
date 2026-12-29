namespace AchPay.Abstractions.Inbound;

public sealed record AchComplianceHoldRecord(
    Guid Id,
    Guid AccountTokenId,
    AchComplianceHoldType HoldType,
    string ReasonCode,
    bool BlocksDebits,
    bool BlocksCredits,
    AchComplianceHoldStatus Status,
    Guid? SourceReturnId,
    Guid? SourceNocId,
    DateTimeOffset? ReleasedAtUtc,
    string? ReleasedBy,
    string? ReleaseReason,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy,
    DateTimeOffset UpdatedAtUtc,
    string UpdatedBy);
