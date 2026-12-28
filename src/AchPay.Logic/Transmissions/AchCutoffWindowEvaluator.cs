using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Transmissions;

namespace AchPay.Logic.Transmissions;

internal sealed record EvaluatedCutoffWindow(
    AchDispatchRunType RunType,
    string CutoffWindowKey,
    DateOnly? MaxEffectiveEntryDateInclusive);

internal static class AchCutoffWindowEvaluator
{
    public static EvaluatedCutoffWindow? Evaluate(
        AchBankingSchedule schedule,
        AchTransmissionOptions options)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(options);

        if (!schedule.IsBankingDay)
        {
            return null;
        }

        DateTimeOffset nowUtc = schedule.AsOfUtc.ToUniversalTime();
        TimeSpan lead = TimeSpan.FromMinutes(Math.Max(0, options.CutoffDispatchLeadMinutes));
        TimeSpan grace = TimeSpan.FromMinutes(Math.Max(0, options.CutoffDispatchGraceMinutes));

        // Prefer matching Same-Day cutoff windows first.
        foreach (SameDayCutoffWindow window in schedule.SameDayWindows)
        {
            DateTimeOffset cutoffUtc = window.CutoffTimeUtc.ToUniversalTime();
            if (nowUtc >= cutoffUtc - lead && nowUtc <= cutoffUtc + grace)
            {
                string key = $"SD:{schedule.CurrentEasternDate:yyyy-MM-dd}:W{window.WindowNumber}";
                return new EvaluatedCutoffWindow(
                    AchDispatchRunType.ScheduledSameDay,
                    key,
                    schedule.CurrentEasternDate);
            }
        }

        DateTimeOffset standardCutoffUtc = ComputeStandardCutoffUtc(schedule);
        if (nowUtc >= standardCutoffUtc - lead && nowUtc <= standardCutoffUtc + grace)
        {
            string key = $"STD:{schedule.CurrentEasternDate:yyyy-MM-dd}";
            return new EvaluatedCutoffWindow(
                AchDispatchRunType.ScheduledStandard,
                key,
                MaxEffectiveEntryDateInclusive: null);
        }

        return null;
    }

    private static DateTimeOffset ComputeStandardCutoffUtc(AchBankingSchedule schedule)
    {
        TimeSpan easternOffset = schedule.AsOfEastern.Offset;
        DateTime local = schedule.CurrentEasternDate.ToDateTime(schedule.StandardCutoffTimeEastern, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, easternOffset).ToUniversalTime();
    }
}
