namespace AchPay.Logic.Validation;

public sealed class AchBusinessRulesOptions
{
    public const string SectionName = "AchBusinessRules";

    public bool EnableIatOrigination { get; set; }
}
