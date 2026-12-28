namespace AchPay.Api.Dtos;

public sealed record AchCalendarHolidayItemResponse(
    string Name,
    DateOnly HolidayDate,
    DateOnly ObservedDate,
    bool IsObservedOnDifferentDay,
    bool IsExtraHoliday,
    bool FederalReserveClosed);
