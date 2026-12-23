namespace AchPay.Abstractions.Cryptography;

public sealed record AeadContext(string Domain, string EntityId, string SchemaVersion = "v1");
