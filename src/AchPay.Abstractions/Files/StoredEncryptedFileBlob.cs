namespace AchPay.Abstractions.Files;

public sealed record StoredEncryptedFileBlob(
    Guid FileId,
    string Ciphertext,
    string EncryptionKeyVersion,
    string ContentSha256,
    long PlaintextByteLength,
    string StorageProvider,
    string StorageReference);
