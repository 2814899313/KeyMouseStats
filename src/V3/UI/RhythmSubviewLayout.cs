using System;
using System.Drawing;

namespace KeyMouseStats
{
    /// <summary>
    /// 24h / 矩阵 / 日历共用的内容视口与自适应几何。
    /// 不持有 Graphics；绘制与命中共用同一份结果。所有子视图都不滚动。
    /// </summary>
    internal sealed class RhythmSubviewLayout
    {
        internal const float PageX = 24f;
        internal const float BottomPad = 12f;
        internal const float MinReadableChartHeight = 150f;
        internal const float StatsBaseHeight = 62f;
        internal const float StatsMaxHeight = 140f;
        internal const float CardStatsGap = 14f;
        internal const float ChartMaxHeight = 960f;
        internal static int BuildCount;
        // 仅测试用：关闭后每次取几何都重算，用于同一构建内复现 Phase 4 的重复布局开销。
        internal static bool CacheEnabled = true;

        internal RectangleF Viewport;
        internal RectangleF Card;
        internal RectangleF Stats;
        /// <summary>相对 viewportTop 的内容高度。无滚动时恒等于视口高度。</summary>
        internal float ContentHeight;
        /// <summary>永远为 0：只读属性供回归断言验证“没有滚动范围”。</summary>
        internal float MaxScroll { get { return 0f; } }

        internal bool ShowStats;
        internal float ChartHeight;
        internal float StatsHeight;

        internal int CalendarColumns;
        internal int CalendarWeeks;
        internal int CalendarDesiredColumns;
        internal bool CalendarLimited;
        internal float CalendarCell;
        internal float CalendarGap;
        internal float CalendarGridX;
        internal float CalendarGridY;
        internal float CalendarSummaryY;
        internal float CalendarSummaryHeight;
        internal bool ShowCalendarSummary;
        internal float CalendarHeaderHeight;
        internal float CalendarFooterHeight;
        internal bool CalendarCompact;

        internal static RhythmSubviewLayout ComputeChart(float cw, float viewportTop, float viewportBottom,
            float scroll, float maxChartHeight)
        {
            BuildCount++;
            RhythmSubviewLayout layout = new RhythmSubviewLayout();
            if (cw < 1f) cw = 1f;
            if (viewportBottom < viewportTop) viewportBottom = viewportTop;
            layout.Viewport = new RectangleF(PageX, viewportTop, cw, Math.Max(0f, viewportBottom - viewportTop));

            int columns = cw >= 760f ? 4 : cw >= 420f ? 2 : 1;
            int rows = (4 + columns - 1) / columns;
            float statsBase = rows * StatsBaseHeight + (rows - 1) * 12f;
            float available = Math.Max(0f, layout.Viewport.Height - BottomPad);
            float chartRoom = available - CardStatsGap - statsBase;

            if (chartRoom >= MinReadableChartHeight)
            {
                layout.ShowStats = true;
                float chartHeight = Math.Min(chartRoom, Math.Min(ChartMaxHeight, Math.Max(1f, maxChartHeight)));
                float leftover = chartRoom - chartHeight;
                float statsHeight = statsBase;
                if (leftover > 0f) statsHeight += Math.Min(leftover, StatsMaxHeight - statsBase);
                layout.ChartHeight = chartHeight;
                layout.StatsHeight = statsHeight;
                layout.Card = new RectangleF(PageX, viewportTop, cw, chartHeight);
                layout.Stats = new RectangleF(PageX, layout.Card.Bottom + CardStatsGap, cw, statsHeight);
            }
            else
            {
                layout.ShowStats = false;
                layout.ChartHeight = available;
                layout.StatsHeight = 0f;
                layout.Card = new RectangleF(PageX, viewportTop, cw, available);
                layout.Stats = RectangleF.Empty;
            }

            layout.ContentHeight = layout.Viewport.Height;
            return layout;
        }

        internal static RhythmSubviewLayout ComputeCalendar(float cw, float viewportTop, float viewportBottom,
            float scroll, int columns, float maxCell, float gap)
        {
            BuildCount++;
            RhythmSubviewLayout layout = new RhythmSubviewLayout();
            if (cw < 1f) cw = 1f;
            if (viewportBottom < viewportTop) viewportBottom = viewportTop;
            layout.Viewport = new RectangleF(PageX, viewportTop, cw, Math.Max(0f, viewportBottom - viewportTop));
            layout.CalendarDesiredColumns = columns;

            if (columns < 1) columns = 1;
            if (gap < 0f) gap = 0f;
            // 53 周在窄窗口不能横向越界：按可用宽度自动降到 26 / 13 周。
            while (columns > 14 && (cw - 110f) / columns - gap < 7.8f)
                columns = columns > 27 ? 26 : 13;
            layout.CalendarLimited = columns < layout.CalendarDesiredColumns;
            layout.CalendarColumns = columns;
            layout.CalendarWeeks = Math.Max(1, (int)Math.Ceiling(columns / 7.0));
            layout.CalendarGap = gap;

            float available = Math.Max(0f, layout.Viewport.Height - BottomPad);
            // 格子尺寸由宽度决定；先算网格自然高度，剩余高度全部交给摘要，
            // 避免 2K 上出现“卡片撑到页底、网格只占顶部”的大块空壳。
            float widthCell = (cw - (available >= 130f ? 110f : 72f)) / columns - gap;
            float naturalCell = Math.Min(maxCell, widthCell);
            if (naturalCell < 4f) naturalCell = 4f;
            layout.CalendarCompact = available < 180f;
            if (available >= 300f)
            {
                layout.CalendarHeaderHeight = 70f;
                layout.CalendarFooterHeight = 72f;
            }
            else if (available >= 130f)
            {
                layout.CalendarHeaderHeight = 70f;
                layout.CalendarFooterHeight = 28f;
            }
            else
            {
                layout.CalendarHeaderHeight = 20f;
                layout.CalendarFooterHeight = 2f;
            }
            float naturalGrid = 7f * (naturalCell + gap) - gap;
            float naturalCard = layout.CalendarHeaderHeight + naturalGrid + layout.CalendarFooterHeight;
            float summaryRoom = available - naturalCard - CardStatsGap;
            layout.ShowCalendarSummary = summaryRoom >= 140f;
            if (layout.ShowCalendarSummary)
            {
                layout.CalendarSummaryHeight = summaryRoom;
                layout.Card = new RectangleF(PageX, viewportTop, cw, naturalCard);
                layout.CalendarSummaryY = layout.Card.Bottom + CardStatsGap;
            }
            else
            {
                layout.CalendarSummaryHeight = 0f;
                layout.Card = new RectangleF(PageX, viewportTop, cw, available);
                layout.CalendarSummaryY = layout.Card.Bottom;
            }

            float cardH = layout.Card.Height;
            layout.CalendarCompact = cardH < 180f;
            float gridRoom = Math.Max(0f, cardH - layout.CalendarHeaderHeight - layout.CalendarFooterHeight);
            float heightCell = gridRoom / 7f - gap;
            float cell = Math.Min(maxCell, Math.Min(widthCell, heightCell));
            if (cell < 4f) cell = 4f;
            float gridW = columns * (cell + gap) - gap;
            layout.CalendarCell = cell;
            layout.CalendarGridX = PageX + Math.Max(layout.CalendarCompact ? 26f : 42f, (cw - gridW) / 2f);
            if (layout.CalendarGridX + gridW > PageX + cw)
                layout.CalendarGridX = PageX + Math.Max(0f, cw - gridW);
            layout.CalendarGridY = viewportTop + layout.CalendarHeaderHeight;

            layout.ContentHeight = layout.Viewport.Height;
            return layout;
        }

        internal static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
