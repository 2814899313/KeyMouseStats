using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Kms.App.Pages;
using TextBlock = Avalonia.Controls.TextBlock;

namespace Kms.App.Widgets;

/// <summary>
/// 3×1 / 3×2 细颗粒指标卡。内容只承载一个主数字、一个短标签和一条辅助说明，
/// 尺寸变化时自适应字号；不显示模块标题栏，避免 3×1 高度被标题吃掉。
/// </summary>
internal sealed class MicroKpiCard : UserControl
{
    private readonly TextBlock _label;
    private readonly HeroValue _value;
    private readonly TextBlock _hint;
    private readonly KpiEnergy? _energy;

    public MicroKpiCard(string label, string value, string hint, Color tone, KpiEnergy? energy = null)
    {
        _energy = energy;
        _label = PageKit.Label(label, 9.5, PageKit.T.Muted, FontWeight.Medium);
        _label.TextTrimming = TextTrimming.CharacterEllipsis;
        _value = new HeroValue(value, PageKit.T.Text);
        _hint = PageKit.Label(hint, 9, PageKit.Alpha(PageKit.T.Muted, 0.78), null, null,
            TextTrimming.CharacterEllipsis);

        Grid body = new()
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"),
            Children =
            {
                _label,
                _value,
                _hint
            }
        };
        Grid.SetRow(_value, 1);
        Grid.SetRow(_hint, 2);
        _value.VerticalAlignment = VerticalAlignment.Center;
        if (_energy is not null)
        {
            _energy.Margin = new Thickness(0, 4, 0, 0);
            Grid.SetRow(_energy, 3);
            body.Children.Add(_energy);
        }

        Content = body;
        SizeChanged += (_, _) => ApplyDensity();
        ApplyDensity();
    }

    private void ApplyDensity()
    {
        double height = Bounds.Height;
        bool tiny = height > 0 && height < 76;
        bool tall = height >= 150;
        _value.SetSize(tiny ? 30 : tall ? 48 : 38);
        _label.FontSize = tall ? 11 : 9.8;
        _hint.FontSize = tall ? 10 : 9;
        _hint.IsVisible = height <= 0 || height >= (_energy is null ? 70 : 86);
        if (_energy is not null)
        {
            _energy.IsVisible = height <= 0 || height >= 54;
        }
    }
}

internal static class MicroKpi
{
    public static WidgetView Card(string label, string value, string hint, Color tone, KpiEnergy? energy = null) => new()
    {
        Content = new MicroKpiCard(label, value, hint, tone, energy),
        ShowHeader = false,
        ContentPadding = new Thickness(12, 9),
        Elevated = true
    };

    public static string Percent(double fraction) =>
        double.IsFinite(fraction)
            ? (fraction * 100).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%"
            : "--";

    public static string DurationMs(double milliseconds) =>
        PageKit.FormatDuration(Math.Max(0, milliseconds) / 1000.0);
}
