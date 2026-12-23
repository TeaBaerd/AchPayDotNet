namespace AchPay.Abstractions.Cryptography;

public sealed record EncryptedPayload(string Ciphertext, string KeyVersion);
