using System.Globalization;
using Kms.App.Apps;
using Kms.Core.Apps;
using Kms.Core.Model;
using Kms.Core.Time;

namespace Kms.App.Widgets;

internal readonly record struct WeekdayHourCell(
    long Keys, long Clicks, double ActiveMinutes,
    double KeyIntensity, double ClickIntensity, double ActiveIntensity,
    bool Available, bool Future)
{
    public double Intensity(int metric) => metric switch
    {
        1 => ClickIntensity,
        2 => ActiveIntensity,
        _ => KeyIntensity
    };
}

/// <summary>周一至周日 × 00…23。所有数值和三通道全局强度均在页面模型构造期冻结。</summary>
internal sealed class WeekdayHourProjection
{
    public WeekdayHourCell[,] Matrix { get; } = new WeekdayHourCell[7, 24];
    public long MaximumKeys { get; private set; }
    public long MaximumClicks { get; private set; }
    public double MaximumActiveMinutes { get; private set; }
    public int HighlightedWeekday { get; private set; } = -1;
    public bool HasDateData { get; private set; }

    public static int WeekdayIndex(DateTime date) => ((int)date.DayOfWeek + 6) % 7;

    public static WeekdayHourProjection Build(StatsData data, TimeScopeRange scope, AppPageContext appContext)
    {
        WeekdayHourProjection result = new()
        {
            HighlightedWeekday = scope.Days == 1 ? WeekdayIndex(scope.Start) : -1,
            HasDateData = appContext.IsAll
        };
        long[,] keys = new long[7, 24];
        long[,] clicks = new long[7, 24];
        double[,] minutes = new double[7, 24];
        bool[] available = new bool[7];
        if (appContext.IsAll)
        {
            foreach (DateTime date in scope.DaySequence())
            {
                int row = WeekdayIndex(date);
                available[row] = true;
                if (!data.History.TryGetValue(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), out DayRecord? day))
                {
                    continue;
                }

                for (int hour = 0; hour < 24; hour++)
                {
                    Add(row, hour, day.HourKeys[hour], day.HourClicks[hour], day.ActiveHours[hour]);
                }
            }
        }
        else if (appContext.Profile is { } profile)
        {
            foreach (AppDatedHourlyBucket bucket in profile.DatedHours)
            {
                if (scope.Contains(bucket.Date) && bucket.Hour is >= 0 and < 24)
                {
                    int row = WeekdayIndex(bucket.Date);
                    available[row] = true;
                    result.HasDateData = true;
                    Add(row, bucket.Hour, bucket.Keys, bucket.Clicks, bucket.ActiveSeconds);
                }
            }

            // 兼容仅有 Hours 的旧调用者：只有明确的单日快照才可无歧义地落到星期行。
            if (!result.HasDateData && scope.Days == 1 && profile.Start.Date == scope.Start.Date
                && profile.End.Date == scope.End.Date && profile.Capabilities.IsExact(AppDataCapability.Hourly))
            {
                int row = WeekdayIndex(scope.Start);
                available[row] = true;
                result.HasDateData = true;
                for (int hour = 0; hour < Math.Min(24, profile.Hours.Count); hour++)
                {
                    AppHourlyBucket bucket = profile.Hours[hour];
                    Add(row, hour, bucket.Keys, bucket.Clicks, bucket.ActiveSeconds);
                }
            }
        }

        bool currentDay = scope.Days == 1 && scope.End.Date == DateTime.Today;
        for (int row = 0; row < 7; row++)
        {
            for (int hour = 0; hour < 24; hour++)
            {
                bool future = currentDay && row == result.HighlightedWeekday && hour > DateTime.Now.Hour;
                if (future)
                {
                    continue;
                }

                result.MaximumKeys = Math.Max(result.MaximumKeys, keys[row, hour]);
                result.MaximumClicks = Math.Max(result.MaximumClicks, clicks[row, hour]);
                result.MaximumActiveMinutes = Math.Max(result.MaximumActiveMinutes, minutes[row, hour]);
            }
        }

        for (int row = 0; row < 7; row++)
        {
            for (int hour = 0; hour < 24; hour++)
            {
                bool future = currentDay && row == result.HighlightedWeekday && hour > DateTime.Now.Hour;
                result.Matrix[row, hour] = new WeekdayHourCell(keys[row, hour], clicks[row, hour], minutes[row, hour],
                    !future && result.MaximumKeys > 0 ? keys[row, hour] / (double)result.MaximumKeys : 0,
                    !future && result.MaximumClicks > 0 ? clicks[row, hour] / (double)result.MaximumClicks : 0,
                    !future && result.MaximumActiveMinutes > 0 ? minutes[row, hour] / result.MaximumActiveMinutes : 0,
                    available[row], future);
            }
        }

        return result;

        void Add(int row, int hour, long keyCount, long clickCount, double seconds)
        {
            keys[row, hour] += Math.Max(0, keyCount);
            clicks[row, hour] += Math.Max(0, clickCount);
            minutes[row, hour] += double.IsFinite(seconds) ? Math.Max(0, seconds) / 60 : 0;
        }
    }
}
