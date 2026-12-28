using System.Globalization;
using System.Text.Json;
using AchPay.Abstractions.Payments;

namespace AchPay.Logic.Payments;

internal static class AchPaymentOutboxPayloadSerializer
{
    public static string SerializePaymentSubmitted(AchPaymentRecord payment)
    {
        // Strictly omit account numbers, routing numbers, and accountTokenId from outbox payloads.
        var payload = new
        {
            paymentId = payment.Id.ToString("D"),
            clientId = payment.CreatedBy,
            achBatchHeaderTemplateId = payment.AchBatchHeaderTemplateId.ToString("D"),
            direction = payment.Direction == AchPaymentDirection.Debit ? "DEBIT" : "CREDIT",
            entryType = payment.EntryType == AchEntryType.Live ? "LIVE" : "PRENOTE",
            transactionCode = payment.TransactionCode,
            amountCents = payment.AmountCents,
            sameDay = payment.SameDay,
            effectiveEntryDate = payment.EffectiveEntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            addendaCount = payment.AddendaCount,
            status = "PENDING",
            duplicateFlag = payment.DuplicateFlag,
            occurredAtUtc = payment.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture)
        };

        return JsonSerializer.Serialize(payload);
    }

    public static string SerializePaymentCanceled(
        Guid paymentId,
        string clientId,
        string? cancellationReason,
        DateTimeOffset occurredAtUtc)
    {
        var payload = new
        {
            paymentId = paymentId.ToString("D"),
            clientId,
            status = "CANCELED",
            cancellationReason,
            occurredAtUtc = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        };

        return JsonSerializer.Serialize(payload);
    }
}
