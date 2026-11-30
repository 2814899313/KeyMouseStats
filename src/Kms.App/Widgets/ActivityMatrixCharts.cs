using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Kms.App.Pages;
using Kms.Core.Stats;
using Kms.Render.Primitives;
using InkText = Kms.Render.Primitives.TextBlock;

namespace Kms.App.Widgets;

internal readonly record struct MatrixGeometry(Rect Plot, int Rows, int Columns)
{
    public Rect Cell(int row, int column)
    {
        double width = Plot.Width / Columns;
        double height = Plot.Height / Rows;
        return new Rect(Plot.X + column * width, Plot.Y + row * height, width, height)
            .Deflate(Math.Min(2, Math.Min(width, height) * 0.12));
    }

    public (int Row, int Column)? Hit(Point point)
    {
        if (Rows <= 0 || Columns <= 0 || !Plot.Contains(point) || Plot.Width <= 0 || Plot.Height <= 0)
        {
            return null;
        }

        int row = Math.Clamp((int)((point.Y - Plot.Y) / Plot.Height * Rows), 0, Rows - 1);
        int column = Math.Clamp((int)((point.X - Plot.X) / Plot.Width * Columns), 0, Columns - 1);
        return Cell(row, column).Contains(point) ? (row, column) : null;
    }
}

internal static class MatrixInk
{
    public static void Cell(DrawingContext context, Rect rect, double intensity, Color tone, bool available, bool hover)
    {
        double radius = Math.Min(4, Math.Min(rect.Width, rect.Height) * 0.28);
        IBrush fill = intensity > 0 && available
            ? ChartInk.VerticalGradient(PageKit.Alpha(tone, 0.18 + intensity * 0.75),
                PageKit.Alpha(tone, 0.10 + intensity * 0.44))
            : PageKit.Brush(PageKit.Alpha(PageKit.T.Material.Track, available ? 1 : 0.40));
        if (intensity > 0 && available && PageKit.T.ChartFinish != Kms.Render.Tokens.ChartFinish.Inherit)
            fill = ChartInk.DataBrush(PageKit.Alpha(tone, 0.18 + intensity * 0.75));
        context.DrawRectangle(fill,
            new Pen(PageKit.Brush(PageKit.Alpha(hover ? PageKit.T.Text : tone, hover ? 0.8 : available ? 0.16 : 0.05)), 0.7),
            rect, radius);
    }
}

internal sealed class WeekdayHourMatrixChart : Control
{
    internal static readonly string[] Weekdays = ["周一", "周二", "周三", "周四", "周五", "周六", "周日"];
    private readonly HourlyWidgetModel _model;
    private (int Row, int Column)? _hover;

    public WeekdayHourMatrixChart(HourlyWidgetModel model)
    {
        _model = model;
        ClipToBounds = true;
        PointerMoved += (_, e) => Hover(Geometry.Hit(e.GetPosition(this)));
        PointerExited += (_, _) => Hover(null);
        ToolTip.SetShowDelay(this, 80);
    }

    internal MatrixGeometry Geometry => new(
        new Rect(30, 17, Math.Max(0, Bounds.Width - 31),
            Math.Max(0, Bounds.Height - (Bounds.Height >= 110 ? 37 : 18))), 7, 24);

    private void Hover((int Row, int Column)? hit)
    {
        if (_hover == hit)
        {
            return;
        }

        _hover = hit;
        ToolTip.SetTip(this, hit is { } cell ? Tooltip(cell.Row, cell.Column) : null);
        InvalidateVisual();
    }

    internal string Tooltip(int row, int hour)
    {
        WeekdayHourCell cell = _model.WeekdayHourMatrix[row, hour];
        string heading = $"{Weekdays[row]} · {hour:00}:00–{hour:00}:59";
        if (cell.Future)
        {
            return heading + "\n该时段尚未发生";
        }

        if (!cell.Available)
        {
            return heading + (_model.WeekdayHours.HasDateData ? "\n当前范围不含该星期记录" : "\n尚无带日期的应用小时桶，未按比例分摊");
        }

        return heading + $"\n击键 {cell.Keys:N0}\n点击 {cell.Clicks:N0}\n活跃 {cell.ActiveMinutes:0.##} 分钟";
    }

    public override void Render(DrawingContext context)
    {
        using var cardTheme = Kms.Render.Theming.CardThemeScope.Enter(this);
        base.Render(context);
        MatrixGeometry geometry = Geometry;
        if (geometry.Plot.Width <= 0 || geometry.Plot.Height <= 0)
        {
            return;
        }

        Color tone = _model.Metric switch { 1 => PageKit.T.Green, 2 => PageKit.T.Purple, _ => PageKit.T.Accent };
        double columnWidth = geometry.Plot.Width / 24;
        int labelStep = columnWidth >= 19 ? 1 : columnWidth >= 10 ? 3 : 6;
        for (int hour = 0; hour < 24; hour += labelStep)
        {
            double x = geometry.Plot.X + hour * columnWidth;
            InkText.DrawCentered(context, hour.ToString("00", CultureInfo.InvariantCulture),
                new Rect(x, 0, Math.Max(columnWidth, 14), 14), 8, PageKit.Brush(PageKit.T.Muted), InkText.NumericFamily);
        }

        double rowHeight = geometry.Plot.Height / 7;
        for (int row = 0; row < 7; row++)
        {
            double y = geometry.Plot.Y + row * rowHeight;
            bool highlight = row == _model.WeekdayHours.HighlightedWeekday;
            if (highlight)
            {
                context.DrawRectangle(PageKit.Brush(PageKit.Alpha(tone, 0.055)),
                    new Pen(PageKit.Brush(PageKit.Alpha(tone, 0.4)), 0.8),
                    new Rect(0.5, y, Math.Max(0, Bounds.Width - 1), rowHeight), 4);
            }

            InkText.DrawCentered(context, Weekdays[row], new Rect(0, y, 26, rowHeight),
                Math.Clamp(rowHeight * 0.62, 6, 9), PageKit.Brush(highlight ? tone : PageKit.T.Muted),
                weight: highlight ? FontWeight.Bold : FontWeight.Normal);
            for (int hour = 0; hour < 24; hour++)
            {
                WeekdayHourCell cell = _model.WeekdayHourMatrix[row, hour];
                MatrixInk.Cell(context, geometry.Cell(row, hour), cell.Intensity(_model.Metric), tone,
                    cell.Available && !cell.Future, _hover == (row, hour));
            }
        }

        if (Bounds.Height >= 110)
        {
            string maximum = _model.Metric switch
            {
                1 => $"{_model.WeekdayHours.MaximumClicks:N0} 点击",
                2 => $"{_model.WeekdayHours.MaximumActiveMinutes:0.##} 分钟",
                _ => $"{_model.WeekdayHours.MaximumKeys:N0} 击键"
            };
            InkText.DrawText(context, $"弱 → 强 · 全局峰值 {maximum}", new Point(30, geometry.Plot.Bottom + 4),
                8, PageKit.Brush(PageKit.T.Muted), maxWidth: Math.Max(1, Bounds.Width - 30));
        }
    }
}

internal sealed class AppKeyMatrixChart : Control
{
    private static readonly string[] Headings = ["字母", "数字\n符号", "修饰键", "导航\n编辑", "功能键", "其他"];
    private static Color[] GroupTones =>
        [PageKit.T.Accent, PageKit.T.Cyan, PageKit.T.Purple, PageKit.T.Green, PageKit.T.Orange, PageKit.T.Muted];
    private readonly AppKeyMatrix _data;
    private (int Row, int Column)? _hover;

    public AppKeyMatrixChart(AppKeyMatrix data)
    {
        _data = data;
        ClipToBounds = true;
        PointerMoved += (_, e) => Hover(Geometry.Hit(e.GetPosition(this)));
        PointerExited += (_, _) => Hover(null);
        ToolTip.SetShowDelay(this, 80);
    }

    internal int VisibleRows => Math.Min(_data.Rows.Count, Math.Max(1, (int)((Bounds.Height - 46) / 18)));
    internal MatrixGeometry Geometry => new(
        new Rect(Math.Clamp(Bounds.Width * 0.30, 52, 112), 29,
            Math.Max(0, Bounds.Width - Math.Clamp(Bounds.Width * 0.30, 52, 112) - 1),
            Math.Max(0, Bounds.Height - 47)), Math.Max(1, VisibleRows), 6);

    private void Hover((int Row, int Column)? hit)
    {
        if (_hover == hit)
        {
            return;
        }

        _hover = hit;
        ToolTip.SetTip(this, hit is { } cell && cell.Row < _data.Rows.Count ? Tooltip(cell.Row, cell.Column) : null);
        InvalidateVisual();
    }

    internal string Tooltip(int row, int group)
    {
        AppKeyMatrixRow app = _data.Rows[row];
        AppKeyMatrixCell cell = _data.Cells[row, group];
        return $"{app.Name} · {InputKeyGroups.Names[group]}\n" + (app.RecordedKeys > 0
            ? $"{cell.Count:N0} 次 · 已采集键位占比 {cell.Share:P1}\nVK 样本 {app.RecordedKeys:N0} / 应用击键 {app.TotalKeys:N0}"
            : "尚无精确 VK 分桶；旧游戏分组未冒充办公输入指纹");
    }

    public override void Render(DrawingContext context)
    {
        using var cardTheme = Kms.Render.Theming.CardThemeScope.Enter(this);
        base.Render(context);
        if (_data.Rows.Count == 0)
        {
            InkText.DrawCentered(context, "暂无应用键位数据", new Rect(Bounds.Size), 10, PageKit.Brush(PageKit.T.Muted));
            return;
        }

        MatrixGeometry geometry = Geometry;
        if (geometry.Plot.Width <= 0 || geometry.Plot.Height <= 0)
        {
            return;
        }

        double columnWidth = geometry.Plot.Width / 6;
        for (int group = 0; group < 6; group++)
        {
            InkText.DrawCentered(context, Headings[group], new Rect(geometry.Plot.X + group * columnWidth, 0, columnWidth, 27),
                columnWidth < 25 ? 7 : 8, PageKit.Brush(PageKit.T.Muted), maxLines: 2);
        }

        double rowHeight = geometry.Plot.Height / geometry.Rows;
        Color[] tones = GroupTones;
        for (int row = 0; row < VisibleRows; row++)
        {
            AppKeyMatrixRow app = _data.Rows[row];
            InkText.DrawText(context, app.Name, new Point(0, geometry.Plot.Y + row * rowHeight + (rowHeight - 12) / 2),
                9, PageKit.Brush(PageKit.T.Text), weight: FontWeight.Medium, maxWidth: geometry.Plot.X - 7);
            for (int group = 0; group < 6; group++)
            {
                AppKeyMatrixCell cell = _data.Cells[row, group];
                Rect rect = geometry.Cell(row, group);
                MatrixInk.Cell(context, rect, cell.Share, tones[group], app.RecordedKeys > 0, _hover == (row, group));
                if (rect.Width >= 35 && rect.Height >= 19 && app.RecordedKeys > 0)
                {
                    InkText.DrawCentered(context, $"{cell.Share:P0}", rect, 8, PageKit.Brush(PageKit.T.Text), InkText.NumericFamily);
                }
                else if (app.RecordedKeys == 0 && rect.Width >= 18 && rect.Height >= 12)
                {
                    InkText.DrawCentered(context, "–", rect, 8, PageKit.Brush(PageKit.T.Muted));
                }
            }
        }

        InkText.DrawText(context, "按行归一 · 精确 VK 样本 · 悬停查看次数", new Point(0, geometry.Plot.Bottom + 3),
            7.5, PageKit.Brush(PageKit.T.Muted), maxWidth: Math.Max(1, Bounds.Width));
    }
}
