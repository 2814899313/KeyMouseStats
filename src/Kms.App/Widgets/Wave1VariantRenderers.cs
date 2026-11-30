using Avalonia;
using Kms.App.Pages;

namespace Kms.App.Widgets;

/// <summary>显式注册，强类型快照输入；不依赖反射、动态 XAML 或运行期聚合。</summary>
internal sealed class AppAreaVariantRenderer(string variantId, bool daily = false) : IWidgetVariantRenderer
{
    public string VariantId { get; } = variantId;

    public WidgetView Render(WidgetContext context)
    {
        AppRankingProjection projection = daily
            ? DailyWidgets.Resolve(context).Apps.Ranking()
            : AppsWidgets.Resolve(context).Snapshot.Ranking();
        bool bubbles = VariantId == "bubbles";
        return new WidgetView
        {
            Content = new AppAreaChart(projection, bubbles),
            HeaderHint = bubbles ? "原生应用图标 · 圆面积对应体量 · 悬停查看占比" : "矩形面积对应体量 · 含其他应用 · 悬停查看明细",
            ContentPadding = new Thickness(context.Span.Rows <= 1 ? 6 : 12),
            Elevated = true,
            FocusTone = PageKit.T.Accent
        };
    }
}

internal sealed class WeekdayHourMatrixRenderer : IWidgetVariantRenderer
{
    public string VariantId => "matrix";

    public WidgetView Render(WidgetContext context) => new()
    {
        Content = new WeekdayHourMatrixChart(HourlyWidgets.Resolve(context)),
        HeaderHint = "周一至周日 × 00–23 点 · 全局强度 · 单日高亮 · 悬停查看精确数值",
        ContentPadding = new Thickness(10),
        Elevated = true,
        FocusTone = PageKit.T.Accent
    };
}

internal sealed class AppKeyMatrixRenderer : IWidgetVariantRenderer
{
    public string VariantId => "matrix";

    public WidgetView Render(WidgetContext context) => new()
    {
        Content = new AppKeyMatrixChart(AppsWidgets.Resolve(context).Snapshot.KeyMatrix),
        HeaderHint = "Top 应用 × 六类办公键位 · 按行归一 · 无 VK 样本明确标记",
        ContentPadding = new Thickness(10),
        Elevated = true
    };
}
