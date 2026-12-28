namespace AchPay.Abstractions.Transmissions;

public sealed record OdfiTransmissionRequest(
    Guid FileId,
    Guid TransmissionId,
    int AttemptNumber,
    string FileName,
    string ContentSha256,
    string ImmediateDestination,
    string ImmediateOrigin,
    DateOnly FileCreationDate,
    string FileIdModifier,
    int BatchCount,
    int EntryAddendaCount,
    long TotalDebitCents,
    long TotalCreditCents,
    ReadOnlyMemory<byte> PlaintextNachaBytes,
    string IdempotencyKey);
