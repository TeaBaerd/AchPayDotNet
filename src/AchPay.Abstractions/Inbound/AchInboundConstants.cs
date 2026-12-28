namespace AchPay.Abstractions.Inbound;

public static class AchInboundConstants
{
    public const int MaxFileNameLength = 128;
    public const int MaxNotesLength = 500;
    public const int MaxOdfiReferenceIdLength = 128;
    public const int MaxErrorCodeLength = 64;
    public const int MaxErrorMessageLength = 500;
    public const int MaxConfirmTargetCount = 1000;
    public const int DefaultNocComplianceBankingDays = 6;
    public const int DefaultReturnRateWindowDays = 60;
    public const int MinReturnRateWindowDays = 1;
    public const int MaxReturnRateWindowDays = 365;
    public const decimal DefaultUnauthorizedReturnRateThresholdPercent = 0.5m;
    public const decimal DefaultAdministrativeReturnRateThresholdPercent = 3.0m;
    public const decimal DefaultOverallReturnRateThresholdPercent = 15.0m;
    public const int DefaultMaxRawFileBytes = 1_048_576;
    public const string AdvisoryLockPrefix = "achpay:inbound:";
    public const string HoldTypeUnauthorizedReturn = "UNAUTHORIZED_RETURN";
    public const string HoldTypeStopPayment = "STOP_PAYMENT";
    public const string HoldTypeReinitiationBlocked = "REINITIATION_BLOCKED";
    public const string HoldTypeNocCorrectionRequired = "NOC_CORRECTION_REQUIRED";
}
