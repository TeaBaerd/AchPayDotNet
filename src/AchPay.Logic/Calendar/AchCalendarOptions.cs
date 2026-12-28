namespace AchPay.Logic.Calendar;

public sealed class AchCalendarOptions
{
    public const string SectionName = "AchCalendar";

    public string TimeZoneId { get; set; } = "America/New_York";

    public List<string> SameDayCutoffs { get; set; } = ["10:30", "14:45", "16:45"];

    public string StandardCutoff { get; set; } = "17:00";

    public long SameDayMaxAmountCents { get; set; } = 100_000_000L;

    public int MaxFutureBankingDays { get; set; } = 60;

    public List<string> ExtraHolidays { get; set; } = [];
}
