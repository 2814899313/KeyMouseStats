using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Kms.App.Pages;
using Kms.App.Platform;
using Kms.Render.Primitives;
using Kms.Render.Tokens;
using InkText = Kms.Render.Primitives.TextBlock;

namespace Kms.App.Widgets;

internal readonly record struct AppAreaTile(int Index, Rect Bounds);

/// <summary>只进行尺寸相关的几何布局，不读取历史、不排序、不做数据聚合。</summary>
internal static class AppAreaGeometry
{
    public static IReadOnlyList<AppAreaTile> Treemap(AppDisplaySet data, Size size)
    {
        List<AppAreaTile> tiles = [];
        if (size.Width <= 0 || size.Height <= 0 || data.PrefixArea[^1] <= 0)
        {
            return tiles;
        }

        Split(0, data.Items.Count, new Rect(size));
        return tiles;

        void Split(int start, int end, Rect bounds)
        {
            double total = data.PrefixArea[end] - data.PrefixArea[start];
            if (total <= 0)
            {
                return;
            }

            if (end - start == 1)
            {
                tiles.Add(new AppAreaTile(start, bounds));
                return;
            }

            int middle = start + 1;
            double best = double.MaxValue;
            for (int i = start + 1; i < end; i++)
            {
                double difference = Math.Abs((data.PrefixArea[i] - data.PrefixArea[start]) / total - 0.5);
                if (difference < best)
                {
                    middle = i;
                    best = difference;
                }
            }

            double fraction = (data.PrefixArea[middle] - data.PrefixArea[start]) / total;
            if (bounds.Width >= bounds.Height)
            {
                double width = bounds.Width * fraction;
                Split(start, middle, new Rect(bounds.X, bounds.Y, width, bounds.Height));
                Split(middle, end, new Rect(bounds.X + width, bounds.Y, bounds.Width - width, bounds.Height));
            }
            else
            {
                double height = bounds.Height * fraction;
                Split(start, middle, new Rect(bounds.X, bounds.Y, bounds.Width, height));
                Split(middle, end, new Rect(bounds.X, bounds.Y + height, bounds.Width, bounds.Height - height));
            }
        }
    }

    public static IReadOnlyList<AppAreaTile> Bubbles(AppDisplaySet data, Size size)
    {
        if (size.Width <= 0 || size.Height <= 0 || data.PrefixArea[^1] <= 0)
        {
            return [];
        }

        double lower = 0;
        double upper = Math.Max(size.Width, size.Height);
        List<AppAreaTile> best = [];
        // 同一平方根尺度；半径比不受装箱影响，圆面积精确对应权重。
        for (int pass = 0; pass < 24; pass++)
        {
            double scale = (lower + upper) / 2;
            if (TryPack(scale, out List<AppAreaTile> packed))
            {
                best = packed;
                lower = scale;
            }
            else
            {
                upper = scale;
            }
        }

        return best;

        bool TryPack(double scale, out List<AppAreaTile> packed)
        {
            List<AppAreaTile> placed = [];
            packed = placed;
            Point center = new(size.Width / 2, size.Height / 2);
            for (int index = 0; index < data.Items.Count; index++)
            {
                double radius = Math.Sqrt(data.Items[index].AreaShare) * scale;
                if (radius <= 0)
                {
                    continue;
                }

                Point? position = null;
                double score = double.MaxValue;
                Consider(center);
                foreach (AppAreaTile prior in placed)
                {
                    double distance = prior.Bounds.Width / 2 + radius + 3;
                    for (int angle = 0; angle < 48; angle++)
                    {
                        double radians = angle * Math.PI / 24;
                        Consider(new Point(prior.Bounds.Center.X + Math.Cos(radians) * distance,
                            prior.Bounds.Center.Y + Math.Sin(radians) * distance));
                    }
                }

                if (position is not { } chosen)
                {
                    return false;
                }

                placed.Add(new AppAreaTile(index, new Rect(chosen.X - radius, chosen.Y - radius, radius * 2, radius * 2)));

                void Consider(Point point)
                {
                    if (point.X - radius < 1 || point.Y - radius < 1
                        || point.X + radius > size.Width - 1 || point.Y + radius > size.Height - 1)
                    {
                        return;
                    }

                    foreach (AppAreaTile prior in placed)
                    {
                        Vector delta = point - prior.Bounds.Center;
                        double minimum = radius + prior.Bounds.Width / 2 + 2.9;
                        if (delta.SquaredLength < minimum * minimum)
                        {
                            return;
                        }
                    }

                    double x = (point.X - center.X) / Math.Max(1, size.Width);
                    double y = (point.Y - center.Y) / Math.Max(1, size.Height);
                    double candidateScore = x * x + y * y;
                    if (candidateScore < score)
                    {
                        score = candidateScore;
                        position = point;
                    }
                }
            }

            return true;
        }
    }
}

/// <summary>原生图标异步载入，Render 仅画缓存像素。小块仅画图标，完整数值保留在 Tooltip。</summary>
internal sealed class AppAreaChart : Control
{
    private static readonly AppIconCacheService SharedIcons = new();
    private readonly AppRankingProjection _projection;
    private readonly bool _bubbles;
    private readonly AppIconCacheService _icons;
    private readonly Dictionary<string, Bitmap> _bitmaps = new(StringComparer.OrdinalIgnoreCase);
    private AppDisplaySet _display;
    private IReadOnlyList<AppAreaTile> _tiles = [];
    private int _hovered = -1;
    private bool _attached;

    public AppAreaChart(AppRankingProjection projection, bool bubbles, AppIconCacheService? icons = null)
    {
        _projection = projection;
        _bubbles = bubbles;
        _icons = icons ?? SharedIcons;
        _display = projection.Display(8);
        ClipToBounds = true;
        SizeChanged += (_, _) => LayoutTiles();
        AttachedToVisualTree += async (_, _) =>
        {
            _attached = true;
            foreach (AppVisualItem item in _projection.Display(12).Items)
            {
                if (!_attached)
                {
                    break;
                }

                if (!item.IsOther && await _icons.GetAsync(item.App.Path) is { } bitmap)
                {
                    _bitmaps[item.App.Path] = bitmap;
                    InvalidateVisual();
                }
            }
        };
        DetachedFromVisualTree += (_, _) => _attached = false;
        PointerMoved += (_, e) => Hover(e.GetPosition(this));
        PointerExited += (_, _) => Hover(new Point(-1, -1));
        ToolTip.SetShowDelay(this, 80);
    }

    internal IReadOnlyList<AppAreaTile> Tiles => _tiles;
    internal AppDisplaySet Display => _display;

    private void LayoutTiles()
    {
        int limit = Bounds.Height < 60 ? 3 : Bounds.Width < 280 || Bounds.Height < 120 ? 6 : 12;
        _display = _projection.Display(limit);
        _tiles = _bubbles
            ? AppAreaGeometry.Bubbles(_display, Bounds.Size)
            : AppAreaGeometry.Treemap(_display, Bounds.Size);
        InvalidateVisual();
    }

    private void Hover(Point point)
    {
        int hit = -1;
        foreach (AppAreaTile tile in _tiles)
        {
            if (tile.Bounds.Contains(point)
                && (!_bubbles || ((Vector)(point - tile.Bounds.Center)).SquaredLength <= Math.Pow(tile.Bounds.Width / 2, 2)))
            {
                hit = tile.Index;
                break;
            }
        }

        if (_hovered == hit)
        {
            return;
        }

        _hovered = hit;
        ToolTip.SetTip(this, hit < 0 ? null : Tooltip(_display.Items[hit]));
        InvalidateVisual();
    }

    internal static string Tooltip(AppVisualItem item) =>
        $"{item.App.Name}{(item.IsOther ? $" · {item.AppCount} 个应用" : "")}\n" +
        $"活跃时长 {PageKit.FormatDuration(item.App.Seconds)} · {item.DurationShare:P1}\n" +
        $"击键 {item.App.Keys:N0} · {item.KeyShare:P1}\n点击 {item.App.Clicks:N0} · {item.ClickShare:P1}";

    public override void Render(DrawingContext context)
    {
        using var cardTheme = Kms.Render.Theming.CardThemeScope.Enter(this);
        base.Render(context);
        if (_tiles.Count == 0)
        {
            InkText.DrawCentered(context, "暂无应用活动", new Rect(Bounds.Size), 10, PageKit.Brush(PageKit.T.Muted));
            return;
        }

        foreach (AppAreaTile tile in _tiles)
        {
            AppVisualItem item = _display.Items[tile.Index];
            Rect rect = _bubbles ? tile.Bounds : tile.Bounds.Deflate(Math.Min(2, Math.Min(tile.Bounds.Width, tile.Bounds.Height) / 5));
            if (rect.Width < 0.5 || rect.Height < 0.5)
            {
                continue;
            }

            Color tone = item.IsOther ? PageKit.T.Muted
                : ColorMath.Mix(PageKit.T.Accent, PageKit.T.Text, Math.Clamp(0.22 - tile.Index * 0.025, 0, 0.22));
            bool hover = tile.Index == _hovered;
            double radius = _bubbles ? rect.Width / 2 : Math.Min(10, Math.Min(rect.Width, rect.Height) / 4);
            context.DrawRectangle(
                PageKit.T.ChartFinish == ChartFinish.Inherit
                    ? ChartInk.VerticalGradient(PageKit.Alpha(tone, hover ? 0.45 : 0.30), PageKit.Alpha(tone, 0.10))
                    : ChartInk.DataBrush(PageKit.Alpha(tone, hover ? 0.5 : 0.38)),
                new Pen(PageKit.Brush(PageKit.Alpha(tone, hover ? 0.85 : 0.36)), 1), rect, radius, radius);
            if (rect.Width < 20 || rect.Height < 18)
            {
                continue;
            }

            DrawLabel(context, item, rect, tone);
        }
    }

    private void DrawLabel(DrawingContext context, AppVisualItem item, Rect rect, Color tone)
    {
        bool detailed = rect.Width >= 116 && rect.Height >= 84;
        bool name = rect.Width >= (_bubbles ? 65 : 70) && rect.Height >= (_bubbles ? 64 : 38);
        double iconSize = detailed ? 28 : name ? 22 : Math.Min(22, Math.Min(rect.Width, rect.Height) * 0.48);
        double centerY = detailed ? rect.Center.Y - 24 : name ? rect.Center.Y - 9 : rect.Center.Y;
        Rect icon = new(rect.Center.X - iconSize / 2, centerY - iconSize / 2, iconSize, iconSize);
        if (!item.IsOther && _bitmaps.TryGetValue(item.App.Path, out Bitmap? bitmap))
        {
            context.DrawImage(bitmap, icon);
        }
        else
        {
            InkText.DrawCentered(context, item.IsOther ? "···" : AppsWidgets.Initial(item.App.Name), icon,
                Math.Max(8, iconSize * 0.58), PageKit.Brush(tone), weight: FontWeight.Bold);
        }

        if (!name)
        {
            return;
        }

        double inset = _bubbles ? rect.Width * 0.15 : 8;
        Rect text = new(rect.X + inset, icon.Bottom + 3, Math.Max(1, rect.Width - inset * 2), 17);
        InkText.DrawCentered(context, AppsWidgets.ShortName(item.App.Name), text, detailed ? 11 : 9,
            PageKit.Brush(PageKit.T.Text), weight: FontWeight.SemiBold);
        if (detailed)
        {
            InkText.DrawCentered(context, PageKit.FormatDuration(item.App.Seconds),
                new Rect(text.X, text.Bottom + 1, text.Width, 16), 10, PageKit.Brush(PageKit.T.Text), InkText.NumericFamily);
            InkText.DrawCentered(context, $"{item.AreaShare:P1} · {_projection.AreaMetric}",
                new Rect(text.X, text.Bottom + 18, text.Width, 14), 8, PageKit.Brush(tone));
        }
    }
}
