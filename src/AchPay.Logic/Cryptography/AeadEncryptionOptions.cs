namespace AchPay.Logic.Cryptography;

public sealed class AeadEncryptionOptions
{
    public const string SectionName = "Encryption";

    public string Provider { get; set; } = "Environment";

    public string ActiveKeyVersion { get; set; } = string.Empty;

    public string Keys { get; set; } = string.Empty;
}
