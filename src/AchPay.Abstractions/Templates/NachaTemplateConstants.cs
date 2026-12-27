namespace AchPay.Abstractions.Templates;

public static class NachaTemplateConstants
{
    public const int ImmediateDestinationLength = 10;
    public const int ImmediateOriginLength = 10;
    public const int MaxImmediateDestinationNameLength = 23;
    public const int MaxImmediateOriginNameLength = 23;
    public const int MaxReferenceCodeLength = 8;

    public const int ServiceClassCodeLength = 3;
    public const int MaxCompanyNameLength = 16;
    public const int MaxCompanyDiscretionaryDataLength = 20;
    public const int MaxCompanyIdentificationLength = 10;
    public const int StandardEntryClassCodeLength = 3;
    public const int MaxCompanyEntryDescriptionLength = 10;
    public const int MaxCompanyDescriptiveDateLength = 6;
    public const int OriginatingDfiIdentificationLength = 8;

    public static IReadOnlySet<string> ValidServiceClassCodes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "200",
        "220",
        "225"
    };

    public static IReadOnlySet<string> SupportedStandardEntryClassCodes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "PPD",
        "CCD",
        "WEB",
        "TEL",
        "CTX",
        "ARC",
        "BOC",
        "POP",
        "RCK",
        "CIE"
    };
}
