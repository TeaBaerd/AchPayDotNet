namespace AchPay.Abstractions.Inbound;

public sealed record AchReturnRateSnapshot(
    int TotalDebitEntryCount,
    long TotalDebitAmountCents,
    int UnauthorizedReturnCount,
    long UnauthorizedReturnAmountCents,
    int AdministrativeReturnCount,
    long AdministrativeReturnAmountCents,
    int OverallReturnCount,
    long OverallReturnAmountCents);
