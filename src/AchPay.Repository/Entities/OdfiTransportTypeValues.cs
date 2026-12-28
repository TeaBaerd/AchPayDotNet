using AchPay.Abstractions.Transmissions;

namespace AchPay.Repository.Entities;

internal static class OdfiTransportTypeValues
{
    public const string LocalMock = AchTransmissionConstants.TransportLocalMock;
    public const string BankApi = AchTransmissionConstants.TransportBankApi;
    public const string Sftp = AchTransmissionConstants.TransportSftp;

    public static string Normalize(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        string trimmed = value.Trim();

        if (string.Equals(trimmed, LocalMock, StringComparison.OrdinalIgnoreCase))
        {
            return LocalMock;
        }

        if (string.Equals(trimmed, BankApi, StringComparison.OrdinalIgnoreCase))
        {
            return BankApi;
        }

        if (string.Equals(trimmed, Sftp, StringComparison.OrdinalIgnoreCase))
        {
            return Sftp;
        }

        throw new ArgumentException("Unsupported ODFI transport type.", nameof(value));
    }
}
