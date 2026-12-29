namespace AchPay.Abstractions.Inbound;

public enum AchInboundFileType
{
    Return,
    Noc,
    Settlement,
    Mixed,
    Unknown
}
