using Avalonia;
using Avalonia.Media;
using Kms.Render.Theming;
using Kms.Render.Tokens;

namespace Kms.Render.Primitives;

/// <summary>数据材质：垂直面积光晕、仅顶端圆角的实体柱和峰值光环。</summary>
public static class ChartInk
{
    public static IBrush VerticalGradient(Color top, Color bottom) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(top, 0), new GradientStop(bottom, 1) }
    };

    public static Color Opacity(Color tone, double alpha) =>
        Color.FromArgb((byte)Math.Round(tone.A * Math.Clamp(alpha, 0, 1)), tone.R, tone.G, tone.B);

    private static ChartFinish Finish => CardThemeScope.Current?.ChartFinish ?? ChartFinish.Inherit;

    public static IBrush Area(Color tone) => Finish switch
    {
        ChartFinish.Solid => new SolidColorBrush(Opacity(tone, 0.24)),
        ChartFinish.Segmented => Segments(Opacity(tone, 0.4)),
        _ => VerticalGradient(Opacity(tone, 0.34), Opacity(tone, 0))
    };

    public static IBrush DataBrush(Color tone, bool horizontal = false) => Finish switch
    {
        ChartFinish.Solid => new SolidColorBrush(tone),
        ChartFinish.Segmented => Segments(tone),
        _ when horizontal => new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Opacity(tone, 0.55), 0), new GradientStop(tone, 1) }
        },
        _ => VerticalGradient(ColorMath.Mix(tone, Colors.White, 0.12), Opacity(tone, 0.55))
    };

    private static IBrush Segments(Color tone) => new DrawingBrush
    {
        Drawing = new GeometryDrawing
        {
            Brush = new SolidColorBrush(tone),
            Geometry = new RectangleGeometry(new Rect(0, 0, 6, 4))
        },
        SourceRect = new RelativeRect(0, 0, 8, 6, RelativeUnit.Absolute),
        DestinationRect = new RelativeRect(0, 0, 8, 6, RelativeUnit.Absolute),
        Stretch = Stretch.Fill,
        TileMode = TileMode.Tile
    };

    public static void Column(DrawingContext context, Rect bounds, Color tone, double radius = 4, bool negative = false)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        double r = Math.Min(radius, Math.Min(bounds.Width / 2, bounds.Height));
        CornerRadius corners = negative ? new CornerRadius(0, 0, r, r) : new CornerRadius(r, r, 0, 0);
        IBrush fill = DataBrush(tone);
        context.DrawRectangle(fill, null, new RoundedRect(bounds, corners), default);
    }

    public static void Peak(DrawingContext context, Point point, Color tone, Color surface)
    {
        if (Finish is ChartFinish.Inherit or ChartFinish.GradientGlow)
        {
            context.DrawEllipse(new SolidColorBrush(Opacity(tone, 0.10)), null, point, 10, 10);
            context.DrawEllipse(new SolidColorBrush(Opacity(tone, 0.16)), null, point, 7, 7);
        }
        context.DrawEllipse(new SolidColorBrush(tone), new Pen(new SolidColorBrush(surface), 2), point, 4, 4);
    }
}
