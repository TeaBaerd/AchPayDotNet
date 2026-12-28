namespace AchPay.Api.Dtos;

public sealed record AchCalendarScheduleResponse(
    DateTimeOffset AsOfUtc,
    DateTimeOffset AsOfEastern,
    string TimeZoneId,
    DateOnly CurrentEasternDate,
    bool IsBankingDay,
    DateOnly NextBankingDay,
    string StandardCutoffTimeEastern,
    bool StandardCutoffPassed,
    DateOnly EarliestStandardEffectiveDate,
    bool SameDayAvailableToday,
    DateOnly EarliestSameDayEffectiveDate,
    DateTimeOffset NextSameDayCutoffUtc,
    int NextSameDayWindowNumber,
    long SameDayMaxAmountCents,
    int MaxFutureBankingDays,
    DateOnly MaxEffectiveEntryDate,
    IReadOnlyList<SameDayCutoffWindowResponse> SameDayWindows);
