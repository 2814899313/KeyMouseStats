// ============================================================================
//  KeyMouseStats v3 · Rhythm.cs
//
//  「时间洞察」一级页:合并原「时段分布」与「使用洞察」。
//    0 24h 分布   —— 24 小时柱(击键 / 点击 / 活跃时长) + 6 档统一范围
//    1 作息矩阵   —— 按星期平均(多指标 · 6 档范围) / 按具体日期(近 7 天逐日对比 · 下钻)
//    2 单日时间轴 —— 活跃/空闲轨道或连续段强度柱 · 分页明细 · 段长分档 · 最长空档 · FlowBoard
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
        /// <summary>活跃段明细翻页 1060 上一页 / 1061 下一页。</summary>
        internal const int RhythmSessionPageChipBase = 1060;
        /// <summary>活跃日历指标 1070 活跃时长 / 1071 击键次数。</summary>
        internal const int RhythmCalendarMetricChipBase = 1070;
        /// <summary>活跃日历跨度 1080..1082:近3月 / 近半年 / 全年。</summary>
        internal const int RhythmCalendarSpanChipBase = 1080;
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
        private int _calendarMetric, _sessionPage;
        private int _calendarSpan = -1;   // 0 近3个月 1 近半年 2 全年,-1 按数据量自动
        private DateTime _insightDay = DateTime.Today;
        private bool _insightCalendarGeometryValid;
        private DateTime _insightCalendarMonday, _insightCalendarFirst, _insightCalendarLast;
        private float _insightCalendarX, _insightCalendarY, _insightCalendarCell, _insightCalendarGap;
        private int _insightCalendarColumns;
        /// <summary>单日时间轴能回看的最早一天,与「本地记录 365 天」一致。</summary>
        internal const int InsightHistoryDays = 364;
        private const int SessionPageSize = 3;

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
            if (id == RhythmDayChipBase) { StepInsightDay(-1); return; }
            if (id == RhythmDayChipBase + 1) { StepInsightDay(0); return; }
            if (id == RhythmDayChipBase + 2) { StepInsightDay(1); return; }
            if (id == RhythmSessionPageChipBase) { _sessionPage = Math.Max(0, _sessionPage - 1); return; }
            if (id == RhythmSessionPageChipBase + 1) { _sessionPage++; return; }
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
            _sessionPage = 0;
            _hover = -1;
            _hoverDetail = "";
            PrepareFlowData(true);
        }

        /// <summary>日历格 / 逐日矩阵行 → 下钻到这一天的单日时间轴。</summary>
        private void DrillToDay(DateTime day)
        {
            _insightDay = day.Date > DateTime.Today ? DateTime.Today : day.Date;
            _hourView = RhythmViewTimeline;
            _sessionPage = 0;
            _hover = -1;
            _hoverDetail = "";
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

        private void PaintRhythm(Graphics g)
        {
            if (_hourView < 0 || _hourView >= RhythmViewCount) _hourView = RhythmViewHours;
            _insightCalendarGeometryValid = false;
            PaintRhythmBar(g);
            if (_hourView == RhythmViewHours) PaintRhythmHours(g);
            else if (_hourView == RhythmViewMatrix) PaintRhythmMatrix(g);
            else if (_hourView == RhythmViewTimeline) PaintRhythmTimeline(g);
            else PaintRhythmCalendar(g);
        }

        /// <summary>统一单行控制栏:左 4 枚视图胶囊,中部按需指标,右侧随视图换范围/日期控件。</summary>
        private void PaintRhythmBar(Graphics g)
        {
            PaintSegmentGroup(g, Cx, 98, RhythmViewTrayWidth, RhythmViewNames, RhythmViewIds, _hourView, false);
            float mid = Cx + RhythmViewTrayWidth + 10f;
            float right = Cx + Cw;
            if (_hourView == RhythmViewHours || _hourView == RhythmViewMatrix)
            {
                PaintSegmentGroup(g, mid, 98, 192, RhythmMetricNames, RhythmMetricIds, _hourMetric, false);
                if (_hourView == RhythmViewMatrix && _matrixMode == 1)
                    AppText(g, "近7天 · 逐日对比", _fSmall, FilterInkColor(), new RectangleF(mid + 200, 98, right - mid - 200, 32), true);
                else
                    PaintStatsRangeChips(g, mid + 200, 100, StatsTimeRangeResolver.PrimaryOrder,
                        StatsRangeAt(_hourRange), RhythmRangeChipBase, right, true);
            }
            else if (_hourView == RhythmViewTimeline)
            {
                PaintSegmentGroup(g, mid, 98, 264, RhythmTrackModeNames, RhythmTrackModeIds, _trackMode, false);
                float stepW = 64, stepGap = 6;
                float stepLeft = right - (stepW * 3 + stepGap * 2);
                PaintStepChip(g, new RectangleF(stepLeft, 99, stepW, StepChipHeight), "前一天", CanStepInsight(-1), RhythmDayChipBase);
                PaintStepChip(g, new RectangleF(stepLeft + stepW + stepGap, 99, stepW, StepChipHeight), "回今天", _insightDay != DateTime.Today, RhythmDayChipBase + 1);
                PaintStepChip(g, new RectangleF(stepLeft + (stepW + stepGap) * 2, 99, stepW, StepChipHeight), "后一天", CanStepInsight(1), RhythmDayChipBase + 2);
            }
            else
            {
                PaintSegmentGroup(g, mid, 98, 168, RhythmCalendarMetricNames, RhythmCalendarMetricIds, _calendarMetric, false);
                float spanW = 84, spanGap = 6;
                float spanLeft = right - (spanW * CalendarSpans.Length + spanGap * (CalendarSpans.Length - 1));
                for (int i = 0; i < CalendarSpans.Length; i++)
                    PaintToggleChip(g, new RectangleF(spanLeft + i * (spanW + spanGap), 99, spanW, ToggleChipHeight),
                        RhythmCalendarSpanNames[i], _calendarSpan == i, RhythmCalendarSpanChipBase + i);
            }
        }

        /// <summary>24h 柱与作息矩阵共用的主卡片。绘制与悬停命中都从这里取,随 ElasticH 拉伸。</summary>
        private RectangleF HourChartRect()
        {
            return new RectangleF(Cx, 150, Cw, 350f + ElasticH);
        }

        /// <summary>矩阵网格边界:按星期 7 行标签窄;按日期左列放日期、右列放当日合计。</summary>
        private static void MatrixGrid(RectangleF card, bool byDate, out float left, out float right, out float top, out float bottom)
        {
            left = card.X + (byDate ? 96f : 52f);
            right = card.Right - (byDate ? 116f : 16f);
            top = card.Y + 70f;
            bottom = card.Bottom - 30f;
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
                return "颜色越亮越活跃 · 柱高为数值 · " + StatsTimeRangeResolver.RangeNote(StatsRangeAt(_hourRange)) + " · 悬停看该时段明细";
            if (_hourView == RhythmViewMatrix)
                return _matrixMode == 1
                    ? "行为近 7 个自然日，列为 0–23 点 · 斜线=无记录或尚未到来 · 点击日期查看单日时间轴"
                    : "行为周一至周日，列为 0–23 点 · " + HourRangeName() + (_hourRange == 0 ? "（进行中）" : " · 按有记录日平均 · 与 24h 分布同一日期集合") + " · 悬停看平均值";
            if (_hourView == RhythmViewTimeline)
                return "活跃不等于专注 · 空白可能未采集 · "
                    + (_trackMode > 0 ? "柱高=" + TrackModeUnit() + "(按当日最强段归一) · " : "")
                    + "导出 " + _insightDay.ToString("yyyy-MM-dd") + " 的时间区间";
            int span = _calendarSpan < 0 ? 2 : _calendarSpan;
            return StatsTimeRangeResolver.Label(CalendarSpans[span]) + " 滚动窗口 · 斜线=无记录 · 橙框=历史异常 · 点击日期查看单日时间轴";
        }

        // ---------------------------------------------------------------- 0 · 24h 分布

        private void PaintRhythmHours(Graphics g)
        {
            long[] vals = HourValues(HourDays());
            RectangleF card = HourChartRect();
            string rangeName = HourRangeName();
            PaintCard(g, card.X, card.Y, card.Width, card.Height,
                _hourMetric == 2 ? "各时段活跃时长 · " + rangeName + " · 纵轴为分钟 · 颜色越亮越活跃"
                    : _hourMetric == 0 ? "各时段击键分布 · " + rangeName + " · 颜色越亮越活跃"
                    : "各时段点击分布 · " + rangeName + " · 颜色越亮越活跃");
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

            string[] t1 = { "最忙时段", "活跃小时", "峰值/小时", "深夜占比 0-6点" };
            if (_hourMetric == 2) { t1[1] = "有活动时段"; t1[2] = "峰值时段时长"; }
            string[] t2 = {
                peakV > 0 ? string.Format("{0:00}:00–{1:00}:00", peak, (peak + 1) % 24) : "--",
                active + (_hourMetric == 2 ? " 个" : " 小时"),
                _hourMetric == 2 ? ActivityMonitor.FormatDuration(peakV) : Analysis.FmtCount(peakV),
                nightPct };
            PaintHourStatCards(g, t1, t2, 514f + ElasticH);
        }

        private long[] HourValues(IEnumerable<DayRecord> days)
        {
            if (_hourMetric != 2) return _hourMetric == 0 ? Analysis.SumHourKeys(days) : Analysis.SumHourClicks(days);
            double[] seconds = new double[24];
            foreach (DayRecord day in days) for (int h = 0; h < 24; h++) seconds[h] += day.ActiveHours[h];
            long[] vals = new long[24];
            for (int h = 0; h < 24; h++) vals[h] = (long)Math.Round(seconds[h]);
            return vals;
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
            float tileW = (Cw - 3 * 16) / 4f;
            for (int i = 0; i < 4; i++)
            {
                float x = Cx + i * (tileW + 16);
                PaintCardBase(g, x, y, tileW, 62);
                using (SolidBrush b = new SolidBrush(Csub))
                    g.DrawString(titles[i], _fSmall, b, x + 16, y + 8);
                using (SolidBrush b = new SolidBrush(Ctext))
                    g.DrawString(values[i], _fNum2, b, x + 16, y + 24);
            }
        }

        private void PaintHourBars(Graphics g, RectangleF rect, long[] vals)
        {
            // 柱子视图没有自己的悬停明细;不清空的话从其他子视图切过来后 Ctrl+C 会复制上一段旧明细。
            _hoverDetail = "";
            float left = rect.X + 50, right = rect.X + rect.Width - 16;
            float top = rect.Y + 38, bottom = rect.Y + rect.Height - 28;
            float ph = bottom - top, pw = right - left;

            long max = 10;
            foreach (long v in vals) if (v > max) max = v;
            double dmax, stepY;
            AxisScale.Nice(max, 4, true, out dmax, out stepY);

            for (int i = 0; i <= 4; i++)
            {
                float gy = bottom - ph * i / 4f;
                using (Pen pen = new Pen(Color.FromArgb(13, Ctext)))
                {
                    if (i != 0) pen.DashStyle = DashStyle.Dash;
                    g.DrawLine(pen, left, gy, right, gy);
                }
                using (SolidBrush b = new SolidBrush(Csub))
                {
                    double labelValue = stepY * i;
                    string t = _hourMetric == 2
                        ? (labelValue / 60.0).ToString("0.#", CultureInfo.InvariantCulture)
                        : AxisScale.Label(labelValue);
                    SizeF sz = g.MeasureString(t, _fAxis);
                    g.DrawString(t, _fAxis, b, left - sz.Width - 6, gy - sz.Height / 2);
                }
            }

            float slot = pw / 24f;
            float barW = slot * 0.58f;
            double grow = Entrance();   // 1.8.0:入场时柱子从基线生长
            for (int i = 0; i < 24; i++)
            {
                float bx = left + slot * i + (slot - barW) / 2;
                float bh = (float)(vals[i] / dmax) * ph * (float)grow;
                bool isNow = i == DateTime.Now.Hour;
                bool isHover = i == _hover;
                double frac = max > 0 ? Math.Max(0, Math.Min(1, vals[i] / (double)max)) : 0;

                // 柱高就是数值,颜色深浅跟着高度走:低频深灰蓝,峰值荧光蓝,悬停青色。
                Color c;
                if (isHover) c = Ccyan;
                else if (vals[i] <= 0) c = Color.FromArgb(70, Csub);
                else
                {
                    c = ArtTheme.Mix(Color.FromArgb(90, Csub), Cblue, (float)Math.Sqrt(frac));
                    if (frac > 0.82) c = ArtTheme.Mix(c, Ccyan, (float)((frac - 0.82) / 0.18));
                }
                using (GraphicsPath p = RoundedRect(bx, bottom - Math.Max(bh, 2), barW, Math.Max(bh, 2), 3))
                {
                    using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
                    if (isNow)
                    {
                        using (Pen outline = new Pen(Color.FromArgb(110, Ctext), 1f))
                            g.DrawPath(outline, p);
                    }
                }

                if (i % 3 == 0)
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(220, Ctext)))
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
                    using (SolidBrush b = new SolidBrush(Ccard2))
                        g.FillPath(b, bp);
                    using (Pen pen = new Pen(Color.FromArgb(50, Ctext)))
                        g.DrawPath(pen, bp);
                }
                using (SolidBrush b = new SolidBrush(Csub))
                    g.DrawString(l1, _fSmall, b, bx + 10, by + 4);
                using (SolidBrush b = new SolidBrush(Ctext))
                    g.DrawString(l2, _fBody, b, bx + 10, by + 19);
            }
        }

        // ---------------------------------------------------------------- 1 · 作息矩阵

        private void PaintRhythmMatrix(Graphics g)
        {
            RectangleF card = HourChartRect();
            if (_matrixMode == 1) { PaintDateMatrix(g, card); return; }

            // 按星期矩阵与 24h 分布必须使用完全相同的日期集合(均包含今天)。
            StatsDateRange bounds = HourMatrixBounds();
            HourProfile.Result profile = HourProfile.BuildRange(Store.SnapshotHistory(), _hourMetric,
                bounds.StartInclusive, bounds.LastInclusive);
            PaintHourMatrix(g, card, profile);

            // 统计卡:矩阵视角换成「工作日 vs 周末」的对照,不再复述全天分布。
            string[] titles = { "最活跃格子", "工作日峰值", "周末峰值", "周末/工作日" };
            if (!profile.HasData)
            {
                PaintHourStatCards(g, titles, new[] { "--", "--", "--", "--" }, 514f + ElasticH);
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
            PaintHourStatCards(g, titles,
                new[] { HourWeekdays[bestRow] + " " + bestCol.ToString("00") + " 点", HourMatrixValue(workPeak), HourMatrixValue(weekendPeak), ratio }, 514f + ElasticH);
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
            PaintCard(g, rect.X, rect.Y, rect.Width, rect.Height,
                "周 × 24 小时作息矩阵 · " + HourRangeName()
                    + (_hourRange == 0 ? "（进行中）" : " · 按有记录日平均 · 含今天"));
            PaintMatrixModeToggle(g, rect);
            float left, right, top, bottom;
            MatrixGrid(rect, false, out left, out right, out top, out bottom);
            float cw = (right - left) / 24f, ch = (bottom - top) / 7f;
            PaintMatrixHourAxis(g, left, top, cw);

            if (!data.HasData)
            {
                _hoverDetail = "";
                AppText(g, "所选区间还没有带小时的记录", _fNum2, Ctext, new RectangleF(rect.X + 80, rect.Y + 150, rect.Width - 160, 36), false);
                AppText(g, "用一会儿键盘或鼠标，矩阵会按星期几与小时累积出作息轮廓。", _fBody, Csub,
                    new RectangleF(rect.X + 80, rect.Y + 188, rect.Width - 160, 26), false);
                return;
            }

            PointF mouse = MouseContent();
            int hover = HourMatrixHoverAt(mouse);
            for (int row = 0; row < 7; row++)
            {
                AppText(g, HourWeekdays[row], _fSmall, Csub, new RectangleF(rect.X + 12, top + row * ch + ch / 2 - 9, 36, 18), false);
                for (int col = 0; col < 24; col++)
                {
                    double value = data.Average[row, col];
                    double frac = data.Max > 0 ? Math.Max(0, Math.Min(1, value / data.Max)) : 0;
                    RectangleF cell = MatrixCell(left, top, cw, ch, row, col);
                    using (SolidBrush b = new SolidBrush(value <= 0 ? HeatScale.Zero : HeatScale.At(frac)))
                        g.FillRectangle(b, cell);
                    if (hover == row * 24 + col)
                        using (Pen outline = new Pen(Color.FromArgb(210, Ctext), 1.4f)) g.DrawRectangle(outline, cell.X, cell.Y, cell.Width, cell.Height);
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
            PaintMatrixTip(g, mouse, left, right, top, bottom, head, "平均 " + body, note);
            _hoverDetail = HourWeekdays[hoverRow] + " " + hoverCol.ToString("00") + ":00 " + body + " · " + note;
        }

        private void PaintMatrixHourAxis(Graphics g, float left, float top, float cw)
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(220, Ctext)))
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
            AppText(g, "低", _fAxis, Csub, new RectangleF(legendX, legendY - 5, 18, 16), false);
            AppText(g, "高", _fAxis, Csub, new RectangleF(legendX + 92, legendY - 5, 18, 16), false);
        }

        private void PaintMatrixTip(Graphics g, PointF mouse, float left, float right, float top, float bottom, string head, string body, string note)
        {
            float boxW = 210, boxH = 58;
            float boxX = Math.Min(Math.Max(mouse.X + 14, left), right - boxW);
            float boxY = Math.Min(Math.Max(mouse.Y - boxH - 12, top), bottom - boxH);
            using (GraphicsPath bp = RoundedRect(boxX, boxY, boxW, boxH, 8))
            {
                using (SolidBrush b = new SolidBrush(Ccard2)) g.FillPath(b, bp);
                using (Pen pen = new Pen(Color.FromArgb(50, Ctext))) g.DrawPath(pen, bp);
            }
            AppText(g, head, _fSmall, Csub, new RectangleF(boxX + 10, boxY + 5, boxW - 20, 18), false);
            AppText(g, body, _fBody, Ctext, new RectangleF(boxX + 10, boxY + 22, boxW - 20, 20), false);
            AppText(g, note, _fAxis, Csub, new RectangleF(boxX + 10, boxY + 41, boxW - 20, 14), false);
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
                "近 7 天 × 24 小时 · 每格" + (_hourMetric == 2 ? "活跃分钟（满格 60）" : HourMetricName() + "次数") + " · 点击日期下钻");
            PaintMatrixModeToggle(g, rect);
            float left, right, top, bottom;
            MatrixGrid(rect, true, out left, out right, out top, out bottom);
            float cw = (right - left) / 24f, ch = (bottom - top) / 7f;
            PaintMatrixHourAxis(g, left, top, cw);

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

            PointF mouse = MouseContent();
            int hover = HourMatrixHoverAt(mouse);
            double[] hourSums = new double[24];
            int sampled = 0; double busiest = 0, totalSum = 0; DateTime bestDay = DateTime.Today;
            for (int row = 0; row < 7; row++)
            {
                DateTime date = dates[row];
                DayRecord day = days[row];
                float y = top + row * ch;
                AppText(g, date.ToString("MM.dd ddd"), _fSmall, date == DateTime.Today ? Cblue : Csub,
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
                    using (SolidBrush b = new SolidBrush(!observed ? Cbg : value <= 0 ? HeatScale.Zero : HeatScale.At(Math.Min(1, frac))))
                        g.FillRectangle(b, cell);
                    if (!observed)
                        using (Pen p = new Pen(Color.FromArgb(65, Csub)))
                            g.DrawLine(p, cell.Left + 2, cell.Bottom - 2, cell.Right - 2, cell.Top + 2);
                    if (hover == row * 24 + h)
                        using (Pen outline = new Pen(Cblue, 2f)) g.DrawRectangle(outline, cell.X - 1, cell.Y - 1, cell.Width + 2, cell.Height + 2);
                }
                // 右侧当日合计 + 迷你条,横向对比哪天更累。
                float sumX = right + 14, sumW = rect.Right - 16 - sumX;
                AppText(g, known[row] ? DateValueText(DateTotal(day)) : "无记录", _fSmall, known[row] ? Cgreen : Csub,
                    new RectangleF(sumX, y + ch / 2 - 13, sumW, 18), false);
                RectangleF mini = new RectangleF(sumX, y + ch / 2 + 6, sumW, 4);
                using (SolidBrush track = new SolidBrush(Color.FromArgb(20, Ctext))) g.FillRectangle(track, mini);
                if (known[row] && totalMax > 0)
                {
                    float width = (float)(mini.Width * DateTotal(day) / totalMax);
                    using (GraphicsPath bar = RoundedRect(mini.X, mini.Y, Math.Max(2, width), mini.Height, 2))
                    using (SolidBrush fill = new SolidBrush(Cgreen)) g.FillPath(fill, bar);
                }
            }
            PaintMatrixLegend(g, right, rect.Bottom - 19);

            if (hover >= 0)
            {
                int row = hover / 24, col = hover % 24;
                bool observed = known[row] && (dates[row] < DateTime.Today || col <= DateTime.Now.Hour);
                string head = dates[row].ToString("MM.dd ddd") + "  " + col.ToString("00") + ":00–" + ((col + 1) % 24).ToString("00") + ":00";
                string body = observed ? HourMetricName() + " " + DateValueText(DateCellValue(days[row], col)) : "无记录 / 尚未到来";
                PaintMatrixTip(g, mouse, left, right, top, bottom, head, body, "点击查看当天单日时间轴");
                _hoverDetail = head + " · " + body;
            }
            else _hoverDetail = "";

            int peak = 0;
            for (int h = 1; h < 24; h++) if (hourSums[h] > hourSums[peak]) peak = h;
            PaintHourStatCards(g,
                new[] { "最活跃的一天", "最忙时段 · 七日累计", "日均" + HourMetricName(), "覆盖" },
                new[] {
                    busiest > 0 ? bestDay.ToString("MM.dd ddd") : "--",
                    hourSums[peak] > 0 ? peak.ToString("00") + ":00–" + ((peak + 1) % 24).ToString("00") + ":00" : "--",
                    sampled > 0 ? DateValueText(totalSum / sampled) : "--",
                    sampled + " / 7 天" }, 514f + ElasticH);
        }

        // ---------------------------------------------------------------- 2 · 单日时间轴

        private string TrackModeUnit()
        {
            return _trackMode == 1 ? "击键/分" : _trackMode == 2 ? "点击/分" : "段长";
        }

        private void PaintRhythmTimeline(Graphics g)
        {
            _segmentBars.Clear();
            _segmentHoverIndex.Build(_segmentBars);
            _hoverDetail = "";
            DayRecord day = Analysis.GetDay(_insightDay);
            bool known = TimeInsights.HasTime(day);
            List<ActiveSession> gaps = TimeInsights.LongGaps(day, 15 * 60);
            List<ActiveSession> sessions = new List<ActiveSession>();
            if (day != null) foreach (ActiveSession s in day.Sessions) if (s.Seconds > 0) sessions.Add(s);

            // ---- 顶部四枚摘要卡 ----
            string[] labels = { "活跃时长", "平均活跃段", "最长活跃段", "长空闲 ≥ 15 分钟" };
            double longest = 0;
            foreach (ActiveSession s in sessions) longest = Math.Max(longest, s.Seconds);
            string[] values = { known ? ActivityMonitor.FormatDuration(day.ActiveSeconds) : "无时间记录",
                day != null && day.Sessions.Count > 0 ? ActivityMonitor.FormatDuration(TimeInsights.MeanSession(day)) : "--",
                longest > 0 ? ActivityMonitor.FormatDuration(longest) : "--",
                known && (day.IdlePeriods.Count > 0 || day.IdleSeconds == 0) ? gaps.Count + " 段" : "未定位" };
            float tileGap = 12f, tileW = (Cw - tileGap * 3f) / 4f;
            for (int i = 0; i < 4; i++)
            {
                float x = Cx + i * (tileW + tileGap);
                PaintCardBase(g, x, 145, tileW, 73);
                InsightText(g, labels[i], x + 12, 151, tileW - 24, _fBody, Csub);
                InsightText(g, values[i], x + 12, 182, tileW - 24, _fH2, i == 3 ? Corange : Cgreen);
            }

            // ---- 全天轨道:区间模式画活跃/空闲,强度模式画连续段柱 ----
            PaintCardBase(g, Cx, 232, Cw, 151);
            InsightText(g, _insightDay.ToString("yyyy.MM.dd ddd") + " · 全天时间轴", Cx + 16, 240, 400, _fH2, Ctext);
            string legend = _trackMode == 0 ? "绿：活跃  橙：观测空闲  底色：无区间记录"
                : "柱高=" + TrackModeUnit() + " · 按当日最强段归一 · 橙线：观测空闲";
            InsightText(g, legend, Cx + 420, 240, Cw - 436, _fSmall, Csub);
            RectangleF track = _trackMode == 0 ? new RectangleF(Cx + 18, 286, Cw - 36, 34) : new RectangleF(Cx + 18, 262, Cw - 36, 58);
            using (SolidBrush b = new SolidBrush(Cbg)) g.FillRectangle(b, track);
            string detail = !known ? "这一天尚无时间数据。"
                : _trackMode == 0 ? "悬停色块查看起止时间与持续时长；短时段以最小 1 像素显示。"
                : "悬停柱块查看起止、持续时长与" + TrackModeUnit() + "；零强度段只留 3 像素底柱。";
            if (day != null)
            {
                if (_trackMode == 0)
                {
                    PaintPeriods(g, day.IdlePeriods, track, Corange, "空闲", ref detail);
                    PaintPeriods(g, day.Sessions, track, Cgreen, "活跃", ref detail);
                }
                else PaintTrackIntensity(g, day, sessions, track, ref detail);
            }
            for (int h = 0; h <= 24; h++)
            {
                float tx = track.X + track.Width * h / 24f;
                using (Pen tick = new Pen(Color.FromArgb(h % 3 == 0 ? 55 : 22, Ctext), h % 3 == 0 ? 1.2f : 0.8f))
                    g.DrawLine(tick, tx, track.Bottom - (h % 3 == 0 ? 8 : 4), tx, track.Bottom);
            }
            for (int h = 0; h <= 24; h += 3)
                InsightText(g, h.ToString("00") + ":00", Math.Max(track.X, Math.Min(track.Right - 36, track.X + track.Width * h / 24 - 18)), 323, 42, _fAxis, Csub);
            InsightText(g, detail, Cx + 18, 352, Cw - 36, _fSmall, Csub);

            // ---- 左下:活跃段明细(分页) + 段长分档 ----
            float halfW = (Cw - 12f) / 2f, rightX = Cx + halfW + 12f;
            PaintCardBase(g, Cx, 397, halfW, 189);
            InsightText(g, "活跃段明细", Cx + 16, 404, 160, _fH2, Ctext);
            int count = day == null ? 0 : day.Sessions.Count;
            int pages = Math.Max(1, (count + SessionPageSize - 1) / SessionPageSize);
            _sessionPage = Math.Max(0, Math.Min(_sessionPage, pages - 1));
            PaintStepChip(g, new RectangleF(Cx + halfW - 165, 403, 72, StepChipHeight), "上一页", _sessionPage > 0, RhythmSessionPageChipBase);
            PaintStepChip(g, new RectangleF(Cx + halfW - 87, 403, 72, StepChipHeight), "下一页", _sessionPage + 1 < pages, RhythmSessionPageChipBase + 1);
            for (int i = 0; i < SessionPageSize && _sessionPage * SessionPageSize + i < count; i++)
            {
                ActiveSession s = day.Sessions[_sessionPage * SessionPageSize + i];
                InsightText(g, s.Start.ToString("HH:mm:ss") + " — " + s.End.ToString("HH:mm:ss") + "    " + ActivityMonitor.FormatDuration(s.Seconds),
                    Cx + 16, 434 + i * 24, halfW - 32, _fBody, Ctext);
            }
            if (count == 0) InsightText(g, "暂无会话记录", Cx + 16, 434, halfW - 32, _fBody, Csub);
            int[] bins = ReportDesign.SegmentBins(sessions);
            PaintSegmentBins(g, Cx + 16, 506, halfW - 32, bins);
            InsightText(g, count == 0 ? "段长分档 · 暂无连续段"
                : "共 " + count + " 段 · 第 " + (_sessionPage + 1) + " / " + pages + " 页 · 短段占比 " + ReportDesign.ShortShare(bins[0], sessions.Count),
                Cx + 16, 506 + SegmentBinHeight + 5, halfW - 32, _fSmall, Csub);

            // ---- 右下:最长空档 + 专注占比 + 工间休息 ----
            PaintCardBase(g, rightX, 397, halfW, 189);
            InsightText(g, "最长空档 · 观测空闲 Top 3", rightX + 16, 404, halfW - 32, _fH2, Ctext);
            for (int i = 0; i < Math.Min(3, gaps.Count); i++)
                InsightText(g, gaps[i].Start.ToString("HH:mm") + " — " + gaps[i].End.ToString("HH:mm") + "    " + ActivityMonitor.FormatDuration(gaps[i].Seconds),
                    rightX + 16, 437 + i * 27, halfW - 32, _fBody, Corange);
            if (gaps.Count == 0) InsightText(g, "暂无已定位的 15 分钟以上空闲", rightX + 16, 440, halfW - 32, _fBody, Csub);
            double observedSeconds = day == null ? 0 : day.ActiveSeconds + day.IdleSeconds;
            string focusText = observedSeconds > 0 ? (100.0 * day.ActiveSeconds / observedSeconds).ToString("0", CultureInfo.InvariantCulture) + "%" : "--";
            string restText = known ? gaps.Count + " 次" : "--";
            float pillW = (halfW - 32f - 10f) / 2f;
            PaintCardBase(g, rightX + 16, 520, pillW, 46);
            InsightText(g, "专注占比(活跃/观测)", rightX + 24, 523, pillW - 16, _fSmall, Csub);
            InsightText(g, focusText, rightX + 26, 538, pillW - 20, _fBody, Cgreen);
            PaintCardBase(g, rightX + 26 + pillW, 520, pillW, 46);
            InsightText(g, "工间休息 · ≥15 分钟", rightX + 36 + pillW, 523, pillW - 20, _fSmall, Csub);
            InsightText(g, restText, rightX + 36 + pillW, 538, pillW - 20, _fBody, Corange);
            InsightText(g, "锁屏不计空闲；空白可能是未采集。", rightX + 16, 570, halfW - 32, _fSmall, Csub);
            PaintFlowBoard(g);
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
        private void PaintSegmentBins(Graphics g, float x, float y, float width, int[] bins)
        {
            string[] names = ReportDesign.SegmentBinNames;
            int binMax = 1; foreach (int value in bins) binMax = Math.Max(binMax, value);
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
                        using (SolidBrush fill = new SolidBrush(Color.FromArgb(14, Ctext))) g.FillPath(fill, path);
                        using (Pen edge = new Pen(Color.FromArgb(26, Ctext))) g.DrawPath(edge, path);
                    }
                    string label = names[i];
                    if (g.MeasureString(label, _fAxis, PointF.Empty, measure).Width + 1f > inner) label = SegmentBinCompactNames[i];
                    RectangleF labelRect = new RectangleF(cx + SegmentBinPad, y + 6, inner, 16);
                    RectangleF valueRect = new RectangleF(cx + SegmentBinPad, labelRect.Bottom + 2, inner, 18);
                    RectangleF barRect = new RectangleF(cx + SegmentBinPad, valueRect.Bottom + SegmentBinRowGap, inner, 3);
                    SegmentText(g, label, _fAxis, Csub, labelRect, false);
                    SegmentText(g, bins[i] + " 次", _fH2, Ctext, valueRect, false);
                    using (SolidBrush trackBrush = new SolidBrush(Color.FromArgb(26, Ctext))) g.FillRectangle(trackBrush, barRect);
                    using (SolidBrush fill = new SolidBrush(i == 0 ? Corange : Cblue))
                        g.FillRectangle(fill, barRect.X, barRect.Y, inner * bins[i] / binMax, barRect.Height);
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
            PointF mouse = MouseContent();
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

            if (record.Date == DateTime.Today)
            {
                double seconds = (DateTime.Now - record.Date).TotalSeconds;
                float x = track.X + (float)(Math.Max(0, Math.Min(86400, seconds)) / 86400 * track.Width);
                using (Pen now = new Pen(Color.FromArgb(210, Cred), 1.4f) { DashStyle = DashStyle.Dash }) g.DrawLine(now, x, track.Y, x, track.Bottom);
            }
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

        private void PaintRhythmCalendar(Graphics g)
        {
            // 先按数据量决定默认窗口:不足 3 个月就先放大看近 3 个月,避免整屏斜线。
            if (_calendarSpan < 0)
            {
                int knownInYear = 0;
                StatsDateRange year = StatsTimeRangeResolver.Resolve(StatsTimeRange.Rolling53Weeks, DateTime.Today);
                for (DateTime d = year.StartInclusive; d < year.EndExclusive; d = d.AddDays(1))
                    if (CalendarKnown(Analysis.GetDay(d))) knownInYear++;
                _calendarSpan = knownInYear < 90 ? 0 : knownInYear < 180 ? 1 : 2;
            }
            _calendarSpan = Math.Max(0, Math.Min(CalendarSpans.Length - 1, _calendarSpan));
            StatsDateRange span = StatsTimeRangeResolver.Resolve(CalendarSpans[_calendarSpan], DateTime.Today);
            DateTime first = span.StartInclusive;
            DateTime last = span.LastInclusive;
            DateTime monday = StatsTimeRangeResolver.WeekStart(first);
            int columns = Math.Max(1, (int)Math.Ceiling(((last - monday).TotalDays + 1) / 7.0));
            // 格子边长由「宽度 / 高度 / 基准上限」三者取小,卡片高度再按格子反推。
            float maxCell = (_calendarSpan == 0 ? 34f : _calendarSpan == 1 ? 24f : 13f) + ElasticH * 0.5f;
            float gap = _calendarSpan == 2 ? 2f : 4f;
            float baseCardH = _calendarSpan == 2 ? 340f : _calendarSpan == 1 ? 380f : 430f;
            float heightLimit = ((PageBottom - 145f) - 85f - 80f) / 7f - gap;
            float cell = Math.Min(Math.Min(maxCell, heightLimit), (Cw - 110) / (float)columns - gap);
            if (cell < 8) cell = 8;
            float gridW = columns * (cell + gap) - gap;
            float cardH = Math.Max(baseCardH, 85f + (7f * (cell + gap) - gap) + 80f);
            float gridX = Cx + Math.Max(42, (Cw - gridW) / 2);
            float gridY = 230;
            _insightCalendarMonday = monday;
            _insightCalendarFirst = first;
            _insightCalendarLast = last;
            _insightCalendarColumns = columns;
            _insightCalendarX = gridX;
            _insightCalendarY = gridY;
            _insightCalendarCell = cell;
            _insightCalendarGap = gap;
            _insightCalendarGeometryValid = true;

            double maximum = 0, total = 0; int knownDays = 0, activeDays = 0, anomalies = 0;
            int bestStreak = 0, streak = 0, weekendKnown = 0, weekendActive = 0;
            double[] weekdaySum = new double[7];
            for (DateTime d = first; d <= last; d = d.AddDays(1))
            {
                DayRecord day = Analysis.GetDay(d);
                if (!CalendarKnown(day)) { streak = 0; continue; }
                double value = _calendarMetric == 0 ? day.ActiveSeconds : day.Keys;
                maximum = Math.Max(maximum, value); total += value; knownDays++;
                if (value > 0) { activeDays++; streak++; if (streak > bestStreak) bestStreak = streak; } else streak = 0;
                int weekday = ((int)d.DayOfWeek + 6) % 7;
                weekdaySum[weekday] += value;
                if (weekday >= 5) { weekendKnown++; if (value > 0) weekendActive++; }
                if (DailySignal.Get(d).High) anomalies++;
            }

            PaintCardBase(g, Cx, 145, Cw, cardH);
            InsightText(g, first.ToString("yyyy.MM.dd") + " — " + last.ToString("yyyy.MM.dd"), Cx + 18, 157, 300, _fH2, Ctext);
            InsightText(g, StatsTimeRangeResolver.Label(CalendarSpans[_calendarSpan]) + " 滚动 · 点击日期查看单日时间轴", Cx + 18, 184, 310, _fBody, Csub);

            string totalText = _calendarMetric == 0 ? "累计活跃  " + ActivityMonitor.FormatDuration(total) : "累计击键  " + Analysis.FmtCount((long)total);
            string[] chipTexts = {
                totalText,
                "活跃 " + activeDays + " 天 / 记录 " + knownDays + " 天",
                "异常 " + anomalies + " 天" };
            Color[] chipInks = { Cgreen, Ctext, Corange };
            float chipW = 166, chipX = Cx + Cw - 3 * (chipW + 8) - 14, chipY = 150;
            for (int i = 0; i < chipTexts.Length; i++)
            {
                RectangleF pill = new RectangleF(chipX + i * (chipW + 8), chipY, chipW, 34);
                using (GraphicsPath path = RoundedRect(pill.X, pill.Y, pill.Width, pill.Height, 8))
                {
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(14, Ctext))) g.FillPath(fill, path);
                    using (Pen pen = new Pen(Color.FromArgb(30, Ctext))) g.DrawPath(pen, path);
                }
                InsightText(g, chipTexts[i], pill.X + 10, pill.Y + 8, chipW - 20, _fSmall, chipInks[i]);
            }

            PointF mouse = MouseContent();
            string detail = "";
            string[] weekdayNames = { "一", "二", "三", "四", "五", "六", "日" };
            for (int row = 0; row < 7; row++)
                InsightText(g, weekdayNames[row], gridX - 20, gridY + row * (cell + gap) + cell / 2 - 8, 20, _fAxis, Csub);

            string lastMonth = "";
            for (DateTime d = first; d <= last; d = d.AddDays(1))
            {
                int offset = (int)(d - monday).TotalDays;
                RectangleF rect = new RectangleF(gridX + offset / 7 * (cell + gap), gridY + offset % 7 * (cell + gap), cell, cell);
                if (d.Day == 1 || d == first)
                {
                    string month = d.ToString("M月");
                    if (month != lastMonth)
                    {
                        // 月份标签左对齐到该月第一周所在列,而不是那一天所在的列。
                        InsightText(g, month, gridX + (offset / 7) * (cell + gap), gridY - 18, 46, _fAxis, Csub);
                        lastMonth = month;
                    }
                }
                DayRecord day = Analysis.GetDay(d);
                bool known = CalendarKnown(day);
                double value = !known ? 0 : _calendarMetric == 0 ? day.ActiveSeconds : day.Keys;
                using (GraphicsPath path = RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, 2))
                using (SolidBrush b = new SolidBrush(Heat(value, maximum, known))) g.FillPath(b, path);
                DailySignal signal = DailySignal.Get(d);
                if (signal.High) using (Pen anomaly = new Pen(Corange, 1.6f)) g.DrawRectangle(anomaly, rect.X - 1, rect.Y - 1, rect.Width + 2, rect.Height + 2);
                if (d == DateTime.Today)
                {
                    using (Pen glow = new Pen(Color.FromArgb(70, Cblue), 4f)) g.DrawRectangle(glow, rect.X - 2, rect.Y - 2, rect.Width + 4, rect.Height + 4);
                    using (Pen todayPen = new Pen(Cblue, 2.2f)) g.DrawRectangle(todayPen, rect.X - 1, rect.Y - 1, rect.Width + 2, rect.Height + 2);
                }
                if (!known) using (Pen p = new Pen(Color.FromArgb(65, Csub))) g.DrawLine(p, rect.Left + 2, rect.Bottom - 2, rect.Right - 2, rect.Top + 2);
                if (rect.Contains(mouse))
                {
                    using (Pen p = new Pen(Cblue, 2)) g.DrawRectangle(p, rect.X - 1, rect.Y - 1, rect.Width + 2, rect.Height + 2);
                    detail = d.ToString("yyyy-MM-dd ddd") + "  ·  点击查看单日时间轴  ·  " + (!known ? "无记录" : _calendarMetric == 0
                        ? ActivityMonitor.FormatDuration(value) : Analysis.FmtCount((long)value) + " 次击键");
                    if (signal.High) detail += " · 击键" + signal.Note;
                }
            }
            _hoverDetail = detail;

            float detailY = gridY + 7 * (cell + gap) - gap + 14;
            InsightText(g, detail.Length > 0 ? detail : "斜线=无记录 · 颜色越浓=数值越高 · 橙框=历史异常 · 蓝框=今天", Cx + 18, detailY, Cw - 36, _fSmall, Csub);
            int busiest = 0;
            for (int i = 1; i < 7; i++) if (weekdaySum[i] > weekdaySum[busiest]) busiest = i;
            if (knownDays > 0)
            {
                string weekend = weekendKnown > 0 ? (weekendActive * 100 / weekendKnown) + "%" : "--";
                InsightText(g, "最长连续 " + bestStreak + " 天 · 周末活跃率 " + weekend + " · 主力 " + weekdayNames[busiest],
                    Cx + 18, detailY + 26, Cw - 36, _fBody, Cgreen);
            }

            // 日历是宽扁形状,高度天然无法铺满 16:10 的 2K 画布;下方余量交给「区间摘要 + 月度活跃」。
            float summaryTop = 145f + cardH + 14f;
            float summaryH = PageBottom - summaryTop;
            if (summaryH >= 74f)
                PaintCalendarSummary(g, summaryTop, summaryH, total, knownDays, activeDays, bestStreak,
                    weekendKnown, weekendActive, weekdayNames, busiest);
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
            PaintCardBase(g, Cx, y, Cw, h);
            bool keys = _calendarMetric == 1;
            InsightText(g, "区间摘要", Cx + 18, y + 9, 240, _fH2, Ctext);
            InsightText(g, keys ? "累计击键 · 月度活跃" : "累计活跃 · 月度活跃", Cx + Cw - 260, y + 12, 240, _fAxis, Csub);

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
                InsightText(g, labels[i], x, y + 34, tileW, _fSmall, Csub);
                InsightText(g, values[i], x, y + 52, tileW, _fNum2, i == 0 ? Cblue : Ctext);
                if (h >= 110f) InsightText(g, notes[i], x, y + 78, tileW, _fAxis, Csub);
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
            using (Pen baseline = new Pen(Color.FromArgb(30, Csub))) g.DrawLine(baseline, chartX, chartBottom, chartX + chartW, chartBottom);
            for (int m = 0; m < 12; m++)
            {
                float bx = chartX + m * slot + slot * 0.22f;
                float bw = slot * 0.56f;
                float bh = (float)(chartH * months[m] / peak);
                if (months[m] > 0 && bh < 3f) bh = 3f;
                using (GraphicsPath bar = RoundedRect(bx, chartBottom - bh, bw, Math.Max(0.1f, bh), 4))
                using (SolidBrush fill = new SolidBrush(months[m] > 0 ? ArtTheme.Mix(Cblue, Cpurple, m / 11f) : Color.FromArgb(22, Csub)))
                    g.FillPath(fill, bar);
                InsightText(g, (m + 1) + "月", chartX + m * slot, chartBottom + 6, slot, _fAxis, Csub);
            }
            InsightText(g, keys ? "击键" : "时长", Cx + 18, chartTop + chartH / 2 - 8, 46, _fAxis, Csub);
        }
    }
}
