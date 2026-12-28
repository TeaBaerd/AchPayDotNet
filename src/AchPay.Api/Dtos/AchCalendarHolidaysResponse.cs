namespace AchPay.Api.Dtos;

public sealed record AchCalendarHolidaysResponse(
    int Year,
    IReadOnlyList<AchCalendarHolidayItemResponse> Holidays);
