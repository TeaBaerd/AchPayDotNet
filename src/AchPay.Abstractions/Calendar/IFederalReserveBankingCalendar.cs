using AchPay.Abstractions.Exceptions;

namespace AchPay.Abstractions.Calendar;

public interface IFederalReserveBankingCalendar
{
    bool IsBankingDay(DateOnly targetDate);

    DateOnly NextBankingDay(DateOnly targetDate);

    DateOnly AddBankingDays(DateOnly startDate, int bankingDays);

    int CountBankingDaysAfter(DateOnly fromExclusive, DateOnly toInclusive);

    IReadOnlyList<FederalReserveHoliday> GetHolidays(int year);

    AchBankingSchedule GetSchedule(DateTimeOffset? asOfUtc = null);

    (DateTimeOffset StartUtc, DateTimeOffset EndUtc) GetEasternDayUtcBounds(DateTimeOffset? asOfUtc = null);

    IReadOnlyList<BusinessRuleViolation> ValidateEffectiveEntryDate(
        DateOnly effectiveEntryDate,
        bool sameDay,
        long amountCents,
        DateTimeOffset? asOfUtc = null);
}
