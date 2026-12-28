using System.Globalization;
using System.Text.Json;

namespace AchPay.Logic.Transmissions;

internal static class AchTransmissionOutboxPayloadSerializer
{
    public static string SerializeFileTransmissionEvent(
        Guid fileId,
        Guid transmissionId,
        string clientId,
        string status,
        string transportType,
        int attemptNumber,
        string? odfiReferenceId,
        string? acknowledgmentCode,
        string? errorCode,
        DateTimeOffset occurredAtUtc)
    {
        // Strictly omit plaintext NACHA content, ciphertext, account numbers, routing numbers, and accountTokenId.
        return JsonSerializer.Serialize(new
        {
            fileId = fileId.ToString("D"),
            transmissionId = transmissionId.ToString("D"),
            clientId,
            status,
            transportType,
            attemptNumber,
            odfiReferenceId,
            acknowledgmentCode,
            errorCode,
            occurredAtUtc = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        });
    }

    public static string SerializePaymentTransmissionEvent(
        Guid paymentId,
        string clientId,
        Guid fileId,
        Guid transmissionId,
        string status,
        string? errorCode,
        DateTimeOffset occurredAtUtc)
    {
        // Strictly omit account numbers, routing numbers, and accountTokenId.
        return JsonSerializer.Serialize(new
        {
            paymentId = paymentId.ToString("D"),
            clientId,
            achGeneratedFileId = fileId.ToString("D"),
            achFileTransmissionId = transmissionId.ToString("D"),
            status,
            errorCode,
            occurredAtUtc = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture)
        });
    }
}
