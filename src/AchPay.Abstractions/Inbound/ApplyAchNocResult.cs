namespace AchPay.Abstractions.Inbound;

public sealed record ApplyAchNocResult(
    AchNotificationOfChangeRecord Noc,
    bool AccountTokenUpdated,
    IReadOnlyList<Guid> ReleasedHoldIds);
