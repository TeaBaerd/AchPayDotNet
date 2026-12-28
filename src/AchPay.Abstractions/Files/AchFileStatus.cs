namespace AchPay.Abstractions.Files;

public enum AchFileStatus
{
    Generated,
    Transmitting,
    Transmitted,
    Acknowledged,
    Failed
}
