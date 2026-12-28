using System.Globalization;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Payments;
using AchPay.Api.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace AchPay.Api.Controllers;

[ApiController]
[Route("api/ach-calendar")]
public sealed class AchCalendarController : ControllerBase
{
    private readonly IFederalReserveBankingCalendar _bankingCalendar;

    public AchCalendarController(IFederalReserveBankingCalendar bankingCalendar)
    {
        _bankingCalendar = bankingCalendar ?? throw new ArgumentNullException(nameof(bankingCalendar));
    }

    [HttpGet("schedule")]
    [ProducesResponseType<AchCalendarScheduleResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public ActionResult<AchCalendarScheduleResponse> GetSchedule()
    {
        AchBankingSchedule schedule = _bankingCalendar.GetSchedule();
        SameDayCutoffWindowResponse[] windows = schedule.SameDayWindows
            .Select(static w => new SameDayCutoffWindowResponse(
                w.WindowNumber,
                w.CutoffTimeEastern.ToString("HH:mm", CultureInfo.InvariantCulture),
                w.CutoffTimeUtc,
                w.Passed))
            .ToArray();

        return Ok(new AchCalendarScheduleResponse(
            schedule.AsOfUtc,
            schedule.AsOfEastern,
            schedule.TimeZoneId,
            schedule.CurrentEasternDate,
            schedule.IsBankingDay,
            schedule.NextBankingDay,
            schedule.StandardCutoffTimeEastern.ToString("HH:mm", CultureInfo.InvariantCulture),
            schedule.StandardCutoffPassed,
            schedule.EarliestStandardEffectiveDate,
            schedule.SameDayAvailableToday,
            schedule.EarliestSameDayEffectiveDate,
            schedule.NextSameDayCutoffUtc,
            schedule.NextSameDayWindowNumber,
            schedule.SameDayMaxAmountCents,
            schedule.MaxFutureBankingDays,
            schedule.MaxEffectiveEntryDate,
            windows));
    }

    [HttpGet("holidays")]
    [ProducesResponseType<AchCalendarHolidaysResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public ActionResult<AchCalendarHolidaysResponse> GetHolidays([FromQuery] int? year)
    {
        int resolvedYear = year ?? _bankingCalendar.GetSchedule().CurrentEasternDate.Year;
        if (resolvedYear < AchPaymentLimits.MinEffectiveEntryYear || resolvedYear > AchPaymentLimits.MaxEffectiveEntryYear)
        {
            throw new BusinessRuleViolationException(
                "Invalid calendar year.",
                [
                    new BusinessRuleViolation(
                        "year",
                        "INVALID_YEAR",
                        $"Year must be between {AchPaymentLimits.MinEffectiveEntryYear} and {AchPaymentLimits.MaxEffectiveEntryYear}.")
                ]);
        }

        IReadOnlyList<FederalReserveHoliday> holidays = _bankingCalendar.GetHolidays(resolvedYear);
        AchCalendarHolidayItemResponse[] items = holidays
            .Select(static h => new AchCalendarHolidayItemResponse(
                h.Name,
                h.HolidayDate,
                h.ObservedDate,
                h.IsObservedOnDifferentDay,
                h.IsExtraHoliday,
                h.FederalReserveClosed))
            .ToArray();

        return Ok(new AchCalendarHolidaysResponse(resolvedYear, items));
    }
}
