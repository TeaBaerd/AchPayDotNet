namespace AchPay.Api.Dtos;

public sealed record AchTransmittedFileArchiveResponse(
    Guid Id,
    Guid AchGeneratedFileId,
    Guid AchFileTransmissionId,
    string FileName,
    string TransportType,
    string StorageProvider,
    string StorageReference,
    string EncryptionKeyVersion,
    string ContentSha256,
    long ContentByteLength,
    DateTimeOffset ArchivedAtUtc,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy,
    DateTimeOffset UpdatedAtUtc,
    string UpdatedBy);
