namespace AchPay.Abstractions.Calendar;

public sealed record FederalReserveHoliday(
    string Name,
    DateOnly HolidayDate,
    DateOnly ObservedDate,
    bool IsObservedOnDifferentDay,
    bool IsExtraHoliday,
    bool FederalReserveClosed);
