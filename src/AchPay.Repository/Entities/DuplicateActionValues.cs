using AchPay.Abstractions.VelocityLimits;

namespace AchPay.Repository.Entities;

internal static class DuplicateActionValues
{
    public const string Reject = "REJECT";
    public const string Flag = "FLAG";

    public static string ToStorageValue(DuplicatePaymentAction action)
    {
        return action switch
        {
            DuplicatePaymentAction.Reject => Reject,
            DuplicatePaymentAction.Flag => Flag,
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unsupported duplicate payment action.")
        };
    }

    public static DuplicatePaymentAction FromStorageValue(string value)
    {
        return value switch
        {
            Reject => DuplicatePaymentAction.Reject,
            Flag => DuplicatePaymentAction.Flag,
            _ => throw new InvalidOperationException($"Unsupported duplicate payment action storage value '{value}'.")
        };
    }
}
