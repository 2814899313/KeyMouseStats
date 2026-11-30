using Kms.App.Widgets;
using Kms.Render.Tokens;

namespace Kms.App.Layout;

/// <summary>应用会话内的格式刷，可跨页面复制；null 也是可复制的“全局默认”。</summary>
public sealed class WidgetStyleClipboard
{
    public static WidgetStyleClipboard Shared { get; } = new();
    public bool HasValue { get; private set; }
    public WidgetStyleOverride? Style { get; private set; }

    public void Copy(WidgetStyleOverride? style)
    {
        Style = style is null ? null : style with { };
        HasValue = true;
    }

    public static bool IsSameType(WidgetPlacement source, WidgetPlacement target)
    {
        if (source.ColSpan != target.ColSpan || source.RowSpan != target.RowSpan) return false;
        bool sourceKpi = source.ModuleId.Contains(".kpi.", StringComparison.Ordinal);
        bool targetKpi = target.ModuleId.Contains(".kpi.", StringComparison.Ordinal);
        if (sourceKpi || targetKpi) return sourceKpi && targetKpi;
        return WidgetRegistry.TryGet(source.ModuleId, out IStatWidgetModule sourceModule)
            && WidgetRegistry.TryGet(target.ModuleId, out IStatWidgetModule targetModule)
            && sourceModule.Descriptor.Category == targetModule.Descriptor.Category;
    }
}
