namespace AchPay.Abstractions.Inbound;

public enum AchInboundMatchStatus
{
    Matched,
    Unmatched,
    InvalidPaymentState,
    AlreadyProcessed
}
