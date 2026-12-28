namespace AchPay.Abstractions.Calendar;

public sealed record AchBankingSchedule(
    DateTimeOffset AsOfUtc,
    DateTimeOffset AsOfEastern,
    string TimeZoneId,
    DateOnly CurrentEasternDate,
    bool IsBankingDay,
    DateOnly NextBankingDay,
    TimeOnly StandardCutoffTimeEastern,
    bool StandardCutoffPassed,
    DateOnly EarliestStandardEffectiveDate,
    bool SameDayAvailableToday,
    DateOnly EarliestSameDayEffectiveDate,
    DateTimeOffset NextSameDayCutoffUtc,
    int NextSameDayWindowNumber,
    long SameDayMaxAmountCents,
    int MaxFutureBankingDays,
    DateOnly MaxEffectiveEntryDate,
    IReadOnlyList<SameDayCutoffWindow> SameDayWindows);
