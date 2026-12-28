using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Exceptions;
using AchPay.Logic.Calendar;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Tests;

public sealed class FederalReserveBankingCalendarTests
{
    [Fact]
    public void GetHolidays_ComputesAll11OfficialHolidays_WithSundayMondayAndSaturdayFridayRules()
    {
        FederalReserveBankingCalendar calendar = CreateCalendar(new DateTimeOffset(2026, 1, 5, 14, 0, 0, TimeSpan.Zero));

        // 2026: July 4 is a Saturday -> Federal Reserve stays open on Friday July 3.
        IReadOnlyList<FederalReserveHoliday> holidays2026 = calendar.GetHolidays(2026);
        Assert.Equal(11, holidays2026.Count);
        FederalReserveHoliday july4_2026 = holidays2026.Single(h => h.HolidayDate == new DateOnly(2026, 7, 4));
        Assert.Equal(new DateOnly(2026, 7, 4), july4_2026.ObservedDate);
        Assert.False(july4_2026.IsObservedOnDifferentDay);
        Assert.True(calendar.IsBankingDay(new DateOnly(2026, 7, 3)));
        Assert.False(calendar.IsBankingDay(new DateOnly(2026, 7, 4)));

        // 2027: July 4 is a Sunday -> observed on Monday July 5.
        IReadOnlyList<FederalReserveHoliday> holidays2027 = calendar.GetHolidays(2027);
        Assert.Equal(11, holidays2027.Count);
        FederalReserveHoliday july4_2027 = holidays2027.Single(h => h.HolidayDate == new DateOnly(2027, 7, 4));
        Assert.Equal(new DateOnly(2027, 7, 5), july4_2027.ObservedDate);
        Assert.True(july4_2027.IsObservedOnDifferentDay);
        Assert.False(calendar.IsBankingDay(new DateOnly(2027, 7, 5)));
        Assert.True(calendar.IsBankingDay(new DateOnly(2027, 7, 6)));

        // Spot-check floating holidays for 2026.
        Assert.Contains(holidays2026, h => h.ObservedDate == new DateOnly(2026, 1, 1));   // New Year's Day
        Assert.Contains(holidays2026, h => h.ObservedDate == new DateOnly(2026, 1, 19));  // MLK Day
        Assert.Contains(holidays2026, h => h.ObservedDate == new DateOnly(2026, 2, 16));  // Washington's Birthday
        Assert.Contains(holidays2026, h => h.ObservedDate == new DateOnly(2026, 5, 25));  // Memorial Day
        Assert.Contains(holidays2026, h => h.ObservedDate == new DateOnly(2026, 6, 19));  // Juneteenth
        Assert.Contains(holidays2026, h => h.ObservedDate == new DateOnly(2026, 9, 7));   // Labor Day
        Assert.Contains(holidays2026, h => h.ObservedDate == new DateOnly(2026, 10, 12)); // Columbus Day
        Assert.Contains(holidays2026, h => h.ObservedDate == new DateOnly(2026, 11, 11)); // Veterans Day
        Assert.Contains(holidays2026, h => h.ObservedDate == new DateOnly(2026, 11, 26)); // Thanksgiving Day
        Assert.Contains(holidays2026, h => h.ObservedDate == new DateOnly(2026, 12, 25)); // Christmas Day
    }

    [Fact]
    public void ExtraHolidays_AreClosedAndReturnedByGetHolidays()
    {
        AchCalendarOptions options = new()
        {
            ExtraHolidays = ["2026-03-17"]
        };
        FederalReserveBankingCalendar calendar = CreateCalendar(
            new DateTimeOffset(2026, 3, 16, 15, 0, 0, TimeSpan.Zero),
            options);

        Assert.False(calendar.IsBankingDay(new DateOnly(2026, 3, 17)));
        Assert.Contains(calendar.GetHolidays(2026), h => h.IsExtraHoliday && h.ObservedDate == new DateOnly(2026, 3, 17));
        Assert.Equal(new DateOnly(2026, 3, 18), calendar.NextBankingDay(new DateOnly(2026, 3, 16)));
    }

    [Fact]
    public void GetSchedule_HandlesSameDayAndStandardCutoffsAcrossEstAndEdt()
    {
        // EDT (UTC-4): Tuesday 2026-07-07 10:29 ET -> 14:29 UTC (all 3 Same-Day windows open).
        FederalReserveBankingCalendar edtBefore = CreateCalendar(new DateTimeOffset(2026, 7, 7, 14, 29, 0, TimeSpan.Zero));
        AchBankingSchedule s1 = edtBefore.GetSchedule();
        Assert.True(s1.IsBankingDay);
        Assert.True(s1.SameDayAvailableToday);
        Assert.Equal(new DateOnly(2026, 7, 7), s1.EarliestSameDayEffectiveDate);
        Assert.Equal(1, s1.NextSameDayWindowNumber);
        Assert.Equal(new DateTimeOffset(2026, 7, 7, 14, 30, 0, TimeSpan.Zero), s1.NextSameDayCutoffUtc);
        Assert.False(s1.StandardCutoffPassed);
        Assert.Equal(new DateOnly(2026, 7, 8), s1.EarliestStandardEffectiveDate);
        Assert.Equal(3, s1.SameDayWindows.Count);
        Assert.All(s1.SameDayWindows, w => Assert.False(w.Passed));

        // EST (UTC-5): Tuesday 2026-12-08 15:00 ET -> 20:00 UTC (windows 1 & 2 passed, window 3 open).
        FederalReserveBankingCalendar estMid = CreateCalendar(new DateTimeOffset(2026, 12, 8, 20, 0, 0, TimeSpan.Zero));
        AchBankingSchedule s2 = estMid.GetSchedule();
        Assert.True(s2.SameDayAvailableToday);
        Assert.Equal(3, s2.NextSameDayWindowNumber);
        Assert.True(s2.SameDayWindows[0].Passed);
        Assert.True(s2.SameDayWindows[1].Passed);
        Assert.False(s2.SameDayWindows[2].Passed);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 21, 45, 0, TimeSpan.Zero), s2.NextSameDayCutoffUtc);

        // EST after 16:45 ET but before 17:00 ET (16:50 ET -> 21:50 UTC).
        FederalReserveBankingCalendar estLate = CreateCalendar(new DateTimeOffset(2026, 12, 8, 21, 50, 0, TimeSpan.Zero));
        AchBankingSchedule s3 = estLate.GetSchedule();
        Assert.False(s3.SameDayAvailableToday);
        Assert.Equal(new DateOnly(2026, 12, 9), s3.EarliestSameDayEffectiveDate);
        Assert.False(s3.StandardCutoffPassed);
        Assert.Equal(new DateOnly(2026, 12, 9), s3.EarliestStandardEffectiveDate);

        // EST after 17:00 ET (17:00 ET -> 22:00 UTC).
        FederalReserveBankingCalendar estAfterStd = CreateCalendar(new DateTimeOffset(2026, 12, 8, 22, 0, 0, TimeSpan.Zero));
        AchBankingSchedule s4 = estAfterStd.GetSchedule();
        Assert.True(s4.StandardCutoffPassed);
        Assert.Equal(new DateOnly(2026, 12, 10), s4.EarliestStandardEffectiveDate);
    }

    [Fact]
    public void ValidateEffectiveEntryDate_EnforcesSameDayCapBankingDayCutoffAnd60DayHorizon()
    {
        // Tuesday 2026-12-08 17:30 EST -> 22:30 UTC (both cutoffs passed).
        DateTimeOffset now = new(2026, 12, 8, 22, 30, 0, TimeSpan.Zero);
        FederalReserveBankingCalendar calendar = CreateCalendar(now);
        AchBankingSchedule schedule = calendar.GetSchedule();

        // Exact $1,000,000 Same-Day cap passes; $1,000,000.01 fails.
        Assert.Empty(calendar.ValidateEffectiveEntryDate(schedule.EarliestSameDayEffectiveDate, sameDay: true, 100_000_000L));
        IReadOnlyList<BusinessRuleViolation> capFail = calendar.ValidateEffectiveEntryDate(schedule.EarliestSameDayEffectiveDate, sameDay: true, 100_000_001L);
        Assert.Contains(capFail, v => v.Code == "SAME_DAY_AMOUNT_LIMIT_EXCEEDED");

        // Past date.
        Assert.Contains(
            calendar.ValidateEffectiveEntryDate(new DateOnly(2026, 12, 7), sameDay: false, 100L),
            v => v.Code == "EFFECTIVE_DATE_IN_PAST");

        // Weekend / non-banking day.
        Assert.Contains(
            calendar.ValidateEffectiveEntryDate(new DateOnly(2026, 12, 12), sameDay: false, 100L),
            v => v.Code == "EFFECTIVE_DATE_NOT_BANKING_DAY");

        // Same-Day cutoff passed for today.
        Assert.Contains(
            calendar.ValidateEffectiveEntryDate(new DateOnly(2026, 12, 8), sameDay: true, 100L),
            v => v.Code == "SAME_DAY_CUTOFF_PASSED");

        // Standard too early (tomorrow after 17:00 ET cutoff).
        Assert.Contains(
            calendar.ValidateEffectiveEntryDate(new DateOnly(2026, 12, 9), sameDay: false, 100L),
            v => v.Code == "STANDARD_EFFECTIVE_DATE_TOO_EARLY");

        // Horizon: 60 banking days allowed; 61 rejected.
        Assert.Empty(calendar.ValidateEffectiveEntryDate(schedule.MaxEffectiveEntryDate, sameDay: false, 100L));
        DateOnly day61 = calendar.NextBankingDay(schedule.MaxEffectiveEntryDate);
        Assert.Contains(
            calendar.ValidateEffectiveEntryDate(day61, sameDay: false, 100L),
            v => v.Code == "EFFECTIVE_DATE_TOO_FAR_IN_FUTURE");
    }

    private static FederalReserveBankingCalendar CreateCalendar(DateTimeOffset utcNow, AchCalendarOptions? options = null)
    {
        return new FederalReserveBankingCalendar(
            Options.Create(options ?? new AchCalendarOptions()),
            new FixedTimeProvider(utcNow));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
