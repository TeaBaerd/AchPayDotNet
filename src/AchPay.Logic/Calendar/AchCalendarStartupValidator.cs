using System.Globalization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Calendar;

internal sealed class AchCalendarStartupValidator : IHostedService
{
    private readonly IOptions<AchCalendarOptions> _options;

    public AchCalendarStartupValidator(IOptions<AchCalendarOptions> options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Validate(_options.Value);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    internal static (TimeZoneInfo TimeZone, TimeOnly StandardCutoff, TimeOnly[] SameDayCutoffs, HashSet<DateOnly> ExtraHolidays) Validate(AchCalendarOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        TimeZoneInfo timeZone = ResolveTimeZone(options.TimeZoneId);

        if (!TimeOnly.TryParseExact(options.StandardCutoff, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly standardCutoff))
        {
            throw new InvalidOperationException("AchCalendar:StandardCutoff must be a valid 24-hour HH:mm value.");
        }

        if (options.SameDayCutoffs is null || options.SameDayCutoffs.Count == 0)
        {
            throw new InvalidOperationException("AchCalendar:SameDayCutoffs must contain at least one HH:mm window.");
        }

        TimeOnly[] sameDayCutoffs = new TimeOnly[options.SameDayCutoffs.Count];
        for (int i = 0; i < options.SameDayCutoffs.Count; i++)
        {
            if (!TimeOnly.TryParseExact(options.SameDayCutoffs[i], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly parsed))
            {
                throw new InvalidOperationException("AchCalendar:SameDayCutoffs entries must be valid 24-hour HH:mm values.");
            }

            if (i > 0 && parsed <= sameDayCutoffs[i - 1])
            {
                throw new InvalidOperationException("AchCalendar:SameDayCutoffs must be strictly ascending.");
            }

            if (parsed > standardCutoff)
            {
                throw new InvalidOperationException("AchCalendar:SameDayCutoffs entries must not exceed AchCalendar:StandardCutoff.");
            }

            sameDayCutoffs[i] = parsed;
        }

        if (options.SameDayMaxAmountCents <= 0)
        {
            throw new InvalidOperationException("AchCalendar:SameDayMaxAmountCents must be positive.");
        }

        if (options.MaxFutureBankingDays <= 0)
        {
            throw new InvalidOperationException("AchCalendar:MaxFutureBankingDays must be positive.");
        }

        HashSet<DateOnly> extraHolidays = [];
        if (options.ExtraHolidays is not null)
        {
            foreach (string rawHoliday in options.ExtraHolidays)
            {
                if (!DateOnly.TryParseExact(rawHoliday?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsedDate))
                {
                    throw new InvalidOperationException("AchCalendar:ExtraHolidays entries must use strict yyyy-MM-dd format.");
                }

                extraHolidays.Add(parsedDate);
            }
        }

        return (timeZone, standardCutoff, sameDayCutoffs, extraHolidays);
    }

    internal static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            throw new InvalidOperationException("AchCalendar:TimeZoneId is required.");
        }

        string trimmed = timeZoneId.Trim();
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(trimmed);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            if (string.Equals(trimmed, "America/New_York", StringComparison.OrdinalIgnoreCase))
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
            }

            throw new InvalidOperationException($"AchCalendar:TimeZoneId '{trimmed}' could not be resolved on this host.", ex);
        }
    }
}
