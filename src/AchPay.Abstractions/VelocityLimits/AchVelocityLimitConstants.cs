namespace AchPay.Abstractions.VelocityLimits;

public static class AchVelocityLimitConstants
{
    public const string DuplicateFlagValue = "FLAGGED_DUPLICATE";
    public const string VelocityAdvisoryLockPrefix = "achnet:velocity:";
    public const int MinDuplicateWindowHours = 0;
    public const int MaxDuplicateWindowHours = 720;
    public const long NachaMaxBatchControlTotalCents = 999_999_999_999L;
    public const int NachaMaxBatchEntryAndAddendaCount = 999_999;
}
