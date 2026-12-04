using System;
using System.Drawing;
using KeyMouseStats;

/// <summary>Phase 4 三个子视图的统一视口、自适应高度和“永不滚动”几何。</summary>
internal static class RhythmSubviewLayoutTests
{
    private static int _checks;

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _checks++;
    }

    private static void Near(float actual, float expected, float tolerance, string message)
    {
        if (Math.Abs(actual - expected) > tolerance)
            throw new Exception(message + " expected=" + expected + " actual=" + actual);
        _checks++;
    }

    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("RhythmSubviewLayoutTests", Run);
    }

    private static void Run()
    {
        RhythmSubviewLayout hours = RhythmSubviewLayout.ComputeChart(832f, 126f, 590f, 0f, 960f);
        Check(hours.Card.Height >= RhythmSubviewLayout.MinReadableChartHeight, "24h 卡片高度可读");
        Check(hours.ShowStats, "1072×724 24h 保留统计卡");
        Check(hours.Stats.Bottom <= hours.Viewport.Bottom - RhythmSubviewLayout.BottomPad + 0.01f,
            "24h 摘要不越过内容底边");
        Check(hours.MaxScroll == 0f, "24h 永不滚动");

        RhythmSubviewLayout compact = RhythmSubviewLayout.ComputeChart(420f, 126f, 400f, 999f, 960f);
        Check(!compact.ShowStats, "紧凑窗口空间不足时隐藏统计卡");
        Check(compact.Card.Height > 62f, "隐藏统计卡后主图吸收高度");
        Check(compact.Card.Bottom <= compact.Viewport.Bottom - RhythmSubviewLayout.BottomPad + 0.01f,
            "紧凑 24h 主图不越过内容底边");
        Check(compact.MaxScroll == 0f, "紧凑窗口也没有滚动");

        RhythmSubviewLayout wide = RhythmSubviewLayout.ComputeChart(2200f, 126f, 1250f, 0f, 960f);
        Check(wide.Card.Height > 520f, "大窗口 24h 主图突破旧的 520 上限");
        Check(wide.Card.Height <= RhythmSubviewLayout.ChartMaxHeight + 0.01f, "24h 主图有合理上限");
        Check(wide.MaxScroll == 0f, "大窗口 24h 不需要滚动");

        RhythmSubviewLayout matrix = RhythmSubviewLayout.ComputeChart(1600f, 126f, 900f, 0f, 960f);
        Check(matrix.Card.Height > 560f, "矩阵主图突破旧的 560 上限");
        Check(matrix.Viewport.Width == 1600f, "矩阵视口宽度等于内容宽");
        Check(matrix.MaxScroll == 0f, "矩阵永不滚动");

        RhythmSubviewLayout calendar = RhythmSubviewLayout.ComputeCalendar(870f, 126f, 650f, 0f, 53, 13f, 2f);
        Check(calendar.CalendarColumns == 53, "53 周列数");
        Check(calendar.CalendarCell >= 8f, "日历格最小尺寸");
        Check(calendar.CalendarGridX >= 24f, "日历网格不越出内容左边界");
        Check(calendar.CalendarGridX + 53f * (calendar.CalendarCell + calendar.CalendarGap)
            <= 24f + 870f + 0.01f, "53 周网格不越出内容右边界");
        Check(calendar.ShowCalendarSummary, "有空间时显示区间摘要");
        Check(calendar.CalendarSummaryY + calendar.CalendarSummaryHeight
            <= calendar.Viewport.Bottom - RhythmSubviewLayout.BottomPad + 0.01f, "摘要不越过内容底边");
        Check(calendar.MaxScroll == 0f, "日历永不滚动");

        RhythmSubviewLayout calendarLarge = RhythmSubviewLayout.ComputeCalendar(2200f, 126f, 1200f, 0f, 14, 34f, 4f);
        Check(calendarLarge.CalendarCell <= 34.01f, "大窗口日历格有上限");
        Check(calendarLarge.CalendarGridX > 24f, "宽屏日历网格居中");
        Check(calendarLarge.MaxScroll == 0f, "大窗口日历不滚动");

        RhythmSubviewLayout calendarNarrow = RhythmSubviewLayout.ComputeCalendar(443f, 126f, 230f, 0f, 53, 13f, 2f);
        Check(calendarNarrow.CalendarColumns < 53, "窄窗口自动降级周数");
        Check(calendarNarrow.CalendarLimited, "降级后标记为窗口限制");
        Check(calendarNarrow.CalendarGridX + calendarNarrow.CalendarColumns
            * (calendarNarrow.CalendarCell + calendarNarrow.CalendarGap)
            <= 24f + 443f + 0.01f, "降级后网格不横向越界");
        Check(!calendarNarrow.ShowCalendarSummary, "极矮窗口隐藏摘要");
        Check(calendarNarrow.MaxScroll == 0f, "极矮日历不滚动");

        RhythmSubviewLayout tinyChart = RhythmSubviewLayout.ComputeChart(443f, 126f, 230f, 0f, 960f);
        Check(!tinyChart.ShowStats && tinyChart.Card.Height <= 92.01f, "极矮窗口只保留主图");
        Check(tinyChart.MaxScroll == 0f, "极矮主图不滚动");

        Console.WriteLine("RhythmSubviewLayoutTests: " + _checks + " 项断言通过");
    }
}
