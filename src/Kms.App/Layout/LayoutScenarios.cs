namespace Kms.App.Layout;

/// <summary>风格元数据与显式布局工厂，NativeAOT 下无需反射或 JSON 发现。</summary>
public sealed class LayoutScenario
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string Description { get; init; }

    public string Badge { get; init; } = "精选";

    public required Func<PageLayoutConfig> Create { get; init; }
}

public sealed record LayoutStyle(string Id, string Name, string Description, string Badge);

/// <summary>所有分析页共享相同的六种官方风格 ID、顺序与展示元数据。</summary>
public static class LayoutScenarios
{
    public static IReadOnlyList<LayoutStyle> Styles { get; } = Array.AsReadOnly<LayoutStyle>(
    [
        new(DefaultLayouts.Standard, "标准全能", "顶部核心指标与下方主图表均衡搭配", "均衡"),
        new(DefaultLayouts.Zen, "极简沉浸", "精简次要指标，放大趋势、心流与分布", "留白"),
        new(DefaultLayouts.Telemetry, "极客全景", "热力矩阵、脉冲、按住时长与外设剖析", "高密度"),
        new(DefaultLayouts.Gallery, "视觉画廊", "树图、图标气泡与极坐标构成图形主视觉", "图形"),
        new(DefaultLayouts.Creator, "创作者与写作台", "关注心流节律、有效时长、上屏产出与工具", "创作"),
        new(DefaultLayouts.Compact, "紧凑小窗", "宽卡片、少列数，适合半屏与窄窗口挂机", "半屏")
    ]);

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<LayoutScenario>> Scenarios =
        DefaultLayouts.Pages.ToDictionary(
            static pageId => pageId,
            static pageId => (IReadOnlyList<LayoutScenario>)Array.AsReadOnly(
                Styles.Select(style => new LayoutScenario
                {
                    Id = style.Id,
                    Name = style.Name,
                    Description = style.Description,
                    Badge = style.Badge,
                    Create = () => DefaultLayouts.Create(style.Id, pageId)
                }).ToArray()),
            StringComparer.Ordinal);

    public static IReadOnlyList<LayoutScenario> ForPage(string pageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pageId);
        return Scenarios.TryGetValue(pageId, out IReadOnlyList<LayoutScenario>? scenarios) ? scenarios : [];
    }
}
