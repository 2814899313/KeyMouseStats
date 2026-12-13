using System;
using System.Collections.Generic;
using System.Globalization;

namespace KeyMouseStats
{
    /// <summary>
    /// 全站统一的时间范围。所有页面只允许从这里取窗口，
    /// 不再各自用「今天往前数几天」或「周一到今天」拼日期。
    /// </summary>
    internal enum StatsTimeRange
    {
        Today = 0,
        Rolling7Days = 1,
        Rolling30Days = 2,
        CalendarWeekToDate = 3,
        CalendarMonthToDate = 4,
        AllAvailable = 5,
        /// <summary>专用扩展：按键排行等允许回看 90 天。</summary>
        Rolling90Days = 6,
        /// <summary>专用扩展：时间洞察 · 活跃日历「全年」= 滚动 53 周，不是自然年。</summary>
        Rolling53Weeks = 7,
        /// <summary>专用扩展：时间洞察 · 活跃日历「近3月」= 滚动 13 周。</summary>
        Rolling13Weeks = 8,
        /// <summary>专用扩展：时间洞察 · 活跃日历「近半年」= 滚动 26 周。</summary>
        Rolling26Weeks = 9
    }

    /// <summary>
    /// 半开区间 [StartInclusive, EndExclusive)。一天就是 [D, D+1)，
    /// 这样相邻窗口不会在午夜重复或遗漏。EndExclusive 固定为「今天 + 1 天」时，
    /// 表示窗口包含正在更新的今日。
    /// </summary>
    internal struct StatsDateRange
    {
        public readonly DateTime StartInclusive;
        public readonly DateTime EndExclusive;
        /// <summary>解析时的本地「今天」，让 IncludesToday 在测试固定日期时也可断言。</summary>
        public readonly DateTime ReferenceToday;

        public StatsDateRange(DateTime startInclusive, DateTime endExclusive)
            : this(startInclusive, endExclusive, DateTime.Today)
        {
        }

        public StatsDateRange(DateTime startInclusive, DateTime endExclusive, DateTime referenceToday)
        {
            DateTime start = startInclusive.Date;
            DateTime end = endExclusive.Date;
            if (end < start) end = start;
            StartInclusive = start;
            EndExclusive = end;
            ReferenceToday = referenceToday.Date;
        }

        public DateTime LastInclusive { get { return EndExclusive.AddDays(-1); } }

        public int DayCount { get { return Math.Max(0, (int)(EndExclusive - StartInclusive).TotalDays); } }

        public bool Contains(DateTime day)
        {
            DateTime date = day.Date;
            return date >= StartInclusive && date < EndExclusive;
        }

        public bool IncludesToday
        {
            get { return Contains(ReferenceToday); }
        }

        /// <summary>给副标用的短区间文案：07-01 至 07-07（跨年时带年份）。</summary>
        public string Describe()
        {
            if (DayCount <= 0) return "无可用日期";
            DateTime last = LastInclusive;
            bool crossYear = StartInclusive.Year != last.Year;
            string format = crossYear ? "yyyy-MM-dd" : "MM-dd";
            return StartInclusive.ToString(format, CultureInfo.InvariantCulture)
                + " 至 " + last.ToString(format, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 时间范围唯一解析入口。本地自然日、周一开始、起止均含。
    /// 页面不得再自行计算周一/月初/今天-N。
    /// </summary>
    internal static class StatsTimeRangeResolver
    {
        /// <summary>主分析页统一顺序：今日 / 近7天 / 近30天 / 本周 / 本月 / 全部。</summary>
        internal static readonly StatsTimeRange[] PrimaryOrder =
        {
            StatsTimeRange.Today,
            StatsTimeRange.Rolling7Days,
            StatsTimeRange.Rolling30Days,
            StatsTimeRange.CalendarWeekToDate,
            StatsTimeRange.CalendarMonthToDate,
            StatsTimeRange.AllAvailable
        };

        /// <summary>按键排行允许在主顺序之后追加近 90 天。</summary>
        internal static readonly StatsTimeRange[] KeyOrder =
        {
            StatsTimeRange.Today,
            StatsTimeRange.Rolling7Days,
            StatsTimeRange.Rolling30Days,
            StatsTimeRange.CalendarWeekToDate,
            StatsTimeRange.CalendarMonthToDate,
            StatsTimeRange.AllAvailable,
            StatsTimeRange.Rolling90Days
        };

        internal static StatsDateRange Resolve(StatsTimeRange range, DateTime today)
        {
            return Resolve(range, today, EarliestDetailDate(today));
        }

        internal static StatsDateRange Resolve(StatsTimeRange range, DateTime today, DateTime? earliestAvailable)
        {
            today = today.Date;
            DateTime end = today.AddDays(1);
            DateTime start;
            switch (range)
            {
                case StatsTimeRange.Rolling7Days:
                    start = today.AddDays(-6);
                    break;
                case StatsTimeRange.Rolling30Days:
                    start = today.AddDays(-29);
                    break;
                case StatsTimeRange.Rolling90Days:
                    start = today.AddDays(-89);
                    break;
                case StatsTimeRange.Rolling13Weeks:
                    start = today.AddDays(-(13 * 7 - 1));
                    break;
                case StatsTimeRange.Rolling26Weeks:
                    start = today.AddDays(-(26 * 7 - 1));
                    break;
                case StatsTimeRange.Rolling53Weeks:
                    start = today.AddDays(-(53 * 7 - 1));
                    break;
                case StatsTimeRange.CalendarWeekToDate:
                    start = WeekStart(today);
                    break;
                case StatsTimeRange.CalendarMonthToDate:
                    start = new DateTime(today.Year, today.Month, 1);
                    break;
                case StatsTimeRange.AllAvailable:
                    start = earliestAvailable.HasValue && earliestAvailable.Value.Date <= today
                        ? earliestAvailable.Value.Date
                        : today;
                    break;
                default:
                    start = today;
                    break;
            }
            return new StatsDateRange(start, end, today);
        }

        /// <summary>本地自然周的周一。周日是 DayOfWeek.Sunday(0)，需要先 +6 再取模。</summary>
        internal static DateTime WeekStart(DateTime day)
        {
            day = day.Date;
            int offset = ((int)day.DayOfWeek + 6) % 7;
            return day.AddDays(-offset);
        }

        internal static string Label(StatsTimeRange range)
        {
            switch (range)
            {
                case StatsTimeRange.Rolling7Days: return "近7天";
                case StatsTimeRange.Rolling30Days: return "近30天";
                case StatsTimeRange.CalendarWeekToDate: return "本周";
                case StatsTimeRange.CalendarMonthToDate: return "本月";
                case StatsTimeRange.AllAvailable: return "全部";
                case StatsTimeRange.Rolling90Days: return "近90天";
                case StatsTimeRange.Rolling13Weeks: return "近13周";
                case StatsTimeRange.Rolling26Weeks: return "近26周";
                case StatsTimeRange.Rolling53Weeks: return "近53周";
                default: return "今日";
            }
        }

        /// <summary>窗口内逐日记录，缺失的日期补零，与旧 Analysis.RangeDays 的消费方式一致。</summary>
        internal static List<DayRecord> Days(StatsTimeRange range)
        {
            return Days(range, DateTime.Today);
        }

        internal static List<DayRecord> Days(StatsTimeRange range, DateTime today)
        {
            StatsDateRange bounds = Resolve(range, today);
            return Analysis.RangeDays(bounds.StartInclusive, bounds.EndExclusive);
        }

        /// <summary>当前 Store 里最早的非空逐日明细（不含未来日）。没有明细时返回 null。</summary>
        internal static DateTime? EarliestDetailDate()
        {
            return EarliestDetailDate(DateTime.Today);
        }

        internal static DateTime? EarliestDetailDate(DateTime today)
        {
            today = today.Date;
            DateTime? earliest = null;
            foreach (KeyValuePair<DateTime, DayRecord> pair in Store.History)
            {
                DateTime date = pair.Key.Date;
                if (date > today || !HasCoverageDetail(pair.Value)) continue;
                if (!earliest.HasValue || date < earliest.Value) earliest = date;
            }
            return earliest;
        }

        /// <summary>「有明细」不只等于 IsEmpty:只记录了鼠标键、但 Clicks 尚未累加的日子也算可用明细。</summary>
        private static bool HasCoverageDetail(DayRecord day)
        {
            if (day == null) return false;
            if (!day.IsEmpty) return true;
            return day.Left > 0 || day.Right > 0 || day.Middle > 0 || day.XButtons > 0
                || day.ClickCells.Count > 0 || day.ClickCellsV1.Count > 0
                || day.KeyCounts.Count > 0 || day.Apps.Count > 0
                || (day.Sessions != null && day.Sessions.Count > 0);
        }

        /// <summary>最早月归档的月初。用于诚实标注「更早已折叠成月汇总」。</summary>
        internal static DateTime? EarliestArchiveMonthStart()
        {
            DateTime? earliest = null;
            foreach (MonthArchive archive in Store.Archives.Values)
            {
                if (archive == null) continue;
                DateTime month = new DateTime(archive.Year, archive.Month, 1);
                if (!earliest.HasValue || month < earliest.Value) earliest = month;
            }
            return earliest;
        }

        /// <summary>
        /// 「全部」不是「全生命周期逐日明细」：启用保留期后，超期日会折叠进月归档。
        /// 页面副标必须把这件事说清楚，而不是只写一个「全部」。
        /// </summary>
        internal static string AllAvailableCoverageNote()
        {
            DateTime? detail = EarliestDetailDate();
            DateTime? archive = EarliestArchiveMonthStart();
            if (!detail.HasValue)
                return archive.HasValue ? "全部 = 暂无逐日明细 · 更早仅保留月汇总" : "全部 = 暂无逐日明细";
            string detailText = detail.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " 起";
            if (archive.HasValue && archive.Value < detail.Value)
                return "全部 = 可用逐日明细自 " + detailText + " · 更早仅保留月汇总";
            return "全部 = 可用逐日明细自 " + detailText;
        }

        /// <summary>页面副标统一入口：非「全部」显示真实日期区间，全部额外说明归档边界。</summary>
        internal static string RangeNote(StatsTimeRange range)
        {
            StatsDateRange bounds = Resolve(range, DateTime.Today);
            if (range == StatsTimeRange.AllAvailable)
                return bounds.Describe() + " · " + AllAvailableCoverageNote();
            string note = bounds.Describe();
            if (range == StatsTimeRange.Today) note += " · 进行中";
            return note;
        }
    }
}
