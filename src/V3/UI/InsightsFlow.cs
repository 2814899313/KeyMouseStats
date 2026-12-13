// ============================================================================
//  KeyMouseStats v3.0 · Milestone 3 / Step 2b  InsightsFlow.cs
//
//  「使用洞察」页的「深度心流与专注洞察」卡片 + 分钟级轨迹时光机轨道。
//  绘制全部走 Cw / ElasticH 弹性栅格;清爽版渲染克制提示胶囊。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KeyMouseStats
{
    internal sealed partial class Dashboard
    {
        private TimelineDrag _timelineDrag = new TimelineDrag();
        private FlowBoardData _flowData;
        private DateTime _flowDataDay = DateTime.MinValue;
        private DateTime _flowDataAt = DateTime.MinValue;
        private DateTime _flowTaggedDay = DateTime.MinValue;
        private DateTime _flowViewDay = DateTime.MinValue;
        private bool _flowViewApplied;
        private bool _flowViewCustom;
        private static readonly FlowConfig FlowUiConfig = new FlowConfig();

        /// <summary>切到洞察页/换日期/定时器时准备;SQLite 读取与标签回写都不在 Paint 内。</summary>
        internal void PrepareFlowData(bool force)
        {
            if (!FlowBoard.Available) { _flowData = null; return; }
            DateTime day = _insightDay.Date;
            bool sameDay = _flowData != null && _flowDataDay == day;
            bool ready = sameDay && _flowData.HasData && _flowData.Report != null;
            // 缓存命中也要重试聚焦:首次数据未就绪时 _flowViewApplied 仍为 false。
            if (!force && ready && (DateTime.Now - _flowDataAt).TotalSeconds < 30)
            {
                ApplyFlowFocusOnce(day, _flowData);
                return;
            }
            FlowBoardData data = FlowBoard.Get(day);
            _flowData = data;
            _flowDataDay = day;
            _flowDataAt = DateTime.Now;
            if (data != null && data.HasData && data.Report != null && _flowTaggedDay != day)
            {
                _flowTaggedDay = day;
                FlowBoard.TagSessions(data);
            }
            ApplyFlowFocusOnce(day, data);
        }

        /// <summary>同一天只自动聚焦一次;双击复位后不会被定时刷新再次拉回。</summary>
        private void ApplyFlowFocusOnce(DateTime day, FlowBoardData data)
        {
            if (_flowViewDay == day && _flowViewApplied) return;
            _flowViewDay = day;
            _flowViewApplied = ApplyFlowFocus(data);
        }

        /// <summary>默认视口聚焦当日首末非 Idle 活跃段;用户拖动/双击后不再自动重置。</summary>
        private bool ApplyFlowFocus(FlowBoardData data)
        {
            int first, last;
            if (data == null || !data.ActiveRange(out first, out last)) return false;
            _timelineDrag.FocusRange(first, last);
            _flowViewCustom = false;
            return true;
        }

        internal static Color FlowColor(FlowState state)
        {
            return InsightSemanticColors.Current.FlowColor(state);
        }

        internal static string FlowLabel(FlowState state)
        {
            if (state == FlowState.Deep) return "深度心流";
            if (state == FlowState.Normal) return "常规活跃";
            if (state == FlowState.Idle) return "空闲/挂机";
            return "碎片切换";
        }

        /// <summary>与 FlowDuration 相同的分钟精度，只换成页面现有的中文时长格式。</summary>
        private static string FlowDurationCn(long ms)
        {
            if (ms <= 0) return "0 分";
            long minutes = ms / 60000;
            if (minutes < 60) return minutes + " 分";
            return (minutes / 60) + " 时" + (minutes % 60 == 0 ? "" : " " + (minutes % 60) + " 分");
        }

        /// <summary>卡片几何由 RhythmTimelineLayout 统一提供；内容不足时不再隐藏整卡。</summary>
        private void PaintFlowBoard(Graphics g, RhythmTimelineLayout layout)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            RectangleF card = layout.Flow;
            if (card.Width <= 1f || card.Height <= 1f) return;
            PaintCardBase(g, card.X, card.Y, card.Width, card.Height);
            bool headerVisible = ClipIntersects(g, new RectangleF(card.X, card.Y, card.Width, 116f));
            bool trackVisible = ClipIntersects(g, layout.FlowTrack);
            bool detailVisible = ClipIntersects(g, layout.FlowDetail);
            if (!headerVisible && !trackVisible && !detailVisible) return;
            float titleW = Math.Min(190f, Math.Max(90f, card.Width * 0.46f));

            // 真正未启用事件库:清爽版提示;标准版初始化失败则给明确诊断引导。
            if (!FlowBoard.Available)
            {
                if (headerVisible)
                    DrawFlowCapsule(g, card.X + 16f, card.Y + 40f, card.Width - 32f, FlowBoard.UnavailableHint);
                return;
            }

            FlowBoardData data = _flowData != null && _flowDataDay == _insightDay.Date ? _flowData : null;
            if (data == null || !data.HasData || data.Report == null)
            {
                if (headerVisible)
                {
                    string hint = _insightDay.Date < DateTime.Today
                        ? "该历史日期没有可用的心流事件记录（不会补生成过去数据）"
                        : FlowBoard.NoDataHint;
                    DrawFlowCapsule(g, card.X + 16f, card.Y + 40f, card.Width - 32f, hint);
                }
                return;
            }
            // 首帧兜底:即便准备流程被早退/缓存路径跳过,首次绘制有效数据也立即聚焦。
            if (_flowViewDay != _insightDay.Date || !_flowViewApplied)
                ApplyFlowFocusOnce(_insightDay.Date, data);

            float pad = 16f;
            float left = card.X + pad;
            float inner = card.Width - pad * 2f;
            float scoreTop = card.Y + 28f;

            if (headerVisible)
            {
                AppText(g, "深度心流与专注洞察", _fInsightHeading, Ctext,
                    new RectangleF(card.X + 14f, card.Y + 5f, titleW, 22f), false);
                // 视口状态 + 全天复位 + 选中区间的显式心流聚焦。
                string viewport = FlowViewportLabel(_timelineDrag.StartSec, _timelineDrag.SpanSec);
                float resetW = 56f;
                float focusW = 104f;
                bool showFocus = CanFocusRhythmSelectionInFlow();
                RectangleF resetRect = new RectangleF(card.Right - pad - resetW, card.Y + 5f, resetW, 26f);
                PaintStepChip(g, resetRect, "全天", !IsFlowFullDay(), RhythmFlowResetChipId,
                    palette.DisabledText);
                float viewportRight = resetRect.X - 8f;
                if (showFocus)
                {
                    RectangleF focusRect = new RectangleF(resetRect.X - focusW - 8f, card.Y + 5f,
                        focusW, 26f);
                    PaintStepChip(g, focusRect, "心流中查看", true, RhythmFlowFocusChipId);
                    viewportRight = focusRect.X - 8f;
                }
                AppText(g, viewport, _fInsightSmall, palette.InsightMuted,
                    new RectangleF(left + titleW + 8f, card.Y + 5f,
                        Math.Max(0f, viewportRight - (left + titleW + 8f)), 22f), true);

                // 专注分：41 大数字 + /100 小单位 + 说明，保留 70/15/15 的原始计算。
                float desiredCostX = left + Math.Max(300f, inner * 0.55f);
                float costX = Math.Min(desiredCostX, card.Right - pad - 120f);
                float costW = card.Right - pad - costX;
                float infoW = Math.Max(120f, Math.Min(inner * 0.52f, costX - left - 8f));
                PaintFlowScore(g, left, scoreTop, data, costX - 8f);
                AppText(g, "根据非空闲活动中的心流状态、窗口粘性及切换情况计算，不代表全天投入时长。",
                    _fInsightSmall, palette.InsightMuted,
                    new RectangleF(left, card.Y + 66f, infoW, 18f), false);
                if (costW >= 120f)
                    PaintFlowCosts(g, costX, scoreTop, costW, data, card.Height >= 250f ? 2 : 1);

                float barY = card.Y + 86f;
                PaintFlowBar(g, left, barY, inner, data);
            }

            if (trackVisible) PaintFlowTrack(g, layout.FlowTrack, data);
            if (detailVisible) PaintFlowDetail(g, layout.FlowDetail.X, layout.FlowDetail.Y, layout.FlowDetail.Width, data);
        }

        private bool IsFlowFullDay()
        {
            return _timelineDrag.SpanSec >= TimelineWindow.DaySeconds;
        }

        private string FlowViewportLabel(int startSec, int spanSec)
        {
            if (spanSec >= TimelineWindow.DaySeconds) return "全天 · 00:00—24:00";
            int end = Math.Min(TimelineWindow.DaySeconds, startSec + spanSec);
            string kind = _flowViewCustom ? "自定义视图" : "聚焦视图";
            return kind + " · " + FlowClockText(startSec) + "—" + FlowClockText(end);
        }

        private static string FlowClockText(int second)
        {
            if (second < 0) second = 0;
            if (second > TimelineWindow.DaySeconds) second = TimelineWindow.DaySeconds;
            if (second == TimelineWindow.DaySeconds) return "24:00";
            return (second / 3600).ToString("00") + ":" + ((second % 3600) / 60).ToString("00");
        }

        private void PaintFlowScore(Graphics g, float x, float y, FlowBoardData data, float detailLimit)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            string score = ((int)Math.Round(data.Report.FocusScore)).ToString();
            Font metric = _fInsightMetric;
            SizeF big = g.MeasureString(score, metric);
            using (SolidBrush ink = new SolidBrush(palette.Text))
                g.DrawString(score, metric, ink, x, y);
            using (SolidBrush sub = new SolidBrush(palette.InsightMuted))
            {
                g.DrawString("/ 100", _fInsightUnit, sub, x + big.Width + 3f,
                    y + big.Height - g.MeasureString("/ 100", _fInsightUnit).Height - 3f);
                float labelX = x + big.Width + 10f + g.MeasureString("/ 100", _fInsightUnit).Width;
                g.DrawString("专注分", _fInsightBody, sub, labelX,
                    y + big.Height - g.MeasureString("专注分", _fInsightBody).Height - 2f);
            }
            string detail = "最长深度心流 " + FlowDurationCn(data.Report.LongestDeepMs)
                + " · 最长专注 " + FlowDurationCn(data.Report.LongestFocusMs);
            float detailX = x + big.Width + 18f + g.MeasureString("/ 100", _fInsightUnit).Width
                + g.MeasureString("专注分", _fInsightBody).Width;
            float detailW = Math.Max(80f, detailLimit - detailX);
            AppText(g, detail, _fInsightSmall, palette.InsightMuted,
                new RectangleF(detailX, y + 10f, detailW, 18f), false);
        }

        private void DrawFlowCapsule(Graphics g, float x, float y, float w, string message)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            using (GraphicsPath path = RoundedRect(x, y, w, 34f, 12f))
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(ThemeArt.Active ? 190 : 150, palette.Card)))
            using (Pen edge = new Pen(palette.ChartGrid, 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(edge, path);
            }
            using (SolidBrush text = new SolidBrush(palette.InsightMuted))
                g.DrawString(message, _fInsightBody, text, new RectangleF(x + 14f, y + 9f, w - 28f, 20f));
        }

        /// <summary>右上角摘要:黄金专注时段 + 对应应用的打断损耗；窄宽度时省略而不是压字。</summary>
        private void PaintFlowCosts(Graphics g, float costX, float y, float costW, FlowBoardData data, int maxLines)
        {
            if (costW < 120f) return;
            InsightSemanticColors palette = InsightSemanticColors.Current;

            string goldenText = FlowGoldenLine(data);
            AppText(g, goldenText, _fInsightSmall, palette.InsightHighlight,
                new RectangleF(costX, y, costW, 18f), false);

            if (data.Costs == null || data.Costs.Count == 0)
            {
                AppText(g, "暂无干扰源样本", _fInsightSmall, palette.InsightMuted,
                    new RectangleF(costX, y + 18f, costW, 18f), false);
                return;
            }
            int shown = 0;
            for (int i = 0; i < data.Costs.Count && shown < maxLines; i++)
            {
                ContextSwitchStat cost = data.Costs[i];
                string line = ShortApp(cost.ProcessName) + " · 平均打断损耗 "
                    + (cost.AvgLagSeconds / 60.0).ToString("0.0") + " 分钟";
                AppText(g, line, _fInsightSmall, i == 0 ? palette.FlowFragmented : palette.InsightMuted,
                    new RectangleF(costX, y + 18f + shown * 16f, costW, 16f), false);
                shown++;
            }
        }

        /// <summary>按「深度权重 + 常规权重」挑选 1–2 个黄金专注段。</summary>
        /// <summary>黄金时段摘要:固定单行,最多两个时段用「 / 」横向拼接。</summary>
        internal static string FlowGoldenLine(FlowBoardData data)
        {
            List<FlowSegment> golden = FlowGoldenSegments(data);
            string text = (data != null && data.Day.Date == DateTime.Today ? "今日黄金时段" : "当日黄金时段") + " · ";
            if (golden.Count == 0) return text + "暂无专注高峰";
            for (int i = 0; i < golden.Count && i < 2; i++)
            {
                if (i > 0) text += " / ";
                FlowSegment segment = golden[i];
                text += FlowClock(segment.StartMs, data) + "–"
                    + FlowClock(segment.EndMs, data) + " " + FlowSegmentApp(data, segment);
            }
            return text;
        }

        private static List<FlowSegment> FlowGoldenSegments(FlowBoardData data)
        {
            List<FlowSegment> picked = new List<FlowSegment>();
            if (data == null || data.Report == null) return picked;
            FlowSegment best1 = null;
            FlowSegment best2 = null;
            long score1 = -1;
            long score2 = -1;
            List<FlowSegment> segments = data.Report.Segments;
            for (int i = 0; i < segments.Count; i++)
            {
                FlowSegment segment = segments[i];
                if (segment.State != FlowState.Deep && segment.State != FlowState.Normal) continue;
                if (segment.LengthMs < 60000) continue;
                long score = segment.LengthMs * (segment.State == FlowState.Deep ? 10L : 6L);
                if (score > score1)
                {
                    score2 = score1;
                    best2 = best1;
                    score1 = score;
                    best1 = segment;
                }
                else if (score > score2)
                {
                    score2 = score;
                    best2 = segment;
                }
            }
            if (best1 != null) picked.Add(best1);
            if (best2 != null) picked.Add(best2);
            if (picked.Count == 2 && picked[0].StartMs > picked[1].StartMs)
            {
                FlowSegment swap = picked[0];
                picked[0] = picked[1];
                picked[1] = swap;
            }
            return picked;
        }

        private static string FlowClock(long ms, FlowBoardData data)
        {
            int sec = (int)((ms - FlowBoard.DayStartMs(data.Day)) / 1000L);
            if (sec < 0) sec = 0;
            if (sec > TimelineWindow.DaySeconds) sec = TimelineWindow.DaySeconds;
            return (sec / 3600).ToString("00") + ":" + ((sec % 3600) / 60).ToString("00");
        }

        private static string FlowSegmentApp(FlowBoardData data, FlowSegment segment)
        {
            string path = segment.PrimaryProcess;
            if (!string.IsNullOrEmpty(path))
            {
                int slash = Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/'));
                string name = slash >= 0 ? path.Substring(slash + 1) : path;
                return ShortApp(name);
            }
            long midMs = (segment.StartMs + segment.EndMs) / 2L;
            int mid = (int)((midMs - FlowBoard.DayStartMs(data.Day)) / 1000L);
            FlowSessionRow row = data.SessionAt(mid);
            return row == null ? "未知应用" : ShortApp(row.ProcessName);
        }

        private void PaintFlowBar(Graphics g, float x, float y, float w, FlowBoardData data)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            float barW = Math.Max(120f, Math.Min(w * 0.58f, 560f));
            float barH = 8f;
            using (GraphicsPath back = RoundedRect(x, y, barW, barH, 4f))
            using (SolidBrush fill = new SolidBrush(palette.ChartTrack))
                g.FillPath(fill, back);

            long total = data.TotalMs;
            if (total <= 0) return;
            float px = x;
            px = DrawFlowSlice(g, px, y, barW, barH, data.DeepMs, total, palette.FlowDeep);
            px = DrawFlowSlice(g, px, y, barW, barH, data.NormalMs, total, palette.FlowNormal);
            DrawFlowSlice(g, px, y, barW, barH, data.FragmentedMs, total, palette.FlowFragmented);

            using (SolidBrush sub = new SolidBrush(palette.InsightMuted))
            {
                // 图例文字 + 对应状态色圆点，颜色与轨道/比例条一致。
                string[] legend = { "深度心流", "常规活跃", "碎片切换" };
                Color[] inks = { palette.FlowDeep, palette.FlowNormal, palette.FlowFragmented };
                float legendX = x;
                for (int gi = 0; gi < legend.Length; gi++)
                {
                    using (SolidBrush dot = new SolidBrush(inks[gi]))
                        g.FillEllipse(dot, legendX, y + 16f, 6f, 6f);
                    g.DrawString(legend[gi], _fInsightSmall, sub, legendX + 10f, y + 13f);
                    legendX += g.MeasureString(legend[gi], _fInsightSmall).Width + 28f;
                }
            }
        }

        private static float DrawFlowSlice(Graphics g, float x, float y, float barW, float barH,
            long part, long total, Color color)
        {
            if (part <= 0 || total <= 0) return x;
            float width = barW * part / total;
            if (width < 1f) width = 1f;
            using (SolidBrush brush = new SolidBrush(color))
                g.FillRectangle(brush, x, y, width, barH);
            return x + width;
        }

        /// <summary>
        /// 分钟级轨迹:底带按四态着色,脉冲柱按每分钟击键起伏,
        /// Deep 区间顶部叠加翡翠高光;Idle 仅保留近留白底带。
        /// </summary>
        private void PaintFlowTrack(Graphics g, RectangleF track, FlowBoardData data)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            _timelineDrag.Track = track;

            using (GraphicsPath back = RoundedRect(track.X, track.Y, track.Width, track.Height, 6f))
            using (SolidBrush fill = new SolidBrush(palette.ChartTrack))
                g.FillPath(fill, back);

            long dayStart = FlowBoard.DayStartMs(_insightDay);
            List<FlowSegment> segments = data.Report.Segments;
            long maxKeys = 1;
            for (int i = 0; i < segments.Count; i++)
            {
                FlowSegment segment = segments[i];
                if (segment.MinuteKeys != null)
                {
                    for (int m = 0; m < segment.MinuteKeys.Count; m++)
                        if (segment.MinuteKeys[m] > maxKeys) maxKeys = segment.MinuteKeys[m];
                }
                else if (segment.LengthMs > 0)
                {
                    long minutes = Math.Max(1L, segment.LengthMs / 60000L);
                    long average = segment.Keys / minutes;
                    if (average > maxKeys) maxKeys = average;
                }
            }

            using (SolidBrush deepPulse = new SolidBrush(palette.FlowDeep))
            using (SolidBrush normalPulse = new SolidBrush(palette.FlowNormal))
            using (SolidBrush fragPulse = new SolidBrush(palette.FlowFragmented))
            using (SolidBrush idleBase = new SolidBrush(palette.ChartTrack))
            using (SolidBrush glow = new SolidBrush(track.Height > 220f
                ? Color.FromArgb(38, palette.FlowDeepHighlight) : palette.FlowDeepHighlight))
            using (Pen glowEdge = new Pen(Color.FromArgb(150, palette.FlowDeepHighlight), 1f))
            {
                // 1. 底部状态带:Idle 近留白,其余用低透明状态色锚定区间。
                for (int i = 0; i < segments.Count; i++)
                {
                    FlowSegment segment = segments[i];
                    float bx0, bx1, bw;
                    if (!FlowTrackSpan(segment, track, dayStart, out bx0, out bx1, out bw)) continue;
                    if (segment.State == FlowState.Idle)
                    {
                        g.FillRectangle(idleBase, bx0, track.Bottom - 2f, bw, 2f);
                        continue;
                    }
                    using (SolidBrush baseBrush = new SolidBrush(Color.FromArgb(42, palette.FlowColor(segment.State))))
                        g.FillRectangle(baseBrush, bx0, track.Bottom - 3f, bw, 3f);
                }

                // 2. 分钟脉冲:输入越密集柱越高;无击键的活动分钟保留 3px 底柱。
                for (int i = 0; i < segments.Count; i++)
                {
                    FlowSegment segment = segments[i];
                    if (segment.State == FlowState.Idle) continue;
                    SolidBrush pulse = segment.State == FlowState.Deep
                        ? deepPulse
                        : (segment.State == FlowState.Normal ? normalPulse : fragPulse);
                    if (segment.MinuteKeys == null)
                    {
                        long minutes = Math.Max(1L, segment.LengthMs / 60000L);
                        long average = segment.Keys / minutes;
                        if (average <= 0) continue;
                        float bx0, bx1, bw;
                        if (!FlowTrackSpan(segment, track, dayStart, out bx0, out bx1, out bw)) continue;
                        float bh = FlowPulseHeight(average, maxKeys, track.Height);
                        g.FillRectangle(pulse, bx0, track.Bottom - bh, bw, bh);
                        continue;
                    }
                    int startSec = (int)((segment.StartMs - dayStart) / 1000L);
                    for (int m = 0; m < segment.MinuteKeys.Count; m++)
                    {
                        long keys = segment.MinuteKeys[m];
                        if (keys <= 0) continue;
                        int sec = startSec + m * 60;
                        if (sec + 60 <= _timelineDrag.StartSec || sec >= _timelineDrag.EndSec) continue;
                        float x0 = TimelineWindow.MapSecToX(sec, track, _timelineDrag.StartSec, _timelineDrag.SpanSec);
                        float x1 = TimelineWindow.MapSecToX(sec + 60, track, _timelineDrag.StartSec, _timelineDrag.SpanSec);
                        float width = x1 - x0;
                        if (width < 1f) width = 1f;
                        if (x1 < track.X || x0 > track.Right) continue;
                        if (x0 < track.X) { width -= track.X - x0; x0 = track.X; }
                        if (x0 + width > track.Right) width = track.Right - x0;
                        if (width <= 0f) continue;
                        float height = FlowPulseHeight(keys, maxKeys, track.Height);
                        g.FillRectangle(pulse, x0, track.Bottom - height, width, height);
                    }
                }

                // 3. Deep 顶部翡翠高光:柔和的半透明光带 + 一条更亮的边。
                for (int i = 0; i < segments.Count; i++)
                {
                    FlowSegment segment = segments[i];
                    if (segment.State != FlowState.Deep) continue;
                    float bx0, bx1, bw;
                    if (!FlowTrackSpan(segment, track, dayStart, out bx0, out bx1, out bw)) continue;
                    g.FillRectangle(glow, bx0, track.Y + 1f, bw, track.Height > 220f ? 2f : 3f);
                    if (track.Height <= 200f)
                        g.DrawLine(glowEdge, bx0, track.Y + 1.5f, bx0 + bw, track.Y + 1.5f);
                }
            }

            // 选中区间的被动联动提示：低透明度范围 + 边界，不改写任何心流状态。
            PaintFlowSelectionHint(g, track);
            PaintFlowNowLine(g, track);

            // 时间刻度:2 小时视窗用 15 分钟刻度,6 小时内用 30 分钟。
            using (SolidBrush sub = new SolidBrush(palette.ChartText))
            using (Pen tick = new Pen(palette.ChartGrid, 1f))
            {
                int step = _timelineDrag.SpanSec <= 3600 ? 300
                    : (_timelineDrag.SpanSec <= 7200 ? 900
                    : (_timelineDrag.SpanSec <= 21600 ? 1800
                    : (_timelineDrag.SpanSec <= 43200 ? 3600 : 2 * 3600)));
                for (int sec = 0; sec <= TimelineWindow.DaySeconds; sec += step)
                {
                    float tx = TimelineWindow.MapSecToX(sec, track, _timelineDrag.StartSec, _timelineDrag.SpanSec);
                    if (tx < track.X - 1f || tx > track.Right + 1f) continue;
                    g.DrawLine(tick, tx, track.Bottom, tx, track.Bottom + 3f);
                    int labelStep = _timelineDrag.SpanSec >= 20 * 3600 ? step * 2 : step;
                    if (sec % labelStep == 0)
                        g.DrawString((sec / 3600).ToString("00") + ":" + ((sec % 3600) / 60).ToString("00"),
                            _fInsightSmall, sub, tx - 15f, track.Bottom + 3f);
                }
            }

            // 游标
            int focus = _timelineDrag.FocusSec;
            if (focus >= 0)
            {
                float cx = TimelineWindow.MapSecToX(focus, track, _timelineDrag.StartSec, _timelineDrag.SpanSec);
                if (cx >= track.X && cx <= track.Right)
                {
                    using (Pen pen = new Pen(palette.TimelineCursor, 1.1f) { DashStyle = DashStyle.Dot })
                        g.DrawLine(pen, cx, track.Y - 3f, cx, track.Bottom + 3f);
                }
            }
        }

        /// <summary>把段映射到轨道并裁剪;返回 false 表示完全不可见。</summary>
        private bool FlowTrackSpan(FlowSegment segment, RectangleF track, long dayStart,
            out float x0, out float x1, out float width)
        {
            int from = (int)((segment.StartMs - dayStart) / 1000L);
            int to = (int)((segment.EndMs - dayStart) / 1000L);
            x0 = TimelineWindow.MapSecToX(from, track, _timelineDrag.StartSec, _timelineDrag.SpanSec);
            x1 = TimelineWindow.MapSecToX(to, track, _timelineDrag.StartSec, _timelineDrag.SpanSec);
            width = x1 - x0;
            if (width < 1f) width = 1f;
            if (x1 < track.X || x0 > track.Right) return false;
            if (x0 < track.X) { width -= track.X - x0; x0 = track.X; }
            if (x0 + width > track.Right) width = track.Right - x0;
            return width > 0f;
        }

        /// <summary>脉冲高度:开方压缩,低输入也可见,高输入不溢出轨道。</summary>
        internal static float FlowPulseHeight(long keys, long maxKeys, float trackHeight)
        {
            float baseHeight = 3f;
            if (trackHeight <= 0f) return 0f;
            if (trackHeight <= baseHeight + 1f) return trackHeight;
            if (keys <= 0 || maxKeys <= 0) return baseHeight;
            double ratio = keys * 1.0 / maxKeys;
            if (ratio > 1.0) ratio = 1.0;
            return baseHeight + (trackHeight - baseHeight - 1f) * (float)Math.Sqrt(ratio);
        }

        private void PaintFlowSelectionHint(Graphics g, RectangleF track)
        {
            if (!_rhythmSelection.HasValue || _rhythmSelection.Date.Date != _insightDay.Date
                || _rhythmSelection.Kind == RhythmIntervalKind.Future) return;
            double from, to;
            if (!RhythmSelectionIntersectsFlow(out from, out to)) return;
            double start = Math.Max(_timelineDrag.StartSec, from);
            double end = Math.Min(_timelineDrag.EndSec, to);
            float x0 = track.X + (float)((start - _timelineDrag.StartSec) / _timelineDrag.SpanSec * track.Width);
            float x1 = track.X + (float)((end - _timelineDrag.StartSec) / _timelineDrag.SpanSec * track.Width);
            x0 = Math.Max(track.X, Math.Min(track.Right, x0));
            x1 = Math.Max(track.X, Math.Min(track.Right, x1));
            if (x1 <= x0) return;
            InsightSemanticColors palette = InsightSemanticColors.Current;
            using (SolidBrush wash = new SolidBrush(Color.FromArgb(20, palette.InteractionSelected)))
                g.FillRectangle(wash, x0, track.Y, Math.Max(1f, x1 - x0), track.Height);
            using (Pen edge = new Pen(Color.FromArgb(185, palette.InteractionSelected), 1.2f) { DashStyle = DashStyle.Dash })
            {
                g.DrawLine(edge, x0, track.Y, x0, track.Bottom);
                g.DrawLine(edge, x1, track.Y, x1, track.Bottom);
            }
        }

        private void PaintFlowNowLine(Graphics g, RectangleF track)
        {
            DateTime now = InsightNow();
            if (now.Date != _insightDay.Date) return;
            double second = (now - _insightDay).TotalSeconds;
            if (second < _timelineDrag.StartSec || second > _timelineDrag.EndSec) return;
            _lastFlowNowSecond = second;
            float x = track.X + (float)((second - _timelineDrag.StartSec)
                / Math.Max(1, _timelineDrag.SpanSec) * track.Width);
            x = Math.Max(track.X, Math.Min(track.Right, x));
            using (Pen nowPen = new Pen(InsightSemanticColors.Current.TimelineNow, 1.1f) { DashStyle = DashStyle.Dash })
                g.DrawLine(nowPen, x, track.Y, x, track.Bottom);
        }

        /// <summary>统一的心流聚焦可用性：只看独立心流数据是否覆盖选中范围，不根据上方四态猜。</summary>
        private bool CanFocusRhythmSelectionInFlow()
        {
            if (!FlowBoard.Available || !_rhythmSelection.HasValue) return false;
            if (_rhythmSelection.Date.Date != _insightDay.Date) return false;
            if (_rhythmSelection.Kind == RhythmIntervalKind.Future) return false;
            if (_flowData == null || _flowDataDay != _insightDay.Date
                || !_flowData.HasData || _flowData.Report == null) return false;
            return FlowRangeHasData(_rhythmSelection.StartSecond, _rhythmSelection.EndSecond);
        }

        private bool FlowRangeHasData(double start, double end)
        {
            if (end <= start || _flowData == null) return false;
            long dayStart = FlowBoard.DayStartMs(_insightDay);
            long from = dayStart + (long)Math.Floor(start) * 1000L;
            long to = dayStart + (long)Math.Ceiling(end) * 1000L;
            if (_flowData.Report != null && _flowData.Report.Segments != null)
            {
                for (int i = 0; i < _flowData.Report.Segments.Count; i++)
                {
                    FlowSegment segment = _flowData.Report.Segments[i];
                    if (segment.EndMs > from && segment.StartMs < to) return true;
                }
            }
            if (_flowData.Sessions != null)
            {
                for (int i = 0; i < _flowData.Sessions.Count; i++)
                {
                    FlowSessionRow row = _flowData.Sessions[i];
                    if (row.EndMs > from && row.StartMs < to) return true;
                }
            }
            if (_flowData.Bursts != null)
            {
                for (int i = 0; i < _flowData.Bursts.Count; i++)
                {
                    FlowBurstRow burst = _flowData.Bursts[i];
                    if (burst.EndMs > from && burst.StartMs < to) return true;
                }
            }
            return false;
        }

        /// <summary>联动信息条:前台应用 / 完整标题 / 心流状态 / 局部输入密度。</summary>
        private void PaintFlowDetail(Graphics g, float x, float y, float w, FlowBoardData data)
        {
            InsightSemanticColors palette = InsightSemanticColors.Current;
            int focus = _timelineDrag.FocusSec;
            if (focus < 0 && _rhythmSelection.HasValue)
            {
                if (_rhythmSelection.Kind == RhythmIntervalKind.Future)
                {
                    AppText(g, "选中区间尚未发生 · 不提供心流聚焦",
                        _fInsightSmall, palette.InsightMuted, new RectangleF(x, y, w, 18f), false);
                    return;
                }
                double from, to;
                if (!RhythmSelectionIntersectsFlow(out from, out to))
                {
                    AppText(g, CanFocusRhythmSelectionInFlow()
                        ? "选中区间不在当前心流视口 · 可点「心流中查看」显式聚焦"
                        : "选中区间没有可用的心流记录",
                        _fInsightSmall, palette.InsightMuted, new RectangleF(x, y, w, 18f), false);
                    return;
                }
                if (!CanFocusRhythmSelectionInFlow())
                {
                    AppText(g, "选中区间没有可用的心流记录",
                        _fInsightSmall, palette.InsightMuted, new RectangleF(x, y, w, 18f), false);
                    return;
                }
            }
            if (focus < 0)
            {
                AppText(g, "在轨道上拖动可平移视窗 · 滚轮缩放 · 单击选中分钟 · 双击复位全天",
                    _fInsightSmall, palette.InsightMuted, new RectangleF(x, y, w, 18f), false);
                return;
            }

            FlowSessionRow row = data.SessionAt(focus);
            long atMs = FlowBoard.DayStartMs(data.Day) + focus * 1000L;
            FlowState state = data.StateAt(atMs);
            string time = (focus / 3600).ToString("00") + ":" + ((focus % 3600) / 60).ToString("00");
            string app = row == null ? "无前台记录" : (string.IsNullOrEmpty(row.ProcessName) ? "未知应用" : row.ProcessName);
            string title = row == null ? "" : (row.WindowTitle ?? "");
            double density = data.DensityAt(focus);
            FlowDiagnostic diag = data.Report.Normalized == null
                ? null
                : FlowAnalyzer.DiagnoseNormalized(data.Report.Normalized, data.Bursts, atMs, FlowUiConfig);
            string reason = FlowReason(state, diag);

            using (SolidBrush sub = new SolidBrush(palette.ChartText))
            using (StringFormat clip = new StringFormat())
            {
                clip.Trimming = StringTrimming.EllipsisCharacter;
                clip.FormatFlags = StringFormatFlags.NoWrap;
                string line = time + " · " + app + " · " + FlowLabel(state);
                if (reason.Length > 0) line += " · " + reason;
                line += " · 局部 " + density.ToString("0") + " 键/分";
                if (title.Length > 0) line += " · " + title;
                g.DrawString(line, _fInsightSmall, sub, new RectangleF(x, y, w, 20f), clip);
            }
        }

        /// <summary>悬停诊断文案:专注段给粘性/输入,碎片段给最可能的打断原因。</summary>
        private static string FlowReason(FlowState state, FlowDiagnostic diag)
        {
            if (state == FlowState.Idle) return "无键鼠输入";
            if (diag == null) return "";
            if (state == FlowState.Deep || state == FlowState.Normal)
            {
                int rate = (int)Math.Round(diag.EffectiveInput * 60.0 / FlowUiConfig.WindowSeconds);
                return "粘性 " + (diag.Stickiness * 100.0).ToString("0") + "% · " + rate + " 键鼠/分";
            }
            if (diag.EffectiveInput < FlowUiConfig.MinInputPerWindow) return "输入不足 / 停顿过长";
            if (diag.IkiCv > FlowUiConfig.IkiCvMax || diag.IkiVar > FlowUiConfig.IkiVarMax) return "停顿过长";
            if (diag.LongCheckouts > 0) return "长切出 / 停顿过长";
            if (diag.Stickiness < FlowUiConfig.NormalStickinessThreshold
                || diag.DistinctCategories > FlowUiConfig.MaxCategoriesPerWindow) return "切窗频繁";
            if (diag.MaxUnrelatedRun >= FlowUiConfig.UnrelatedSwitchLimit) return "连续切出";
            if (diag.WorkToNonWork > FlowUiConfig.MaxWorkToNonWork) return "工作流被打断";
            return "节律不稳";
        }

        private static string ShortApp(string processName)
        {
            if (string.IsNullOrEmpty(processName)) return "未知应用";
            string name = processName;
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 4);
            return name;
        }

        // ---------------------------------------------------------------- 交互入口

        /// <summary>轨道是否捕获该点(传入未滚动的内容坐标；内部加当前滚动偏移)。</summary>
        private bool FlowTrackHit(float cx, float cy)
        {
            if (_insightLayout == null || !_insightLayout.ShowFlow) return false;
            if (cy < _insightLayout.Viewport.Top || cy > _insightLayout.Viewport.Bottom) return false;
            return _timelineDrag.HitTrack(cx, cy);
        }

        private void ResetFlowTagCache()
        {
            _flowData = null;
            _flowDataDay = DateTime.MinValue;
            _flowDataAt = DateTime.MinValue;
            _flowTaggedDay = DateTime.MinValue;
            _flowViewDay = DateTime.MinValue;
            _flowViewApplied = false;
        }
    }
}
