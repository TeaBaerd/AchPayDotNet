namespace AchPay.Api.Dtos;

public sealed record ApplyAchNocResponse(
    AchNotificationOfChangeResponse Noc,
    bool AccountTokenUpdated,
    IReadOnlyList<Guid> ReleasedHoldIds);
