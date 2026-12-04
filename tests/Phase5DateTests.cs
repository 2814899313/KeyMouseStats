using System;
using KeyMouseStats;

/// <summary>Phase 5 日期边界/闰年/53 周边界的纯逻辑回归。</summary>
internal static class Phase5DateTests
{
    private static int _checks;

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _checks++;
    }

    private static void Main()
    {
        StatsDateRange week = StatsTimeRangeResolver.Resolve(StatsTimeRange.CalendarWeekToDate,
            new DateTime(2026, 1, 1));
        Check(week.StartInclusive == new DateTime(2025, 12, 29), "跨年周从周一开始");
        Check(week.LastInclusive == new DateTime(2026, 1, 1), "跨年周包含今天");
        Check(week.DayCount == 4, "跨年周天数正确");

        StatsDateRange month = StatsTimeRangeResolver.Resolve(StatsTimeRange.CalendarMonthToDate,
            new DateTime(2026, 1, 1));
        Check(month.StartInclusive == new DateTime(2026, 1, 1), "月初边界正确");

        StatsDateRange year53 = StatsTimeRangeResolver.Resolve(StatsTimeRange.Rolling53Weeks,
            new DateTime(2026, 12, 3));
        Check(year53.DayCount == 371, "53 周为 371 天");
        Check(year53.LastInclusive == new DateTime(2026, 12, 3), "53 周末尾为今天");
        Check(year53.StartInclusive == new DateTime(2025, 11, 28), "53 周起点正确");

        StatsDateRange leap = StatsTimeRangeResolver.Resolve(StatsTimeRange.Rolling7Days,
            new DateTime(2024, 3, 1));
        Check(leap.Contains(new DateTime(2024, 2, 29)), "2024-02-29 可包含在滚动窗口");
        StatsDateRange leap2028 = StatsTimeRangeResolver.Resolve(StatsTimeRange.Rolling7Days,
            new DateTime(2028, 3, 1));
        Check(leap2028.Contains(new DateTime(2028, 2, 29)), "2028-02-29 可包含在滚动窗口");
        Check(!DateTime.IsLeapYear(2100), "2100 为非闰年");
        Check(DateTime.IsLeapYear(2024) && DateTime.IsLeapYear(2028), "2024/2028 为闰年");

        DateTime sunday = new DateTime(2026, 12, 6);
        DateTime monday = StatsTimeRangeResolver.WeekStart(sunday);
        Check(monday.DayOfWeek == DayOfWeek.Monday, "周日归属前一自然周");
        Check((sunday - monday).TotalDays == 6, "周日到周一偏移 6 天");

        DateTime last = new DateTime(2024, 2, 29, 23, 59, 59);
        DateTime next = last.AddSeconds(1);
        Check(next == new DateTime(2024, 3, 1), "闰日 23:59:59 后进入 3 月 1 日");
        Check(next.Date != last.Date, "跨午夜日期切换");
        Check(DateTime.DaysInMonth(2024, 2) == 29 && DateTime.DaysInMonth(2100, 2) == 28,
            "闰年/非闰年二月天数");

        // 固定时区的 DST 边界只验证本地墙钟字段不丢失；不修改系统时区。
        try
        {
            TimeZoneInfo pacific = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
            DateTime spring = new DateTime(2026, 3, 8, 12, 0, 0);
            DateTime winter = new DateTime(2026, 1, 1, 12, 0, 0);
            Check(pacific.GetUtcOffset(spring) != pacific.GetUtcOffset(winter),
                "DST 时区春季偏移与冬季不同");
        }
        catch (TimeZoneNotFoundException)
        {
            Console.WriteLine("Phase5DateTests: DST timezone unavailable; wall-clock assertions only");
        }
        catch (InvalidTimeZoneException)
        {
            Console.WriteLine("Phase5DateTests: DST timezone invalid; wall-clock assertions only");
        }

        Console.WriteLine("Phase5DateTests: " + _checks + " 项断言通过");
    }
}
