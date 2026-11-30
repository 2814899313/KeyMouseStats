using Kms.Render.Tokens;

namespace Kms.App.Layout;

/// <summary>
/// 4.3.0-pre 官方精选矩阵：六种风格 × 九页。显式工厂与坐标不依赖反射；
/// 每次创建都返回独立工作副本，standard 沿用现有默认布局与次级视图约定。
/// </summary>
public static class DefaultLayouts
{
    public const string Standard = "standard";
    public const string Zen = "zen";
    public const string Telemetry = "telemetry";
    public const string Gallery = "gallery";
    public const string Creator = "creator";
    public const string Compact = "compact";

    public static IReadOnlyList<string> Pages { get; } = Array.AsReadOnly<string>(
    [
        PageIds.Overview, PageIds.Trends, PageIds.Hourly, PageIds.Keys, PageIds.Apps,
        PageIds.Insights, PageIds.Chars, PageIds.Daily, PageIds.Heatmap
    ]);

    public static PageLayoutConfig Create(string styleId, string pageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(styleId);
        ArgumentException.ThrowIfNullOrWhiteSpace(pageId);
        PageLayoutConfig layout = styleId switch
        {
            Standard => CreateStandard(pageId),
            Zen => CreateZen(pageId),
            Telemetry => CreateTelemetry(pageId),
            Gallery => CreateGallery(pageId),
            Creator => CreateCreator(pageId),
            Compact => CreateCompact(pageId),
            _ => throw new ArgumentException($"未知官方风格：{styleId}。", nameof(styleId))
        };
        ApplyCardStyles(layout, styleId);
        return layout;
    }

    public static IReadOnlyList<PageLayoutConfig> CreateAll(string styleId) =>
        Pages.Select(pageId => Create(styleId, pageId)).ToArray();

    private static PageLayoutConfig CreateStandard(string pageId) => pageId switch
    {
        PageIds.Overview => LayoutPresets.CreateOverview(),
        PageIds.Trends => LayoutPresets.CreateTrends(),
        PageIds.Hourly => LayoutPresets.CreateHourly(),
        PageIds.Keys => LayoutPresets.CreateKeys(),
        PageIds.Apps => LayoutPresets.CreateApps(),
        PageIds.Insights => LayoutPresets.CreateInsights(),
        PageIds.Chars => LayoutPresets.CreateChars(),
        PageIds.Daily => LayoutPresets.CreateDaily(),
        PageIds.Heatmap => LayoutPresets.CreateHeatmap(),
        _ => throw UnknownPage(pageId)
    };

    // 少量大卡片，留下呼吸空间，主视觉占据全宽。
    private static PageLayoutConfig CreateZen(string pageId) => pageId switch
    {
        PageIds.Overview => LayoutPresets.CreateOverviewMinimal(),
        PageIds.Apps => Page(pageId,
            P("apps.kpi.top_app", "value", 0, 0, 6, 1),
            P("apps.kpi.focus_share", "value", 6, 0, 6, 1),
            P("apps.ranking_list", "bubbles", 0, 1, 12, 4)),
        PageIds.Trends => Page(pageId,
            P("trends.period_summary", "strip", 0, 0, 12, 1),
            P("trends.metric_selector_chart", "line", 0, 1, 12, 3),
            P("trends.rhythm_profile", "weekday", 0, 4, 12, 2)),
        PageIds.Hourly => Page(pageId,
            P("hourly.summary_strip", "strip", 0, 0, 12, 1),
            P("hourly.distribution_chart", "area", 0, 1, 12, 3),
            P("hourly.peak_windows", "strip", 0, 4, 12, 2)),
        PageIds.Keys => Page(pageId,
            P("keys.kpi.total", "value", 0, 0, 6, 1),
            P("keys.kpi.avg_hold", "value", 6, 0, 6, 1),
            P("keys.ranking_list", "keycaps", 0, 1, 12, 5)),
        PageIds.Insights => Page(pageId,
            P("insights.kpi.focus_time", "value", 0, 0, 6, 1),
            P("insights.kpi.flow_score", "value", 6, 0, 6, 1),
            P("insights.focus_pulse", "timeline", 0, 1, 12, 3),
            P("insights.rhythm_profile", "list", 0, 4, 12, 2)),
        PageIds.Chars => Page(pageId,
            P("chars.kpi.total", "value", 0, 0, 6, 1),
            P("chars.kpi.avg_len", "value", 6, 0, 6, 1),
            P("chars.char_cloud", "cloud", 0, 1, 12, 5)),
        PageIds.Daily => Page(pageId,
            P("daily.briefing_card", "hero", 0, 0, 12, 2),
            P("daily.timeline", "day", 0, 2, 12, 2)),
        PageIds.Heatmap => Page(pageId,
            P("heatmap.kpi.clicks", "value", 0, 0, 6, 1),
            P("heatmap.kpi.coverage", "value", 6, 0, 6, 1),
            P("heatmap.screen_canvas", "grid", 0, 1, 12, 4)),
        _ => throw UnknownPage(pageId)
    };

    // 高密度剖析：矩阵、脉冲、直方图、组合键与设备磨损优先。
    private static PageLayoutConfig CreateTelemetry(string pageId) => pageId switch
    {
        PageIds.Overview => Page(pageId,
            P("overview.kpi.key_rate", "minimal", 0, 0, 3, 1),
            P("overview.kpi.apm", "minimal", 3, 0, 3, 1),
            P("overview.kpi.keys", "sparkline", 6, 0, 3, 1),
            P("overview.kpi.clicks", "sparkline", 9, 0, 3, 1),
            P("hourly.distribution_chart", "matrix", 0, 1, 12, 3),
            P("hardware.peripheral_wear", "wear", 0, 4, 6, 2),
            P("keys.ranking_list", "keycaps", 6, 4, 6, 2)),
        PageIds.Apps => Page(pageId,
            P("apps.kpi.count", "value", 0, 0, 3, 1),
            P("apps.kpi.top_app", "value", 3, 0, 3, 1),
            P("apps.kpi.focus_share", "value", 6, 0, 3, 1),
            P("apps.kpi.switches", "value", 9, 0, 3, 1),
            P("apps.ranking_list", "list", 0, 1, 6, 2),
            P("apps.category_summary", "bars", 6, 1, 6, 2),
            P("apps.key_composition", "matrix", 0, 3, 12, 3)),
        PageIds.Trends => Page(pageId,
            P("trends.kpi.total", "value", 0, 0, 3, 1),
            P("trends.kpi.daily_avg", "value", 3, 0, 3, 1),
            P("trends.kpi.peak_day", "value", 6, 0, 3, 1),
            P("trends.kpi.growth", "value", 9, 0, 3, 1),
            P("trends.metric_selector_chart", "impulse", 0, 1, 8, 3),
            P("trends.detail_list", "list", 8, 1, 4, 3),
            P("trends.rhythm_profile", "weekday", 0, 4, 6, 2),
            P("trends.insight_notes", "list", 6, 4, 6, 2)),
        PageIds.Hourly => Page(pageId,
            P("hourly.kpi.peak_hour", "value", 0, 0, 3, 1),
            P("hourly.kpi.active_hours", "value", 3, 0, 3, 1),
            P("hourly.kpi.night_ratio", "value", 6, 0, 3, 1),
            P("hourly.kpi.offpeak_hour", "value", 9, 0, 3, 1),
            P("hourly.distribution_chart", "matrix", 0, 1, 8, 3),
            P("hourly.hour_detail", "ring", 8, 1, 4, 3),
            P("hourly.top_hours", "list", 0, 4, 6, 2),
            P("hourly.peak_windows", "strip", 6, 4, 6, 2)),
        PageIds.Keys => Page(pageId,
            P("keys.kpi.total", "value", 0, 0, 3, 1),
            P("keys.kpi.top_key", "value", 3, 0, 3, 1),
            P("keys.kpi.avg_hold", "value", 6, 0, 3, 1),
            P("keys.kpi.combo_ratio", "value", 9, 0, 3, 1),
            P("keys.combo_list", "list", 0, 1, 6, 2),
            P("keys.hold_chart", "histogram", 6, 1, 6, 3),
            P("keys.ranking_list", "keycaps", 0, 3, 6, 2),
            P("hardware.peripheral_wear", "wear", 6, 4, 6, 2)),
        PageIds.Insights => Page(pageId,
            P("insights.kpi.focus_time", "value", 0, 0, 4, 1),
            P("insights.kpi.sessions", "value", 4, 0, 4, 1),
            P("insights.kpi.flow_score", "value", 8, 0, 4, 1),
            P("insights.focus_pulse", "timeline", 0, 1, 8, 3),
            P("insights.focus_sessions", "list", 8, 1, 4, 3),
            P("insights.year_calendar", "matrix", 0, 4, 7, 2),
            P("insights.rhythm_profile", "list", 7, 4, 5, 2)),
        PageIds.Chars => Page(pageId,
            P("chars.kpi.total", "value", 0, 0, 3, 1),
            P("chars.kpi.avg_len", "value", 3, 0, 3, 1),
            P("chars.kpi.distinct", "value", 6, 0, 3, 1),
            P("chars.kpi.first_rate", "value", 9, 0, 3, 1),
            P("chars.chart_board", "board", 0, 1, 12, 5)),
        PageIds.Daily => Page(pageId,
            P("daily.briefing_card", "hero", 0, 0, 12, 1),
            P("daily.timeline", "day", 0, 1, 7, 2),
            P("daily.app_list", "list", 7, 1, 5, 2),
            P("daily.highlights_grid", "grid", 0, 3, 6, 1),
            P("daily.key_list", "list", 6, 3, 6, 1),
            P("daily.period_trend", "line", 0, 4, 12, 2)),
        PageIds.Heatmap => Page(pageId,
            P("heatmap.kpi.clicks", "value", 0, 0, 3, 1),
            P("heatmap.kpi.channel", "value", 3, 0, 3, 1),
            P("heatmap.kpi.top_zone", "value", 6, 0, 3, 1),
            P("heatmap.kpi.coverage", "value", 9, 0, 3, 1),
            P("heatmap.screen_canvas", "grid", 0, 1, 8, 3),
            P("heatmap.zone_stats", "zones", 8, 1, 4, 3),
            P("heatmap.top_cells", "list", 0, 4, 6, 2),
            P("heatmap.channel_mix", "legend", 6, 4, 6, 2)),
        _ => throw UnknownPage(pageId)
    };

    // 图形占据首屏，摘要移至末尾；只选已注册的真实图形变体。
    private static PageLayoutConfig CreateGallery(string pageId) => pageId switch
    {
        PageIds.Overview => Page(pageId,
            P("overview.distribution_ring", "treemap", 0, 0, 6, 3),
            P("hourly.distribution_chart", "area", 6, 0, 6, 3),
            P("insights.focus_pulse", "timeline", 0, 3, 12, 3)),
        PageIds.Apps => Page(pageId,
            P("apps.ranking_list", "treemap", 0, 0, 12, 4),
            P("apps.category_summary", "treemap", 0, 4, 6, 2),
            P("apps.key_composition", "stacked", 6, 4, 6, 2)),
        PageIds.Trends => Page(pageId,
            P("trends.metric_selector_chart", "cumulative", 0, 0, 12, 3),
            P("trends.rhythm_profile", "weekday", 0, 3, 12, 2)),
        PageIds.Hourly => Page(pageId,
            P("hourly.distribution_chart", "polar", 0, 0, 12, 3),
            P("hourly.peak_windows", "strip", 0, 3, 12, 2),
            P("hourly.kpi.peak_hour", "value", 0, 5, 6, 1),
            P("hourly.kpi.night_ratio", "value", 6, 5, 6, 1)),
        PageIds.Keys => Page(pageId,
            P("keys.ranking_list", "keycaps", 0, 0, 12, 5),
            P("keys.summary_strip", "strip", 0, 5, 12, 1)),
        PageIds.Insights => Page(pageId,
            P("insights.year_calendar", "matrix", 0, 0, 12, 2),
            P("insights.focus_pulse", "timeline", 0, 2, 12, 3),
            P("insights.kpi.focus_time", "value", 0, 5, 6, 1),
            P("insights.kpi.flow_score", "value", 6, 5, 6, 1)),
        PageIds.Chars => Page(pageId,
            P("chars.char_cloud", "cloud", 0, 0, 12, 5),
            P("chars.kpi.total", "value", 0, 5, 6, 1),
            P("chars.kpi.distinct", "value", 6, 5, 6, 1)),
        PageIds.Daily => Page(pageId,
            P("daily.app_list", "bubbles", 0, 0, 12, 2),
            P("daily.timeline", "day", 0, 2, 12, 2),
            P("daily.briefing_card", "hero", 0, 4, 12, 2)),
        PageIds.Heatmap => Page(pageId,
            P("heatmap.screen_canvas", "grid", 0, 0, 12, 4),
            P("heatmap.zone_stats", "zones", 0, 4, 6, 2),
            P("heatmap.channel_mix", "legend", 6, 4, 6, 2)),
        _ => throw UnknownPage(pageId)
    };

    // 心流、有效时长、上屏产出和主力工具共享页面快照，不新增采集链路。
    private static PageLayoutConfig CreateCreator(string pageId) => pageId switch
    {
        PageIds.Overview => Page(pageId,
            P("overview.kpi.active", "minimal", 0, 0, 6, 1),
            P("chars.kpi.total", "value", 6, 0, 6, 1),
            P("insights.focus_pulse", "timeline", 0, 1, 12, 3),
            P("apps.ranking_list", "bubbles", 0, 4, 6, 2),
            P("chars.kpi.avg_len", "value", 6, 4, 6, 2)),
        PageIds.Apps => Page(pageId,
            P("apps.kpi.top_app", "value", 0, 0, 6, 1),
            P("apps.kpi.focus_share", "value", 6, 0, 6, 1),
            P("apps.ranking_list", "bubbles", 0, 1, 12, 2),
            P("insights.focus_pulse", "timeline", 0, 3, 12, 3)),
        PageIds.Trends => Page(pageId,
            P("trends.metric_selector_chart", "cumulative", 0, 0, 12, 3),
            P("insights.focus_pulse", "timeline", 0, 3, 12, 3)),
        PageIds.Hourly => Page(pageId,
            P("hourly.distribution_chart", "area", 0, 0, 12, 3),
            P("insights.focus_pulse", "timeline", 0, 3, 12, 3)),
        PageIds.Keys => Page(pageId,
            P("keys.kpi.total", "value", 0, 0, 6, 1),
            P("keys.kpi.combo_ratio", "value", 6, 0, 6, 1),
            P("keys.ranking_list", "bars", 0, 1, 6, 2),
            P("keys.combo_list", "list", 6, 1, 6, 2),
            P("insights.focus_pulse", "timeline", 0, 3, 12, 3)),
        PageIds.Insights => Page(pageId,
            P("overview.kpi.active", "minimal", 0, 0, 6, 1),
            P("insights.kpi.focus_time", "value", 6, 0, 6, 1),
            P("insights.focus_pulse", "timeline", 0, 1, 12, 3),
            P("apps.ranking_list", "treemap", 0, 4, 6, 2),
            P("chars.kpi.avg_len", "value", 6, 4, 6, 2)),
        PageIds.Chars => Page(pageId,
            P("insights.focus_pulse", "timeline", 0, 0, 12, 3),
            P("chars.input_summary", "strip", 0, 3, 12, 1),
            P("chars.kpi.avg_len", "value", 0, 4, 6, 2),
            P("apps.ranking_list", "treemap", 6, 4, 6, 2)),
        PageIds.Daily => Page(pageId,
            P("daily.briefing_card", "hero", 0, 0, 12, 1),
            P("insights.focus_pulse", "timeline", 0, 1, 12, 3),
            P("daily.app_list", "bubbles", 0, 4, 6, 2),
            P("chars.kpi.total", "value", 6, 4, 6, 2)),
        PageIds.Heatmap => Page(pageId,
            P("heatmap.screen_canvas", "grid", 0, 0, 12, 3),
            P("insights.focus_pulse", "timeline", 0, 3, 12, 3)),
        _ => throw UnknownPage(pageId)
    };

    // 所有卡片至少六列宽，最多两列；避免把多项摘要条压入半屏窗口。
    private static PageLayoutConfig CreateCompact(string pageId) => pageId switch
    {
        PageIds.Overview => Page(pageId,
            P("overview.kpi.active", "minimal", 0, 0, 6, 1),
            P("overview.kpi.keys", "minimal", 6, 0, 6, 1),
            P("overview.distribution_ring", "bars", 0, 1, 12, 3),
            P("keys.top5_bars", "list", 0, 4, 12, 2)),
        PageIds.Apps => Page(pageId,
            P("apps.kpi.count", "value", 0, 0, 6, 1),
            P("apps.kpi.top_app", "value", 6, 0, 6, 1),
            P("apps.ranking_list", "list", 0, 1, 12, 5)),
        PageIds.Trends => Page(pageId,
            P("trends.kpi.total", "value", 0, 0, 6, 1),
            P("trends.kpi.growth", "value", 6, 0, 6, 1),
            P("trends.metric_selector_chart", "line", 0, 1, 12, 3),
            P("trends.insight_notes", "list", 0, 4, 12, 2)),
        PageIds.Hourly => Page(pageId,
            P("hourly.kpi.peak_hour", "value", 0, 0, 6, 1),
            P("hourly.kpi.active_hours", "value", 6, 0, 6, 1),
            P("hourly.distribution_chart", "columns", 0, 1, 12, 3),
            P("hourly.top_hours", "list", 0, 4, 12, 2)),
        PageIds.Keys => Page(pageId,
            P("keys.kpi.total", "value", 0, 0, 6, 1),
            P("keys.kpi.avg_hold", "value", 6, 0, 6, 1),
            P("keys.combo_list", "list", 0, 1, 12, 5)),
        PageIds.Insights => Page(pageId,
            P("insights.kpi.focus_time", "value", 0, 0, 6, 1),
            P("insights.kpi.sessions", "value", 6, 0, 6, 1),
            P("insights.focus_pulse", "timeline", 0, 1, 12, 3),
            P("insights.year_calendar", "matrix", 0, 4, 12, 2)),
        PageIds.Chars => Page(pageId,
            P("chars.kpi.total", "value", 0, 0, 6, 1),
            P("chars.kpi.first_rate", "value", 6, 0, 6, 1),
            P("chars.word_ranking", "list", 0, 1, 12, 5)),
        PageIds.Daily => Page(pageId,
            P("daily.briefing_card", "hero", 0, 0, 12, 2),
            P("daily.timeline", "day", 0, 2, 12, 2),
            P("daily.app_list", "list", 0, 4, 12, 2)),
        PageIds.Heatmap => Page(pageId,
            P("heatmap.screen_canvas", "grid", 0, 0, 12, 4),
            P("heatmap.top_cells", "list", 0, 4, 6, 2),
            P("heatmap.channel_mix", "legend", 6, 4, 6, 2)),
        _ => throw UnknownPage(pageId)
    };

    private static PageLayoutConfig Page(string pageId, params WidgetPlacement[] placements) =>
        new() { PageId = pageId, Placements = [.. placements] };

    private static void ApplyCardStyles(PageLayoutConfig layout, string styleId)
    {
        if (styleId is not (Gallery or Telemetry)) return;
        string[] galleryColors = ["#60A5FA", "#A78BFA", "#22D3EE"];
        int visual = 0;
        foreach (WidgetPlacement placement in layout.Placements)
        {
            bool small = placement.RowSpan == 1;
            if (styleId == Gallery)
            {
                placement.Style = new WidgetStyleOverride
                {
                    Surface = small ? CardSurface.FlatMinimal : visual == 0 ? CardSurface.ElevatedGlow : CardSurface.TintedGlass,
                    AccentHex = galleryColors[visual % galleryColors.Length],
                    ChartFinish = small ? ChartFinish.Solid : ChartFinish.GradientGlow,
                    HeaderMode = small ? CardHeaderMode.Standard : CardHeaderMode.HoverOnly
                };
            }
            else
            {
                placement.Style = new WidgetStyleOverride
                {
                    Surface = small ? CardSurface.FlatMinimal : CardSurface.TerminalGrid,
                    AccentHex = small ? null : "#22D3EE",
                    ChartFinish = ChartFinish.Segmented,
                    HeaderMode = small ? CardHeaderMode.Standard : CardHeaderMode.Compact
                };
            }
            if (!small) visual++;
        }
    }

    private static WidgetPlacement P(string module, string variant, int col, int row, int columns, int rows) =>
        new() { ModuleId = module, VariantId = variant, Col = col, Row = row, ColSpan = columns, RowSpan = rows };

    private static ArgumentException UnknownPage(string pageId) => new($"未知分析页面：{pageId}。", nameof(pageId));
}
