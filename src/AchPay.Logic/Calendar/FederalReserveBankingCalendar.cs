using System.Collections.Concurrent;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Exceptions;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Calendar;

internal sealed class FederalReserveBankingCalendar : IFederalReserveBankingCalendar
{
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;
    private readonly string _timeZoneId;
    private readonly TimeOnly _standardCutoff;
    private readonly TimeOnly[] _sameDayCutoffs;
    private readonly long _sameDayMaxAmountCents;
    private readonly int _maxFutureBankingDays;
    private readonly HashSet<DateOnly> _extraHolidays;
    private readonly ConcurrentDictionary<int, (IReadOnlyList<FederalReserveHoliday> Holidays, HashSet<DateOnly> ClosedDates)> _yearCache = new();

    public FederalReserveBankingCalendar(
        IOptions<AchCalendarOptions> options,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

        AchCalendarOptions value = options.Value;
        (_timeZone, _standardCutoff, _sameDayCutoffs, _extraHolidays) = AchCalendarStartupValidator.Validate(value);
        _timeZoneId = value.TimeZoneId.Trim();
        _sameDayMaxAmountCents = value.SameDayMaxAmountCents;
        _maxFutureBankingDays = value.MaxFutureBankingDays;
    }

    public bool IsBankingDay(DateOnly targetDate)
    {
        if (targetDate.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            return false;
        }

        (_, HashSet<DateOnly> closedDates) = GetYearEntry(targetDate.Year);
        return !closedDates.Contains(targetDate);
    }

    public DateOnly NextBankingDay(DateOnly targetDate)
    {
        DateOnly cursor = targetDate.AddDays(1);
        while (!IsBankingDay(cursor))
        {
            cursor = cursor.AddDays(1);
        }

        return cursor;
    }

    public DateOnly AddBankingDays(DateOnly startDate, int bankingDays)
    {
        if (bankingDays == 0)
        {
            return startDate;
        }

        int step = bankingDays > 0 ? 1 : -1;
        int remaining = Math.Abs(bankingDays);
        DateOnly cursor = startDate;

        while (remaining > 0)
        {
            cursor = cursor.AddDays(step);
            if (IsBankingDay(cursor))
            {
                remaining--;
            }
        }

        return cursor;
    }

    public int CountBankingDaysAfter(DateOnly fromExclusive, DateOnly toInclusive)
    {
        if (toInclusive <= fromExclusive)
        {
            return 0;
        }

        int count = 0;
        for (DateOnly cursor = fromExclusive.AddDays(1); cursor <= toInclusive; cursor = cursor.AddDays(1))
        {
            if (IsBankingDay(cursor))
            {
                count++;
            }
        }

        return count;
    }

    public IReadOnlyList<FederalReserveHoliday> GetHolidays(int year)
    {
        if (year < 1 || year > 9999)
        {
            throw new ArgumentOutOfRangeException(nameof(year), year, "Year must be between 1 and 9999.");
        }

        return GetYearEntry(year).Holidays;
    }

    public (DateTimeOffset StartUtc, DateTimeOffset EndUtc) GetEasternDayUtcBounds(DateTimeOffset? asOfUtc = null)
    {
        DateTimeOffset utc = (asOfUtc ?? _timeProvider.GetUtcNow()).ToUniversalTime();
        DateTimeOffset eastern = TimeZoneInfo.ConvertTime(utc, _timeZone);
        DateOnly currentDate = DateOnly.FromDateTime(eastern.DateTime);

        DateTimeOffset startUtc = ToUtcFromEastern(currentDate, TimeOnly.MinValue);
        DateTimeOffset endUtc = ToUtcFromEastern(currentDate.AddDays(1), TimeOnly.MinValue);
        return (startUtc, endUtc);
    }

    public AchBankingSchedule GetSchedule(DateTimeOffset? asOfUtc = null)
    {
        DateTimeOffset utc = (asOfUtc ?? _timeProvider.GetUtcNow()).ToUniversalTime();
        DateTimeOffset eastern = TimeZoneInfo.ConvertTime(utc, _timeZone);
        DateOnly currentDate = DateOnly.FromDateTime(eastern.DateTime);
        TimeOnly currentTime = TimeOnly.FromDateTime(eastern.DateTime);

        bool isBankingDay = IsBankingDay(currentDate);
        DateOnly nextBankingDay = NextBankingDay(currentDate);

        bool standardCutoffPassed = !isBankingDay || currentTime >= _standardCutoff;
        DateOnly earliestStandardEffectiveDate = !standardCutoffPassed
            ? nextBankingDay
            : NextBankingDay(nextBankingDay);

        bool sameDayAvailableToday = isBankingDay && currentTime < _sameDayCutoffs[^1];
        DateOnly earliestSameDayEffectiveDate = sameDayAvailableToday ? currentDate : nextBankingDay;

        DateOnly windowDisplayDate = isBankingDay ? currentDate : nextBankingDay;
        SameDayCutoffWindow[] windows = new SameDayCutoffWindow[_sameDayCutoffs.Length];
        int nextWindowNumber = 1;
        DateTimeOffset nextCutoffUtc = ToUtcFromEastern(earliestSameDayEffectiveDate, _sameDayCutoffs[0]);
        bool foundUpcomingToday = false;

        for (int i = 0; i < _sameDayCutoffs.Length; i++)
        {
            TimeOnly cutoffEastern = _sameDayCutoffs[i];
            DateTimeOffset cutoffUtc = ToUtcFromEastern(windowDisplayDate, cutoffEastern);
            bool passed = isBankingDay && currentTime >= cutoffEastern;
            windows[i] = new SameDayCutoffWindow(i + 1, cutoffEastern, cutoffUtc, passed);

            if (sameDayAvailableToday && !passed && !foundUpcomingToday)
            {
                nextWindowNumber = i + 1;
                nextCutoffUtc = cutoffUtc;
                foundUpcomingToday = true;
            }
        }

        DateOnly maxEffectiveEntryDate = AddBankingDays(currentDate, _maxFutureBankingDays);

        return new AchBankingSchedule(
            utc,
            eastern,
            _timeZoneId,
            currentDate,
            isBankingDay,
            nextBankingDay,
            _standardCutoff,
            standardCutoffPassed,
            earliestStandardEffectiveDate,
            sameDayAvailableToday,
            earliestSameDayEffectiveDate,
            nextCutoffUtc,
            nextWindowNumber,
            _sameDayMaxAmountCents,
            _maxFutureBankingDays,
            maxEffectiveEntryDate,
            windows);
    }

    public IReadOnlyList<BusinessRuleViolation> ValidateEffectiveEntryDate(
        DateOnly effectiveEntryDate,
        bool sameDay,
        long amountCents,
        DateTimeOffset? asOfUtc = null)
    {
        List<BusinessRuleViolation> violations = [];
        AchBankingSchedule schedule = GetSchedule(asOfUtc);

        if (sameDay && amountCents > _sameDayMaxAmountCents)
        {
            violations.Add(new BusinessRuleViolation(
                "amountCents",
                "SAME_DAY_AMOUNT_LIMIT_EXCEEDED",
                "Same-Day ACH entries cannot exceed $1,000,000.00."));
        }

        if (!IsBankingDay(effectiveEntryDate))
        {
            violations.Add(new BusinessRuleViolation(
                "effectiveEntryDate",
                "EFFECTIVE_DATE_NOT_BANKING_DAY",
                "Effective entry date must be a Federal Reserve banking day."));
        }

        if (effectiveEntryDate < schedule.CurrentEasternDate)
        {
            violations.Add(new BusinessRuleViolation(
                "effectiveEntryDate",
                "EFFECTIVE_DATE_IN_PAST",
                "Effective entry date cannot be in the past."));
        }
        else if (sameDay && effectiveEntryDate < schedule.EarliestSameDayEffectiveDate)
        {
            violations.Add(new BusinessRuleViolation(
                "effectiveEntryDate",
                "SAME_DAY_CUTOFF_PASSED",
                "Same-Day ACH cutoff window has passed for the requested effective entry date."));
        }
        else if (!sameDay && effectiveEntryDate < schedule.EarliestStandardEffectiveDate)
        {
            violations.Add(new BusinessRuleViolation(
                "effectiveEntryDate",
                "STANDARD_EFFECTIVE_DATE_TOO_EARLY",
                "Effective entry date is earlier than the earliest eligible standard ACH settlement date."));
        }

        if (effectiveEntryDate > schedule.MaxEffectiveEntryDate)
        {
            violations.Add(new BusinessRuleViolation(
                "effectiveEntryDate",
                "EFFECTIVE_DATE_TOO_FAR_IN_FUTURE",
                $"Effective entry date cannot be more than {_maxFutureBankingDays} banking days in the future."));
        }

        return violations;
    }

    private DateTimeOffset ToUtcFromEastern(DateOnly targetDate, TimeOnly targetTime)
    {
        DateTime local = targetDate.ToDateTime(targetTime, DateTimeKind.Unspecified);
        if (_timeZone.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        TimeSpan offset = _timeZone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    private (IReadOnlyList<FederalReserveHoliday> Holidays, HashSet<DateOnly> ClosedDates) GetYearEntry(int year)
    {
        return _yearCache.GetOrAdd(year, BuildYearEntry);
    }

    private (IReadOnlyList<FederalReserveHoliday> Holidays, HashSet<DateOnly> ClosedDates) BuildYearEntry(int year)
    {
        List<FederalReserveHoliday> holidays =
        [
            BuildFixedHoliday("New Year's Day", new DateOnly(year, 1, 1)),
            BuildFloatingHoliday("Birthday of Martin Luther King, Jr.", NthDayOfWeekInMonth(year, 1, DayOfWeek.Monday, 3)),
            BuildFloatingHoliday("Washington's Birthday", NthDayOfWeekInMonth(year, 2, DayOfWeek.Monday, 3)),
            BuildFloatingHoliday("Memorial Day", LastDayOfWeekInMonth(year, 5, DayOfWeek.Monday)),
            BuildFixedHoliday("Juneteenth National Independence Day", new DateOnly(year, 6, 19)),
            BuildFixedHoliday("Independence Day", new DateOnly(year, 7, 4)),
            BuildFloatingHoliday("Labor Day", NthDayOfWeekInMonth(year, 9, DayOfWeek.Monday, 1)),
            BuildFloatingHoliday("Columbus Day", NthDayOfWeekInMonth(year, 10, DayOfWeek.Monday, 2)),
            BuildFixedHoliday("Veterans Day", new DateOnly(year, 11, 11)),
            BuildFloatingHoliday("Thanksgiving Day", NthDayOfWeekInMonth(year, 11, DayOfWeek.Thursday, 4)),
            BuildFixedHoliday("Christmas Day", new DateOnly(year, 12, 25))
        ];

        HashSet<DateOnly> closedDates = [];
        foreach (FederalReserveHoliday holiday in holidays)
        {
            closedDates.Add(holiday.ObservedDate);
        }

        foreach (DateOnly extra in _extraHolidays.Where(d => d.Year == year).OrderBy(static d => d))
        {
            holidays.Add(new FederalReserveHoliday(
                "Configured Holiday",
                extra,
                extra,
                IsObservedOnDifferentDay: false,
                IsExtraHoliday: true,
                FederalReserveClosed: true));
            closedDates.Add(extra);
        }

        holidays.Sort(static (left, right) => left.ObservedDate.CompareTo(right.ObservedDate));
        return (holidays.ToArray(), closedDates);
    }

    private static FederalReserveHoliday BuildFixedHoliday(string name, DateOnly holidayDate)
    {
        // Federal Reserve Banks observe Sunday holidays on Monday; Saturday holidays remain on Saturday (Friday stays open).
        DateOnly observedDate = holidayDate.DayOfWeek == DayOfWeek.Sunday
            ? holidayDate.AddDays(1)
            : holidayDate;

        return new FederalReserveHoliday(
            name,
            holidayDate,
            observedDate,
            IsObservedOnDifferentDay: observedDate != holidayDate,
            IsExtraHoliday: false,
            FederalReserveClosed: true);
    }

    private static FederalReserveHoliday BuildFloatingHoliday(string name, DateOnly holidayDate)
    {
        return new FederalReserveHoliday(
            name,
            holidayDate,
            holidayDate,
            IsObservedOnDifferentDay: false,
            IsExtraHoliday: false,
            FederalReserveClosed: true);
    }

    private static DateOnly NthDayOfWeekInMonth(int year, int month, DayOfWeek dayOfWeek, int occurrence)
    {
        DateOnly firstOfMonth = new(year, month, 1);
        int delta = ((int)dayOfWeek - (int)firstOfMonth.DayOfWeek + 7) % 7;
        return firstOfMonth.AddDays(delta + ((occurrence - 1) * 7));
    }

    private static DateOnly LastDayOfWeekInMonth(int year, int month, DayOfWeek dayOfWeek)
    {
        DateOnly lastOfMonth = new(year, month, DateTime.DaysInMonth(year, month));
        int delta = ((int)lastOfMonth.DayOfWeek - (int)dayOfWeek + 7) % 7;
        return lastOfMonth.AddDays(-delta);
    }
}
