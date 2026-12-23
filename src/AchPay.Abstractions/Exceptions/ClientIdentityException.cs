namespace AchPay.Abstractions.Exceptions;

public sealed class ClientIdentityException : Exception
{
    public ClientIdentityException()
        : base("Client identity claim is missing or invalid.")
    {
    }

    public ClientIdentityException(string message)
        : base(message)
    {
    }

    public ClientIdentityException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
