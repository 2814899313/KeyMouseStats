using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Kms.App.Pages;
using Kms.Render.Primitives;
using PrimitiveText = Kms.Render.Primitives.TextBlock;

namespace Kms.App.Widgets;

internal readonly record struct KpiBenchmark(double P50, double P90)
{
    public bool IsUsable => double.IsFinite(P50) && double.IsFinite(P90) && P50 >= 0 && P90 > 0 && P90 >= P50;
    public double Maximum => P90 * 1.2;
}

/// <summary>有基准时显示今日水位与分位刻度；速率/活跃量用实际参照值显示分段能量格。</summary>
internal sealed class KpiEnergy : Control
{
    private readonly Color _tone;
    private readonly KpiBenchmark? _benchmark;
    private double _value;
    private double _maximum;

    public KpiEnergy(double value, double maximum, Color tone, string reference, KpiBenchmark? benchmark = null)
    {
        _tone = tone;
        _benchmark = benchmark is { IsUsable: true } ? benchmark : null;
        Height = _benchmark is null ? 8 : 18;
        ClipToBounds = true;
        ToolTip.SetTip(this, reference);
        SetValue(value, maximum);
    }

    public void SetValue(double value, double maximum)
    {
        _value = double.IsFinite(value) ? Math.Max(0, value) : 0;
        _maximum = _benchmark?.Maximum ?? (double.IsFinite(maximum) ? Math.Max(1, maximum) : 1);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        using var cardTheme = Kms.Render.Theming.CardThemeScope.Enter(this);
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        double fraction = Math.Clamp(_value / _maximum, 0, 1);
        IBrush track = PageKit.Brush(PageKit.T.Material.Track);
        IBrush ink = PageKit.T.ChartFinish == Kms.Render.Tokens.ChartFinish.Inherit
            ? PageKit.Gradient(ChartInk.Opacity(_tone, 0.42), _tone, 0) : ChartInk.DataBrush(_tone, horizontal: true);
        if (_benchmark is null && PageKit.T.ChartFinish is Kms.Render.Tokens.ChartFinish.Inherit or Kms.Render.Tokens.ChartFinish.Segmented)
        {
            const int count = 20;
            double gap = Math.Min(3, Bounds.Width / count * 0.25);
            double width = Math.Max(0, (Bounds.Width - gap * (count - 1)) / count);
            for (int i = 0; i < count; i++)
            {
                Rect cell = new(i * (width + gap), 0, width, Bounds.Height);
                context.FillRectangle(track, cell, 2);
                double level = Math.Clamp(fraction * count - i, 0, 1);
                if (level > 0)
                {
                    context.FillRectangle(ink, new Rect(cell.X, cell.Y, cell.Width * level, cell.Height), 2);
                }
            }

            return;
        }

        double barHeight = Math.Min(6, Bounds.Height);
        Rect bar = new(0, 0, Bounds.Width, barHeight);
        context.FillRectangle(track, bar, 4);
        context.FillRectangle(ink, new Rect(bar.X, bar.Y, bar.Width * fraction, bar.Height), 4);
        if (_benchmark is not { } baseline) return;
        double p50 = Bounds.Width * baseline.P50 / _maximum;
        double p90 = Bounds.Width * baseline.P90 / _maximum;
        Pen marker = new(PageKit.Brush(PageKit.Alpha(PageKit.T.Text, 0.65)), 1);
        foreach (double x in new[] { p50, p90 })
        {
            context.DrawLine(marker, new Point(x, 0), new Point(x, bar.Bottom + 2));
        }

        if (Bounds.Height < 17 || Bounds.Width < 90)
        {
            return;
        }

        if (p90 - p50 < 32)
        {
            DrawLabel(context, "P50·P90", (p50 + p90) / 2, 48);
        }
        else
        {
            DrawLabel(context, "P50", p50, 25);
            DrawLabel(context, "P90", p90, 25);
        }
    }

    private void DrawLabel(DrawingContext context, string label, double x, double width) =>
        PrimitiveText.DrawText(context, label,
            new Point(Math.Clamp(x - width / 2, 0, Math.Max(0, Bounds.Width - width)), 9),
            7.5, PageKit.Brush(PageKit.T.Muted), PrimitiveText.NumericFamily, maxWidth: width);
}
