namespace AchPay.Abstractions.Exceptions;

public sealed class AeadEncryptionException : Exception
{
    public AeadEncryptionException()
        : base("Unable to process cryptographic operation.")
    {
    }

    public AeadEncryptionException(string message)
        : base(message)
    {
    }

    public AeadEncryptionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
