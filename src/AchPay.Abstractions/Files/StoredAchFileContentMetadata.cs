namespace AchPay.Abstractions.Files;

public sealed record StoredAchFileContentMetadata(
    string StorageProvider,
    string StorageReference,
    string EncryptionKeyVersion,
    string ContentSha256,
    long PlaintextByteLength);
