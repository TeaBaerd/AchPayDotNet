namespace AchPay.Abstractions.Exceptions;

public sealed class BusinessRuleViolationException : Exception
{
    public BusinessRuleViolationException()
        : base("One or more business rules were violated.")
    {
        Violations = [];
    }

    public BusinessRuleViolationException(string message)
        : base(message)
    {
        Violations = [];
    }

    public BusinessRuleViolationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Violations = [];
    }

    public BusinessRuleViolationException(string message, IReadOnlyList<BusinessRuleViolation> violations)
        : base(message)
    {
        Violations = violations ?? throw new ArgumentNullException(nameof(violations));
    }

    public BusinessRuleViolationException(
        string message,
        IReadOnlyList<BusinessRuleViolation> violations,
        Exception innerException)
        : base(message, innerException)
    {
        Violations = violations ?? throw new ArgumentNullException(nameof(violations));
    }

    public IReadOnlyList<BusinessRuleViolation> Violations { get; }
}
