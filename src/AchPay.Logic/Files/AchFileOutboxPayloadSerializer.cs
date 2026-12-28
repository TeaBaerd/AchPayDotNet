using System.Globalization;
using System.Text.Json;
using AchPay.Abstractions.Files;

namespace AchPay.Logic.Files;

internal static class AchFileOutboxPayloadSerializer
{
    public static string SerializeAchFileGenerated(AchGeneratedFileRecord file)
    {
        // Strictly omit plaintext NACHA content, ciphertext, account numbers, routing numbers, and accountTokenId.
        var payload = new
        {
            fileId = file.Id.ToString("D"),
            clientId = file.CreatedBy,
            achFileHeaderTemplateId = file.AchFileHeaderTemplateId.ToString("D"),
            fileName = file.FileName,
            fileCreationDate = file.FileCreationDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            fileCreationTime = file.FileCreationTime,
            fileIdModifier = file.FileIdModifier,
            batchCount = file.BatchCount,
            blockCount = file.BlockCount,
            entryAddendaCount = file.EntryAddendaCount,
            entryHash = file.EntryHash,
            totalDebitCents = file.TotalDebitCents,
            totalCreditCents = file.TotalCreditCents,
            totalLineCount = file.TotalLineCount,
            contentSha256 = file.ContentSha256,
            status = "GENERATED",
            occurredAtUtc = file.GeneratedAtUtc.ToString("O", CultureInfo.InvariantCulture)
        };

        return JsonSerializer.Serialize(payload);
    }

    public static string SerializePaymentFileGenerated(
        Guid paymentId,
        string clientId,
        Guid fileId,
        Guid batchId,
        string traceNumber,
        DateTimeOffset occurredAtUtc)
    {
        // Strictly omit account numbers, routing numbers, and accountTokenId.
        var payload = new
        {
            paymentId = paymentId.ToString("D"),
            clientId,
            achGeneratedFileId = fileId.ToString("D"),
            achBatchId = batchId.ToString("D"),
            traceNumber,
            status = "FILE_GENERATED",
            occurredAtUtc = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        };

        return JsonSerializer.Serialize(payload);
    }
}
