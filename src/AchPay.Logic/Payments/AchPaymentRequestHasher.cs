using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using AchPay.Abstractions.Payments;

namespace AchPay.Logic.Payments;

internal static class AchPaymentRequestHasher
{
    public static string ComputeHash(
        Guid achBatchHeaderTemplateId,
        Guid accountTokenId,
        AchPaymentDirection direction,
        AchEntryType entryType,
        long amountCents,
        bool sameDay,
        DateOnly effectiveEntryDate,
        string? individualIdentificationNumber,
        string individualName,
        string? discretionaryData,
        IReadOnlyList<AchPaymentAddendaRecord> orderedAddenda)
    {
        var canonical = new
        {
            achBatchHeaderTemplateId = achBatchHeaderTemplateId.ToString("D"),
            accountTokenId = accountTokenId.ToString("D"),
            direction = direction == AchPaymentDirection.Debit ? "DEBIT" : "CREDIT",
            entryType = entryType == AchEntryType.Live ? "LIVE" : "PRENOTE",
            amountCents,
            sameDay,
            effectiveEntryDate = effectiveEntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            individualIdentificationNumber,
            individualName,
            discretionaryData,
            addenda = orderedAddenda.Select(static a => new
            {
                sequenceNumber = a.SequenceNumber,
                addendaTypeCode = a.AddendaTypeCode,
                paymentRelatedInformation = a.PaymentRelatedInformation
            }).ToArray()
        };

        byte[] utf8Bytes = JsonSerializer.SerializeToUtf8Bytes(canonical);
        byte[] digest = SHA256.HashData(utf8Bytes);
        return Convert.ToHexStringLower(digest);
    }
}
