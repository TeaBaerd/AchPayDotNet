namespace AchPay.Abstractions.Exceptions;

public sealed class DomainConflictException : Exception
{
    public DomainConflictException()
        : base("The request conflicts with the current resource state.")
    {
    }

    public DomainConflictException(string message)
        : base(message)
    {
    }

    public DomainConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
