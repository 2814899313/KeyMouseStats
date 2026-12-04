using System;
using System.Drawing;
using KeyMouseStats;

/// <summary>
/// 「时间洞察 · 单日时间轴」纯布局几何回归。
/// 页面不再滚动：所有尺寸都必须 MaxScroll == 0，模块按优先级收缩/隐藏。
/// </summary>
internal static class RhythmTimelineLayoutTests
{
    private static int _checks;

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _checks++;
    }

    private static void Near(float actual, float expected, float tolerance, string message)
    {
        Check(Math.Abs(actual - expected) <= tolerance, message + "（期望 " + expected + "，实际 " + actual + "）");
    }

    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("RhythmTimelineLayoutTests", Run);
    }

    private static void Run()
    {
        Check(RhythmTimelineLayout.PageX == 24f, "页面左边距保持 24");
        Check(RhythmTimelineLayout.SessionRowHeight >= 26f, "明细行高不小于 26");
        Scenario("2560x1440", 2320f, 1306f, 30, RhythmTimelineLayout.ModeFull);
        Scenario("1920x1080", 1680f, 946f, 30, RhythmTimelineLayout.ModeFull);
        Scenario("1600x954", 1360f, 820f, 4, RhythmTimelineLayout.ModeFull);
        Scenario("1366x768", 1126f, 634f, 4, RhythmTimelineLayout.ModeMedium);
        Scenario("1072x724", 832f, 590f, 17, RhythmTimelineLayout.ModeMedium);
        Scenario("911x485", 671f, 351f, 4, RhythmTimelineLayout.ModeCompact);
        Scenario("683x364", 443f, 230f, 4, RhythmTimelineLayout.ModeCompact);

        RhythmTimelineLayout a = RhythmTimelineLayout.Compute(799f, 150f, 700f, 32f, 84f, 140f, 4, true);
        Check(a.KpiColumns == 4 && a.KpiRows == 1, "紧凑档 Cw 799 使用 1×4 KPI");
        RhythmTimelineLayout b = RhythmTimelineLayout.Compute(800f, 150f, 700f, 32f, 84f, 140f, 4, true);
        Check(b.KpiColumns == 4 && b.KpiRows == 1, "紧凑档 Cw 800 使用 1×4 KPI");
        RhythmTimelineLayout c = RhythmTimelineLayout.Compute(419f, 150f, 700f, 32f, 84f, 140f, 4, true);
        Check(c.KpiColumns == 4 && c.KpiRows == 1, "Cw 419 使用紧凑 1×4 KPI");
        RhythmTimelineLayout d = RhythmTimelineLayout.Compute(320f, 150f, 700f, 32f, 84f, 140f, 4, true);
        Check(d.KpiCards[0].Width > 0f && d.Timeline.Width > 0f, "极窄窗口仍有正尺寸和时间轴");

        RhythmTimelineLayout mid = RhythmTimelineLayout.Compute(832f, 150f, 590f, 32f, 84f, 140f, 30, true);
        Check(mid.MaxScroll == 0f, "滚动范围恒为 0");
        Check(mid.SessionRows <= mid.SessionCapacity, "可见行数不超过容量");
        Check(!mid.ShowSessions, "1072×724 隐藏明细卡");
        Check(mid.ShowFlow && mid.DetailsSummaryOnly, "1072×724 保留心流并使用一行摘要");

        RhythmTimelineLayout noScroll = RhythmTimelineLayout.Compute(2320f, 150f, 2000f, 32f, 84f, 140f, 4, true);
        Check(noScroll.MaxScroll == 0f, "大窗口同样无滚动");

        RhythmTimelineLayout empty = RhythmTimelineLayout.Compute(832f, 150f, 590f, 32f, 84f, 140f, 0, false);
        Check(empty.ShowFlow && empty.Flow.Height > 0f, "无数据时保留紧凑心流卡");
        Check(empty.FlowTrack.Width == 0f, "无数据不伪造心流轨道");
        Check(empty.SessionRows == 0 && empty.SessionCapacity == 0, "空明细没有分页状态");

        // 1600×954 / 1920×1080 / 2560×1440：桌面高度只允许主图与心流吸收，
        // 不允许出现“只差几像素”的滚动条，也不允许 2K 页尾留下大块空壳。
        RhythmTimelineLayout desk = RhythmTimelineLayout.Compute(1360f, 126f, 820f, 32f, 84f, 140f, 4, true);
        Check(desk.MaxScroll == 0f, "1600×954 无滚动条");
        Check(desk.Mode == RhythmTimelineLayout.ModeFull, "1600×954 恢复完整档");
        Check(desk.ShowSessions && desk.ShowGaps, "1600×954 明细卡与空档卡恢复");
        RhythmTimelineLayout wide = RhythmTimelineLayout.Compute(1680f, 126f, 946f, 32f, 84f, 140f, 4, true);
        Check(wide.MaxScroll == 0f, "1920×1080 无滚动条");
        Check(wide.Flow.Height > 320f, "1920×1080 心流卡吸收剩余高度");
        RhythmTimelineLayout tall = RhythmTimelineLayout.Compute(2320f, 126f, 1306f, 32f, 84f, 140f, 4, true);
        Check(tall.MaxScroll == 0f, "2560×1440 无滚动条");
        Check(tall.Flow.Height >= 560f, "2560×1440 心流卡填充剩余高度");
        Check(tall.FlowTrack.Height >= 380f, "2560×1440 心流轨道随高度增长");
        Check(tall.Flow.Bottom <= 1306f - RhythmTimelineLayout.BottomPad + 0.01f, "2560×1440 心流卡不越过内容底边");
        RhythmTimelineLayout emptyDesk = RhythmTimelineLayout.Compute(1360f, 126f, 820f, 32f, 84f, 140f, 0, false);
        Check(Math.Abs(emptyDesk.Flow.Height - RhythmTimelineLayout.FlowEmptyHeight) < 0.01f, "无数据心流卡保持紧凑");
        RhythmTimelineLayout emptyTall = RhythmTimelineLayout.Compute(2320f, 126f, 1306f, 32f, 84f, 140f, 30, false, 3);
        Check(emptyTall.Flow.Top >= emptyTall.Sessions.Bottom - 0.01f, "无数据 2K 心流卡仍在明细下方（"
            + emptyTall.Sessions.Bottom + " / " + emptyTall.Flow.Top + "）");

        RhythmTimelineLayout wideRows = RhythmTimelineLayout.Compute(1360f, 126f, 820f, 32f, 84f, 140f,
            30, false, 0);
        Check(wideRows.SessionRows == wideRows.SessionCapacity, "窗口放得下多少就展示多少，不再分页");
        Check(wideRows.SessionRows <= RhythmTimelineLayout.SessionRowsPerPageWide,
            "常规窗口明细行数不超过宽档上限");
        Check(wideRows.SessionRows >= RhythmTimelineLayout.SessionRowsMin,
            "完整档至少展示 4 行");
        Check(Math.Abs(wideRows.Gaps.Height - RhythmTimelineLayout.GapsEmptyHeight) < 0.01f,
            "无长空档时右卡使用紧凑高度");

        // 档位滞回：进入 1600×954 后，缩到只差几像素仍保持完整档。
        RhythmTimelineLayout leaving = RhythmTimelineLayout.Compute(1350f, 126f, 806f, 32f, 84f, 140f,
            4, true, 0, RhythmTimelineLayout.ModeFull);
        Check(leaving.Mode == RhythmTimelineLayout.ModeFull, "完整档退出使用 -8px 滞回");
        RhythmTimelineLayout entering = RhythmTimelineLayout.Compute(1350f, 126f, 806f, 32f, 84f, 140f,
            4, true, 0, RhythmTimelineLayout.ModeMedium);
        Check(entering.Mode == RhythmTimelineLayout.ModeMedium, "完整档进入使用 +12px 滞回");

        ToolbarPack();
        Console.WriteLine("RhythmTimelineLayoutTests: " + _checks + " 项断言通过");
    }

    private static void Scenario(string name, float cw, float pageBottom, int count, int expectedMode)
    {
        RhythmTimelineLayout l = RhythmTimelineLayout.Compute(cw, 126f, pageBottom, 32f, 84f, 140f, count, true);
        Check(l.Viewport.Width > 0f && l.Viewport.Height > 0f, name + " 视口有效");
        Check(l.Mode == expectedMode, name + " 命中预期档位");
        Check(l.MaxScroll == 0f, name + " 不滚动");
        Check(l.ContentHeight <= l.Viewport.Height + 0.01f, name + " 内容高度不超过视口");
        Check(l.KpiCards.Length == 4, name + " 四张 KPI");
        for (int i = 0; i < l.KpiCards.Length; i++)
        {
            Check(l.KpiCards[i].Width > 0f && l.KpiCards[i].Height > 0f, name + " KPI 尺寸有效 " + i);
            Check(Within(l.KpiCards[i], l.Viewport), name + " KPI 在视口内 " + i);
            for (int j = i + 1; j < l.KpiCards.Length; j++)
                Check(!l.KpiCards[i].IntersectsWith(l.KpiCards[j]), name + " KPI 不重叠 " + i + "/" + j);
        }
        Check(l.Timeline.Y >= l.KpiCards[0].Bottom, name + " 时间轴在 KPI 下方");
        Check(l.Timeline.Width > 0f && l.Timeline.Height > 0f, name + " 时间轴尺寸有效");
        Check(Within(l.Timeline, l.Viewport), name + " 时间轴在视口内");
        if (l.ShowSessions)
        {
            Check(l.Sessions.Width > 0f && l.Sessions.Height > 0f, name + " 明细尺寸有效");
            Check(Within(l.Sessions, l.Viewport), name + " 明细在视口内");
            Check(l.Sessions.Y >= l.Timeline.Bottom, name + " 明细在时间轴下方");
        }
        else Check(l.Sessions.Width == 0f && l.Sessions.Height == 0f, name + " 隐藏明细不占几何");
        if (l.ShowGaps)
        {
            Check(l.Gaps.Width > 0f && l.Gaps.Height > 0f, name + " 空档尺寸有效");
            Check(Within(l.Gaps, l.Viewport), name + " 空档在视口内");
        }
        else Check(l.Gaps.Width == 0f && l.Gaps.Height == 0f, name + " 隐藏空档不占几何");
        if (l.ShowFlow)
        {
            Check(l.Flow.Width > 0f && l.Flow.Height > 0f, name + " 心流卡保留");
            Check(Within(l.Flow, l.Viewport), name + " 心流卡在视口内");
            Check(l.Flow.Y >= l.Timeline.Bottom, name + " 心流在时间轴下方");
            if (l.FlowTrack.Width > 0f)
            {
                Check(l.FlowTrack.Height >= RhythmTimelineLayout.FlowTrackMinHeight,
                    name + " 心流轨道有最小有效高度");
                Check(l.FlowTrack.Top >= l.Flow.Top && l.FlowTrack.Bottom <= l.Flow.Bottom, name + " 轨道在卡片内");
                Check(l.FlowDetail.Top >= l.FlowTrack.Bottom && l.FlowDetail.Bottom <= l.Flow.Bottom,
                    name + " 详情在轨道下方且在卡片内");
            }
        }
        else Check(l.Flow.Width == 0f && l.Flow.Height == 0f, name + " 隐藏心流不占几何");
        Check(l.SessionCapacity >= 0, name + " 无分页状态");
        Check(l.SessionRows >= 0 && l.SessionRows <= l.SessionCapacity, name + " 可见行数有效");
    }

    private static bool Within(RectangleF rect, RectangleF bounds)
    {
        return rect.Left >= bounds.Left - 0.01f && rect.Top >= bounds.Top - 0.01f
            && rect.Right <= bounds.Right + 0.01f && rect.Bottom <= bounds.Bottom + 0.01f;
    }

    private static void ToolbarPack()
    {
        float[] widths = { 316f, 192f, 276f };
        bool[] right = { false, false, true };
        RhythmToolbarLayout wide = RhythmToolbarLayout.Pack(832f, 10f, 6f, 32f, widths, right);
        Check(wide.Rows == 1 && near(wide.Height, 32f), "Cw 832 工具栏单行");
        Check(wide.Slots[2].Rect.Right <= 832.01f && wide.Slots[2].Rect.X >= wide.Slots[1].Rect.Right,
            "Cw 832 范围组不与指标组重叠");

        RhythmToolbarLayout narrow = RhythmToolbarLayout.Pack(671f, 10f, 6f, 32f, widths, right);
        Check(narrow.Rows == 1, "Cw 671 工具栏仍为单行");
        for (int i = 0; i < narrow.Slots.Length; i++)
        {
            Check(narrow.Slots[i].Rect.Width > 0f, "工具栏槽位宽度有效 " + i);
            Check(narrow.Slots[i].Rect.Left >= -0.01f && narrow.Slots[i].Rect.Right <= 671.01f,
                "工具栏槽位在宽度内 " + i);
        }
        for (int i = 0; i < narrow.Slots.Length; i++)
            for (int j = i + 1; j < narrow.Slots.Length; j++)
                Check(!narrow.Slots[i].Rect.IntersectsWith(narrow.Slots[j].Rect),
                    "工具栏槽位不重叠 " + i + "/" + j);

        RhythmToolbarLayout clamped = RhythmToolbarLayout.Pack(320f, 10f, 6f, 32f, new float[] { 500f, 192f }, new bool[] { false, true });
        Check(clamped.Rows == 1, "超窄工具栏不换行");
        Check(clamped.Slots[0].Rect.Width <= 320f && clamped.Slots[0].Rect.Right <= 320.01f, "超宽槽位夹到 Cw");
        Check(clamped.Slots[1].Rect.Right <= 320.01f, "右对齐槽位不越界");
    }

    private static bool near(float a, float b)
    {
        return Math.Abs(a - b) <= 0.01f;
    }
}
