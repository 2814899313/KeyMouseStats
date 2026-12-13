using System;
using System.Drawing;

namespace KeyMouseStats
{
    /// <summary>工具栏中的一个控件组。只保存几何，不持有 Graphics。</summary>
    internal sealed class RhythmToolbarSlot
    {
        internal float Width;
        internal bool RightAligned;
        internal RectangleF Rect;
    }

    /// <summary>
    /// 时间洞察工具栏的单行布局。
    /// 宽度不足时按比例收缩各控件组，绝不换行把页面内容整体下推。
    /// 只做水平装箱，不依赖具体控件类型；绘制层按槽位顺序画视图/指标/范围组。
    /// </summary>
    internal sealed class RhythmToolbarLayout
    {
        internal RhythmToolbarSlot[] Slots;
        internal int Rows;
        internal float Height;

        internal static RhythmToolbarLayout Pack(float cw, float gap, float rowGap, float rowHeight,
            float[] widths, bool[] rightAligned)
        {
            RhythmToolbarLayout result = new RhythmToolbarLayout();
            int count = widths == null ? 0 : widths.Length;
            result.Slots = new RhythmToolbarSlot[count];
            result.Rows = 1;
            result.Height = rowHeight;
            if (count == 0) return result;

            float widthLimit = cw > 0f ? cw : 1f;
            float gapTotal = Math.Max(0f, gap) * (count - 1);
            float available = Math.Max(1f, widthLimit - gapTotal);
            float requested = 0f;
            for (int i = 0; i < count; i++) requested += Math.Max(1f, widths[i]);
            float scale = requested > available ? available / requested : 1f;

            float x = 0f;
            for (int i = 0; i < count; i++)
            {
                float width = Math.Max(1f, widths[i]) * scale;
                if (width > widthLimit) width = widthLimit;
                bool right = rightAligned != null && i < rightAligned.Length && rightAligned[i];
                float left = right ? Math.Max(0f, widthLimit - width) : x;
                if (left + width > widthLimit) left = Math.Max(0f, widthLimit - width);
                RhythmToolbarSlot slot = new RhythmToolbarSlot();
                slot.Width = width;
                slot.RightAligned = right;
                slot.Rect = new RectangleF(left, 0f, width, rowHeight);
                result.Slots[i] = slot;
                x = left + width + Math.Max(0f, gap);
            }
            return result;
        }
    }

    /// <summary>
    /// 「时间洞察 · 单日时间轴」的统一布局结果。
    /// 页面不再滚动：内容按优先级压缩/隐藏，所有几何都落在视口内。
    /// 所有数值均为内容坐标（未叠加 DPI 缩放）。
    /// </summary>
    internal sealed class RhythmTimelineLayout
    {
        internal const float PageX = 24f;
        internal const float SectionGap = 12f;
        internal const float KpiGap = 12f;
        internal const float DetailHeaderHeight = 62f;
        internal const float DetailFooterBinsRight = 24f;
        internal const float DetailFooterBinsBottom = 84f;
        internal const float SessionRowHeight = 26f;
        internal const float DetailMinHeight = 232f;
        internal const float DetailMinHeightBinsRight = 192f;
        internal const float DetailMaxHeight = 560f;
        internal const float GapsHeight = 210f;
        internal const float GapsEmptyHeight = 150f;
        internal const int SessionRowsPerPageWide = 12;
        internal const int SessionRowsMin = 4;
        internal const float FlowMinDataHeight = 204f;
        internal const float FlowEmptyHeight = 96f;
        // 2K 等高视口把剩余高度给心流主图，而不是在页尾留下大块空背景。
        internal const float FlowMaxHeight = 600f;
        internal const float FlowTrackTopOffset = 116f;
        internal const float FlowTrackBottomReserve = 40f;
        internal const float FlowTrackMinHeight = 48f;
        internal const float FlowTrackMaxHeight = 420f;
        internal const float BottomPad = 12f;

        internal const int ModeCompact = 0;
        internal const int ModeMedium = 1;
        internal const int ModeFull = 2;

        internal RectangleF Viewport;
        internal RectangleF[] KpiCards;
        internal RectangleF Timeline;
        internal RectangleF Sessions;
        internal RectangleF Gaps;
        internal RectangleF Flow;
        internal RectangleF FlowTrack;
        internal RectangleF FlowDetail;
        internal float ToolbarHeight;
        /// <summary>相对 viewportTop 的内容高度。无滚动时恒等于视口高度。</summary>
        internal float ContentHeight;
        /// <summary>永远为 0：只读属性让回归断言能直接验证“没有滚动范围”。</summary>
        internal float MaxScroll { get { return 0f; } }
        internal int KpiColumns;
        internal int KpiRows;
        internal bool StackedDetails;
        internal bool BinsRight;
        internal int SessionCapacity;
        internal int SessionRows;
        internal int Mode;
        internal bool ShowSessions;
        internal bool ShowGaps;
        internal bool ShowFlow;
        internal bool DetailsSummaryOnly;
        internal bool TimelineCompact;

        internal static RhythmTimelineLayout Compute(float cw, float viewportTop, float viewportBottom,
            float toolbarHeight, float kpiHeight, float timelineHeight,
            int sessionCount, bool flowHasData)
        {
            return Compute(cw, viewportTop, viewportBottom, toolbarHeight, kpiHeight,
                timelineHeight, sessionCount, flowHasData, -1, -1);
        }

        internal static RhythmTimelineLayout Compute(float cw, float viewportTop, float viewportBottom,
            float toolbarHeight, float kpiHeight, float timelineHeight,
            int sessionCount, bool flowHasData, int gapCount)
        {
            return Compute(cw, viewportTop, viewportBottom, toolbarHeight, kpiHeight,
                timelineHeight, sessionCount, flowHasData, gapCount, -1);
        }

        internal static RhythmTimelineLayout Compute(float cw, float viewportTop, float viewportBottom,
            float toolbarHeight, float kpiHeight, float timelineHeight,
            int sessionCount, bool flowHasData, int gapCount, int previousMode)
        {
            RhythmTimelineLayout layout = new RhythmTimelineLayout();
            if (cw < 1f) cw = 1f;
            if (viewportBottom < viewportTop) viewportBottom = viewportTop;
            if (kpiHeight < 1f) kpiHeight = 1f;
            if (timelineHeight < 1f) timelineHeight = 1f;

            layout.ToolbarHeight = toolbarHeight;
            layout.Viewport = new RectangleF(PageX, viewportTop, cw, Math.Max(0f, viewportBottom - viewportTop));
            float viewportH = layout.Viewport.Height;
            layout.Mode = ChooseMode(cw, viewportH, previousMode);

            // ---- KPI：4 张永不隐藏，窄/矮窗口只压缩卡片高度，不缩字号。
            if (layout.Mode == ModeCompact)
            {
                layout.KpiColumns = cw >= 380f ? 4 : cw >= 220f ? 2 : 1;
                layout.KpiRows = (4 + layout.KpiColumns - 1) / layout.KpiColumns;
                float availableForKpi = viewportH - SectionGap - 36f;
                float perRow = (availableForKpi - (layout.KpiRows - 1) * KpiGap) / layout.KpiRows;
                if (perRow < 30f) perRow = 30f;
                if (perRow > 56f) perRow = 56f;
                kpiHeight = perRow;
            }
            else
            {
                layout.KpiColumns = cw >= 800f ? 4 : cw >= 420f ? 2 : 1;
                layout.KpiRows = layout.KpiColumns >= 4 ? 1 : layout.KpiColumns == 2 ? 2 : 4;
            }

            layout.KpiCards = new RectangleF[4];
            float cardWidth = (cw - KpiGap * (layout.KpiColumns - 1)) / layout.KpiColumns;
            if (cardWidth < 1f) cardWidth = 1f;
            for (int i = 0; i < 4; i++)
            {
                int row = i / layout.KpiColumns;
                int col = i % layout.KpiColumns;
                layout.KpiCards[i] = new RectangleF(PageX + col * (cardWidth + KpiGap),
                    viewportTop + row * (kpiHeight + KpiGap), cardWidth, kpiHeight);
            }
            float kpiBlock = layout.KpiRows * kpiHeight + (layout.KpiRows - 1) * KpiGap;
            float y = viewportTop + kpiBlock + SectionGap;

            layout.StackedDetails = cw < 760f;
            float detailWidth = layout.StackedDetails ? cw : (cw - SectionGap) * 7f / 12f;
            float gapsWidth = layout.StackedDetails ? cw : cw - detailWidth - SectionGap;
            if (detailWidth < 1f) detailWidth = 1f;
            if (gapsWidth < 1f) gapsWidth = 1f;
            layout.BinsRight = detailWidth >= 620f;
            int footer = layout.BinsRight ? (int)DetailFooterBinsRight : (int)DetailFooterBinsBottom;
            float detailMin = layout.BinsRight ? DetailMinHeightBinsRight : DetailMinHeight;
            float detailMax = detailMaxForRows(layout.BinsRight, footer, SessionRowsPerPageWide);

            ResetRects(layout);
            if (layout.Mode == ModeCompact)
            {
                float timelineH = viewportH - kpiBlock - SectionGap;
                if (timelineH < 24f) timelineH = 24f;
                layout.Timeline = new RectangleF(PageX, y, cw, timelineH);
                layout.TimelineCompact = true;
                layout.ShowFlow = false;
                layout.ShowSessions = false;
                layout.ShowGaps = false;
                layout.DetailsSummaryOnly = false;
                layout.Flow = RectangleF.Empty;
            }
            else if (layout.Mode == ModeMedium)
            {
                float flowH = flowHasData ? FlowMinDataHeight : FlowEmptyHeight;
                float timelineH = viewportH - kpiBlock - SectionGap * 2f - flowH;
                if (timelineH < 80f) timelineH = 80f;
                float timelineCap = flowHasData ? 220f : 320f;
                if (timelineH > timelineCap) timelineH = timelineCap;
                flowH = viewportH - kpiBlock - SectionGap * 2f - timelineH;
                if (flowH < 72f) flowH = 72f;
                layout.Timeline = new RectangleF(PageX, y, cw, timelineH);
                layout.TimelineCompact = timelineH < 110f;
                layout.ShowFlow = true;
                layout.ShowSessions = false;
                layout.ShowGaps = false;
                layout.DetailsSummaryOnly = true;
                layout.Flow = new RectangleF(PageX, layout.Timeline.Bottom + SectionGap, cw, flowH);
            }
            else
            {
                float timelineH = timelineHeight;
                if (timelineH < 110f) timelineH = 110f;
                layout.Timeline = new RectangleF(PageX, y, cw, timelineH);
                layout.TimelineCompact = timelineH < 110f;
                layout.ShowFlow = true;
                layout.ShowSessions = true;
                layout.ShowGaps = true;
                layout.DetailsSummaryOnly = false;

                float flowH = flowHasData ? FlowMinDataHeight : FlowEmptyHeight;
                float blockTop = layout.Timeline.Bottom + SectionGap;
                int rows = Math.Max(0, Math.Min(SessionRowsPerPageWide, sessionCount));
                float initialRows = Math.Max(1, Math.Min(SessionRowsMin, rows));
                float detailH = HeaderPlusRows(layout.BinsRight, footer, initialRows);
                if (detailH < detailMin) detailH = detailMin;
                if (detailH > detailMax) detailH = detailMax;
                float gapH = gapCount <= 0 ? GapsEmptyHeight : GapsHeight;

                // 先尝试完整展示；空间实在不够时再按 P2 的优先顺序隐藏。
                float availableBottom = viewportBottom - BottomPad;
                float minBlock = Math.Min(detailH, gapH);
                float capacity = availableBottom - blockTop - SectionGap - flowH;
                if (capacity < minBlock)
                {
                    layout.ShowGaps = false;
                    if (capacity < detailMin)
                    {
                        layout.ShowSessions = false;
                        layout.DetailsSummaryOnly = true;
                        detailH = capacity > 0f ? capacity : 0f;
                    }
                    else
                    {
                        detailH = capacity;
                    }
                    gapH = 0f;
                }

                float blockH = Math.Max(detailH, gapH);
                for (int guard = 0; guard < 4; guard++)
                {
                    blockH = Math.Max(detailH, gapH);
                    float bottom = blockTop + blockH + SectionGap + flowH;
                    float extra = availableBottom - bottom;
                    if (extra <= 0.5f) break;
                    float flowRoom = flowHasData ? FlowMaxHeight - flowH : 0f;
                    if (flowRoom > 0f)
                    {
                        float grow = Math.Min(extra * 0.9f, flowRoom);
                        flowH += grow;
                        extra -= grow;
                    }
                    float detailRoom = layout.ShowSessions ? detailMax - detailH : 0f;
                    if (extra > 0.5f && detailRoom > 0f)
                    {
                        float grow = Math.Min(extra, detailRoom);
                        detailH += grow;
                        extra -= grow;
                    }
                    if (extra > 0.5f)
                    {
                        // 心流无数据固定 96、明细最多 12 行时，剩余高度交给时间轴主图，
                        // 保证 2K 上也不会在页尾留下大块空白。
                        timelineH += extra;
                        extra = 0f;
                    }
                    if (extra <= 0.5f) break;
                }

                // 时间轴长高后重新取块起点，避免明细/心流压到时间轴上。
                blockTop = y + timelineH + SectionGap;
                blockH = Math.Max(layout.ShowSessions ? detailH : 0f, layout.ShowGaps ? gapH : 0f);
                float finalBottom = blockTop + blockH + SectionGap + flowH;
                if (finalBottom > availableBottom)
                {
                    float overflow = finalBottom - availableBottom;
                    float room = flowH - 72f;
                    if (room > 0f)
                    {
                        float cut = Math.Min(overflow, room);
                        flowH -= cut;
                        overflow -= cut;
                    }
                    if (overflow > 0f && layout.ShowSessions)
                    {
                        detailH = Math.Max(0f, detailH - overflow);
                        if (detailH < detailMin) layout.ShowSessions = false;
                    }
                    blockH = Math.Max(layout.ShowSessions ? detailH : 0f, layout.ShowGaps ? gapH : 0f);
                }

                layout.Timeline = new RectangleF(PageX, y, cw, timelineH);
                layout.TimelineCompact = timelineH < 110f;
                layout.Sessions = layout.ShowSessions
                    ? new RectangleF(PageX, blockTop, detailWidth, detailH)
                    : RectangleF.Empty;
                layout.Gaps = layout.ShowGaps
                    ? new RectangleF(PageX + (layout.StackedDetails ? 0f : detailWidth + SectionGap),
                        blockTop, gapsWidth, gapH)
                    : RectangleF.Empty;
                layout.Flow = new RectangleF(PageX, blockTop + blockH + SectionGap, cw, flowH);
            }

            layout.ContentHeight = viewportH;

            int capacityRows = 0;
            if (layout.ShowSessions)
            {
                capacityRows = LayoutFrame.CalcVisibleRows(layout.Sessions.Height,
                    DetailHeaderHeight, footer, SessionRowHeight, 40f, int.MaxValue);
                if (capacityRows < 1) capacityRows = 1;
            }
            layout.SessionCapacity = capacityRows;
            layout.SessionRows = layout.ShowSessions
                ? Math.Min(capacityRows, Math.Max(0, sessionCount)) : 0;

            if (layout.ShowFlow && flowHasData)
            {
                float topOffset = layout.Flow.Height >= 180f ? FlowTrackTopOffset : Math.Max(56f, layout.Flow.Height * 0.44f);
                float available = layout.Flow.Height - topOffset - FlowTrackBottomReserve;
                if (available < 24f) available = 24f;
                float trackHeight = Math.Min(FlowTrackMaxHeight, available);
                layout.FlowTrack = new RectangleF(layout.Flow.X + 16f, layout.Flow.Y + topOffset,
                    layout.Flow.Width - 32f, trackHeight);
                float detailY = layout.FlowTrack.Bottom + 20f;
                if (detailY + 18f > layout.Flow.Bottom - 4f) detailY = Math.Max(layout.FlowTrack.Bottom + 2f,
                    layout.Flow.Bottom - 22f);
                layout.FlowDetail = new RectangleF(layout.Flow.X + 16f, detailY,
                    Math.Max(1f, layout.Flow.Width - 32f), 18f);
            }
            return layout;
        }

        private static int ChooseMode(float cw, float viewportH, int previousMode)
        {
            // 滞回：进入用 +12，退出用 -8，避免窗口在临界点抖动。
            bool fullEnter = cw >= 1360f && viewportH >= 694f;
            bool fullStay = cw >= 1340f && viewportH >= 674f;
            if (previousMode == ModeFull)
            {
                if (fullStay) return ModeFull;
            }
            else if (fullEnter) return ModeFull;

            if (previousMode == ModeMedium)
            {
                if (cw >= 812f && viewportH >= 392f) return ModeMedium;
            }
            else if (cw >= 832f && viewportH >= 412f) return ModeMedium;
            return ModeCompact;
        }

        private static float detailMaxForRows(bool binsRight, int footer, int rows)
        {
            if (rows < SessionRowsMin) rows = SessionRowsMin;
            float height = DetailHeaderHeight + footer + 8f + rows * SessionRowHeight;
            if (height > DetailMaxHeight) height = DetailMaxHeight;
            return height;
        }

        private static float HeaderPlusRows(bool binsRight, int footer, float rows)
        {
            if (rows < 1f) rows = 1f;
            return DetailHeaderHeight + footer + 8f + rows * SessionRowHeight;
        }

        private static void ResetRects(RhythmTimelineLayout layout)
        {
            layout.Timeline = RectangleF.Empty;
            layout.Sessions = RectangleF.Empty;
            layout.Gaps = RectangleF.Empty;
            layout.Flow = RectangleF.Empty;
            layout.FlowTrack = RectangleF.Empty;
            layout.FlowDetail = RectangleF.Empty;
        }

        internal static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
