namespace AchPay.Abstractions.Inbound;

public sealed record NachaInboundFileControlInfo(
    int BatchCount,
    int BlockCount,
    int EntryAddendaCount,
    string EntryHash,
    long TotalDebitCents,
    long TotalCreditCents);
