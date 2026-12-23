namespace AchPay.Api.Middleware;

public sealed class RequestLimitsOptions
{
    public const string SectionName = "RequestLimits";

    public long MaxRequestBodySizeBytes { get; set; } = 1_048_576;
}
