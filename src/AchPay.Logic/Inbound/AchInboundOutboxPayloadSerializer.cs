using System.Globalization;
using System.Text.Json;
using AchPay.Abstractions.Inbound;

namespace AchPay.Logic.Inbound;

internal static class AchInboundOutboxPayloadSerializer
{
    public static string SerializePaymentSettled(
        Guid paymentId,
        Guid settlementId,
        string clientId,
        long amountCents,
        DateOnly settlementDate,
        string traceNumber,
        AchSettlementSource source,
        DateTimeOffset occurredAtUtc)
    {
        return JsonSerializer.Serialize(new
        {
            paymentId = paymentId.ToString("D"),
            settlementId = settlementId.ToString("D"),
            clientId,
            status = "SETTLED",
            amountCents,
            settlementDate = settlementDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            traceNumber,
            source = source == AchSettlementSource.InboundFile ? "INBOUND_FILE" : "MANUAL_CONFIRMATION",
            occurredAtUtc = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        });
    }

    public static string SerializePaymentReturned(
        Guid paymentId,
        Guid returnId,
        string clientId,
        string returnReasonCode,
        AchReturnCategory returnCategory,
        long amountCents,
        string originalTraceNumber,
        DateTimeOffset occurredAtUtc)
    {
        string category = returnCategory switch
        {
            AchReturnCategory.Unauthorized => "UNAUTHORIZED",
            AchReturnCategory.Administrative => "ADMINISTRATIVE",
            _ => "OTHER"
        };

        return JsonSerializer.Serialize(new
        {
            paymentId = paymentId.ToString("D"),
            returnId = returnId.ToString("D"),
            clientId,
            status = "RETURNED",
            returnReasonCode,
            returnCategory = category,
            amountCents,
            originalTraceNumber,
            occurredAtUtc = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        });
    }

    public static string SerializeAccountNocReceived(
        Guid nocId,
        Guid paymentId,
        string clientId,
        string changeCode,
        DateOnly complianceDeadlineDate,
        string originalTraceNumber,
        DateTimeOffset occurredAtUtc)
    {
        return JsonSerializer.Serialize(new
        {
            nocId = nocId.ToString("D"),
            paymentId = paymentId.ToString("D"),
            clientId,
            changeCode,
            complianceDeadlineDate = complianceDeadlineDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            originalTraceNumber,
            occurredAtUtc = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        });
    }
}
