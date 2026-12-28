namespace AchPay.Logic.VelocityLimits;

public sealed class AchVelocityLimitOptions
{
    public const string SectionName = "AchVelocityLimits";

    public long DefaultMaxSingleDebitCents { get; set; } = 10_000_000L;

    public long DefaultMaxBatchDebitCents { get; set; } = 100_000_000L;

    public long DefaultMaxDailyDebitCents { get; set; } = 500_000_000L;

    public long DefaultMaxSingleCreditCents { get; set; } = 10_000_000L;

    public long DefaultMaxBatchCreditCents { get; set; } = 100_000_000L;

    public long DefaultMaxDailyCreditCents { get; set; } = 500_000_000L;

    public int DefaultMaxDailyPaymentCount { get; set; } = 10_000;

    public int DefaultDuplicateWindowHours { get; set; } = 24;

    public string DefaultDuplicateAction { get; set; } = "REJECT";

    public long CeilingSingleDebitCents { get; set; } = 9_999_999_999L;

    public long CeilingBatchDebitCents { get; set; } = 999_999_999_999L;

    public long CeilingDailyDebitCents { get; set; } = 9_999_999_999_999L;

    public long CeilingSingleCreditCents { get; set; } = 9_999_999_999L;

    public long CeilingBatchCreditCents { get; set; } = 999_999_999_999L;

    public long CeilingDailyCreditCents { get; set; } = 9_999_999_999_999L;

    public int CeilingDailyPaymentCount { get; set; } = 100_000;

    public int AdvisoryLockTimeoutSeconds { get; set; } = 10;
}
