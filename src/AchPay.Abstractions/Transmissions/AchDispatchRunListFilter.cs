namespace AchPay.Abstractions.Transmissions;

public sealed record AchDispatchRunListFilter(
    AchDispatchRunType? RunType = null,
    AchDispatchRunStatus? Status = null);
