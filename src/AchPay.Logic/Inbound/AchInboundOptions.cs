using AchPay.Abstractions.Inbound;

namespace AchPay.Logic.Inbound;

public sealed class AchInboundOptions
{
    public const string SectionName = "AchInbound";

    public int AdvisoryLockTimeoutSeconds { get; set; } = 30;

    public int NocComplianceBankingDays { get; set; } = AchInboundConstants.DefaultNocComplianceBankingDays;

    public int ReturnRateWindowDays { get; set; } = AchInboundConstants.DefaultReturnRateWindowDays;

    public decimal UnauthorizedReturnRateThresholdPercent { get; set; } = AchInboundConstants.DefaultUnauthorizedReturnRateThresholdPercent;

    public decimal AdministrativeReturnRateThresholdPercent { get; set; } = AchInboundConstants.DefaultAdministrativeReturnRateThresholdPercent;

    public decimal OverallReturnRateThresholdPercent { get; set; } = AchInboundConstants.DefaultOverallReturnRateThresholdPercent;

    public int MaxRawFileBytes { get; set; } = AchInboundConstants.DefaultMaxRawFileBytes;
}
