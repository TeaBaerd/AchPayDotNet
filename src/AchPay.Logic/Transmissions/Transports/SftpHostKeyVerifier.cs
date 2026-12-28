using System.Security.Cryptography;

namespace AchPay.Logic.Transmissions.Transports;

internal static class SftpHostKeyVerifier
{
    private const int Sha256ByteLength = 32;
    private const string Sha256Prefix = "SHA256:";

    public static byte[] ParseExpectedSha256(string fingerprint)
    {
        if (!TryParseExpectedSha256(fingerprint, out byte[] bytes))
        {
            throw new InvalidOperationException(
                "AchTransmission:Sftp:ExpectedHostKeySha256 must be a valid SHA-256 fingerprint ('SHA256:<base64>' or 64-character hex string).");
        }

        return bytes;
    }

    public static bool TryParseExpectedSha256(string? fingerprint, out byte[] expectedBytes)
    {
        expectedBytes = [];
        if (string.IsNullOrWhiteSpace(fingerprint))
        {
            return false;
        }

        string trimmed = fingerprint.Trim();
        if (trimmed.StartsWith(Sha256Prefix, StringComparison.OrdinalIgnoreCase))
        {
            string base64Part = trimmed[Sha256Prefix.Length..].Trim();
            if (base64Part.Length == 0)
            {
                return false;
            }

            int remainder = base64Part.Length % 4;
            if (remainder == 2)
            {
                base64Part += "==";
            }
            else if (remainder == 3)
            {
                base64Part += "=";
            }
            else if (remainder == 1)
            {
                return false;
            }

            try
            {
                byte[] decoded = Convert.FromBase64String(base64Part);
                if (decoded.Length != Sha256ByteLength)
                {
                    return false;
                }

                expectedBytes = decoded;
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        string hexCandidate = trimmed.Replace(":", string.Empty, StringComparison.Ordinal);
        if (hexCandidate.Length != Sha256ByteLength * 2 || !hexCandidate.All(char.IsAsciiHexDigit))
        {
            return false;
        }

        expectedBytes = Convert.FromHexString(hexCandidate);
        return expectedBytes.Length == Sha256ByteLength;
    }

    public static bool Verify(ReadOnlySpan<byte> hostKeyBytes, ReadOnlySpan<byte> expectedSha256Bytes)
    {
        if (hostKeyBytes.IsEmpty || expectedSha256Bytes.Length != Sha256ByteLength)
        {
            return false;
        }

        Span<byte> actualHash = stackalloc byte[Sha256ByteLength];
        SHA256.HashData(hostKeyBytes, actualHash);
        return CryptographicOperations.FixedTimeEquals(actualHash, expectedSha256Bytes);
    }
}
