namespace AchPay.Logic.Files;

public sealed class AchFileGenerationOptions
{
    public const string SectionName = "AchFileGeneration";

    public int AdvisoryLockTimeoutSeconds { get; set; } = 30;
}
