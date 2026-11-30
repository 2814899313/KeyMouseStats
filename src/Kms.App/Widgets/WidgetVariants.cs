using Kms.App.Layout;

namespace Kms.App.Widgets;

/// <summary>用户可见的变体说明。RecommendedMinSpan 始终取自模块允许的跨度集合。</summary>
public sealed record WidgetVariantDescriptor(
    string VariantId,
    string DisplayName,
    string Description,
    WidgetSpan RecommendedMinSpan);

/// <summary>
/// 单一变体的视图渲染扩展点。实现应消费页面快照并只负责构建 UI，
/// 不应在渲染过程中重复执行历史聚合。
/// </summary>
public interface IWidgetVariantRenderer
{
    string VariantId { get; }

    WidgetView Render(WidgetContext context);
}

/// <summary>显式工厂适配器；适合静态注册且不依赖反射的 NativeAOT 场景。</summary>
public sealed class DelegateWidgetVariantRenderer(
    string variantId,
    Func<WidgetContext, WidgetView> render) : IWidgetVariantRenderer
{
    public string VariantId { get; } = variantId;

    public WidgetView Render(WidgetContext context) => render(context);
}

internal static class WidgetVariantCatalog
{
    public static IReadOnlyList<WidgetVariantDescriptor> Normalize(WidgetDescriptor descriptor)
    {
        string[] ids = descriptor.SupportedVariants.ToArray();
        if (ids.Length == 0 || ids.Any(static id => !IsNormalizedId(id))
            || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
        {
            throw new ArgumentException($"模块 {descriptor.ModuleId} 的变体标识必须唯一且使用小写 kebab-case。", nameof(descriptor));
        }

        if (string.IsNullOrWhiteSpace(descriptor.DefaultVariantId))
        {
            descriptor.DefaultVariantId = ids[0];
        }

        if (!ids.Contains(descriptor.DefaultVariantId, StringComparer.Ordinal))
        {
            throw new ArgumentException($"模块 {descriptor.ModuleId} 的默认变体不在 SupportedVariants 中。", nameof(descriptor));
        }

        IReadOnlyList<WidgetVariantDescriptor> variants = descriptor.Variants.Count == 0
            ? ids.Select(id => Create(descriptor, id)).ToArray()
            : descriptor.Variants;

        if (variants.Count != ids.Length
            || variants.Select(static variant => variant.VariantId).Distinct(StringComparer.Ordinal).Count() != ids.Length
            || ids.Any(id => !variants.Any(variant => string.Equals(variant.VariantId, id, StringComparison.Ordinal))))
        {
            throw new ArgumentException($"模块 {descriptor.ModuleId} 的变体展示元数据必须与 SupportedVariants 一一对应。", nameof(descriptor));
        }

        foreach (WidgetVariantDescriptor variant in variants)
        {
            if (!IsNormalizedId(variant.VariantId)
                || string.IsNullOrWhiteSpace(variant.DisplayName)
                || string.IsNullOrWhiteSpace(variant.Description)
                || !descriptor.SupportedSpans.Contains(variant.RecommendedMinSpan))
            {
                throw new ArgumentException($"模块 {descriptor.ModuleId} 的变体 {variant.VariantId} 元数据不完整或推荐跨度不受支持。", nameof(descriptor));
            }
        }

        return variants;
    }

    public static bool IsNormalizedId(string? value)
    {
        if (string.IsNullOrEmpty(value) || value[0] is < 'a' or > 'z' || value[^1] == '-')
        {
            return false;
        }

        bool previousDash = false;
        foreach (char character in value)
        {
            bool dash = character == '-';
            if (!(character is >= 'a' and <= 'z')
                && !(character is >= '0' and <= '9')
                && !dash)
            {
                return false;
            }

            if (dash && previousDash)
            {
                return false;
            }

            previousDash = dash;
        }

        return true;
    }

    public static string DescribeForSelector(WidgetVariantDescriptor variant) =>
        $"{variant.Description} · 建议至少 {variant.RecommendedMinSpan}";

    private static WidgetVariantDescriptor Create(WidgetDescriptor descriptor, string id)
    {
        (string name, string description, int columns, int rows) = id switch
        {
            "treemap" when descriptor.ModuleId is "apps.ranking_list" or "daily.app_list" =>
                ("应用矩形树图", "按活跃时长划分圆角面积，展示原生图标、名称与占比，长尾合并为其他。", descriptor.OwnerPage == PageId.Daily ? 5 : 6, 2),
            "bubbles" => ("图标气泡图", "原生应用图标气泡簇，半径按时长平方根缩放，悬停查看精确时长和击键占比。", descriptor.OwnerPage == PageId.Daily ? 5 : 6, 2),
            "matrix" when descriptor.ModuleId == "hourly.distribution_chart" =>
                ("星期×小时热力矩阵", "周一至周日 × 24 小时强度，支持击键、点击、活跃分钟及单日所在行高亮。", 8, 3),
            "matrix" when descriptor.ModuleId == "apps.key_composition" =>
                ("应用×键位组矩阵", "Top 应用在字母、数字/符号、修饰键、导航/编辑、功能键、其他上的精确 VK 输入指纹。", 6, 3),
            "ring" => ("环形图", "按比例展示各类别构成。", 4, 2),
            "bars" => ("条形图", "以长度比较类别数值，适合快速排序对照。", 4, 2),
            "treemap" => ("矩形树图", "用矩形面积呈现占比，适合多类别全貌。", 4, 3),
            "keycaps" => ("键帽矩阵", "按实体键位布局显示按键强度。", 6, 3),
            "list" => ("排行列表", "以文字和数值列出排名及明细。", 3, 2),
            "inline" => ("单行摘要", "紧凑地展示区间关键结论。", 12, 1),
            "strip" => ("横向摘要", "以横向指标条展示多项汇总值。", 12, 1),
            "line" => ("折线图", "突出连续时间序列的走势变化。", 6, 2),
            "impulse" => ("脉冲柱图", "强调单时段峰值与离散变化。", 6, 2),
            "cumulative" => ("累计曲线", "展示区间内总量的累积推进过程。", 6, 2),
            "weekday" => ("星期节奏", "按星期聚合对比平均活跃节奏。", 6, 1),
            "columns" => ("分时柱图", "比较 24 小时各时段的活动量。", 6, 2),
            "area" => ("面积曲线", "填充展示时段强度与波峰波谷。", 6, 2),
            "polar" => ("极坐标图", "环形呈现 24 小时周期性分布。", 6, 3),
            "timeline" => ("时间线", "按真实时间位置呈现活动阶段。", 8, 3),
            "matrix" => ("日历矩阵", "以矩阵色阶浏览长期作息规律。", 7, 2),
            "cloud" => ("词云", "按出现频率突出高频字符。", 7, 4),
            "board" => ("分析图板", "并列查看字符构成、时段和效率图表。", 12, 4),
            "privacy" => ("隐私说明", "说明数据采集来源与隐私边界。", 12, 4),
            "hero" => ("主视觉摘要", "突出展示日报核心指标和亮点。", 12, 2),
            "day" => ("日内时间线", "按日展示会话、活跃段与空闲段。", 7, 2),
            "grid" => ("空间网格", "在屏幕坐标上呈现点击位置密度。", 8, 3),
            "zones" => ("区域九宫格", "按屏幕区域聚合点击并对照分布。", 4, 3),
            "legend" => ("通道构成", "对照不同点击通道的数量与比例。", 6, 2),
            "stacked" => ("堆叠构成", "按应用和键位组显示组成及相对占比。", 4, 3),
            "wear" => ("设备磨损", "对照设备累计使用量与寿命估算。", 8, 5),
            "summary" => ("健康摘要", "呈现设备健康状态及主要统计值。", 4, 2),
            "notes" => ("说明卡", "展示估算口径和数据解释。", 4, 2),
            "histogram" => ("时长直方图", "按时长区间查看按键保持分布。", 4, 5),
            "mix" => ("分组构成", "对照不同语义键位组的使用比例。", 4, 3),
            "value" => ("数值卡", "以单项核心数值和说明呈现指标。", 3, 1),
            "sparkline" => ("趋势微图", "在指标卡中附加轻量趋势线。", 3, 1),
            "minimal" => ("极简数值", "以紧凑版式突出单个数值。", 3, 1),
            _ => ($"{descriptor.Title}·{id}", "以紧凑视图呈现该模块数据。", 3, 1)
        };

        WidgetSpan? supported = descriptor.SupportedSpans
            .Where(span => span.Columns >= columns && span.Rows >= rows)
            .OrderBy(static span => span.Columns * span.Rows)
            .ThenBy(static span => span.Columns)
            .Select(static span => (WidgetSpan?)span)
            .FirstOrDefault();
        WidgetSpan recommendation = supported
            ?? descriptor.SupportedSpans
                .OrderByDescending(static span => span.Columns * span.Rows)
                .ThenByDescending(static span => span.Columns)
                .First();

        return new WidgetVariantDescriptor(id, name, description, recommendation);
    }
}
