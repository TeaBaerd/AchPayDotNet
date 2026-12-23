namespace AchPay.Abstractions.Exceptions;

public sealed record BusinessRuleViolation(string Field, string Code, string Message);
