namespace AchPay.Abstractions.Inbound;

public enum AchComplianceHoldType
{
    UnauthorizedReturn,
    StopPayment,
    ReinitiationBlocked,
    NocCorrectionRequired
}
