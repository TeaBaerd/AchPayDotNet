namespace AchPay.Abstractions.Compliance;

public sealed record AccountComplianceHoldInfo(
    Guid Id,
    Guid AccountTokenId,
    string HoldType,
    bool BlocksDebits,
    bool BlocksCredits,
    DateTimeOffset CreatedAtUtc);
