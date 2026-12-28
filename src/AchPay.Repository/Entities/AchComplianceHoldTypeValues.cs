using AchPay.Abstractions.Inbound;

namespace AchPay.Repository.Entities;

internal static class AchComplianceHoldTypeValues
{
    public const string UnauthorizedReturn = AchInboundConstants.HoldTypeUnauthorizedReturn;
    public const string StopPayment = AchInboundConstants.HoldTypeStopPayment;
    public const string ReinitiationBlocked = AchInboundConstants.HoldTypeReinitiationBlocked;
    public const string NocCorrectionRequired = AchInboundConstants.HoldTypeNocCorrectionRequired;

    public static string ToStorageValue(AchComplianceHoldType value)
    {
        return value switch
        {
            AchComplianceHoldType.UnauthorizedReturn => UnauthorizedReturn,
            AchComplianceHoldType.StopPayment => StopPayment,
            AchComplianceHoldType.ReinitiationBlocked => ReinitiationBlocked,
            AchComplianceHoldType.NocCorrectionRequired => NocCorrectionRequired,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported compliance hold type.")
        };
    }

    public static AchComplianceHoldType FromStorageValue(string value)
    {
        return value switch
        {
            UnauthorizedReturn => AchComplianceHoldType.UnauthorizedReturn,
            StopPayment => AchComplianceHoldType.StopPayment,
            ReinitiationBlocked => AchComplianceHoldType.ReinitiationBlocked,
            NocCorrectionRequired => AchComplianceHoldType.NocCorrectionRequired,
            _ => throw new InvalidOperationException("Unsupported compliance hold type in database.")
        };
    }
}
