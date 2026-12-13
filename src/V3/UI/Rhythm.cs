// ============================================================================
//  KeyMouseStats v3 · Rhythm.cs
//
//  「时间洞察」一级页:合并原「时段分布」与「使用洞察」。
//    0 24h 分布   —— 24 小时柱(击键 / 点击 / 活跃时长) + 6 档统一范围
//    1 作息矩阵   —— 按星期平均(多指标 · 6 档范围) / 按具体日期(近 7 天逐日对比 · 下钻)
//    2 单日时间轴 —— 活跃/空闲轨道或连续段强度柱 · 自适应明细 · 段长分档 · 最长空档 · FlowBoard
//    3 活跃日历   —— 滚动 13 / 26 / 53 周热力日历 + 区间摘要 + 月度柱
//
//  TabId.Hours(2) 承载本页;TabId.Insights(5) 只作历史别名,进入时一律归一到 Hours。
//  本页所有胶囊使用独立的 1000..1099 id 空间,不再与其他页共用 30..35 / 80..82 / 200..231。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace KeyMouseStats
{
    internal sealed partial class Dashboard
    {
        // ---------------------------------------------------------------- 子视图与 id 空间

        internal const int RhythmViewHours = 0;
        internal const int RhythmViewMatrix = 1;
        internal const int RhythmViewTimeline = 2;
        internal const int RhythmViewCalendar = 3;
        internal const int RhythmViewCount = 4;

        internal const int RhythmChipFirst = 1000;
        /// <summary>顶部视图胶囊 1000..1003。</summary>
        internal const int RhythmViewChipBase = 1000;
        /// <summary>指标胶囊 1010..1012:击键 / 点击 / 活跃时长。</summary>
        internal const int RhythmMetricChipBase = 1010;
        /// <summary>统一时间范围胶囊 1020..1025(PrimaryOrder)。</summary>
        internal const int RhythmRangeChipBase = 1020;
        /// <summary>作息矩阵二级切换 1030 按星期平均 / 1031 按具体日期。</summary>
        internal const int RhythmMatrixModeChipBase = 1030;
        /// <summary>单日时间轴轨道模式 1040..1043:区间 / 击键强度 / 点击强度 / 段长。</summary>
        internal const int RhythmTrackModeChipBase = 1040;
        /// <summary>单日步进 1050 前一天 / 1051 回今天 / 1052 后一天。</summary>
        internal const int RhythmDayChipBase = 1050;
        /// <summary>活跃日历指标 1070 活跃时长 / 1071 击键次数。</summary>
        internal const int RhythmCalendarMetricChipBase = 1070;
        /// <summary>活跃日历跨度 1080..1082:近3月 / 近半年 / 全年。</summary>
        internal const int RhythmCalendarSpanChipBase = 1080;
        /// <summary>全天轨道的复合键盘焦点；不按分钟/短区间拆成数百个 Tab 停靠点。</summary>
        internal const int RhythmTimelineChipId = 1091;
        /// <summary>选中区间后，在心流卡中显式聚焦。</summary>
        internal const int RhythmFlowFocusChipId = 1092;
        internal const int RhythmChipLast = 1099;

        private static readonly string[] RhythmViewNames = { "24h 分布", "作息矩阵", "单日时间轴", "活跃日历" };
        private static readonly int[] RhythmViewIds = { 1000, 1001, 1002, 1003 };
        private static readonly string[] RhythmMetricNames = { "击键", "点击", "活跃时长" };
        private static readonly int[] RhythmMetricIds = { 1010, 1011, 1012 };
        private static readonly string[] RhythmMatrixModeNames = { "按星期平均", "按具体日期" };
        private static readonly int[] RhythmMatrixModeIds = { 1030, 1031 };
        private static readonly string[] RhythmTrackModeNames = { "区间", "击键强度", "点击强度", "段长" };
        private static readonly int[] RhythmTrackModeIds = { 1040, 1041, 1042, 1043 };
        private static readonly string[] RhythmCalendarMetricNames = { "活跃时长", "击键次数" };
        private static readonly int[] RhythmCalendarMetricIds = { 1070, 1071 };
        private static readonly string[] RhythmCalendarSpanNames = { "近3月·13周", "近半年·26周", "全年·53周" };
        private static readonly string[] RhythmCalendarSpanCompactNames = { "13周", "26周", "53周" };

        /// <summary>活跃日历三档跨度,统一由 StatsTimeRangeResolver 解析起止。</summary>
        internal static readonly StatsTimeRange[] CalendarSpans =
        {
            StatsTimeRange.Rolling13Weeks,
            StatsTimeRange.Rolling26Weeks,
            StatsTimeRange.Rolling53Weeks
        };

        private const float RhythmViewTrayWidth = 316f;

        /// <summary>作息矩阵:0 按星期平均 / 1 按具体日期(近 7 天)。</summary>
        private int _matrixMode;
        /// <summary>单日时间轴轨道:0 活跃/空闲区间 / 1 击键强度 / 2 点击强度 / 3 段长。</summary>
        private int _trackMode;

        // ---- 单日时间轴与活跃日历的状态(原「使用洞察」) ----
        private int _calendarMetric;
        private int _calendarSpan = -1;   // 0 近3个月 1 近半年 2 全年,-1 按数据量自动
        private DateTime _insightDay = DateTime.Today;
        private bool _insightCalendarGeometryValid;
        private DateTime _insightCalendarMonday, _insightCalendarFirst, _insightCalendarLast;
        private float _insightCalendarX, _insightCalendarY, _insightCalendarCell, _insightCalendarGap;
        private int _insightCalendarColumns;
        /// <summary>单日时间轴能回看的最早一天,与「本地记录 365 天」一致。</summary>
        internal const int InsightHistoryDays = 364;
        /// <summary>时间洞察 · 心流视口复位。</summary>
        internal const int RhythmFlowResetChipId = 1090;
        /// <summary>24h / 矩阵 / 日历的复合键盘焦点；不为每个小时或日期拆 Tab 点。</summary>
        internal const int RhythmSubviewChipId = 1093;
        /// <summary>工具栏与内容视口的统一几何；绘制/命中共用同一份结果，页面不滚动。</summary>
        private RhythmToolbarLayout _rhythmToolbar;
        private RhythmTimelineLayout _insightLayout;
        private RhythmSubviewLayout _hoursLayout, _matrixLayout, _calendarLayout, _subviewLayout;
        private float _hoursLayoutCw = -1f, _hoursLayoutTop = -1f, _hoursLayoutBottom = -1f;
        private float _hoursLayoutToolbar = -1f;
        private float _matrixLayoutCw = -1f, _matrixLayoutTop = -1f, _matrixLayoutBottom = -1f;
        private float _matrixLayoutToolbar = -1f;
        private bool _legacySubviewForTests;
        private long[] _hoursCache;
        private int _hoursObservedDays;
        private long _hoursCacheRevision = -1;
        private int _hoursCacheMetric = -1, _hoursCacheRange = -1;
        private HourProfile.Result _matrixProfileCache;
        private long _matrixCacheRevision = -1;
        private int _matrixCacheMetric = -1, _matrixCacheRange = -1;
        internal int HoursCacheBuilds, MatrixCacheBuilds, CalendarCacheBuilds;
        private DayRecord[] _calendarDayCache;
        private bool[] _calendarKnownCache;
        private double[] _calendarValueCache;
        private long _calendarCacheRevision = -1;
        private int _calendarCacheSpan = -1, _calendarCacheMetric = -1;
        private DateTime _calendarCacheFirst, _calendarCacheLast;
        private float _rhythmToolbarHeight = 32f;
        private int _rhythmToolbarHeightView = -1;
        private int _rhythmLayoutMode = -1;

        // Phase 2：四态语义、选择、心流反标与键盘复合焦点。
        private RhythmDaySemantics _rhythmSemantics;
        private readonly RhythmSelection _rhythmSelection = new RhythmSelection();
        private readonly RhythmSelection _rhythmHover = new RhythmSelection();
        private RectangleF _rhythmTrackRect;
        private readonly List<RectangleF> _rhythmSessionRowRects = new List<RectangleF>();
        private readonly List<long> _rhythmSessionRowAnchors = new List<long>();
        private readonly List<RectangleF> _rhythmGapRowRects = new List<RectangleF>();
        private readonly List<long> _rhythmGapRowAnchors = new List<long>();
        private readonly List<RectangleF> _rhythmIntervalHitRects = new List<RectangleF>();
        private readonly List<RhythmInterval> _rhythmIntervalHits = new List<RhythmInterval>();
        private int _rhythmKeyboardIndex;
        private RhythmInterval _flowCursorInterval;
        private DateTime _insightNowOverride = DateTime.MinValue;
        private double _lastNowLineSecond = -1.0;
        private double _lastFlowNowSecond = -1.0;
        private System.Windows.Forms.ToolTip _insightToolTip;
        private string _insightToolTipText = "";
        private const float RhythmToolbarTop = 78f;
        private const float RhythmToolbarRowHeight = 32f;
        private const float RhythmToolbarRowGap = 6f;
        private const float RhythmToolbarGap = 10f;
        private const float RhythmToolbarContentGap = 16f;

        /// <summary>当前是否停在「时间洞察 · 单日时间轴」:时光机拖拽、导出与 FlowBoard 都只在这里生效。</summary>
        private bool IsTimelineView
        {
            get { return !_medalHall && _tab == TabId.Hours && _hourView == RhythmViewTimeline; }
        }

        /// <summary>历史别名归一:Insights(5) 不再是独立页面。</summary>
        private static TabId NormalizeTab(TabId tab)
        {
            return tab == TabId.Insights ? TabId.Hours : tab;
        }

        private void SetRhythmView(int view)
        {
            _hourView = Math.Max(0, Math.Min(RhythmViewCount - 1, view));
            _hover = -1;
            _hoverDetail = "";
            _chipFocus = -1;
            ClearRhythmSelectionState();
            if (_hourView == RhythmViewTimeline) PrepareFlowData(true);
        }

        private void ApplyRhythmChip(int id)
        {
            if (id >= RhythmViewChipBase && id < RhythmViewChipBase + RhythmViewCount)
            {
                _tab = TabId.Hours;
                SetRhythmView(id - RhythmViewChipBase);
                return;
            }
            if (id >= RhythmMetricChipBase && id <= RhythmMetricChipBase + 2) { _hourMetric = id - RhythmMetricChipBase; _hover = -1; return; }
            if (id >= RhythmRangeChipBase && id < RhythmRangeChipBase + StatsTimeRangeResolver.PrimaryOrder.Length)
            {
                _hourRange = id - RhythmRangeChipBase; _hover = -1; return;
            }
            if (id >= RhythmMatrixModeChipBase && id <= RhythmMatrixModeChipBase + 1) { _matrixMode = id - RhythmMatrixModeChipBase; _hover = -1; return; }
            if (id >= RhythmTrackModeChipBase && id <= RhythmTrackModeChipBase + 3) { _trackMode = id - RhythmTrackModeChipBase; _hover = -1; _hoverDetail = ""; return; }
            if (id == RhythmTimelineChipId)
            {
                if (!_rhythmSelection.HasValue) MoveRhythmSelection(1);
                else Invalidate();
                return;
            }
            if (id == RhythmFlowFocusChipId) { FocusRhythmSelectionInFlow(); return; }
            if (id == RhythmSubviewChipId)
            {
                if (_hourView == RhythmViewCalendar && _calendarLayout != null && _hover >= 0)
                {
                    StatsDateRange span = StatsTimeRangeResolver.Resolve(CalendarSpans[_calendarSpan], DateTime.Today);
                    int weeks = Math.Max(1, _calendarLayout.CalendarWeeks);
                    DateTime first = span.LastInclusive.AddDays(-(weeks * 7 - 1));
                    DateTime date = first.AddDays(_hover);
                    if (date >= first && date <= span.LastInclusive) DrillToDay(date);
                }
                else
                {
                    if (_hover < 0) _hover = 0;
                    Invalidate();
                }
                return;
            }
            if (id == RhythmDayChipBase) { StepInsightDay(-1); return; }
            if (id == RhythmDayChipBase + 1) { StepInsightDay(0); return; }
            if (id == RhythmDayChipBase + 2) { StepInsightDay(1); return; }
            if (id == RhythmFlowResetChipId)
            {
                if (_timelineDrag.ResetView())
                {
                    _flowViewCustom = false;
                    _flowCursorInterval = null;
                    Invalidate();
                }
                return;
            }
            if (id >= RhythmCalendarMetricChipBase && id <= RhythmCalendarMetricChipBase + 1) { _calendarMetric = id - RhythmCalendarMetricChipBase; return; }
            if (id >= RhythmCalendarSpanChipBase && id < RhythmCalendarSpanChipBase + CalendarSpans.Length) { _calendarSpan = id - RhythmCalendarSpanChipBase; return; }
        }

        /// <summary>这一天是否可翻。抽出来给按钮判禁用:边界处灰化且不登记命中区。</summary>
        internal bool CanStepInsight(int delta)
        {
            DateTime next = _insightDay.AddDays(delta);
            return next >= DateTime.Today.AddDays(-InsightHistoryDays) && next <= DateTime.Today;
        }

        /// <summary>单日步进:-1 前一天 / 0 回今天 / +1 后一天。越界时夹在 [今天-364, 今天]。</summary>
        private void StepInsightDay(int delta)
        {
            if (delta == 0) _insightDay = DateTime.Today;
            else if (CanStepInsight(delta)) _insightDay = _insightDay.AddDays(delta);
            DateTime earliest = DateTime.Today.AddDays(-InsightHistoryDays);
            if (_insightDay < earliest) _insightDay = earliest;
            if (_insightDay > DateTime.Today) _insightDay = DateTime.Today;
            _hover = -1;
            _hoverDetail = "";
            ClearRhythmSelectionState();
            PrepareFlowData(true);
        }

        /// <summary>日历格 / 逐日矩阵行 → 下钻到这一天的单日时间轴。</summary>
        private void DrillToDay(DateTime day)
        {
            _insightDay = day.Date > DateTime.Today ? DateTime.Today : day.Date;
            _hourView = RhythmViewTimeline;
            _hover = -1;
            _hoverDetail = "";
            _chipFocus = -1;
            _timelineDrag.CursorSec = -1;
            _flowCursorInterval = null;
            _flowViewCustom = false;
            ClearRhythmSelectionState();
            PrepareFlowData(true);
        }

        private bool HandleInsightClick(PointF point)
        {
            DateTime date;
            RectangleF rect;
            if (!InsightDateAt(point, out date, out rect)) return false;
            DrillToDay(date);
            return true;
        }

        /// <summary>可下钻日期的命中:日历按已发布的网格几何,逐日矩阵按与绘制同源的行几何。</summary>
        private bool InsightDateAt(PointF point, out DateTime date, out RectangleF rect)
        {
            date = DateTime.MinValue;
            rect = RectangleF.Empty;
            if (_medalHall || _tab != TabId.Hours) return false;
            if (_hourView == RhythmViewCalendar && _insightCalendarGeometryValid)
            {
                float pitch = _insightCalendarCell + _insightCalendarGap;
                if (pitch <= 0 || point.X < _insightCalendarX || point.Y < _insightCalendarY) return false;
                int column = (int)((point.X - _insightCalendarX) / pitch);
                int row = (int)((point.Y - _insightCalendarY) / pitch);
                if (column < 0 || column >= _insightCalendarColumns || row < 0 || row >= 7
                    || point.X >= _insightCalendarX + column * pitch + _insightCalendarCell
                    || point.Y >= _insightCalendarY + row * pitch + _insightCalendarCell) return false;
                date = _insightCalendarMonday.AddDays(column * 7 + row);
                if (date < _insightCalendarFirst || date > _insightCalendarLast) return false;
                rect = new RectangleF(_insightCalendarX + column * pitch,
                    _insightCalendarY + row * pitch, _insightCalendarCell, _insightCalendarCell);
                return true;
            }
            if (_hourView == RhythmViewMatrix && _matrixMode == 1)
            {
                RectangleF card = HourChartRect();
                float left, right, top, bottom;
                MatrixGrid(card, true, out left, out right, out top, out bottom);
                float pitch = (bottom - top) / 7f;
                if (pitch <= 0 || point.X < card.X + 12 || point.X >= card.Right - 12 || point.Y < top || point.Y >= bottom) return false;
                int row = Math.Min(6, (int)((point.Y - top) / pitch));
                date = StatsTimeRangeResolver.Resolve(StatsTimeRange.Rolling7Days, DateTime.Today).StartInclusive.AddDays(row);
                rect = new RectangleF(card.X + 12, top + row * pitch, card.Width - 24, pitch);
                return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- 页面入口与控制栏

        /// <summary>仅 Phase 4 前后对比 harness 使用：复现 Phase 3 的固定高度子视图。</summary>
        internal void SetLegacySubviewForTests(bool enabled)
        {
            _legacySubviewForTests = enabled;
            _hoursLayout = null;
            _matrixLayout = null;
            _calendarLayout = null;
            _subviewLayout = null;
        }

        private void PaintRhythm(Graphics g)
        {
            if (_hourView < 0 || _hourView >= RhythmViewCount) _hourView = RhythmViewHours;
            _insightCalendarGeometryValid = false;
            PaintRhythmBar(g);
            if (_legacySubviewForTests && _hourView != RhythmViewTimeline)
            {
                _subviewLayout = null;
                if (_hourView == RhythmViewHours)
                {
                    _hoursLayout = LegacyChartLayout(520f);
                    PaintRhythmHours(g);
                }
                else if (_hourView == RhythmViewMatrix)
                {
                    _matrixLayout = LegacyChartLayout(560f);
                    PaintRhythmMatrix(g);
                }
                else
                {
                    _calendarLayout = LegacyCalendarLayout();
                    PaintRhythmCalendar(g);
                }
                return;
            }
            if (_hourView == RhythmViewTimeline)
            {
                _subviewLayout = null;
                PaintRhythmTimeline(g);
                return;
            }

            if (_hourView == RhythmViewHours)
                EnsureHoursLayout();
            else if (_hourView == RhythmViewMatrix)
                EnsureMatrixLayout();
            else
                _calendarLayout = PrepareCalendarLayout();
            _subviewLayout = _hourView == RhythmViewHours ? _hoursLayout
                : _hourView == RhythmViewMatrix ? _matrixLayout : _calendarLayout;
            if (_subviewLayout == null) return;

            GraphicsState state = g.Save();
            try
            {
                g.SetClip(_subviewLayout.Viewport, CombineMode.Intersect);
                if (_hourView == RhythmViewHours) PaintRhythmHours(g);
                else if (_hourView == RhythmViewMatrix) PaintRhythmMatrix(g);
                else PaintRhythmCalendar(g);
            }
            finally
            {
                g.Restore(state);
            }
        }

        private RhythmSubviewLayout LegacyChartLayout(float maxChart)
        {
            RhythmSubviewLayout layout = new RhythmSubviewLayout();
            float top = RhythmContentTop;
            float height = PageBottom - top - 90f;
            if (height < 220f) height = 220f;
            if (height > maxChart) height = maxChart;
            layout.Viewport = new RectangleF(RhythmSubviewLayout.PageX, top, Cw, Math.Max(0f, PageBottom - top));
            layout.Card = new RectangleF(RhythmSubviewLayout.PageX, top, Cw, height);
            layout.Stats = new RectangleF(RhythmSubviewLayout.PageX, layout.Card.Bottom + 14f, Cw, 62f);
            layout.ContentHeight = layout.Viewport.Height;
            return layout;
        }

        private RhythmSubviewLayout LegacyCalendarLayout()
        {
            StatsDateRange span = StatsTimeRangeResolver.Resolve(CalendarSpans[_calendarSpan], DateTime.Today);
            DateTime monday = StatsTimeRangeResolver.WeekStart(span.StartInclusive);
            int columns = Math.Max(1, (int)Math.Ceiling(((span.LastInclusive - monday).TotalDays + 1) / 7.0));
            float maxCell = (_calendarSpan == 0 ? 34f : _calendarSpan == 1 ? 24f : 13f) + Math.Max(0f, ElasticH * 0.5f);
            float gap = _calendarSpan == 2 ? 2f : 4f;
            float cardTop = 125f + RhythmToolbarOffset;
            float heightLimit = ((PageBottom - cardTop) - 85f - 80f) / 7f - gap;
            float cell = Math.Min(Math.Min(maxCell, heightLimit), (Cw - 110) / (float)columns - gap);
            if (cell < 8f) cell = 8f;
            float gridW = columns * (cell + gap) - gap;
            float baseCardH = _calendarSpan == 2 ? 340f : _calendarSpan == 1 ? 380f : 430f;
            float cardH = Math.Max(baseCardH, 85f + (7f * (cell + gap) - gap) + 80f);
            RhythmSubviewLayout layout = new RhythmSubviewLayout();
            layout.Viewport = new RectangleF(RhythmSubviewLayout.PageX, RhythmContentTop, Cw,
                Math.Max(0f, PageBottom - RhythmContentTop));
            layout.Card = new RectangleF(RhythmSubviewLayout.PageX, cardTop, Cw, cardH);
            layout.CalendarColumns = columns;
            layout.CalendarCell = cell;
            layout.CalendarGap = gap;
            layout.CalendarGridX = Cx + Math.Max(42f, (Cw - gridW) / 2f);
            layout.CalendarGridY = 210f + RhythmToolbarOffset;
            layout.CalendarSummaryY = cardTop + cardH + 14f;
            layout.ContentHeight = layout.Viewport.Height;
            return layout;
        }

        private RhythmSubviewLayout PrepareCalendarLayout()
        {
            if (_calendarSpan < 0)
            {
                int knownInYear = 0;
                StatsDateRange year = StatsTimeRangeResolver.Resolve(StatsTimeRange.Rolling53Weeks, DateTime.Today);
                for (DateTime d = year.StartInclusive; d < year.EndExclusive; d = d.AddDays(1))
                    if (CalendarKnown(Analysis.GetDay(d))) knownInYear++;
                _calendarSpan = knownInYear < 90 ? 0 : knownInYear < 180 ? 1 : 2;
            }
            _calendarSpan = Math.Max(0, Math.Min(CalendarSpans.Length - 1, _calendarSpan));
            DateTime first, last;
            int weeks, columns;
            bool limited;
            ResolveCalendarWindow(out first, out last, out weeks, out columns, out limited);
            float maxCell = (_calendarSpan == 0 ? 34f : _calendarSpan == 1 ? 24f : 13f) + Math.Max(0f, ElasticH * 0.5f);
            float gap = _calendarSpan == 2 ? 2f : 4f;
            RhythmSubviewLayout layout = RhythmSubviewLayout.ComputeCalendar(Cw, RhythmContentTop, PageBottom,
                0f, columns, maxCell, gap);
            layout.CalendarWeeks = weeks;
            layout.CalendarLimited = limited;
            return layout;
        }

        /// <summary>
        /// 日历实际显示的窗口。宽度不足以排下 53 周时自动降级到 26 / 13 周，
        /// 只影响“看得见多少天”，不改变统计窗口与导出数据。
        /// </summary>
        private void ResolveCalendarWindow(out DateTime first, out DateTime last, out int weeks,
            out int columns, out bool limited)
        {
            StatsDateRange span = StatsTimeRangeResolver.Resolve(CalendarSpans[_calendarSpan], DateTime.Today);
            last = span.LastInclusive;
            int desired = Math.Max(1, span.DayCount / 7);
            weeks = desired;
            float gap = _calendarSpan == 2 ? 2f : 4f;
            first = span.StartInclusive;
            columns = CalendarGridColumns(first, last);
            while (weeks > 13)
            {
                float widthCell = (Cw - 110f) / columns - gap;
                if (widthCell >= 7.8f) break;
                weeks = weeks >= 53 ? 26 : 13;
                first = last.AddDays(-(weeks * 7 - 1));
                columns = CalendarGridColumns(first, last);
            }
            limited = weeks < desired;
        }

        private static int CalendarGridColumns(DateTime first, DateTime last)
        {
            DateTime monday = StatsTimeRangeResolver.WeekStart(first);
            return Math.Max(1, (int)Math.Ceiling(((last - monday).TotalDays + 1) / 7.0));
        }

        /// <summary>统一控制栏:按实际文字宽度装箱，宽度不足时换行，不再把右侧控件硬夹到左侧。</summary>
        private void PaintRhythmBar(Graphics g)
        {
            float[] widths;
            bool[] rights;
            int[] kinds;
            if (_hourView == RhythmViewTimeline)
            {
                widths = new float[] {
                    Math.Max(RhythmViewTrayWidth, MeasureSegmentGroupWidth(g, RhythmViewNames, 64f)),
                    Math.Max(264f, MeasureSegmentGroupWidth(g, RhythmTrackModeNames, 58f)),
                    204f
                };
                rights = new bool[] { false, false, true };
                kinds = new int[] { 0, 3, 4 };
            }
            else if (_hourView == RhythmViewCalendar)
            {
                widths = new float[] {
                    Math.Max(RhythmViewTrayWidth, MeasureSegmentGroupWidth(g, RhythmViewNames, 64f)),
                    Math.Max(168f, MeasureSegmentGroupWidth(g, RhythmCalendarMetricNames, 72f)),
                    264f
                };
                rights = new bool[] { false, false, true };
                kinds = new int[] { 0, 5, 6 };
            }
            else
            {
                bool matrixText = _hourView == RhythmViewMatrix && _matrixMode == 1;
                float rangeWidth = matrixText
                    ? g.MeasureString("近7天 · 逐日对比", _fInsightSmall).Width + 18f
                    : StatsRangeChipsWidth();
                widths = new float[] {
                    Math.Max(RhythmViewTrayWidth, MeasureSegmentGroupWidth(g, RhythmViewNames, 64f)),
                    Math.Max(192f, MeasureSegmentGroupWidth(g, RhythmMetricNames, 56f)),
                    Math.Max(matrixText ? 120f : 200f, rangeWidth)
                };
                rights = new bool[] { false, false, true };
                kinds = new int[] { 0, 1, matrixText ? 7 : 2 };
            }

            _rhythmToolbar = RhythmToolbarLayout.Pack(Cw, RhythmToolbarGap, RhythmToolbarRowGap,
                RhythmToolbarRowHeight, widths, rights);
            _rhythmToolbarHeight = _rhythmToolbar.Height;
            _rhythmToolbarHeightView = _hourView;
            for (int i = 0; i < _rhythmToolbar.Slots.Length; i++)
            {
                RhythmToolbarSlot slot = _rhythmToolbar.Slots[i];
                float x = Cx + slot.Rect.X;
                float y = RhythmToolbarTop + slot.Rect.Y;
                switch (kinds[i])
                {
                    case 0:
                        PaintSegmentGroup(g, x, y, slot.Width, RhythmViewNames, RhythmViewIds, _hourView, false);
                        break;
                    case 1:
                        PaintSegmentGroup(g, x, y, slot.Width, RhythmMetricNames, RhythmMetricIds, _hourMetric, false);
                        break;
                    case 2:
                    {
                        float total = StatsRangeChipsWidth();
                        // 极窄窗口宁可收起范围组，也不让胶囊横向越出页面。
                        if (slot.Width + 0.5f < total) break;
                        if (slot.Width > total) x += slot.Width - total;
                        PaintStatsRangeChips(g, x, y + 1f, StatsTimeRangeResolver.PrimaryOrder,
                            StatsRangeAt(_hourRange), RhythmRangeChipBase, 0f, true);
                        break;
                    }
                    case 3:
                        PaintSegmentGroup(g, x, y, slot.Width, RhythmTrackModeNames, RhythmTrackModeIds, _trackMode, false);
                        break;
                    case 4:
                    {
                        float stepW = slot.Width >= 204f ? 64f : Math.Max(40f, (slot.Width - 12f) / 3f);
                        float stepGap = slot.Width >= 204f ? 6f : 6f;
                        if (stepW * 3f + stepGap * 2f > slot.Width)
                        {
                            stepW = Math.Max(36f, (slot.Width - stepGap * 2f) / 3f);
                        }
                        Color disabledInk = InsightSemanticColors.Current.DisabledText;
                        PaintStepChip(g, new RectangleF(x, y + 1f, stepW, StepChipHeight), "前一天", CanStepInsight(-1), RhythmDayChipBase, disabledInk);
                        PaintStepChip(g, new RectangleF(x + stepW + stepGap, y + 1f, stepW, StepChipHeight), "回今天", _insightDay != DateTime.Today, RhythmDayChipBase + 1, disabledInk);
                        PaintStepChip(g, new RectangleF(x + (stepW + stepGap) * 2f, y + 1f, stepW, StepChipHeight), "后一天", CanStepInsight(1), RhythmDayChipBase + 2, disabledInk);
                        break;
                    }
                    case 5:
                        PaintSegmentGroup(g, x, y, slot.Width, RhythmCalendarMetricNames, RhythmCalendarMetricIds, _calendarMetric, false);
                        break;
                    case 6:
                    {
                        float spanW = slot.Width >= 264f ? 84f : Math.Max(50f, (slot.Width - 12f) / 3f);
                        float spanGap = 6f;
                        if (spanW * 3f + spanGap * 2f > slot.Width)
                            spanW = Math.Max(44f, (slot.Width - spanGap * 2f) / 3f);
                        bool compactSpan = spanW < 84f;
                        for (int s = 0; s < CalendarSpans.Length; s++)
                            PaintToggleChip(g, new RectangleF(x + s * (spanW + spanGap), y + 1f, spanW, ToggleChipHeight),
                                compactSpan ? RhythmCalendarSpanCompactNames[s] : RhythmCalendarSpanNames[s],
                                _calendarSpan == s, RhythmCalendarSpanChipBase + s);
                        break;
                    }
                    case 7:
                        AppText(g, "近7天 · 逐日对比", _fInsightSmall, FilterInkColor(),
                            new RectangleF(x, y, slot.Width, 32f), false);
                        break;
                }
            }
        }

        private float MeasureSegmentGroupWidth(Graphics g, string[] labels, float minSegment)
        {
            if (labels == null || labels.Length == 0) return 1f;
            float total = 6f + 3f * (labels.Length - 1);
            for (int i = 0; i < labels.Length; i++)
                total += Math.Max(minSegment, g.MeasureString(labels[i], _fChip).Width + 18f);
            return total;
        }

        private float StatsRangeChipsWidth()
        {
            float total = 0f;
            StatsTimeRange[] ranges = StatsTimeRangeResolver.PrimaryOrder;
            for (int i = 0; i < ranges.Length; i++)
            {
                if (i > 0) total += 4f;
                total += StatsChipWidth(StatsTimeRangeResolver.Label(ranges[i]), true);
            }
            return total;
        }

        /// <summary>工具栏底边之后的页面内容起点；基准 32 高时等于旧的 y=150。</summary>
        private float RhythmContentTop
        {
            get { return RhythmToolbarTop + RhythmToolbarHeightForCurrentView + RhythmToolbarContentGap; }
        }

        private float RhythmToolbarOffset
        {
            get { return RhythmToolbarHeightForCurrentView - RhythmToolbarRowHeight; }
        }

        private float RhythmToolbarHeightForCurrentView
        {
            get { return _rhythmToolbarHeightView == _hourView ? _rhythmToolbarHeight : RhythmToolbarRowHeight; }
        }

        /// <summary>24h 柱与作息矩阵共用的主卡片。绘制与悬停命中都从这里取,随可用高度拉伸。</summary>
        private void EnsureHoursLayout()
        {
            float toolbar = RhythmToolbarHeightForCurrentView;
            if (RhythmSubviewLayout.CacheEnabled && _hoursLayout != null && Math.Abs(_hoursLayoutCw - Cw) < 0.01f
                && Math.Abs(_hoursLayoutTop - RhythmContentTop) < 0.01f
                && Math.Abs(_hoursLayoutBottom - PageBottom) < 0.01f
                && Math.Abs(_hoursLayoutToolbar - toolbar) < 0.01f)
                return;
            _hoursLayout = RhythmSubviewLayout.ComputeChart(Cw, RhythmContentTop, PageBottom, 0f,
                RhythmSubviewLayout.ChartMaxHeight);
            _hoursLayoutCw = Cw; _hoursLayoutTop = RhythmContentTop; _hoursLayoutBottom = PageBottom;
            _hoursLayoutToolbar = toolbar;
        }

        private void EnsureMatrixLayout()
        {
            float toolbar = RhythmToolbarHeightForCurrentView;
            if (RhythmSubviewLayout.CacheEnabled && _matrixLayout != null && Math.Abs(_matrixLayoutCw - Cw) < 0.01f
                && Math.Abs(_matrixLayoutTop - RhythmContentTop) < 0.01f
                && Math.Abs(_matrixLayoutBottom - PageBottom) < 0.01f
                && Math.Abs(_matrixLayoutToolbar - toolbar) < 0.01f)
                return;
            _matrixLayout = RhythmSubviewLayout.ComputeChart(Cw, RhythmContentTop, PageBottom, 0f,
                RhythmSubviewLayout.ChartMaxHeight);
            _matrixLayoutCw = Cw; _matrixLayoutTop = RhythmContentTop; _matrixLayoutBottom = PageBottom;
            _matrixLayoutToolbar = toolbar;
        }

        private RectangleF HourChartRect()
        {
            if (_hourView == RhythmViewHours)
            {
                EnsureHoursLayout();
                return _hoursLayout.Card;
            }
            if (_hourView == RhythmViewMatrix)
            {
                EnsureMatrixLayout();
                return _matrixLayout.Card;
            }
            float top = RhythmContentTop;
            float height = PageBottom - top - 90f;
            if (height < 220f) height = 220f;
            return new RectangleF(Cx, top, Cw, height);
        }

        /// <summary>矩阵网格边界:按星期 7 行标签窄;按日期左列放日期、右列放当日合计。</summary>
        private static void MatrixGrid(RectangleF card, bool byDate, out float left, out float right, out float top, out float bottom)
        {
            left = card.X + (byDate ? 96f : 52f);
            right = card.Right - (byDate ? 116f : 16f);
            float maxWidth = 24f * (byDate ? 52f : 56f);
            if (right - left > maxWidth)
            {
                float center = (left + right) / 2f;
                left = center - maxWidth / 2f;
                right = center + maxWidth / 2f;
            }
            float header = card.Height >= 150f ? 70f : card.Height >= 100f ? 48f : 30f;
            float footer = card.Height >= 150f ? 30f : card.Height >= 100f ? 18f : 8f;
            top = card.Y + header;
            bottom = card.Bottom - footer;
            if (bottom < top + 7f) bottom = top + 7f;
        }

        /// <summary>24h 柱的悬停下标。命中区跟随实际卡片高度,不再写死 (Cx,188,Cw,312)。</summary>
        private int HourBarHoverAt(PointF point)
        {
            RectangleF card = HourChartRect();
            float left = card.X + 50, right = card.Right - 16;
            if (right <= left || point.X < left || point.X >= right || point.Y < card.Y + 30 || point.Y >= card.Bottom) return -1;
            int index = (int)((point.X - left) / ((right - left) / 24f));
            return index >= 0 && index < 24 ? index : -1;
        }

        /// <summary>矩阵悬停格 = row*24+col;-1 表示不在格子上。两种矩阵模式共用同一套几何。</summary>
        private int HourMatrixHoverAt(PointF point)
        {
            RectangleF card = HourChartRect();
            float left, right, top, bottom;
            MatrixGrid(card, _matrixMode == 1, out left, out right, out top, out bottom);
            float cellWidth = (right - left) / 24f;
            float cellHeight = (bottom - top) / 7f;
            if (cellWidth <= 2 || cellHeight <= 2) return -1;
            if (point.X < left || point.X >= right || point.Y < top || point.Y >= bottom) return -1;
            int column = Math.Min(23, (int)Math.Floor((point.X - left) / cellWidth));
            int row = Math.Min(6, (int)Math.Floor((point.Y - top) / cellHeight));
            RectangleF cell = MatrixCell(left, top, cellWidth, cellHeight, row, column);
            return cell.Contains(point) ? row * 24 + column : -1;
        }

        private static RectangleF MatrixCell(float left, float top, float cellWidth, float cellHeight, int row, int column)
        {
            return new RectangleF(left + column * cellWidth + 1, top + row * cellHeight + 1,
                Math.Max(2, cellWidth - 2), Math.Max(2, cellHeight - 2));
        }

        /// <summary>页脚提示(也用于 Ctrl+C 复制「你在看什么」)。</summary>
        private string RhythmFooterHint()
        {
            if (_hourView == RhythmViewHours)
                return HourRangeName() + (_hourRange == 0 ? "进行中" : _hourRange == 5 ? "可用明细" : "")
                    + " · 柱高 = 数值 · 框 = 当前小时 · 悬停看明细";
            if (_hourView == RhythmViewMatrix)
                return _matrixMode == 1
                    ? "行为近 7 个自然日，列为 0–23 点 · 斜线=无记录或尚未到来 · 点击日期查看单日时间轴"
                    : "行为周一至周日，列为 0–23 点 · " + HourRangeName() + (_hourRange == 0 ? "（进行中）" : " · 按有记录日平均 · 与 24h 分布同一日期集合") + " · 悬停看平均值";
            if (_hourView == RhythmViewTimeline)
            {
                if (Cw < 760f)
                    return "活跃≠专注 · 空白可能未采集 · 导出当日区间";
                return "活跃不等于专注 · 空白可能未采集 · "
                    + (_trackMode > 0 ? "柱高=" + TrackModeUnit() + "(按当日最强段归一) · " : "")
                    + "导出 " + _insightDay.ToString("yyyy-MM-dd") + " 的时间区间";
            }
            int span = _calendarSpan < 0 ? 2 : _calendarSpan;
            if (_calendarLayout != null && _calendarLayout.CalendarLimited)
                return "窗口限制 · 当前近 " + Math.Max(1, _calendarLayout.CalendarWeeks)
                    + " 周（原 " + StatsTimeRangeResolver.Label(CalendarSpans[span])
                    + "） · 斜线=无记录 · 点击日期查看单日时间轴";
            return StatsTimeRangeResolver.Label(CalendarSpans[span]) + " 滚动窗口 · 斜线=无记录 · 橙框=历史异常 · 点击日期查看单日时间轴";
        }

        // ---------------------------------------------------------------- 0 · 24h 分布

        private void PaintRhythmHours(Graphics g)
        {
            long[] vals = HourValues(HourDays());
            RectangleF card = HourChartRect();
            string rangeName = HourRangeName();
            string hourTitle = _hourMetric == 2 ? "各时段活跃时长" : _hourMetric == 0 ? "各时段击键分布" : "各时段点击分布";
            // 范围 / 单位 / 色阶都算口径,挪到标题右侧的弱化小字;窄宽度下只留范围,标题行放不下三条。
            string hourNote = rangeName + (_hourMetric == 2 ? " · 纵轴为分钟" : "") + " · 颜色越浓越活跃";
            if (Cw < 760f) hourNote = rangeName;
            PaintCard(g, card.X, card.Y, card.Width, card.Height, hourTitle, hourNote);
            PaintHourBars(g, card, vals);

            int peak = 0; long peakV = 0; int active = 0; long sum = 0;
            for (int i = 0; i < 24; i++)
            {
                sum += vals[i];
                if (vals[i] > peakV) { peakV = vals[i]; peak = i; }
                if (vals[i] > 0) active++;
            }
            long nightSum = 0;
            for (int i = 0; i < 6; i++) nightSum += vals[i];
            string nightPct = sum > 0 ? (100.0 * nightSum / sum).ToString("0.#", CultureInfo.InvariantCulture) + "%" : "--";

            if (sum <= 0)
            {
                InsightSemanticColors empty = InsightSemanticColors.Current;
                AppText(g, "所选区间没有可分析的记录", _fInsightHeading, empty.Text,
                    new RectangleF(card.X + 50f, card.Y + card.Height / 2f - 18f, card.Width - 100f, 28f), false);
                AppText(g, "切换日期范围或先积累一些键鼠输入后再看分布。", _fInsightBody, empty.InsightMuted,
                    new RectangleF(card.X + 50f, card.Y + card.Height / 2f + 14f, card.Width - 100f, 22f), false);
            }
            string[] t1 = { "最忙时段", "活跃小时", "峰值/小时", "深夜占比" };
            string[] n1 = { null, null, null, "0–6 点" };
            if (_hourMetric == 2) { t1[1] = "有活动时段"; t1[2] = "峰值日均"; n1[2] = _hoursObservedDays + " 个记录日"; }
            _chipLedger.Add(RhythmSubviewChipId, card);
            string[] t2 = {
                peakV > 0 ? string.Format("{0:00}:00–{1:00}:00", peak, (peak + 1) % 24) : "--",
                active + (_hourMetric == 2 ? " 个" : " 小时"),
                _hourMetric == 2 ? (_hoursObservedDays > 0
                    ? ActivityMonitor.FormatDuration(peakV / (double)_hoursObservedDays) : "--") : Analysis.FmtCount(peakV),
                nightPct };
            if (_hoursLayout != null && _hoursLayout.ShowStats)
                PaintHourStatCards(g, t1, t2, n1, _hoursLayout.Stats.Y);
        }

        private long[] HourValues(IEnumerable<DayRecord> days)
        {
            long revision = StatsRevision.Value;
            if (_hoursCache != null && _hoursCacheRevision == revision
                && _hoursCacheMetric == _hourMetric && _hoursCacheRange == _hourRange)
                return _hoursCache;
            long[] values;
            if (_hourMetric != 2)
            {
                values = _hourMetric == 0 ? Analysis.SumHourKeys(days) : Analysis.SumHourClicks(days);
            }
            else
            {
                double[] seconds = new double[24];
                _hoursObservedDays = 0;
                foreach (DayRecord day in days)
                {
                    // 与星期矩阵一致:只数实际存在的记录日,排除 RangeDays 为缺失日期补出的空记录。
                    if (Store.History.ContainsKey(day.Date)) _hoursObservedDays++;
                    for (int h = 0; h < 24; h++) seconds[h] += day.ActiveHours[h];
                }
                values = new long[24];
                for (int h = 0; h < 24; h++) values[h] = (long)Math.Round(seconds[h]);
            }
            HoursCacheBuilds++;
            _hoursCache = values;
            _hoursCacheRevision = revision;
            _hoursCacheMetric = _hourMetric;
            _hoursCacheRange = _hourRange;
            return values;
        }

        /// <summary>当前时段指标的中文叫法:标题、页脚、悬停气泡共用一套词。</summary>
        private string HourMetricName()
        {
            return _hourMetric == 2 ? "活跃时长" : _hourMetric == 1 ? "点击" : "击键";
        }

        private static readonly string[] HourWeekdays = { "周一", "周二", "周三", "周四", "周五", "周六", "周日" };

        private string HourMatrixValue(double value)
        {
            return _hourMetric == 2
                ? value.ToString("0.#", CultureInfo.InvariantCulture) + " 分钟"
                : Analysis.FmtCount((long)Math.Round(value)) + " 次";
        }

        private string HourRangeName()
        {
            return StatsTimeRangeResolver.Label(StatsRangeAt(_hourRange));
        }

        /// <summary>24h 分布当前时间跨度对应的日期。统一走 StatsTimeRangeResolver,今日含实时内存记录。</summary>
        private IEnumerable<DayRecord> HourDays()
        {
            return StatsTimeRangeResolver.Days(StatsRangeAt(_hourRange));
        }

        /// <summary>24h 分布与按星期矩阵共用的日期边界。返回半开区间,避免矩阵再自己算「今天-N」。</summary>
        private StatsDateRange HourMatrixBounds()
        {
            return StatsTimeRangeResolver.Resolve(StatsRangeAt(_hourRange), DateTime.Today);
        }

        /// <summary>矩阵悬停说明:真实反映当前选中的时间范围,而不是写死「近 90 天」。</summary>
        internal static string MatrixSampleNote(StatsTimeRange range, int weekday, int days)
        {
            string name = HourWeekdays[Math.Max(0, Math.Min(6, weekday))];
            if (range == StatsTimeRange.Today) return "今日（" + name + "）" + (days > 0 ? "有记录" : "暂无记录");
            return StatsTimeRangeResolver.Label(range) + "内有 " + days + " 个" + name + "有记录";
        }

        private void PaintHourStatCards(Graphics g, string[] titles, string[] values, float y)
        {
            PaintHourStatCards(g, titles, values, null, y);
        }

        /// <summary>
        /// 统计卡的标题只放指标名,口径(记录日数 / 时段范围 / 累计方式)写在标题行右侧的弱化小字里。
        /// 旧版把口径拼进标题(「峰值日均 · 30记录日」「深夜占比 0-6点」),主词被口径挤掉,读不出这是哪一项。
        /// </summary>
        private void PaintHourStatCards(Graphics g, string[] titles, string[] values, string[] notes, float y)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            int columns = Cw >= 760f ? 4 : Cw >= 420f ? 2 : 1;
            float gap = 16f;
            float tileW = (Cw - (columns - 1) * gap) / columns;
            int rows = (4 + columns - 1) / columns;
            float statsH = _subviewLayout != null && _subviewLayout.ShowStats ? _subviewLayout.StatsHeight : 0f;
            float tileH = statsH > 0f ? (statsH - (rows - 1) * 12f) / rows : 62f;
            if (tileH < 62f) tileH = 62f;
            if (tileH > 140f) tileH = 140f;
            for (int i = 0; i < 4; i++)
            {
                int row = i / columns, col = i % columns;
                float x = Cx + col * (tileW + gap);
                float ty = y + row * (tileH + 12f);
                PaintCardBase(g, x, ty, tileW, tileH);
                float textY = tileH > 90f ? ty + (tileH - 48f) / 2f : ty;
                using (SolidBrush b = new SolidBrush(palette.InsightMuted))
                    g.DrawString(titles[i], _fSmall, b, x + 16, textY + 8);
                string note = notes != null && i < notes.Length ? notes[i] : null;
                if (!string.IsNullOrEmpty(note))
                {
                    float left = x + 16 + g.MeasureString(titles[i], _fSmall).Width + 8f;
                    float width = x + tileW - 14f - left;
                    if (width >= 36f)
                        using (SolidBrush b = new SolidBrush(palette.InsightMuted))
                        using (StringFormat format = new StringFormat { Alignment = StringAlignment.Far,
                            LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter,
                            FormatFlags = StringFormatFlags.NoWrap })
                            g.DrawString(note, _fAxis, b, new RectangleF(left, textY + 4, width, 20), format);
                }
                using (SolidBrush b = new SolidBrush(palette.Text))
                    g.DrawString(values[i], _fNum2, b, x + 16, textY + 24);
            }
        }

        /// <summary>24h 柱状图的轴范围；活跃时长用秒画柱、整分钟定义四个分隔。</summary>
        internal static void ComputeHourBarAxis(long max, int hourMetric, out double dmax, out double stepY)
        {
            if (hourMetric == 2)
            {
                // 必须先在分钟量纲取整步长;最低 1 分钟会令短时段峰值显得较矮,这是当前设计取舍。
                AxisScale.Nice(max / 60.0, 4, true, out dmax, out stepY);
                stepY = Math.Ceiling(stepY);
                dmax = stepY * 4 * 60.0;
            }
            else AxisScale.Nice(max, 4, true, out dmax, out stepY);
        }

        /// <summary>24h 分布的活跃时长标签为整分钟;其他指标沿用通用轴格式。</summary>
        internal static string HourBarAxisLabel(int hourMetric, double labelValue)
        {
            return hourMetric == 2
                ? labelValue.ToString("0", CultureInfo.InvariantCulture)
                : AxisScale.Label(labelValue);
        }

        /// <summary>Mix 丢弃 alpha,所以渐变低值色从不透明卡片色开始。</summary>
        internal static Color HourBarLowInk(InsightSemanticColors palette)
        {
            return ArtTheme.Mix(palette.Card, palette.Text, 0.12);
        }

        /// <summary>每根柱子的状态/指标颜色,零值特意保留半透明。</summary>
        internal static Color HourBarColor(InsightSemanticColors palette, int hourMetric, long value,
            long max, Color lowInk, bool isHover)
        {
            Color metricInk = hourMetric == 2 ? palette.DataActive
                : hourMetric == 1 ? palette.DataObservedIdle : palette.InteractionSelected;
            if (isHover) return palette.InteractionHover;
            if (value <= 0) return Color.FromArgb(70, palette.ChartText);
            double frac = max > 0 ? Math.Max(0, Math.Min(1, value / (double)max)) : 0;
            return ArtTheme.Mix(lowInk, metricInk, (float)Math.Sqrt(frac));
        }

        private void PaintHourBars(Graphics g, RectangleF rect, long[] vals)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            // 柱子视图没有自己的悬停明细;不清空的话从其他子视图切过来后 Ctrl+C 会复制上一段旧明细。
            _hoverDetail = "";
            float left = rect.X + 50, right = rect.X + rect.Width - 16;
            float top = rect.Y + (rect.Height >= 70f ? 38f : 22f);
            float bottom = rect.Y + rect.Height - (rect.Height >= 70f ? 28f : 20f);
            if (bottom < top + 8f) bottom = Math.Min(rect.Bottom - 2f, top + 8f);
            float ph = Math.Max(4f, bottom - top), pw = right - left;

            long max = 10;
            foreach (long v in vals) if (v > max) max = v;
            double dmax, stepY;
            ComputeHourBarAxis(max, _hourMetric, out dmax, out stepY);

            for (int i = 0; i <= 4; i++)
            {
                float gy = bottom - ph * i / 4f;
                using (Pen pen = new Pen(palette.ChartGrid))
                {
                    if (i != 0) pen.DashStyle = DashStyle.Dash;
                    g.DrawLine(pen, left, gy, right, gy);
                }
                using (SolidBrush b = new SolidBrush(palette.ChartText))
                {
                    double labelValue = stepY * i;
                    string t = HourBarAxisLabel(_hourMetric, labelValue);
                    SizeF sz = g.MeasureString(t, _fAxis);
                    g.DrawString(t, _fAxis, b, left - sz.Width - 6, gy - sz.Height / 2);
                }
            }

            float slot = pw / 24f;
            float barW = Math.Min(44f, slot * 0.58f);
            if (barW < 3f) barW = 3f;
            double grow = Entrance();   // 1.8.0:入场时柱子从基线生长
            Color lowInk = HourBarLowInk(palette);
            for (int i = 0; i < 24; i++)
            {
                float bx = left + slot * i + (slot - barW) / 2;
                float bh = (float)(vals[i] / dmax) * ph * (float)grow;
                bool isNow = i == InsightNow().Hour;
                bool isHover = i == _hover;

                // 非零柱从低值色渐变到指标色,避免峰值再换色造成亮度回落。
                Color c = HourBarColor(palette, _hourMetric, vals[i], max, lowInk, isHover);
                using (GraphicsPath p = RoundedRect(bx, bottom - Math.Max(bh, 2), barW, Math.Max(bh, 2), 3))
                {
                    using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
                    if (isNow)
                    {
                        using (Pen outline = new Pen(palette.InteractionFocus, 1f))
                            g.DrawPath(outline, p);
                    }
                }

                if (i % 3 == 0)
                {
                    using (SolidBrush b = new SolidBrush(palette.Text))
                    {
                        string t = i.ToString("00");
                        g.DrawString(t, _fBody, b, left + slot * i + slot / 2 - 9, bottom + 6);
                    }
                }
            }

            if (_hover >= 0 && _hover < 24)
            {
                long v = vals[_hover];
                string l1 = string.Format("{0:00}:00–{1:00}:00", _hover, (_hover + 1) % 24);
                string l2 = _hourMetric == 2 ? ActivityMonitor.FormatDuration(v) : Analysis.FmtCount(v) + " 次";
                _hoverDetail = l1 + " · " + HourMetricName() + " " + l2;
                float tw = 110;
                float bx = left + slot * _hover + slot / 2 - tw / 2;
                bx = Math.Max(rect.X + 8, Math.Min(bx, rect.Right - tw - 8));
                float by = top - 2;
                using (GraphicsPath bp = RoundedRect(bx, by, tw, 42, 8))
                {
                    using (SolidBrush b = new SolidBrush(palette.Card))
                        g.FillPath(b, bp);
                    using (Pen pen = new Pen(palette.ChartGrid))
                        g.DrawPath(pen, bp);
                }
                using (SolidBrush b = new SolidBrush(palette.ChartText))
                    g.DrawString(l1, _fSmall, b, bx + 10, by + 4);
                using (SolidBrush b = new SolidBrush(palette.Text))
                    g.DrawString(l2, _fBody, b, bx + 10, by + 19);
            }
        }

        // ---------------------------------------------------------------- 1 · 作息矩阵

        private void PaintRhythmMatrix(Graphics g)
        {
            RectangleF card = HourChartRect();
            _chipLedger.Add(RhythmSubviewChipId, card);
            if (_matrixMode == 1) { PaintDateMatrix(g, card); return; }

            // 按星期矩阵与 24h 分布必须使用完全相同的日期集合(均包含今天)。
            StatsDateRange bounds = HourMatrixBounds();
            long matrixRevision = StatsRevision.Value;
            if (_matrixProfileCache == null || _matrixCacheRevision != matrixRevision
                || _matrixCacheMetric != _hourMetric || _matrixCacheRange != _hourRange)
            {
                _matrixProfileCache = HourProfile.BuildRange(Store.SnapshotHistory(), _hourMetric,
                    bounds.StartInclusive, bounds.LastInclusive);
                MatrixCacheBuilds++;
                _matrixCacheRevision = matrixRevision;
                _matrixCacheMetric = _hourMetric;
                _matrixCacheRange = _hourRange;
            }
            HourProfile.Result profile = _matrixProfileCache;
            PaintHourMatrix(g, card, profile);

            // 统计卡:矩阵视角换成「工作日 vs 周末」的对照,不再复述全天分布。
            string[] titles = { "最活跃格子", "工作日峰值", "周末峰值", "周末/工作日" };
            if (!profile.HasData)
            {
                if (_matrixLayout != null && _matrixLayout.ShowStats)
                    PaintHourStatCards(g, titles, new[] { "--", "--", "--", "--" }, _matrixLayout.Stats.Y);
                return;
            }
            int bestRow = 0, bestCol = 0;
            double workPeak = 0, weekendPeak = 0;
            for (int row = 0; row < 7; row++)
                for (int col = 0; col < 24; col++)
                {
                    double value = profile.Average[row, col];
                    if (value > profile.Average[bestRow, bestCol]) { bestRow = row; bestCol = col; }
                    if (row < 5) { if (value > workPeak) workPeak = value; }
                    else if (value > weekendPeak) weekendPeak = value;
                }
            string ratio = workPeak > 0 ? (weekendPeak / workPeak * 100).ToString("0", CultureInfo.InvariantCulture) + "%" : "--";
            if (_matrixLayout != null && _matrixLayout.ShowStats)
                PaintHourStatCards(g, titles,
                    new[] { HourWeekdays[bestRow] + " " + bestCol.ToString("00") + " 点", HourMatrixValue(workPeak), HourMatrixValue(weekendPeak), ratio }, _matrixLayout.Stats.Y);
        }

        /// <summary>矩阵卡右上角的二级切换:按星期平均 / 按具体日期。</summary>
        private void PaintMatrixModeToggle(Graphics g, RectangleF card)
        {
            PaintSegmentGroup(g, card.Right - 216, card.Y + 6, 208, RhythmMatrixModeNames, RhythmMatrixModeIds, _matrixMode, false);
        }

        /// <summary>
        /// 周 × 24 小时作息矩阵:纵轴周一至周日,横轴 0–23 点,格子颜色=所选范围内该星期几该小时的平均强度。
        /// </summary>
        private void PaintHourMatrix(Graphics g, RectangleF rect, HourProfile.Result data)
        {
            string matrixTitle = Cw < 760f
                ? "作息矩阵 · " + HourRangeName()
                : "周 × 24 小时作息矩阵 · " + HourRangeName()
                    + (_hourRange == 0 ? "（进行中）" : " · 按有记录日平均 · 含今天");
            PaintCard(g, rect.X, rect.Y, rect.Width, rect.Height, matrixTitle);
            PaintMatrixModeToggle(g, rect);
            float left, right, top, bottom;
            MatrixGrid(rect, false, out left, out right, out top, out bottom);
            float cw = (right - left) / 24f, ch = (bottom - top) / 7f;
            if (rect.Height >= 120f) PaintMatrixHourAxis(g, left, top, cw);

            if (!data.HasData)
            {
                _hoverDetail = "";
                InsightSemanticColors emptyPalette = InsightSemanticColors.Current;
                float emptyY = Math.Max(rect.Y + 36f, rect.Y + rect.Height / 2f - 30f);
                AppText(g, "所选区间还没有带小时的记录", _fNum2, emptyPalette.Text,
                    new RectangleF(rect.X + 50, emptyY, Math.Max(40f, rect.Width - 100), 32), false);
                if (rect.Height >= 100f)
                    AppText(g, "用一会儿键盘或鼠标，矩阵会按星期几与小时累积出作息轮廓。", _fBody, emptyPalette.InsightMuted,
                        new RectangleF(rect.X + 50, emptyY + 34, Math.Max(40f, rect.Width - 100), 24), false);
                return;
            }

            PointF mouse = InsightMouse();
            int hover = RhythmSubviewHasFocus() ? (_hover < 0 ? 0 : _hover) : HourMatrixHoverAt(mouse);
            InsightSemanticColors palette = InsightSemanticColors.Current;
            bool rowLabels = ch >= 12f;
            for (int row = 0; row < 7; row++)
            {
                if (rowLabels)
                    AppText(g, HourWeekdays[row], _fSmall, palette.ChartText, new RectangleF(rect.X + 12, top + row * ch + ch / 2 - 9, 36, 18), false);
                for (int col = 0; col < 24; col++)
                {
                    double value = data.Average[row, col];
                    double frac = data.Max > 0 ? Math.Max(0, Math.Min(1, value / data.Max)) : 0;
                    RectangleF cell = MatrixCell(left, top, cw, ch, row, col);
                    using (SolidBrush b = new SolidBrush(value <= 0 ? HeatScale.Zero : HeatScale.At(frac)))
                        g.FillRectangle(b, cell);
                    if (hover == row * 24 + col)
                        using (Pen outline = new Pen(RhythmSubviewHasFocus()
                            ? palette.InteractionFocus : palette.InteractionHover, 1.4f))
                            g.DrawRectangle(outline, cell.X + 1f, cell.Y + 1f, cell.Width - 2f, cell.Height - 2f);
                }
            }
            PaintMatrixLegend(g, right, rect.Bottom - 19);

            if (hover < 0) { _hoverDetail = ""; return; }
            int hoverRow = hover / 24, hoverCol = hover % 24;
            string head = HourWeekdays[hoverRow] + " " + hoverCol.ToString("00") + ":00–" + ((hoverCol + 1) % 24).ToString("00") + ":00";
            string body = _hourMetric == 2
                ? data.Average[hoverRow, hoverCol].ToString("0.#", CultureInfo.InvariantCulture) + " 分钟/小时"
                : Analysis.FmtCount((long)Math.Round(data.Average[hoverRow, hoverCol])) + " 次/小时";
            string note = MatrixSampleNote(StatsRangeAt(_hourRange), hoverRow, data.Days[hoverRow]);
            PointF tipMouse = mouse;
            if (RhythmSubviewHasFocus())
                tipMouse = new PointF(left + (hoverCol + 0.5f) * cw, top + (hoverRow + 0.5f) * ch);
            PaintMatrixTip(g, tipMouse, left, right, top, bottom, head, "平均 " + body, note);
            _hoverDetail = HourWeekdays[hoverRow] + " " + hoverCol.ToString("00") + ":00 " + body + " · " + note;
        }

        private void PaintMatrixHourAxis(Graphics g, float left, float top, float cw)
        {
            using (SolidBrush b = new SolidBrush(InsightSemanticColors.Current.Text))
            {
                for (int h = 0; h < 24; h += 3)
                    g.DrawString(h.ToString("00"), _fBody, b, left + cw * h + cw / 2 - 9, top - 19);
                g.DrawString("23", _fBody, b, left + cw * 23 + cw / 2 - 9, top - 19);
            }
        }

        private void PaintMatrixLegend(Graphics g, float right, float legendY)
        {
            float legendX = right - 132;
            for (int i = 0; i < 72; i++)
                using (SolidBrush b = new SolidBrush(HeatScale.At(i / 71.0)))
                    g.FillRectangle(b, legendX + 18 + i, legendY, 1, 7);
            InsightSemanticColors palette = InsightSemanticColors.Current;
            AppText(g, "低", _fAxis, palette.ChartText, new RectangleF(legendX, legendY - 5, 18, 16), false);
            AppText(g, "高", _fAxis, palette.ChartText, new RectangleF(legendX + 92, legendY - 5, 18, 16), false);
        }

        private void PaintMatrixTip(Graphics g, PointF mouse, float left, float right, float top, float bottom, string head, string body, string note)
        {
            float boxW = 210, boxH = 58;
            float boxX = Math.Min(Math.Max(mouse.X + 14, left), right - boxW);
            float boxY = Math.Min(Math.Max(mouse.Y - boxH - 12, top), bottom - boxH);
            InsightSemanticColors palette = InsightSemanticColors.Current;
            using (GraphicsPath bp = RoundedRect(boxX, boxY, boxW, boxH, 8))
            {
                using (SolidBrush b = new SolidBrush(palette.Card)) g.FillPath(b, bp);
                using (Pen pen = new Pen(palette.ChartGrid)) g.DrawPath(pen, bp);
            }
            AppText(g, head, _fSmall, palette.ChartText, new RectangleF(boxX + 10, boxY + 5, boxW - 20, 18), false);
            AppText(g, body, _fBody, palette.Text, new RectangleF(boxX + 10, boxY + 22, boxW - 20, 20), false);
            AppText(g, note, _fAxis, palette.ChartText, new RectangleF(boxX + 10, boxY + 41, boxW - 20, 14), false);
        }

        /// <summary>按具体日期的某一格数值:击键 / 点击为次数,活跃时长为秒。</summary>
        private double DateCellValue(DayRecord day, int hour)
        {
            if (day == null) return 0;
            return _hourMetric == 0 ? day.HourKeys[hour] : _hourMetric == 1 ? day.HourClicks[hour] : day.ActiveHours[hour];
        }

        private bool DateKnown(DayRecord day)
        {
            return _hourMetric == 2 ? TimeInsights.HasTime(day) : day != null && !day.IsEmpty;
        }

        private double DateTotal(DayRecord day)
        {
            if (day == null) return 0;
            return _hourMetric == 0 ? day.Keys : _hourMetric == 1 ? day.Clicks : day.ActiveSeconds;
        }

        private string DateValueText(double value)
        {
            return _hourMetric == 2 ? ActivityMonitor.FormatDuration(value) : Analysis.FmtCount((long)Math.Round(value)) + " 次";
        }

        /// <summary>
        /// 近 7 天 × 24 小时逐日矩阵(原「七日节奏」):每行是一个具体日期,今日尚未到来的小时画斜线,
        /// 点击行下钻到单日时间轴。活跃时长按满格 60 分钟着色;击键 / 点击按 7×24 内最大值归一。
        /// </summary>
        private void PaintDateMatrix(Graphics g, RectangleF rect)
        {
            PaintCard(g, rect.X, rect.Y, rect.Width, rect.Height,
                Cw < 760f ? "近 7 天 × 24 小时 · 点击日期下钻"
                    : "近 7 天 × 24 小时 · 每格" + (_hourMetric == 2 ? "活跃分钟（满格 60）" : HourMetricName() + "次数") + " · 点击日期下钻");
            PaintMatrixModeToggle(g, rect);
            float left, right, top, bottom;
            MatrixGrid(rect, true, out left, out right, out top, out bottom);
            float cw = (right - left) / 24f, ch = (bottom - top) / 7f;
            if (rect.Height >= 120f) PaintMatrixHourAxis(g, left, top, cw);

            StatsDateRange week = StatsTimeRangeResolver.Resolve(StatsTimeRange.Rolling7Days, DateTime.Today);
            DateTime[] dates = new DateTime[7];
            DayRecord[] days = new DayRecord[7];
            bool[] known = new bool[7];
            double cellMax = 0, totalMax = 0;
            for (int i = 0; i < 7; i++)
            {
                dates[i] = week.StartInclusive.AddDays(i);
                days[i] = Analysis.GetDay(dates[i]);
                known[i] = DateKnown(days[i]);
                if (!known[i]) continue;
                totalMax = Math.Max(totalMax, DateTotal(days[i]));
                for (int h = 0; h < 24; h++) cellMax = Math.Max(cellMax, DateCellValue(days[i], h));
            }

            PointF mouse = InsightMouse();
            int hover = RhythmSubviewHasFocus() ? (_hover < 0 ? 0 : _hover) : HourMatrixHoverAt(mouse);
            double[] hourSums = new double[24];
            int sampled = 0; double busiest = 0, totalSum = 0; DateTime bestDay = DateTime.Today;
            for (int row = 0; row < 7; row++)
            {
                DateTime date = dates[row];
                DayRecord day = days[row];
                float y = top + row * ch;
                InsightSemanticColors palette = InsightSemanticColors.Current;
                if (ch >= 12f)
                    AppText(g, date.ToString("MM.dd ddd"), _fSmall,
                        date == DateTime.Today ? palette.TimelineNow : palette.ChartText,
                        new RectangleF(rect.X + 14, y + ch / 2 - 9, 80, 18), false);
                if (known[row])
                {
                    sampled++;
                    double total = DateTotal(day);
                    totalSum += total;
                    if (total > busiest) { busiest = total; bestDay = date; }
                }
                for (int h = 0; h < 24; h++)
                {
                    bool observed = known[row] && (date < DateTime.Today || h <= DateTime.Now.Hour);
                    double value = observed ? DateCellValue(day, h) : 0;
                    hourSums[h] += value;
                    double frac = _hourMetric == 2 ? value / 3600.0 : cellMax > 0 ? value / cellMax : 0;
                    RectangleF cell = MatrixCell(left, top, cw, ch, row, h);
                    Color cellColor = observed
                        ? (value <= 0 ? HeatScale.Zero : HeatScale.At(Math.Min(1, frac)))
                        : (date == DateTime.Today ? palette.DataFuture : palette.DataUnrecorded);
                    using (SolidBrush b = new SolidBrush(cellColor)) g.FillRectangle(b, cell);
                    if (!observed)
                        using (Pen p = new Pen(date == DateTime.Today ? palette.ChartGrid : palette.DataUnrecordedHatch))
                            g.DrawLine(p, cell.Left + 2, cell.Bottom - 2, cell.Right - 2, cell.Top + 2);
                    if (hover == row * 24 + h)
                        using (Pen outline = new Pen(RhythmSubviewHasFocus()
                            ? palette.InteractionFocus : palette.InteractionHover, 2f))
                            g.DrawRectangle(outline, cell.X - 1, cell.Y - 1, cell.Width + 2, cell.Height + 2);
                }
                // 右侧当日合计 + 迷你条,横向对比哪天更累。
                if (ch >= 12f)
                {
                    float sumX = right + 14, sumW = Math.Min(180f, rect.Right - 16 - sumX);
                    if (sumW > 20f)
                    {
                        AppText(g, known[row] ? DateValueText(DateTotal(day)) : "无记录", _fSmall,
                            known[row] ? palette.DataActive : palette.InsightMuted,
                            new RectangleF(sumX, y + ch / 2 - 13, sumW, 18), false);
                        RectangleF mini = new RectangleF(sumX, y + ch / 2 + 6, sumW, 4);
                        using (SolidBrush track = new SolidBrush(palette.ChartTrack)) g.FillRectangle(track, mini);
                        if (known[row] && totalMax > 0)
                        {
                            float width = (float)(mini.Width * DateTotal(day) / totalMax);
                            using (GraphicsPath bar = RoundedRect(mini.X, mini.Y, Math.Max(2, width), mini.Height, 2))
                            using (SolidBrush fill = new SolidBrush(palette.DataActive)) g.FillPath(fill, bar);
                        }
                    }
                }
            }
            PaintMatrixLegend(g, right, rect.Bottom - 19);

            if (hover >= 0)
            {
                int row = hover / 24, col = hover % 24;
                bool observed = known[row] && (dates[row] < DateTime.Today || col <= DateTime.Now.Hour);
                string head = dates[row].ToString("MM.dd ddd") + "  " + col.ToString("00") + ":00–" + ((col + 1) % 24).ToString("00") + ":00";
                string body = observed ? HourMetricName() + " " + DateValueText(DateCellValue(days[row], col)) : "无记录 / 尚未到来";
                PointF tipMouse = RhythmSubviewHasFocus()
                    ? new PointF(left + (col + 0.5f) * cw, top + (row + 0.5f) * ch) : mouse;
                PaintMatrixTip(g, tipMouse, left, right, top, bottom, head, body, "点击查看当天单日时间轴");
                _hoverDetail = head + " · " + body;
            }
            else _hoverDetail = "";

            int peak = 0;
            for (int h = 1; h < 24; h++) if (hourSums[h] > hourSums[peak]) peak = h;
            PaintHourStatCards(g,
                new[] { "最活跃的一天", "最忙时段", "日均" + HourMetricName(), "覆盖" },
                new[] {
                    busiest > 0 ? bestDay.ToString("MM.dd ddd") : "--",
                    hourSums[peak] > 0 ? peak.ToString("00") + ":00–" + ((peak + 1) % 24).ToString("00") + ":00" : "--",
                    sampled > 0 ? DateValueText(totalSum / sampled) : "--",
                    sampled + " / 7 天" },
                new[] { null, "七日累计", null, null }, HourChartRect().Bottom + 14f);
        }

        // ---------------------------------------------------------------- 2 · 单日时间轴

        private string TrackModeUnit()
        {
            return _trackMode == 1 ? "击键/分" : _trackMode == 2 ? "点击/分" : "段长";
        }

        // ---------------------------------------------------------------- Phase 2 · 选择/四态/联动

        private DateTime InsightNow()
        {
            return _insightNowOverride == DateTime.MinValue ? DateTime.Now : _insightNowOverride;
        }

        private void ClearRhythmSelectionState()
        {
            _rhythmSelection.Clear();
            _rhythmHover.Clear();
            _rhythmKeyboardIndex = 0;
            _flowCursorInterval = null;
            if (_timelineDrag.CursorSec >= 0) _timelineDrag.ClearCursor();
            UpdateInsightTooltip();
        }

        private void ClearRhythmSelection()
        {
            bool had = _rhythmSelection.HasValue || _rhythmHover.HasValue || _flowCursorInterval != null;
            RhythmSelection old = CloneRhythmSelection(_rhythmSelection);
            RhythmInterval oldCursor = _flowCursorInterval;
            ClearRhythmSelectionState();
            if (had)
            {
                InvalidateRhythmSelection(old, null);
                InvalidateRhythmFlowCursorRegions(oldCursor, null);
            }
        }

        private static RhythmSelection CloneRhythmSelection(RhythmSelection source)
        {
            RhythmSelection copy = new RhythmSelection();
            if (source == null || !source.HasValue) return copy;
            copy.Date = source.Date;
            copy.StartSecond = source.StartSecond;
            copy.EndSecond = source.EndSecond;
            copy.Kind = source.Kind;
            copy.Source = source.Source;
            copy.AnchorTicks = source.AnchorTicks;
            return copy;
        }

        /// <summary>选择/取消选择只刷新相关卡片与行，并保留不连续的脏区域。</summary>
        private void InvalidateRhythmSelection(RhythmSelection oldSelection, RhythmSelection newSelection)
        {
            if (!IsTimelineView || _insightLayout == null) { Invalidate(); return; }
            List<RectangleF> rects = new List<RectangleF>();
            CollectRhythmSelectionRects(rects, oldSelection, false);
            CollectRhythmSelectionRects(rects, newSelection, false);
            if (SelectionNeedsFlowChrome(oldSelection) || SelectionNeedsFlowChrome(newSelection))
                CollectRhythmSelectionRects(rects, _rhythmSelection, true);
            InvalidateRhythmContentRects(rects);
        }

        private bool SelectionNeedsFlowChrome(RhythmSelection selection)
        {
            if (selection == null || !selection.HasValue) return true;
            if (selection.Kind == RhythmIntervalKind.Future) return true;
            if (selection.Date.Date != _insightDay.Date) return true;
            double from = Math.Max(selection.StartSecond, _timelineDrag.StartSec);
            double to = Math.Min(selection.EndSecond, _timelineDrag.EndSec);
            return to <= from + 0.001;
        }

        private void CollectRhythmSelectionRects(List<RectangleF> rects, RhythmSelection selection,
            bool includeFlowChrome)
        {
            if (_insightLayout == null) return;
            AddRhythmRect(rects, _rhythmTrackRect);
            AddRhythmRect(rects, new RectangleF(_insightLayout.Timeline.X,
                _insightLayout.Timeline.Bottom - 21f, _insightLayout.Timeline.Width, 18f));
            if (selection != null && selection.HasValue)
            {
                if (selection.Kind == RhythmIntervalKind.Active)
                {
                    DayRecord day = Analysis.GetDay(_insightDay);
                    int index = FindSessionIndex(day, selection.AnchorTicks);
                    if (_insightLayout.ShowSessions && index >= 0 && index < _insightLayout.SessionRows)
                    {
                        float y = _insightLayout.Sessions.Y + 62f + index * RhythmTimelineLayout.SessionRowHeight;
                        AddRhythmRect(rects, new RectangleF(_insightLayout.Sessions.X,
                            y - 4f, _insightLayout.Sessions.Width, 26f));
                    }
                }
                else if (selection.Kind == RhythmIntervalKind.ObservedIdle)
                {
                    for (int i = 0; i < _rhythmGapRowAnchors.Count && i < _rhythmGapRowRects.Count; i++)
                    {
                        if (_rhythmGapRowAnchors[i] != selection.AnchorTicks) continue;
                        RectangleF row = _rhythmGapRowRects[i];
                        AddRhythmRect(rects, new RectangleF(row.X, row.Y, row.Width, row.Height + 4f));
                        break;
                    }
                }
            }
            if (_insightLayout.Flow.Width > 0f)
            {
                if (includeFlowChrome)
                {
                    AddRhythmRect(rects, new RectangleF(_insightLayout.Flow.X,
                        _insightLayout.Flow.Y + 2f, _insightLayout.Flow.Width, 34f));
                    if (_insightLayout.FlowDetail.Width > 0f)
                        AddRhythmRect(rects, _insightLayout.FlowDetail);
                }
                if (selection != null && selection.HasValue
                    && selection.Kind != RhythmIntervalKind.Future
                    && selection.Date.Date == _insightDay.Date
                    && _timelineDrag.Track.Width > 0f)
                {
                    double from = Math.Max(selection.StartSecond, _timelineDrag.StartSec);
                    double to = Math.Min(selection.EndSecond, _timelineDrag.EndSec);
                    if (to > from)
                    {
                        RectangleF track = _timelineDrag.Track;
                        float x0 = track.X + (float)((from - _timelineDrag.StartSec)
                            / Math.Max(1, _timelineDrag.SpanSec) * track.Width);
                        float x1 = track.X + (float)((to - _timelineDrag.StartSec)
                            / Math.Max(1, _timelineDrag.SpanSec) * track.Width);
                        AddRhythmRect(rects, new RectangleF(
                            Math.Max(track.X, x0 - 3f), track.Y,
                            Math.Max(4f, Math.Min(track.Right, x1 + 3f) - Math.Max(track.X, x0 - 3f)),
                            track.Height));
                    }
                }
            }
        }

        private static void AddRhythmRect(List<RectangleF> rects, RectangleF rect)
        {
            if (rect.Width > 0f && rect.Height > 0f) rects.Add(rect);
        }

        private Rectangle RhythmContentPixelRect(RectangleF contentRect)
        {
            float s = LayoutFrame.Sanitize(_s);
            return Rectangle.Round(new RectangleF(
                (ContentX + contentRect.X) * s,
                (ContentY + contentRect.Y) * s,
                contentRect.Width * s,
                contentRect.Height * s));
        }

        private void InvalidateRhythmContentRects(List<RectangleF> rects)
        {
            if (rects == null || rects.Count == 0) return;
            using (Region region = new Region())
            {
                bool any = false;
                for (int i = 0; i < rects.Count; i++)
                {
                    Rectangle px = RhythmContentPixelRect(rects[i]);
                    if (px.Width <= 0 || px.Height <= 0) continue;
                    region.Union(px);
                    any = true;
                }
                if (any) Invalidate(region);
            }
        }

        private static string RhythmClock(double second)
        {
            int total = (int)Math.Floor(second + 0.0001);
            if (total < 0) total = 0;
            if (total > 86400) total = 86400;
            if (total == 86400) return "24:00";
            return (total / 3600).ToString("00") + ":" + ((total % 3600) / 60).ToString("00");
        }

        private static string RhythmKindName(RhythmIntervalKind kind)
        {
            if (kind == RhythmIntervalKind.Active) return "活跃";
            if (kind == RhythmIntervalKind.ObservedIdle) return "观测空闲";
            if (kind == RhythmIntervalKind.Unrecorded) return "无区间记录";
            return "尚未发生";
        }

        private static string RhythmDetailText(RhythmIntervalKind kind, double start, double end)
        {
            string range = RhythmClock(start) + "–" + RhythmClock(end);
            string duration = ActivityMonitor.FormatDuration(Math.Max(0.0, end - start));
            if (kind == RhythmIntervalKind.Unrecorded)
                return "无区间记录  " + range + "  ·  " + duration + "  ·  不能推断为离开/空闲";
            if (kind == RhythmIntervalKind.Future)
                return "尚未发生  " + range + "  ·  剩余 " + duration;
            return RhythmKindName(kind) + "  " + range + "  ·  " + duration;
        }

        private static string RhythmDetailText(RhythmSelection selection)
        {
            return selection.HasValue
                ? RhythmDetailText(selection.Kind, selection.StartSecond, selection.EndSecond) : "";
        }

        private bool IsRhythmSelected(RhythmIntervalKind kind, long anchorTicks)
        {
            return _rhythmSelection.HasValue && _rhythmSelection.Kind == kind
                && _rhythmSelection.AnchorTicks == anchorTicks;
        }

        private bool IsRhythmHovered(RhythmIntervalKind kind, long anchorTicks)
        {
            return _rhythmHover.HasValue && _rhythmHover.Kind == kind
                && _rhythmHover.AnchorTicks == anchorTicks;
        }

        private bool IsFlowCursorHighlight(RhythmIntervalKind kind, long anchorTicks)
        {
            return _flowCursorInterval != null && _flowCursorInterval.Kind == kind
                && _flowCursorInterval.AnchorTicks == anchorTicks;
        }

        private static int FindSessionIndex(DayRecord day, long anchorTicks)
        {
            if (day == null || anchorTicks <= 0) return -1;
            for (int i = 0; i < day.Sessions.Count; i++)
            {
                ActiveSession session = day.Sessions[i];
                if (session != null && session.Start.Ticks == anchorTicks) return i;
            }
            return -1;
        }

        private void SelectRhythmInterval(RhythmInterval interval, RhythmSelectionSource source)
        {
            if (interval == null) { ClearRhythmSelection(); return; }
            RhythmSelection old = CloneRhythmSelection(_rhythmSelection);
            _rhythmSelection.Bind(interval, source);
            _rhythmKeyboardIndex = Math.Max(0, RhythmIntervalIndex(interval));
            UpdateInsightTooltip();
            InvalidateRhythmSelection(old, _rhythmSelection);
        }

        private int RhythmIntervalIndex(RhythmInterval target)
        {
            if (target == null || _rhythmSemantics == null) return -1;
            for (int i = 0; i < _rhythmSemantics.Intervals.Count; i++)
            {
                RhythmInterval interval = _rhythmSemantics.Intervals[i];
                if (interval.SameTarget(target)) return i;
            }
            return -1;
        }

        private void MoveRhythmSelection(int delta)
        {
            if (_rhythmSemantics == null || _rhythmSemantics.Intervals.Count == 0) return;
            int count = _rhythmSemantics.Intervals.Count;
            int current = -1;
            if (_rhythmSelection.HasValue)
            {
                for (int i = 0; i < count; i++)
                {
                    RhythmInterval interval = _rhythmSemantics.Intervals[i];
                    if (interval.Kind == _rhythmSelection.Kind
                        && (interval.AnchorTicks == _rhythmSelection.AnchorTicks
                            || Math.Abs(interval.StartSecond - _rhythmSelection.StartSecond) < 0.01))
                    {
                        current = i;
                        break;
                    }
                }
            }
            int next = current < 0 ? (delta >= 0 ? 0 : count - 1) : current + delta;
            if (next < 0) next = 0;
            if (next >= count) next = count - 1;
            _rhythmKeyboardIndex = next;
            SelectRhythmInterval(_rhythmSemantics.Intervals[next], RhythmSelectionSource.Keyboard);
        }

        private bool RhythmTrackHasFocus()
        {
            return IsTimelineView && _chipFocus >= 0 && _chipFocus < _chipIds.Count
                && _chipIds[_chipFocus] == RhythmTimelineChipId;
        }

        private bool RhythmSubviewHasFocus()
        {
            return _tab == TabId.Hours && _hourView != RhythmViewTimeline
                && _chipFocus >= 0 && _chipFocus < _chipIds.Count
                && _chipIds[_chipFocus] == RhythmSubviewChipId;
        }

        private void MoveRhythmSubviewFocus(int dx, int dy)
        {
            if (_hourView == RhythmViewHours)
            {
                int hour = _hover < 0 ? 0 : _hover;
                hour = Math.Max(0, Math.Min(23, hour + dx));
                _hover = hour;
                Invalidate();
                return;
            }
            if (_hourView == RhythmViewMatrix)
            {
                int cell = _hover < 0 ? 0 : _hover;
                int row = cell / 24, col = cell % 24;
                col = Math.Max(0, Math.Min(23, col + dx));
                row = Math.Max(0, Math.Min(6, row + dy));
                _hover = row * 24 + col;
                Invalidate();
                return;
            }
            if (_hourView == RhythmViewCalendar && _calendarLayout != null)
            {
                int count = Math.Max(1, _calendarLayout.CalendarWeeks * 7);
                int index = _hover < 0 ? 0 : _hover;
                if (dx != 0) index += dx;
                if (dy != 0) index += dy * 7;
                index = Math.Max(0, Math.Min(count - 1, index));
                _hover = index;
                Invalidate();
            }
        }

        private void SyncRhythmSelection(RhythmDaySemantics semantics)
        {
            if (semantics == null || !_rhythmSelection.HasValue) return;
            if (_rhythmSelection.Date.Date != _insightDay.Date)
            {
                ClearRhythmSelectionState();
                return;
            }
            RhythmInterval match = semantics.Find(_rhythmSelection);
            if (match == null)
            {
                ClearRhythmSelectionState();
                return;
            }
            RhythmSelectionSource source = _rhythmSelection.Source;
            _rhythmSelection.Bind(match, source);
        }

        private void SyncRhythmHover(RhythmDaySemantics semantics)
        {
            if (!_rhythmHover.HasValue) return;
            if (semantics == null || _rhythmHover.Date.Date != _insightDay.Date)
            {
                _rhythmHover.Clear();
                return;
            }
            RhythmInterval match = semantics.Find(_rhythmHover);
            if (match == null) _rhythmHover.Clear();
            else _rhythmHover.Bind(match, _rhythmHover.Source);
        }

        private void SyncFlowCursorInterval(RhythmDaySemantics semantics)
        {
            if (semantics == null || _timelineDrag.CursorSec < 0)
            {
                _flowCursorInterval = null;
                return;
            }
            RhythmInterval at = semantics.At(_timelineDrag.CursorSec);
            _flowCursorInterval = at != null && (at.Kind == RhythmIntervalKind.Active
                || at.Kind == RhythmIntervalKind.ObservedIdle) ? at : null;
        }

        /// <summary>只有心流轨道的显式点击才反标；hover 永远不会升级成选择。</summary>
        private void SyncRhythmFlowCursorFromDrag()
        {
            RhythmInterval oldCursor = _flowCursorInterval;
            _flowCursorInterval = null;
            if (_rhythmSemantics == null || _timelineDrag.CursorSec < 0)
            {
                InvalidateRhythmFlowCursorRegions(oldCursor, null);
                return;
            }
            SyncFlowCursorInterval(_rhythmSemantics);
            InvalidateRhythmFlowCursorRegions(oldCursor, _flowCursorInterval);
        }

        private void InvalidateRhythmFlowCursorRegions(RhythmInterval oldCursor, RhythmInterval newCursor)
        {
            if (_insightLayout == null) { Invalidate(); return; }
            List<RectangleF> rects = new List<RectangleF>();
            AddRhythmRect(rects, _insightLayout.Timeline);
            CollectFlowCursorRowRects(rects, oldCursor);
            CollectFlowCursorRowRects(rects, newCursor);
            if (_insightLayout.FlowDetail.Width > 0f) AddRhythmRect(rects, _insightLayout.FlowDetail);
            InvalidateRhythmContentRects(rects);
        }

        private void CollectFlowCursorRowRects(List<RectangleF> rects, RhythmInterval interval)
        {
            if (interval == null || interval.Kind != RhythmIntervalKind.Active || _insightLayout == null) return;
            DayRecord day = Analysis.GetDay(_insightDay);
            int index = FindSessionIndex(day, interval.AnchorTicks);
            if (!_insightLayout.ShowSessions || index < 0 || index >= _insightLayout.SessionRows) return;
            float y = _insightLayout.Sessions.Y + 62f + index * RhythmTimelineLayout.SessionRowHeight;
            AddRhythmRect(rects, new RectangleF(_insightLayout.Sessions.X,
                y - 4f, _insightLayout.Sessions.Width, 26f));
        }

        private int RhythmHoverSignature()
        {
            if (!_rhythmHover.HasValue) return 0;
            unchecked
            {
                int h = (int)_rhythmHover.Kind + 1;
                h = h * 31 + (int)Math.Round(_rhythmHover.StartSecond);
                h = h * 31 + (int)Math.Round(_rhythmHover.EndSecond);
                return h;
            }
        }

        private void UpdateInsightTooltip()
        {
            string text = _rhythmHover.HasValue ? RhythmDetailText(_rhythmHover) : "";
            if (text == _insightToolTipText) return;
            _insightToolTipText = text;
            if (_insightToolTip == null) _insightToolTip = new System.Windows.Forms.ToolTip();
            try { _insightToolTip.SetToolTip(this, text); }
            catch { }
        }

        /// <summary>鼠标 hover 只更新临时状态，不升级为持久选择。</summary>
        private bool UpdateRhythmHover(PointF content)
        {
            if (!IsTimelineView || _rhythmSemantics == null || _insightLayout == null)
            {
                bool had = _rhythmHover.HasValue;
                _rhythmHover.Clear();
                UpdateInsightTooltip();
                return had;
            }
            PointF screenPoint = new PointF(content.X, content.Y);
            PointF p = content;
            RhythmInterval hit = null;
            RhythmSelectionSource source = RhythmSelectionSource.Timeline;
            if (!_insightLayout.Viewport.Contains(screenPoint))
            {
                bool had = _rhythmHover.HasValue;
                _rhythmHover.Clear();
                UpdateInsightTooltip();
                return had;
            }
            for (int i = 0; i < _rhythmSessionRowRects.Count; i++)
            {
                if (!_rhythmSessionRowRects[i].Contains(p)) continue;
                hit = i < _rhythmSessionRowAnchors.Count
                    ? _rhythmSemantics.FindByAnchor(RhythmIntervalKind.Active, _rhythmSessionRowAnchors[i]) : null;
                source = RhythmSelectionSource.SessionRow;
                break;
            }
            if (hit == null)
            {
                for (int i = 0; i < _rhythmGapRowRects.Count; i++)
                {
                    if (!_rhythmGapRowRects[i].Contains(p)) continue;
                    hit = i < _rhythmGapRowAnchors.Count
                        ? _rhythmSemantics.FindByAnchor(RhythmIntervalKind.ObservedIdle, _rhythmGapRowAnchors[i]) : null;
                    source = RhythmSelectionSource.GapRow;
                    break;
                }
            }
            if (hit == null && _rhythmTrackRect.Width > 0f && _rhythmTrackRect.Contains(p))
            {
                double second = (_rhythmTrackRect.Width <= 0f ? 0.0
                    : (p.X - _rhythmTrackRect.X) / _rhythmTrackRect.Width * RhythmDaySemantics.DaySeconds);
                hit = _rhythmSemantics.Hit(second, RhythmDaySemantics.DaySeconds / _rhythmTrackRect.Width);
            }
            bool changed = hit == null ? _rhythmHover.HasValue : !_rhythmHover.SameTarget(hit);
            if (!changed) return false;
            if (hit == null) _rhythmHover.Clear();
            else _rhythmHover.Bind(hit, source);
            UpdateInsightTooltip();
            return true;
        }

        private bool HandleRhythmSelectionClick(PointF point)
        {
            if (!IsTimelineView || _rhythmSemantics == null || _insightLayout == null) return false;
            PointF screenPoint = new PointF(point.X, point.Y);
            PointF p = point;
            if (!_insightLayout.Viewport.Contains(screenPoint)) return false;
            for (int i = 0; i < _rhythmSessionRowRects.Count; i++)
            {
                if (!_rhythmSessionRowRects[i].Contains(p)) continue;
                RhythmInterval hit = i < _rhythmSessionRowAnchors.Count
                    ? _rhythmSemantics.FindByAnchor(RhythmIntervalKind.Active, _rhythmSessionRowAnchors[i]) : null;
                if (hit != null) { SelectRhythmInterval(hit, RhythmSelectionSource.SessionRow); return true; }
            }
            for (int i = 0; i < _rhythmGapRowRects.Count; i++)
            {
                if (!_rhythmGapRowRects[i].Contains(p)) continue;
                RhythmInterval hit = i < _rhythmGapRowAnchors.Count
                    ? _rhythmSemantics.FindByAnchor(RhythmIntervalKind.ObservedIdle, _rhythmGapRowAnchors[i]) : null;
                if (hit != null) { SelectRhythmInterval(hit, RhythmSelectionSource.GapRow); return true; }
            }
            if (_rhythmTrackRect.Width > 0f && _rhythmTrackRect.Contains(p))
            {
                double second = (p.X - _rhythmTrackRect.X) / _rhythmTrackRect.Width * RhythmDaySemantics.DaySeconds;
                RhythmInterval hit = _rhythmSemantics.Hit(second,
                    RhythmDaySemantics.DaySeconds / _rhythmTrackRect.Width);
                if (hit != null) { SelectRhythmInterval(hit, RhythmSelectionSource.Timeline); return true; }
            }
            return false;
        }

        private void FocusRhythmSelectionInFlow()
        {
            if (!CanFocusRhythmSelectionInFlow()) return;
            int start = (int)Math.Floor(_rhythmSelection.StartSecond);
            int end = (int)Math.Ceiling(_rhythmSelection.EndSecond);
            if (end <= start) end = start + 1;
            if (_timelineDrag.FocusRange(start, end))
            {
                _flowViewCustom = true;
                _flowCursorInterval = null;
                Invalidate();
            }
        }

        private bool RhythmSelectionIntersectsFlow(out double from, out double to)
        {
            from = 0;
            to = 0;
            if (!_rhythmSelection.HasValue) return false;
            from = Math.Max(_rhythmSelection.StartSecond, _timelineDrag.StartSec);
            to = Math.Min(_rhythmSelection.EndSecond, _timelineDrag.EndSec);
            return to > from + 0.001;
        }

        /// <summary>当前时间线/心流游标的秒级局部失效；旧位置也必须进入脏区域。</summary>
        private void InvalidateInsightLiveRegions()
        {
            if (!IsTimelineView || _insightLayout == null) return;
            List<RectangleF> rects = new List<RectangleF>();
            if (_rhythmTrackRect.Width > 0f)
            {
                AddNowLineRects(rects, _lastNowLineSecond, _rhythmTrackRect, true);
                DateTime now = InsightNow();
                if (now.Date == _insightDay.Date)
                    AddNowLineRects(rects, (now - _insightDay).TotalSeconds, _rhythmTrackRect, true);
            }
            if (_timelineDrag.Track.Width > 0f)
            {
                AddFlowNowLineRects(rects, _lastFlowNowSecond);
                DateTime now = InsightNow();
                if (now.Date == _insightDay.Date)
                    AddFlowNowLineRects(rects, (now - _insightDay).TotalSeconds);
            }
            AddFutureSelectionEdgeRects(rects);
            InvalidateRhythmContentRects(rects);
        }

        /// <summary>
        /// Future 选择的起点随当前时间右移、终点固定在 24:00。整段失效太重，
        /// 但只刷当前线会留下旧起点描边；这里把旧/新起点之间的窄条一起失效。
        /// </summary>
        private void AddFutureSelectionEdgeRects(List<RectangleF> rects)
        {
            if (_rhythmTrackRect.Width <= 0f || !_rhythmSelection.HasValue
                || _rhythmSelection.Kind != RhythmIntervalKind.Future
                || _rhythmSelection.Date.Date != _insightDay.Date) return;
            DateTime now = InsightNow();
            if (now.Date != _insightDay.Date) return;
            double oldSecond = _rhythmSelection.StartSecond;
            double newSecond = (now - _insightDay).TotalSeconds;
            float oldX = _rhythmTrackRect.X + (float)(oldSecond / RhythmDaySemantics.DaySeconds * _rhythmTrackRect.Width);
            float newX = _rhythmTrackRect.X + (float)(newSecond / RhythmDaySemantics.DaySeconds * _rhythmTrackRect.Width);
            float left = Math.Max(_rhythmTrackRect.X, Math.Min(oldX, newX) - 3f);
            float right = Math.Min(_rhythmTrackRect.Right, Math.Max(oldX, newX) + 3f);
            if (right > left)
                AddRhythmRect(rects, new RectangleF(left, _rhythmTrackRect.Y - 2f,
                    right - left, _rhythmTrackRect.Height + 4f));
        }

        private void AddNowLineRects(List<RectangleF> rects, double second, RectangleF track, bool label)
        {
            if (second < 0 || second > RhythmDaySemantics.DaySeconds || track.Width <= 0f) return;
            float x = track.X + (float)(second / RhythmDaySemantics.DaySeconds * track.Width);
            AddRhythmRect(rects, new RectangleF(x - 5f, track.Y - 4f, 10f, track.Height + 8f));
            if (label)
                AddRhythmRect(rects, new RectangleF(
                    Math.Max(track.X, Math.Min(track.Right - 78f, x - 38f)),
                    track.Y + 2f, 78f, 18f));
        }

        private void AddFlowNowLineRects(List<RectangleF> rects, double second)
        {
            RectangleF track = _timelineDrag.Track;
            if (track.Width <= 0f || second < _timelineDrag.StartSec || second > _timelineDrag.EndSec) return;
            float x = track.X + (float)((second - _timelineDrag.StartSec)
                / Math.Max(1, _timelineDrag.SpanSec) * track.Width);
            AddRhythmRect(rects, new RectangleF(x - 5f, track.Y - 2f, 10f, track.Height + 4f));
        }

        private void PaintRhythmTimeline(Graphics g)
        {
            _segmentBars.Clear();
            _segmentHoverIndex.Build(_segmentBars);
            _rhythmIntervalHitRects.Clear();
            _rhythmIntervalHits.Clear();
            _rhythmSessionRowRects.Clear();
            _rhythmSessionRowAnchors.Clear();
            _rhythmGapRowRects.Clear();
            _rhythmGapRowAnchors.Clear();
            _lastNowLineSecond = -1.0;
            _lastFlowNowSecond = -1.0;
            _hoverDetail = "";
            DayRecord day = Analysis.GetDay(_insightDay);
            bool known = TimeInsights.HasTime(day);
            List<ActiveSession> gaps = TimeInsights.LongGaps(day, 15 * 60);
            List<ActiveSession> sessions = new List<ActiveSession>();
            if (day != null) foreach (ActiveSession s in day.Sessions) if (s.Seconds > 0) sessions.Add(s);

            DateTime now = InsightNow();
            RhythmDaySemantics semantics = RhythmDaySemantics.Build(_insightDay,
                day == null ? null : day.Sessions, day == null ? null : day.IdlePeriods, now);
            _rhythmSemantics = semantics;
            SyncRhythmSelection(semantics);
            SyncRhythmHover(semantics);
            SyncFlowCursorInterval(semantics);

            bool hasFlow = FlowBoard.Available && _flowData != null && _flowDataDay == _insightDay.Date
                && _flowData.HasData && _flowData.Report != null;
            float kpiHeight = MeasureInsightKpiHeight(g);
            float timelineHeight = _trackMode == 0 ? 140f : 190f;
            int sessionCount = day == null ? 0 : day.Sessions.Count;
            RhythmTimelineLayout layout = RhythmTimelineLayout.Compute(Cw, RhythmContentTop, PageBottom,
                _rhythmToolbarHeight, kpiHeight, timelineHeight,
                sessionCount, hasFlow, gaps.Count, _rhythmLayoutMode);
            _rhythmLayoutMode = layout.Mode;
            _insightLayout = layout;

            GraphicsState contentState = g.Save();
            try
            {
                g.SetClip(new RectangleF(0f, layout.Viewport.Y, Cx + Cw + 28f, layout.Viewport.Height),
                    CombineMode.Intersect);
                bool kpiVisible = false;
                for (int i = 0; i < layout.KpiCards.Length; i++)
                    kpiVisible |= ClipIntersects(g, layout.KpiCards[i]);
                if (kpiVisible) PaintInsightKpis(g, layout, day, known, sessions, gaps);
                if (ClipIntersects(g, layout.Timeline))
                    PaintInsightDayTrack(g, layout, day, known, sessions, semantics, now);
                if (layout.ShowSessions && ClipIntersects(g, layout.Sessions))
                    PaintInsightSessions(g, layout, day, sessions, semantics);
                if (layout.ShowGaps && ClipIntersects(g, layout.Gaps))
                    PaintInsightGaps(g, layout, day, gaps, known, semantics);
                if (layout.ShowFlow && ClipIntersects(g, layout.Flow))
                    PaintFlowBoard(g, layout);
            }
            finally
            {
                g.Restore(contentState);
            }
        }

        private float MeasureInsightKpiHeight(Graphics g)
        {
            float label = g.MeasureString("活跃时长", _fInsightBody).Height;
            float metric = g.MeasureString("123", _fInsightMetric).Height;
            float height = 10f + label + 7f + metric + 10f;
            return Math.Max(84f, height);
        }

        private void PaintInsightKpis(Graphics g, RhythmTimelineLayout layout, DayRecord day, bool known,
            List<ActiveSession> sessions, List<ActiveSession> gaps)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            string[] labels = { "活跃时长", "平均活跃段", "最长活跃段", "长空闲 ≥ 15 分钟" };
            double longest = 0;
            foreach (ActiveSession s in sessions) longest = Math.Max(longest, s.Seconds);
            string[] values = { known ? ActivityMonitor.FormatDuration(day.ActiveSeconds) : "无时间记录",
                day != null && day.Sessions.Count > 0 ? ActivityMonitor.FormatDuration(TimeInsights.MeanSession(day)) : "--",
                longest > 0 ? ActivityMonitor.FormatDuration(longest) : "--",
                known && (day.IdlePeriods.Count > 0 || day.IdleSeconds == 0) ? gaps.Count + " 段" : "未定位" };
            for (int i = 0; i < layout.KpiCards.Length; i++)
            {
                RectangleF card = layout.KpiCards[i];
                PaintCardBase(g, card.X, card.Y, card.Width, card.Height);
                AppText(g, labels[i], _fInsightBody, palette.InsightMuted,
                    new RectangleF(card.X + 14f, card.Y + 9f, card.Width - 28f, 20f), false);
                RectangleF value = new RectangleF(card.X + 14f, card.Y + 31f, card.Width - 28f,
                    Math.Max(24f, card.Height - 39f));
                PaintInsightMetricValue(g, values[i], value,
                    i == 3 ? palette.DataObservedIdle : palette.DataActive);
            }
        }

        private void PaintInsightDayTrack(Graphics g, RhythmTimelineLayout layout, DayRecord day, bool known,
            List<ActiveSession> sessions, RhythmDaySemantics semantics, DateTime now)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            RectangleF card = layout.Timeline;
            PaintCardBase(g, card.X, card.Y, card.Width, card.Height);
            bool compactCard = layout.TimelineCompact || card.Height < 110f;
            float headerHeight = compactCard ? Math.Max(18f, Math.Min(24f, card.Height * 0.5f)) : 50f;
            float detailReserve = card.Height >= 90f ? 21f : 0f;
            float axisReserve = compactCard ? 0f : 18f;
            float bottomReserve = 8f + axisReserve + detailReserve;
            float trackHeight = Math.Max(6f, card.Bottom - bottomReserve - (card.Y + headerHeight));
            RectangleF track = new RectangleF(card.X + 18f, card.Y + headerHeight, card.Width - 36f,
                trackHeight);
            _rhythmTrackRect = track;
            bool headerVisible = ClipIntersects(g, new RectangleF(card.X, card.Y, card.Width, headerHeight + 1f));
            bool trackVisible = ClipIntersects(g, track);
            if (headerVisible)
            {
                AppText(g, _insightDay.ToString("yyyy.MM.dd ddd") + " · 全天时间轴", _fInsightHeading, Ctext,
                    new RectangleF(card.X + 16f, card.Y + (compactCard ? 2f : 7f), card.Width - 32f,
                        compactCard ? 16f : 22f), false);
                if (!compactCard) PaintRhythmLegend(g, card);
            }
            string detail = !known ? "这一天尚无完整的可定位区间。空白不代表可以推断离开或休息。"
                : _trackMode == 0 ? "单击轨道/明细查看区间；方向键遍历；斜纹=无区间记录，空=尚未发生。"
                : "柱高=" + TrackModeUnit() + " · 按当日最强段归一；斜纹=无记录，空=尚未发生。";
            if (trackVisible)
            {
                using (SolidBrush b = new SolidBrush(Cbg)) g.FillRectangle(b, track);
                if (semantics != null)
                {
                    PaintRhythmStates(g, semantics, track, _trackMode > 0);
                    if (_trackMode > 0 && day != null)
                        PaintTrackIntensity(g, day, sessions, track, ref detail);
                    PaintInsightNowLine(g, track, now);
                    PaintInsightFlowCursorLine(g, track);
                }
                for (int h = 0; h <= 24; h++)
                {
                    float tx = track.X + track.Width * h / 24f;
                    using (Pen tick = new Pen(h % 3 == 0 ? palette.ChartGrid : palette.ChartTrack,
                        h % 3 == 0 ? 1.2f : 0.8f))
                        g.DrawLine(tick, tx, track.Bottom - (h % 3 == 0 ? 8 : 4), tx, track.Bottom);
                }
                if (!compactCard)
                    for (int h = 0; h <= 24; h += 3)
                        AppText(g, h.ToString("00") + ":00", _fInsightSmall, palette.ChartText,
                            new RectangleF(Math.Max(track.X, Math.Min(track.Right - 40f, track.X + track.Width * h / 24f - 20f)),
                                track.Bottom + 2f, 44f, 16f), false);
            }

            string shown;
            if (_rhythmHover.HasValue) shown = RhythmDetailText(_rhythmHover);
            else if (_rhythmSelection.HasValue) shown = RhythmDetailText(_rhythmSelection);
            else if (_timelineDrag.CursorSec >= 0)
                shown = "心流游标 " + RhythmClock(_timelineDrag.CursorSec)
                    + (_flowCursorInterval == null ? " · 无匹配活跃/空闲记录" : " · " + RhythmKindName(_flowCursorInterval.Kind));
            else if (layout.DetailsSummaryOnly && !(_trackMode > 0 && _hover >= 0))
            {
                double longestSession = 0;
                for (int i = 0; i < sessions.Count; i++) longestSession = Math.Max(longestSession, sessions[i].Seconds);
                shown = "活跃段明细已收起 · 共 " + sessions.Count + " 段 · 最长 "
                    + (longestSession > 0 ? ActivityMonitor.FormatDuration(longestSession) : "--");
            }
            else shown = detail;
            if (!_rhythmHover.HasValue && !_rhythmSelection.HasValue && semantics != null && semantics.Anomalies.Count > 0)
                shown += " · 数据异常 " + semantics.Anomalies.Count + " 处";
            _hoverDetail = shown;
            Color detailInk = _rhythmHover.HasValue || _rhythmSelection.HasValue ? palette.Text : palette.InsightMuted;
            if (card.Height >= 90f)
                AppText(g, shown, _fInsightSmall, detailInk,
                    new RectangleF(card.X + 18f, card.Bottom - 21f, card.Width - 36f, 18f), false);

            // 复合焦点：整个轨道只登记一个 Tab 停靠点，内部用左右方向键遍历区间。
            _chipLedger.Add(RhythmTimelineChipId, track);
        }

        private void PaintRhythmLegend(Graphics g, RectangleF card)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            string[] labels = { "活跃", "观测空闲", "无区间记录", "尚未发生" };
            Color[] inks = { palette.DataActive, palette.DataObservedIdle,
                palette.DataUnrecorded, palette.DataFuture };
            float x = card.X + 16f;
            float y = card.Y + 27f;
            for (int i = 0; i < labels.Length; i++)
            {
                RectangleF swatch = new RectangleF(x, y + 4f, 7f, 7f);
                using (SolidBrush fill = new SolidBrush(inks[i])) g.FillRectangle(fill, swatch);
                if (i == 2)
                {
                    using (Pen hatch = new Pen(palette.DataUnrecordedHatch, 0.8f))
                    {
                        GraphicsState st = g.Save();
                        try
                        {
                            g.SetClip(swatch, CombineMode.Intersect);
                            for (float sx = swatch.Left - 4f; sx < swatch.Right; sx += 3f)
                                g.DrawLine(hatch, sx, swatch.Bottom, sx + swatch.Height, swatch.Top);
                        }
                        finally { g.Restore(st); }
                    }
                }
                else if (i == 3)
                {
                    using (Pen edge = new Pen(palette.ChartGrid, 0.8f) { DashStyle = DashStyle.Dash })
                        g.DrawRectangle(edge, swatch.X, swatch.Y, swatch.Width, swatch.Height);
                }
                AppText(g, labels[i], _fInsightSmall, palette.ChartText,
                    new RectangleF(x + 11f, y, 80f, 18f), false);
                x += 11f + g.MeasureString(labels[i], _fInsightSmall).Width + 14f;
            }
            if (_trackMode > 0)
            {
                string mode = "柱高=" + TrackModeUnit() + " · 按当日最强段归一";
                float modeW = g.MeasureString(mode, _fInsightSmall).Width;
                if (x + modeW < card.Right - 16f)
                    AppText(g, mode, _fInsightSmall, palette.InsightMuted,
                        new RectangleF(x, y, modeW + 4f, 18f), false);
            }
        }

        private void PaintRhythmStates(Graphics g, RhythmDaySemantics semantics, RectangleF track, bool backgroundOnly)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            for (int i = 0; i < semantics.Intervals.Count; i++)
            {
                RhythmInterval interval = semantics.Intervals[i];
                bool barLayer = interval.Kind == RhythmIntervalKind.Active
                    || interval.Kind == RhythmIntervalKind.ObservedIdle;
                bool isSelected = _rhythmSelection.SameTarget(interval);
                bool isHovered = _rhythmHover.SameTarget(interval);
                if (backgroundOnly && barLayer)
                {
                    if (!isSelected && !isHovered) continue;
                    float bx = track.X + (float)(interval.StartSecond / RhythmDaySemantics.DaySeconds * track.Width);
                    float bw = Math.Max(1f, (float)((interval.EndSecond - interval.StartSecond)
                        / RhythmDaySemantics.DaySeconds * track.Width));
                    RectangleF barRect = new RectangleF(bx, track.Y, bw, track.Height);
                    using (Pen border = new Pen(isSelected ? palette.InteractionSelected : palette.InteractionHover, 1.4f))
                        g.DrawRectangle(border, barRect.X + 0.5f, barRect.Y + 1f,
                            Math.Max(1f, barRect.Width - 1f), Math.Max(1f, barRect.Height - 2f));
                    continue;
                }
                float x = track.X + (float)(interval.StartSecond / RhythmDaySemantics.DaySeconds * track.Width);
                float w = Math.Max(1f, (float)((interval.EndSecond - interval.StartSecond)
                    / RhythmDaySemantics.DaySeconds * track.Width));
                RectangleF rect = new RectangleF(x, track.Y, w, track.Height);
                _rhythmIntervalHitRects.Add(rect);
                _rhythmIntervalHits.Add(interval);

                if (interval.Kind == RhythmIntervalKind.Active)
                {
                    using (SolidBrush b = new SolidBrush(palette.DataActive)) g.FillRectangle(b, rect);
                }
                else if (interval.Kind == RhythmIntervalKind.ObservedIdle)
                {
                    using (SolidBrush b = new SolidBrush(palette.DataObservedIdle)) g.FillRectangle(b, rect);
                }
                else if (interval.Kind == RhythmIntervalKind.Unrecorded)
                {
                    using (SolidBrush b = new SolidBrush(palette.DataUnrecorded)) g.FillRectangle(b, rect);
                    // 低成本斜纹：避免在 2K 宽度上铺满高密度 hatch，只保留可辨识的稀疏纹理。
                    using (Pen hatch = new Pen(palette.DataUnrecordedHatch, 0.8f))
                    {
                        GraphicsState st = g.Save();
                        try
                        {
                            g.SetClip(rect, CombineMode.Intersect);
                            for (float sx = rect.Left - rect.Height; sx < rect.Right; sx += 22f)
                                g.DrawLine(hatch, sx, rect.Bottom, sx + rect.Height, rect.Top);
                        }
                        finally { g.Restore(st); }
                    }
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(palette.DataFuture)) g.FillRectangle(b, rect);
                }

                if (isSelected)
                {
                    using (Pen border = new Pen(palette.InteractionSelected, 2.2f))
                        g.DrawRectangle(border, rect.X + 1f, rect.Y + 2f,
                            Math.Max(1f, rect.Width - 2f), Math.Max(1f, rect.Height - 4f));
                    using (SolidBrush top = new SolidBrush(palette.InteractionSelected))
                        g.FillRectangle(top, rect.X + 1f, rect.Y + 1f,
                            Math.Max(1f, rect.Width - 2f), 2f);
                }
                else if (isHovered)
                {
                    using (Pen border = new Pen(palette.InteractionHover, 1f))
                        g.DrawRectangle(border, rect.X + 0.5f, rect.Y + 1f,
                            Math.Max(1f, rect.Width - 1f), Math.Max(1f, rect.Height - 2f));
                }
            }
        }

        private void PaintInsightNowLine(Graphics g, RectangleF track, DateTime now)
        {
            if (now.Date != _insightDay.Date) return;
            double second = (now - _insightDay).TotalSeconds;
            if (second < 0 || second > RhythmDaySemantics.DaySeconds) return;
            InsightSemanticColors palette = InsightSemanticColors.Current;
            _lastNowLineSecond = second;
            float x = track.X + (float)(second / RhythmDaySemantics.DaySeconds * track.Width);
            using (Pen nowPen = new Pen(palette.TimelineNow, 1.25f) { DashStyle = DashStyle.Dash })
                g.DrawLine(nowPen, x, track.Y, x, track.Bottom);
            string label = "现在 " + now.ToString("HH:mm");
            float labelW = g.MeasureString(label, _fInsightSmall).Width + 10f;
            float labelX = Math.Max(track.X + 2f, Math.Min(track.Right - labelW - 2f, x - labelW / 2f));
            RectangleF pill = new RectangleF(labelX, track.Y + 2f, labelW, 17f);
            using (GraphicsPath path = RoundedRect(pill.X, pill.Y, pill.Width, pill.Height, 5f))
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(205, palette.Background))) g.FillPath(fill, path);
            using (Pen edge = new Pen(Color.FromArgb(100, palette.TimelineNow), 0.8f))
            using (GraphicsPath outline = RoundedRect(pill.X, pill.Y, pill.Width, pill.Height, 5f))
                g.DrawPath(edge, outline);
            AppText(g, label, _fInsightSmall, palette.TimelineNow, pill, true);
        }

        private void PaintInsightFlowCursorLine(Graphics g, RectangleF track)
        {
            if (_timelineDrag.CursorSec < 0 || _timelineDrag.CursorSec > TimelineWindow.DaySeconds) return;
            InsightSemanticColors palette = InsightSemanticColors.Current;
            float x = track.X + _timelineDrag.CursorSec * track.Width / TimelineWindow.DaySeconds;
            using (Pen cursor = new Pen(Color.FromArgb(215, palette.TimelineCursor), 1.4f) { DashStyle = DashStyle.Dot })
                g.DrawLine(cursor, x, track.Y, x, track.Bottom);
            using (SolidBrush dot = new SolidBrush(palette.TimelineCursor)) g.FillEllipse(dot, x - 3f, track.Y + 1f, 6f, 6f);
            string label = "心流 " + RhythmClock(_timelineDrag.CursorSec);
            float labelW = g.MeasureString(label, _fInsightSmall).Width + 8f;
            float labelX = Math.Max(track.X + 2f, Math.Min(track.Right - labelW - 2f, x - labelW / 2f));
            RectangleF pill = new RectangleF(labelX, track.Bottom - 19f, labelW, 16f);
            using (GraphicsPath path = RoundedRect(pill.X, pill.Y, pill.Width, pill.Height, 4f))
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(205, palette.Background))) g.FillPath(fill, path);
            AppText(g, label, _fInsightSmall, palette.TimelineCursor, pill, true);
        }

        private void PaintInsightSessions(Graphics g, RhythmTimelineLayout layout, DayRecord day,
            List<ActiveSession> sessions, RhythmDaySemantics semantics)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            RectangleF card = layout.Sessions;
            PaintCardBase(g, card.X, card.Y, card.Width, card.Height);
            float pad = 14f;
            AppText(g, "活跃段明细", _fInsightHeading, Ctext,
                new RectangleF(card.X + pad, card.Y + 7f, Math.Max(40f, card.Width - pad * 2f), 22f), false);

            float timeW = Math.Max(72f, g.MeasureString("00:00:00", _fInsightTime).Width + 10f);
            float durationW = 96f;
            float measuredTableW = timeW * 2f + 24f + durationW;
            float innerW = card.Width - pad * 2f;
            float minTableW = measuredTableW + 8f;
            float tableMax = Math.Max(minTableW, Math.Min(560f, innerW - 320f));
            float tableW = layout.BinsRight
                ? LayoutFrame.Clamp(card.Width * 0.42f, minTableW, tableMax)
                : innerW;
            float endX = card.X + pad + tableW * 0.34f;
            float tableRight = card.X + pad + tableW;
            AppText(g, "开始", _fInsightSmall, palette.ChartText, new RectangleF(card.X + pad, card.Y + 40f, timeW, 18f), false);
            AppText(g, "结束", _fInsightSmall, palette.ChartText, new RectangleF(endX, card.Y + 40f, timeW, 18f), false);
            AppText(g, "持续时长", _fInsightSmall, palette.ChartText,
                new RectangleF(tableRight - durationW, card.Y + 40f, durationW, 18f), true);

            int count = day == null ? 0 : day.Sessions.Count;
            int startIndex = 0;
            for (int i = 0; i < layout.SessionRows; i++)
            {
                int index = startIndex + i;
                if (index >= count || day.Sessions[index] == null) continue;
                ActiveSession s = day.Sessions[index];
                float rowY = card.Y + 62f + i * RhythmTimelineLayout.SessionRowHeight;
                bool selected = IsRhythmSelected(RhythmIntervalKind.Active, s.Start.Ticks);
                bool hovered = IsRhythmHovered(RhythmIntervalKind.Active, s.Start.Ticks);
                bool flowCursor = IsFlowCursorHighlight(RhythmIntervalKind.Active, s.Start.Ticks);
                if (selected || hovered || flowCursor)
                {
                    RectangleF row = new RectangleF(card.X + pad - 3f, rowY - 3f, tableW + 3f, 24f);
                    Color rowInk = flowCursor && !selected ? palette.TimelineCursor : palette.InteractionSelected;
                    using (GraphicsPath path = RoundedRect(row.X, row.Y, row.Width, row.Height, 5f))
                    {
                        using (SolidBrush fill = new SolidBrush(Color.FromArgb(selected ? 34 : flowCursor ? 30 : 16, rowInk)))
                            g.FillPath(fill, path);
                        if (selected || flowCursor)
                            using (Pen edge = new Pen(Color.FromArgb(selected ? 150 : 120, rowInk), 1f))
                                g.DrawPath(edge, path);
                    }
                }
                _rhythmSessionRowRects.Add(new RectangleF(card.X + pad, rowY - 3f, tableW, 24f));
                _rhythmSessionRowAnchors.Add(s.Start.Ticks);
                AppText(g, s.Start.ToString("HH:mm:ss"), _fInsightTime, palette.Text,
                    new RectangleF(card.X + pad, rowY, timeW, 20f), false);
                AppText(g, s.End.ToString("HH:mm:ss"), _fInsightTime, palette.Text,
                    new RectangleF(endX, rowY, timeW, 20f), false);
                AppText(g, ActivityMonitor.FormatDuration(s.Seconds), _fInsightTime, palette.Text,
                    new RectangleF(tableRight - durationW, rowY, durationW, 20f), true);
            }
            if (count == 0)
                AppText(g, "暂无会话记录", _fInsightBody, palette.InsightMuted,
                    new RectangleF(card.X + pad, card.Y + 62f, tableW, 20f), false);

            int[] bins = ReportDesign.SegmentBins(sessions);
            float binsX = layout.BinsRight ? card.X + pad + tableW + 12f : card.X + pad;
            float binsY = layout.BinsRight ? card.Y + 62f : card.Y + 62f + layout.SessionRows * RhythmTimelineLayout.SessionRowHeight + 8f;
            float binsW = layout.BinsRight ? Math.Max(40f, card.Right - pad - binsX) : card.Width - pad * 2f;
            if (layout.BinsRight)
            {
                using (Pen divider = new Pen(palette.ChartGrid))
                    g.DrawLine(divider, binsX - 8f, card.Y + 40f, binsX - 8f, card.Bottom - 20f);
                AppText(g, "段长分布", _fInsightSmall, palette.ChartText,
                    new RectangleF(binsX, card.Y + 40f, binsW, 18f), false);
                PaintSegmentBinsVertical(g, binsX, binsY, Math.Max(40f, binsW), card.Bottom - 21f, bins, sessions.Count);
            }
            else
                PaintSegmentBins(g, binsX, binsY, binsW, bins, sessions.Count);
            int shownRows = Math.Min(layout.SessionRows, count);
            string caption = count == 0 ? "段长分档 · 暂无连续段"
                : "当前展示 " + shownRows + " 段，共 " + count + " 段 · 短段占比 "
                    + ReportDesign.ShortShare(bins[0], sessions.Count);
            float captionY = layout.BinsRight ? card.Bottom - 21f : binsY + SegmentBinHeight + 4f;
            AppText(g, caption, _fInsightSmall, palette.InsightMuted,
                new RectangleF(card.X + pad, captionY, card.Width - pad * 2f, 18f), false);
        }

        private void PaintInsightGaps(Graphics g, RhythmTimelineLayout layout, DayRecord day,
            List<ActiveSession> gaps, bool known, RhythmDaySemantics semantics)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            RectangleF card = layout.Gaps;
            PaintCardBase(g, card.X, card.Y, card.Width, card.Height);
            float pad = 14f;
            AppText(g, "最长空档 · 观测空闲 Top 3", _fInsightHeading, Ctext,
                new RectangleF(card.X + pad, card.Y + 7f, card.Width - pad * 2f, 22f), false);
            float timeW = Math.Max(108f, g.MeasureString("00:00 — 00:00", _fInsightTime).Width + 8f);
            float durationW = 88f;
            float rowTop = card.Y + 38f;
            if (gaps.Count == 0)
            {
                AppText(g, "暂无已定位的 15 分钟以上空闲", _fInsightBody, palette.InsightMuted,
                    new RectangleF(card.X + pad, rowTop + 2f, card.Width - pad * 2f, 20f), false);
            }
            else
            {
                double maxGap = gaps[0].Seconds > 0 ? gaps[0].Seconds : 1;
                for (int i = 0; i < Math.Min(3, gaps.Count); i++)
                {
                    float y = rowTop + i * 30f;
                    bool selected = IsRhythmSelected(RhythmIntervalKind.ObservedIdle, gaps[i].Start.Ticks);
                    bool hovered = IsRhythmHovered(RhythmIntervalKind.ObservedIdle, gaps[i].Start.Ticks);
                    bool flowCursor = IsFlowCursorHighlight(RhythmIntervalKind.ObservedIdle, gaps[i].Start.Ticks);
                    if (selected || hovered || flowCursor)
                    {
                        RectangleF row = new RectangleF(card.X + pad - 3f, y - 3f,
                            card.Width - pad * 2f + 3f, 24f);
                        Color rowInk = flowCursor && !selected ? palette.TimelineCursor : palette.InteractionSelected;
                        using (GraphicsPath path = RoundedRect(row.X, row.Y, row.Width, row.Height, 5f))
                        {
                            using (SolidBrush fill = new SolidBrush(Color.FromArgb(selected ? 30 : flowCursor ? 28 : 14, rowInk)))
                                g.FillPath(fill, path);
                            if (selected || flowCursor)
                                using (Pen edge = new Pen(Color.FromArgb(selected ? 125 : 105, rowInk), 1f))
                                    g.DrawPath(edge, path);
                        }
                    }
                    _rhythmGapRowRects.Add(new RectangleF(card.X + pad, y - 3f, card.Width - pad * 2f, 24f));
                    _rhythmGapRowAnchors.Add(gaps[i].Start.Ticks);
                    AppText(g, gaps[i].Start.ToString("HH:mm") + " — " + gaps[i].End.ToString("HH:mm"),
                        _fInsightTime, palette.DataObservedIdle, new RectangleF(card.X + pad, y, timeW, 20f), false);
                    float barX = card.X + pad + timeW + 8f;
                    float barW = card.Width - pad * 2f - timeW - durationW - 16f;
                    if (barW > 16f)
                    {
                        RectangleF track = new RectangleF(barX, y + 7f, barW, 6f);
                        using (SolidBrush b = new SolidBrush(palette.ChartTrack)) g.FillRectangle(b, track);
                        using (GraphicsPath p = RoundedRect(track.X, track.Y, Math.Max(2f,
                            (float)(track.Width * gaps[i].Seconds / maxGap)), track.Height, 3))
                        using (SolidBrush b = new SolidBrush(palette.DataObservedIdle)) g.FillPath(b, p);
                    }
                    AppText(g, ActivityMonitor.FormatDuration(gaps[i].Seconds), _fInsightTime, palette.DataObservedIdle,
                        new RectangleF(card.Right - pad - durationW, y, durationW, 20f), true);
                }
            }

            double observedSeconds = day == null ? 0 : day.ActiveSeconds + day.IdleSeconds;
            string activeShare = observedSeconds > 0
                ? (100.0 * day.ActiveSeconds / observedSeconds).ToString("0", CultureInfo.InvariantCulture) + "%"
                : "--";
            string restText = known ? gaps.Count + " 次" : "--";
            float pillW = (card.Width - pad * 2f - 8f) / 2f;
            float pillY = card.Bottom - 82f;
            PaintCardBase(g, card.X + pad, pillY, pillW, 54f);
            AppText(g, "观测活跃占比", _fInsightSmall, palette.ChartText,
                new RectangleF(card.X + pad + 8f, pillY + 4f, pillW - 16f, 16f), false);
            PaintInsightMetricValue(g, activeShare,
                new RectangleF(card.X + pad + 8f, pillY + 19f, pillW - 16f, 30f), palette.DataActive);
            PaintCardBase(g, card.X + pad + pillW + 8f, pillY, pillW, 54f);
            string restLabel = pillW >= 170f ? "长空闲次数 · ≥15 分钟" : "长空闲 · ≥15 分钟";
            AppText(g, restLabel, _fInsightSmall, palette.ChartText,
                new RectangleF(card.X + pad + pillW + 16f, pillY + 4f, pillW - 16f, 16f), false);
            PaintInsightMetricValue(g, restText,
                new RectangleF(card.X + pad + pillW + 16f, pillY + 19f, pillW - 16f, 30f), palette.DataObservedIdle);
            string fullNote = "锁屏不计空闲；空白可能是未采集。活跃占比不含未观测时间。";
            string shortNote = "锁屏不计空闲；空白可能未采集。";
            float noteW = card.Width - pad * 2f;
            string note = g.MeasureString(fullNote, _fInsightSmall).Width <= noteW
                ? fullNote : shortNote;
            AppText(g, note, _fInsightSmall, palette.InsightMuted,
                new RectangleF(card.X + pad, card.Bottom - 22f, noteW, 18f), false);
        }

        private void PaintInsightMetricValue(Graphics g, string text, RectangleF rect, Color color)
        {
            if (string.IsNullOrEmpty(text) || rect.Width <= 2f || rect.Height <= 2f) return;
            bool hasDigit = false;
            for (int i = 0; i < text.Length; i++) if (char.IsDigit(text[i])) { hasDigit = true; break; }
            if (!hasDigit)
            {
                AppText(g, text, _fInsightHeading, InsightSemanticColors.Current.DisabledText, rect, false);
                return;
            }

            List<string> parts = new List<string>();
            List<bool> number = new List<bool>();
            int start = 0;
            bool current = char.IsDigit(text[0]) || text[0] == '.' || text[0] == ',';
            for (int i = 1; i < text.Length; i++)
            {
                bool next = char.IsDigit(text[i]) || text[i] == '.' || text[i] == ',';
                if (next == current) continue;
                parts.Add(text.Substring(start, i - start));
                number.Add(current);
                start = i;
                current = next;
            }
            parts.Add(text.Substring(start));
            number.Add(current);

            Font metric = _fInsightMetric;
            float total = 0f;
            for (int i = 0; i < parts.Count; i++)
                total += g.MeasureString(parts[i], number[i] ? metric : _fInsightUnit).Width;
            if (total > rect.Width)
            {
                metric = _fInsightMetricCompact;
                total = 0f;
                for (int i = 0; i < parts.Count; i++)
                    total += g.MeasureString(parts[i], number[i] ? metric : _fInsightUnit).Width;
            }
            if (total > rect.Width)
            {
                string clipped = TextFit.Ellipsis(g, text, metric, rect.Width);
                AppText(g, clipped, metric, color, rect, false);
                return;
            }

            float baseline = rect.Y + FontAscent(g, metric) + 2f;
            float x = rect.X;
            for (int i = 0; i < parts.Count; i++)
            {
                Font font = number[i] ? metric : _fInsightUnit;
                Color ink = number[i] ? color : Csub;
                float top = baseline - FontAscent(g, font);
                using (SolidBrush brush = new SolidBrush(ink))
                using (StringFormat format = StringFormat.GenericTypographic)
                    g.DrawString(parts[i], font, brush, x, top, format);
                x += g.MeasureString(parts[i], font).Width;
            }
        }

        private static float FontAscent(Graphics g, Font font)
        {
            float line = font.FontFamily.GetLineSpacing(font.Style);
            if (line <= 0f) return font.GetHeight(g) * 0.8f;
            return font.GetHeight(g) * font.FontFamily.GetCellAscent(font.Style) / line;
        }

        private PointF InsightMouse()
        {
            return MouseContent();
        }

        /// <summary>局部绘制时跳过与真实裁剪区域不相交的卡片，避免 GDI 裁剪“假装省掉”仍执行全部构建。</summary>
        private static bool ClipIntersects(Graphics g, RectangleF rect)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return false;
            return g.VisibleClipBounds.IntersectsWith(rect);
        }

        /// <summary>宽窗口右侧的四条纵向段长进度：标签左侧、次数右侧、进度条在下方。</summary>
        private void PaintSegmentBinsVertical(Graphics g, float x, float y, float width, float bottom, int[] bins, int total)
        {
            if (width <= 4f || bottom <= y + 8f) return;
            InsightSemanticColors palette = InsightSemanticColors.Current;
            int denom = Math.Max(1, total);
            string[] names = ReportDesign.SegmentBinNames;
            float available = bottom - y - 4f;
            float rowH = Math.Min(46f, Math.Max(20f, available / 4f));
            for (int i = 0; i < 4 && i < bins.Length; i++)
            {
                float rowY = y + i * rowH;
                float countX = x + Math.Max(0f, width - 64f);
                float labelW = Math.Max(40f, countX - x - 8f);
                SegmentText(g, names[i], _fInsightSmall, palette.ChartText,
                    new RectangleF(x, rowY, labelW, 16f), false);
                AppText(g, bins[i] + " 次", _fInsightBody, palette.Text,
                    new RectangleF(countX, rowY, 64f, 16f), true);
                RectangleF track = new RectangleF(x, rowY + rowH - 8f, width, 4f);
                using (SolidBrush b = new SolidBrush(palette.ChartTrack)) g.FillRectangle(b, track);
                float fillWidth = track.Width * bins[i] / denom;
                if (bins[i] > 0 && fillWidth < 2f) fillWidth = 2f;
                if (bins[i] <= 0) fillWidth = 0f;
                using (SolidBrush fill = new SolidBrush(i == 0 ? palette.InsightHighlight : palette.InteractionSelected))
                    g.FillRectangle(fill, track.X, track.Y, fillWidth, track.Height);
            }
        }

        /// <summary>段长分档的紧凑标签:格子放不下完整标签时使用,与 ReportDesign.SegmentBinNames 一一对应。</summary>
        internal static readonly string[] SegmentBinCompactNames = { "<5分", "5–30分", "30–60分", "≥60分" };
        /// <summary>分档格的内边距,以及标签行、次数行、进度条之间的最小竖向留白。</summary>
        internal const float SegmentBinPad = 8f;
        internal const float SegmentBinRowGap = 3f;
        internal const float SegmentBinHeight = 53f;

        /// <summary>上一帧段长分档格的实际文字与进度条边界(内容坐标),供离屏测试断言三行互不重叠。</summary>
        private readonly List<RectangleF> _segmentBinLabelRects = new List<RectangleF>();
        private readonly List<RectangleF> _segmentBinValueRects = new List<RectangleF>();
        private readonly List<RectangleF> _segmentBinBarRects = new List<RectangleF>();
        private readonly List<RectangleF> _segmentBinCellRects = new List<RectangleF>();
        private readonly List<string> _segmentBinLabels = new List<string>();

        /// <summary>
        /// 段长分档:四枚格子上下排布,上行小字标签,中行加粗次数,底部进度条;
        /// 分档阈值与短段占比与报告页共用 ReportDesign。标签独占整行宽度,
        /// 完整标签放不下时换紧凑标签,仍放不下再省略号截断,文字之间不会再左右相撞。
        /// </summary>
        private void PaintSegmentBins(Graphics g, float x, float y, float width, int[] bins, int total)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            string[] names = ReportDesign.SegmentBinNames;
            int denom = Math.Max(1, total);
            float gap = 6f, cellW = (width - gap * 3f) / 4f, cellH = SegmentBinHeight;
            float inner = Math.Max(0f, cellW - SegmentBinPad * 2f);
            _segmentBinLabelRects.Clear(); _segmentBinValueRects.Clear(); _segmentBinBarRects.Clear();
            _segmentBinCellRects.Clear(); _segmentBinLabels.Clear();
            using (StringFormat measure = new StringFormat(StringFormat.GenericTypographic))
            {
                measure.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
                for (int i = 0; i < 4; i++)
                {
                    float cx = x + i * (cellW + gap);
                    using (GraphicsPath path = RoundedRect(cx, y, cellW, cellH, 7))
                    {
                        using (SolidBrush fill = new SolidBrush(palette.ChartTrack)) g.FillPath(fill, path);
                        using (Pen edge = new Pen(palette.ChartGrid)) g.DrawPath(edge, path);
                    }
                    string label = names[i];
                    if (g.MeasureString(label, _fAxis, PointF.Empty, measure).Width + 1f > inner) label = SegmentBinCompactNames[i];
                    RectangleF labelRect = new RectangleF(cx + SegmentBinPad, y + 6, inner, 16);
                    RectangleF valueRect = new RectangleF(cx + SegmentBinPad, labelRect.Bottom + 2, inner, 18);
                    RectangleF barRect = new RectangleF(cx + SegmentBinPad, valueRect.Bottom + SegmentBinRowGap, inner, 3);
                    SegmentText(g, label, _fAxis, palette.ChartText, labelRect, false);
                    SegmentText(g, bins[i] + " 次", _fH2, palette.Text, valueRect, false);
                    using (SolidBrush trackBrush = new SolidBrush(palette.ChartTrack)) g.FillRectangle(trackBrush, barRect);
                    float fillWidth = inner * bins[i] / denom;
                    if (bins[i] > 0 && fillWidth < 2f) fillWidth = 2f;
                    if (bins[i] <= 0) fillWidth = 0f;
                    using (SolidBrush fill = new SolidBrush(i == 0 ? palette.InsightHighlight : palette.InteractionSelected))
                        g.FillRectangle(fill, barRect.X, barRect.Y, fillWidth, barRect.Height);
                    _segmentBinCellRects.Add(new RectangleF(cx, y, cellW, cellH));
                    _segmentBinLabelRects.Add(labelRect);
                    _segmentBinValueRects.Add(valueRect);
                    _segmentBinBarRects.Add(barRect);
                    _segmentBinLabels.Add(label);
                }
            }
        }

        /// <summary>与 AppText 相同的单行省略绘制,但用 GenericTypographic,和上面的实测宽度同一口径。</summary>
        private static void SegmentText(Graphics g, string text, Font font, Color color, RectangleF rect, bool right)
        {
            if (rect.Width <= 0) return;
            using (SolidBrush brush = new SolidBrush(color))
            using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.FormatFlags |= StringFormatFlags.NoWrap;
                format.Trimming = StringTrimming.EllipsisCharacter;
                format.Alignment = right ? StringAlignment.Far : StringAlignment.Near;
                format.LineAlignment = StringAlignment.Center;
                g.DrawString(text, font, brush, rect, format);
            }
        }

        private void PaintPeriods(Graphics g, List<ActiveSession> periods, RectangleF track, Color color, string label, ref string detail)
        {
            PointF mouse = InsightMouse();
            foreach (ActiveSession s in periods)
            {
                double from = Math.Max(0, (s.Start - _insightDay).TotalSeconds);
                double until = Math.Min(86400, (s.End - _insightDay).TotalSeconds);
                if (until <= from) continue;
                RectangleF rect = new RectangleF(track.X + (float)(from / 86400 * track.Width), track.Y,
                    Math.Max(1, (float)((until - from) / 86400 * track.Width)), track.Height);
                using (SolidBrush b = new SolidBrush(color)) g.FillRectangle(b, rect);
                if (rect.Contains(mouse)) detail = label + "  " + s.Start.ToString("HH:mm:ss") + " — " + s.End.ToString("HH:mm:ss") + "  ·  " + ActivityMonitor.FormatDuration(s.Seconds);
            }
        }

        /// <summary>
        /// 连续段强度(原「时段分布 · 连续段」):每段一根柱,柱高与颜色 = 该段强度,按**当日**最强段归一。
        /// 口径跟随轨道模式:击键 APM / 点击 CPM / 段长分钟。观测空闲以底部橙线标出。
        /// </summary>
        private void PaintTrackIntensity(Graphics g, DayRecord record, List<ActiveSession> sessions, RectangleF track, ref string detail)
        {
            DateTime dayStart = _insightDay.Date;
            foreach (ActiveSession idle in record.IdlePeriods)
            {
                double from = Math.Max(0, (idle.Start - dayStart).TotalSeconds);
                double until = Math.Min(86400, (idle.End - dayStart).TotalSeconds);
                if (until <= from) continue;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(170, Corange)))
                    g.FillRectangle(b, track.X + (float)(from / 86400 * track.Width), track.Bottom - 3,
                        Math.Max(1, (float)((until - from) / 86400 * track.Width)), 3);
            }

            int metric = _trackMode - 1;   // 0 击键 / 1 点击 / 2 段长
            double[] rates = new double[sessions.Count];
            // 归一化下限跟随单位:击键/点击用 1 次/分兜底;段长用 1 秒折分钟兜底。
            double maxRate = metric == 2 ? 1.0 / 60.0 : 1;
            for (int i = 0; i < sessions.Count; i++)
            {
                ActiveSession session = sessions[i];
                double keys = 0, clicks = 0;
                if (metric != 2)
                {
                    for (int h = 0; h < 24; h++)
                    {
                        DateTime hs = record.Date.AddHours(h), he = hs.AddHours(1);
                        DateTime from = session.Start > hs ? session.Start : hs, to = session.End < he ? session.End : he;
                        double overlap = (to - from).TotalSeconds; if (overlap <= 0) continue;
                        if (record.ActiveHours[h] > 0)
                        {
                            keys += record.HourKeys[h] * overlap / record.ActiveHours[h];
                            clicks += record.HourClicks[h] * overlap / record.ActiveHours[h];
                        }
                    }
                }
                rates[i] = metric == 2 ? session.Seconds / 60.0
                    : session.Seconds > 0 ? (metric == 1 ? clicks : keys) / session.Seconds * 60 : 0;
                maxRate = Math.Max(maxRate, rates[i]);
            }

            float plotH = track.Height - 6f;
            Color low = ArtTheme.Composite(Ccyan, 64, Ccard);
            for (int i = 0; i < sessions.Count; i++)
            {
                ActiveSession session = sessions[i];
                double startSeconds = Math.Max(0, (session.Start - dayStart).TotalSeconds);
                double endSeconds = Math.Min(86400, (session.End - dayStart).TotalSeconds);
                float x = track.X + (float)(startSeconds / 86400 * track.Width);
                float w = Math.Max(2, (float)(endSeconds / 86400 * track.Width) - (float)(startSeconds / 86400 * track.Width));
                float ratio = (float)Math.Max(0, Math.Min(1, rates[i] / maxRate));
                float height = ratio <= 0 ? 3 : 4 + ratio * (plotH - 4);
                float top = track.Bottom - 4 - height;
                Color color = ArtTheme.Mix(low, Ccyan, (float)Math.Sqrt(ratio));
                using (GraphicsPath path = RoundedRect(x, top, w, height, 2))
                {
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(i == _hover ? 250 : 215, color))) g.FillPath(fill, path);
                    if (i == _hover) using (Pen edge = new Pen(Color.FromArgb(200, Ctext), 1f)) g.DrawPath(edge, path);
                }
                // 命中区覆盖整条轨道高度且至少 8px 宽:短段与零强度段都能悬停到。
                float hitW = Math.Max(w, 8f);
                _segmentBars.Add(new RectangleF(x + w / 2 - hitW / 2, track.Y, hitW, track.Height));
                if (i == _hover)
                {
                    string strength = metric == 2
                        ? "占当日最长段 " + (100.0 * rates[i] / maxRate).ToString("0", CultureInfo.InvariantCulture) + "%"
                        : (int)Math.Round(rates[i]) + (metric == 1 ? " 点击/分" : " 击键/分");
                    detail = "连续段  " + session.Start.ToString("HH:mm") + "–" + session.End.ToString("HH:mm")
                        + "  ·  持续 " + ActivityMonitor.FormatDuration(session.Seconds) + "  ·  " + strength;
                    _hoverDetail = detail;
                }
            }
            _segmentHoverIndex.Build(_segmentBars);

        }

        // ---------------------------------------------------------------- 3 · 活跃日历

        private void InsightText(Graphics g, string text, float x, float y, float width, Font font, Color color)
        { AppText(g, text, font, color, new RectangleF(x, y, width, 24), false); }

        private Color Heat(double value, double maximum, bool known)
        {
            if (!known) return Cbg;
            if (ThemeArt.Active) return value <= 0 || maximum <= 0 ? HeatScale.Zero : HeatScale.At(value / maximum);
            if (value <= 0 || maximum <= 0) return ArtTheme.Mix(Ccard, Ctext, 0.12);
            double fraction = Math.Sqrt(Math.Min(1, value / maximum));
            return ArtTheme.Mix(Ccard2, Cgreen, 0.2 + 0.8 * fraction);
        }

        private bool CalendarKnown(DayRecord day)
        {
            return _calendarMetric == 0 ? TimeInsights.HasTime(day) : day != null && !day.IsEmpty;
        }

        private void EnsureCalendarCache(DateTime first, DateTime last)
        {
            long revision = StatsRevision.Value;
            if (_calendarDayCache != null && _calendarCacheRevision == revision
                && _calendarCacheSpan == _calendarSpan && _calendarCacheMetric == _calendarMetric
                && _calendarCacheFirst == first && _calendarCacheLast == last)
                return;
            int count = Math.Max(1, (int)(last - first).TotalDays + 1);
            _calendarDayCache = new DayRecord[count];
            _calendarKnownCache = new bool[count];
            _calendarValueCache = new double[count];
            for (int i = 0; i < count; i++)
            {
                DateTime date = first.AddDays(i);
                DayRecord day = Analysis.GetDay(date);
                _calendarDayCache[i] = day;
                _calendarKnownCache[i] = CalendarKnown(day);
                _calendarValueCache[i] = !_calendarKnownCache[i] ? 0
                    : _calendarMetric == 0 ? day.ActiveSeconds : day.Keys;
            }
            CalendarCacheBuilds++;
            _calendarCacheRevision = revision;
            _calendarCacheSpan = _calendarSpan;
            _calendarCacheMetric = _calendarMetric;
            _calendarCacheFirst = first;
            _calendarCacheLast = last;
        }

        private void PaintRhythmCalendar(Graphics g)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            StatsDateRange span = StatsTimeRangeResolver.Resolve(CalendarSpans[_calendarSpan], DateTime.Today);
            RhythmSubviewLayout layout = _calendarLayout;
            if (layout == null) layout = PrepareCalendarLayout();
            DateTime last = span.LastInclusive;
            int weeks = Math.Max(1, layout.CalendarWeeks);
            DateTime first = last.AddDays(-(weeks * 7 - 1));
            DateTime monday = StatsTimeRangeResolver.WeekStart(first);
            int columns = layout.CalendarColumns;
            float cell = layout.CalendarCell;
            float gap = layout.CalendarGap;
            float cardTop = layout.Card.Y;
            float cardH = layout.Card.Height;
            float gridX = layout.CalendarGridX;
            float gridY = layout.CalendarGridY;
            _insightCalendarMonday = monday;
            _insightCalendarFirst = first;
            _insightCalendarLast = last;
            _insightCalendarColumns = columns;
            _insightCalendarX = gridX;
            _insightCalendarY = gridY;
            _insightCalendarCell = cell;
            _insightCalendarGap = gap;
            _insightCalendarGeometryValid = true;

            EnsureCalendarCache(first, last);
            double maximum = 0, total = 0; int knownDays = 0, activeDays = 0, anomalies = 0;
            int bestStreak = 0, streak = 0, weekendKnown = 0, weekendActive = 0;
            double[] weekdaySum = new double[7];
            for (int i = 0; i < _calendarDayCache.Length; i++)
            {
                DateTime d = first.AddDays(i);
                DayRecord day = _calendarDayCache[i];
                if (!_calendarKnownCache[i]) { streak = 0; continue; }
                double value = _calendarValueCache[i];
                maximum = Math.Max(maximum, value); total += value; knownDays++;
                if (value > 0) { activeDays++; streak++; if (streak > bestStreak) bestStreak = streak; } else streak = 0;
                int weekday = ((int)d.DayOfWeek + 6) % 7;
                weekdaySum[weekday] += value;
                if (weekday >= 5) { weekendKnown++; if (value > 0) weekendActive++; }
                if (DailySignal.Get(d).High) anomalies++;
            }

            PaintCardBase(g, Cx, cardTop, Cw, cardH);
            _chipLedger.Add(RhythmSubviewChipId, new RectangleF(Cx, cardTop, Cw, cardH));
            bool showChips = cardH >= 150f && Cw >= 760f;
            float headerTextW = showChips ? Math.Max(80f, Cw - 590f) : Math.Max(80f, Cw - 36f);
            string title = first.ToString("yyyy.MM.dd") + " — " + last.ToString("yyyy.MM.dd");
            if (layout.CalendarLimited) title += " · 窗口限制 · 当前近 " + weeks + " 周";
            if (layout.CalendarCompact)
                AppText(g, title, _fInsightHeading, Ctext,
                    new RectangleF(Cx + 18, cardTop + 3, headerTextW, 16), false);
            else
                InsightText(g, title, Cx + 18, cardTop + 12, headerTextW, _fInsightHeading, Ctext);
            if (cardH >= 130f)
                AppText(g, (layout.CalendarLimited
                        ? "窗口宽度不足，已自动降级 · 点击日期查看单日时间轴"
                        : StatsTimeRangeResolver.Label(CalendarSpans[_calendarSpan]) + " 滚动 · 点击日期查看单日时间轴"),
                    _fInsightBody, palette.InsightMuted,
                    new RectangleF(Cx + 18, cardTop + 32, headerTextW, 18), false);

            if (showChips)
            {
                string totalText = _calendarMetric == 0 ? "累计活跃  " + ActivityMonitor.FormatDuration(total) : "累计击键  " + Analysis.FmtCount((long)total);
                string[] chipTexts = {
                    totalText,
                    "活跃 " + activeDays + " 天 / 记录 " + knownDays + " 天",
                    "异常 " + anomalies + " 天" };
                // 异常天数是警示语义:0 天不是异常,不能继续用橙色,否则页面上永远挂着一个假警报。
                Color[] chipInks = { palette.DataActive, palette.Text,
                    anomalies > 0 ? palette.DataObservedIdle : palette.InsightMuted };
                float chipW = Math.Min(166f, Math.Max(80f, (Cw - 52f) / 3f));
                float chipX = Cx + Cw - 3 * (chipW + 8) - 14, chipY = cardTop + 4f;
                for (int i = 0; i < chipTexts.Length; i++)
                {
                    RectangleF pill = new RectangleF(chipX + i * (chipW + 8), chipY, chipW, 28);
                    using (GraphicsPath path = RoundedRect(pill.X, pill.Y, pill.Width, pill.Height, 8))
                    {
                        using (SolidBrush fill = new SolidBrush(Color.FromArgb(14, Ctext))) g.FillPath(fill, path);
                        using (Pen pen = new Pen(Color.FromArgb(30, Ctext))) g.DrawPath(pen, path);
                    }
                    AppText(g, chipTexts[i], _fSmall, chipInks[i],
                        new RectangleF(pill.X + 10, pill.Y + 5, chipW - 20, 18), false);
                }
            }

            PointF mouse = InsightMouse();
            string detail = "";
            string[] weekdayNames = { "一", "二", "三", "四", "五", "六", "日" };
            if (cell >= 12f)
                for (int row = 0; row < 7; row++)
                    InsightText(g, weekdayNames[row], gridX - 20, gridY + row * (cell + gap) + cell / 2 - 8, 20, _fAxis, palette.ChartText);

            string lastMonth = "";
            float lastMonthLabelX = float.MinValue;
            int dayIndex = 0;
            int focusDay = RhythmSubviewHasFocus() ? Math.Max(0, _hover) : -1;
            for (DateTime d = first; d <= last; d = d.AddDays(1), dayIndex++)
            {
                int offset = (int)(d - monday).TotalDays;
                int column = offset / 7;
                if (column >= columns) break;
                RectangleF rect = new RectangleF(gridX + column * (cell + gap), gridY + offset % 7 * (cell + gap), cell, cell);
                if ((d.Day == 1 || d == first) && !layout.CalendarCompact)
                {
                    string month = d.ToString("M月");
                    float labelX = gridX + (offset / 7) * (cell + gap);
                    // 区间首月只剩几天时不抢下一月的标签位置；标签间距不足时跳过。
                    bool partialFirst = d == first && first.Day > 7;
                    if (!partialFirst && month != lastMonth && labelX >= lastMonthLabelX + 34f)
                    {
                        InsightText(g, month, labelX, gridY - 18, 46, _fAxis, palette.ChartText);
                        lastMonth = month;
                        lastMonthLabelX = labelX;
                    }
                }
                DayRecord day = _calendarDayCache[dayIndex];
                bool known = _calendarKnownCache[dayIndex];
                double value = _calendarValueCache[dayIndex];
                using (GraphicsPath path = RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, 2))
                using (SolidBrush b = new SolidBrush(Heat(value, maximum, known))) g.FillPath(b, path);
                DailySignal signal = DailySignal.Get(d);
                if (signal.High) using (Pen anomaly = new Pen(palette.DataObservedIdle, 1.6f)) g.DrawRectangle(anomaly, rect.X - 1, rect.Y - 1, rect.Width + 2, rect.Height + 2);
                if (d == DateTime.Today)
                {
                    using (Pen glow = new Pen(Color.FromArgb(70, palette.TimelineNow), 4f)) g.DrawRectangle(glow, rect.X - 2, rect.Y - 2, rect.Width + 4, rect.Height + 4);
                    using (Pen todayPen = new Pen(palette.TimelineNow, 2.2f)) g.DrawRectangle(todayPen, rect.X - 1, rect.Y - 1, rect.Width + 2, rect.Height + 2);
                }
                if (!known) using (Pen p = new Pen(palette.DataUnrecordedHatch)) g.DrawLine(p, rect.Left + 2, rect.Bottom - 2, rect.Right - 2, rect.Top + 2);
                bool hovered = rect.Contains(mouse);
                bool focused = dayIndex == focusDay;
                if (hovered)
                    using (Pen p = new Pen(palette.InteractionHover, 2f)) g.DrawRectangle(p, rect.X - 1, rect.Y - 1, rect.Width + 2, rect.Height + 2);
                if (focused)
                    using (Pen p = new Pen(InsightSemanticColors.Current.InteractionFocus, 2f))
                        g.DrawRectangle(p, rect.X - 2, rect.Y - 2, rect.Width + 4, rect.Height + 4);
                if (hovered || focused)
                {
                    detail = d.ToString("yyyy-MM-dd ddd") + "  ·  点击查看单日时间轴  ·  " + (!known ? "无记录" : _calendarMetric == 0
                        ? ActivityMonitor.FormatDuration(value) : Analysis.FmtCount((long)value) + " 次击键");
                    if (signal.High) detail += " · 击键" + signal.Note;
                }
            }
            _hoverDetail = detail;

            float detailY = gridY + 7 * (cell + gap) - gap + (cell >= 12f ? 14f : 3f);
            if (detailY + 14f <= cardTop + cardH)
                InsightText(g, detail.Length > 0 ? detail : "斜线=无记录 · 颜色越浓=数值越高 · 橙框=历史异常 · 蓝框=今天", Cx + 18, detailY, Cw - 36, _fSmall, palette.InsightMuted);
            int busiest = 0;
            for (int i = 1; i < 7; i++) if (weekdaySum[i] > weekdaySum[busiest]) busiest = i;
            if (knownDays > 0 && cardH >= 130f && detailY + 26f + 16f <= cardTop + cardH)
            {
                string weekend = weekendKnown > 0 ? (weekendActive * 100 / weekendKnown) + "%" : "--";
                InsightText(g, "最长连续 " + bestStreak + " 天 · 周末活跃率 " + weekend + " · 主力 " + weekdayNames[busiest],
                    Cx + 18, detailY + 26, Cw - 36, _fBody, palette.DataActive);
            }

            if (layout.ShowCalendarSummary && layout.CalendarSummaryHeight > 0f)
                PaintCalendarSummary(g, layout.CalendarSummaryY, layout.CalendarSummaryHeight, total, knownDays,
                    activeDays, bestStreak, weekendKnown, weekendActive, weekdayNames, busiest);
        }

        /// <summary>摘要卡用的紧凑时长:超过 100 小时不再带分钟,避免 1072 宽下压到相邻列。</summary>
        private static string SummaryDuration(double seconds)
        {
            int total = (int)Math.Round(Math.Max(0, seconds));
            int hours = total / 3600, minutes = (total % 3600) / 60;
            if (hours >= 100) return hours + " 时";
            return hours > 0 ? hours + " 时 " + minutes.ToString("00", CultureInfo.InvariantCulture) + " 分"
                : minutes.ToString(CultureInfo.InvariantCulture) + " 分";
        }

        /// <summary>日历下方的摘要卡:四项区间指标 + (高度足够时) 12 个月活跃柱。</summary>
        private void PaintCalendarSummary(Graphics g, float y, float h, double total, int knownDays, int activeDays,
            int bestStreak, int weekendKnown, int weekendActive, string[] weekdayNames, int busiest)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            PaintCardBase(g, Cx, y, Cw, h);
            bool keys = _calendarMetric == 1;
            InsightText(g, "区间摘要", Cx + 18, y + 9, 240, _fH2, palette.Text);
            InsightText(g, keys ? "累计击键 · 月度活跃" : "累计活跃 · 月度活跃", Cx + Cw - 260, y + 12, 240, _fAxis, palette.InsightMuted);

            string[] labels = { keys ? "累计击键" : "累计活跃", "日均", "最长连续", "活跃覆盖" };
            string[] values =
            {
                keys ? Analysis.FmtCount((long)total) : SummaryDuration(total),
                knownDays > 0 ? (keys ? Analysis.FmtCount((long)(total / knownDays)) : SummaryDuration(total / knownDays)) : "--",
                bestStreak + " 天",
                knownDays > 0 ? (activeDays * 100 / knownDays) + "%" : "--"
            };
            string[] notes =
            {
                "记录 " + knownDays + " 天",
                "按有记录日计",
                weekendKnown > 0 ? "周末活跃 " + (weekendActive * 100 / weekendKnown) + "%" : "周末暂无样本",
                "主力 " + weekdayNames[busiest]
            };
            float gap = 16f;
            float tileW = (Cw - 36f - gap * 3f) / 4f;
            for (int i = 0; i < 4; i++)
            {
                float x = Cx + 18f + i * (tileW + gap);
                InsightText(g, labels[i], x, y + 34, tileW, _fSmall, palette.ChartText);
                InsightText(g, values[i], x, y + 52, tileW, _fNum2, i == 0 ? palette.TimelineNow : palette.Text);
                if (h >= 110f) InsightText(g, notes[i], x, y + 78, tileW, _fAxis, palette.ChartText);
            }

            if (h < 190f) return;
            // 月度活跃柱:只画今年已经过去的月份,缺失月留空槽。一次遍历快照,不再按月重复扫描全史。
            DateTime today = DateTime.Today;
            double[] months = new double[12];
            DateTime yearStart = new DateTime(today.Year, 1, 1);
            foreach (DayRecord day in Store.SnapshotHistory())
            {
                if (day == null || day.Date < yearStart || day.Date > today) continue;
                months[day.Date.Month - 1] += keys ? day.Keys : day.ActiveSeconds;
            }
            double peak = 1;
            for (int m = 0; m < 12; m++) if (months[m] > peak) peak = months[m];
            float chartTop = y + 108f, chartBottom = y + h - 30f;
            float chartH = Math.Max(30f, chartBottom - chartTop);
            float chartX = Cx + 70f, chartW = Cw - 100f;
            float slot = chartW / 12f;
            using (Pen baseline = new Pen(palette.ChartGrid)) g.DrawLine(baseline, chartX, chartBottom, chartX + chartW, chartBottom);
            for (int m = 0; m < 12; m++)
            {
                float bx = chartX + m * slot + slot * 0.22f;
                float bw = slot * 0.56f;
                float bh = (float)(chartH * months[m] / peak);
                if (months[m] > 0 && bh < 3f) bh = 3f;
                using (GraphicsPath bar = RoundedRect(bx, chartBottom - bh, bw, Math.Max(0.1f, bh), 4))
                using (SolidBrush fill = new SolidBrush(months[m] > 0
                    ? ArtTheme.Mix(palette.InteractionSelected, palette.InsightHighlight, m / 11f)
                    : palette.ChartTrack))
                    g.FillPath(fill, bar);
                InsightText(g, (m + 1) + "月", chartX + m * slot, chartBottom + 6, slot, _fAxis, palette.ChartText);
            }
            InsightText(g, keys ? "击键" : "时长", Cx + 18, chartTop + chartH / 2 - 8, 46, _fAxis, palette.ChartText);
        }
    }
}
