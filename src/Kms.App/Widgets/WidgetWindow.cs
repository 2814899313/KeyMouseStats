using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Kms.App.Overlays;
using Kms.App.Platform;
using Kms.Core.Model;
using Kms.Render.Primitives;
using Kms.Render.Theming;
using Kms.Render.Tokens;
using Kms.Storage.Footprint;
using PrimitiveText = Kms.Render.Primitives.TextBlock;

namespace Kms.App.Widgets;

/// <summary>桌面悬浮组件：四种信息视图、主题同步、模式快捷键与拖动。</summary>
internal sealed class WidgetWindow : OverlayWindow
{
    private readonly LoadedStats _stats;
    private readonly WidgetSurface _surface;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _pulseTimer;
    private int _mode;

    public WidgetWindow(
        LoadedStats stats,
        Func<long>? liveApm = null,
        Func<StorageFootprintSnapshot>? storageSnapshot = null,
        Func<DateTime>? clock = null)
    {
        _stats = stats;
        Width = 292;
        Height = 248;
        Title = "键鼠统计悬浮窗";

        _surface = new WidgetSurface(stats, liveApm, storageSnapshot, clock, ThemeManager.Current);
        Content = _surface;
        PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
            {
                CycleMode();
                e.Handled = true;
                return;
            }

            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                if (TrySelectModeAt(e.GetPosition(_surface)))
                {
                    e.Handled = true;
                    return;
                }

                EnableDrag(e);
            }
        };
        PointerWheelChanged += (_, e) =>
        {
            HandleWheelDelta(e.Delta.Y);
            e.Handled = true;
        };
        PointerReleased += (_, _) => SavePosition();

        ThemeManager.Changed += OnThemeChanged;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            if (IsVisible)
            {
                _surface.UpdateLiveValues();
            }
        };
        _timer.Start();
        _pulseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _pulseTimer.Tick += (_, _) =>
        {
            if (IsVisible && _mode == 0)
            {
                _surface.InvalidatePulse();
            }
        };
        _pulseTimer.Start();
    }

    public int Mode => _mode;

    internal int ThemeId => _surface.ThemeId;

    internal Color ThemeAccent => _surface.ThemeAccent;

    internal string ModeSubtitle => _surface.ModeSubtitle;

    public void CycleMode() => CycleMode(1);

    internal void CycleMode(int direction)
    {
        _mode = (_mode + direction + 4) % 4;
        _surface.SetMode(_mode);
    }

    internal void HandleWheelDelta(double deltaY)
    {
        if (double.IsFinite(deltaY) && deltaY != 0)
        {
            CycleMode(deltaY > 0 ? 1 : -1);
        }
    }

    public void SetMode(int mode)
    {
        _mode = Math.Clamp(mode, 0, 3);
        _surface.SetMode(_mode);
    }

    internal bool TrySelectModeAt(Point point)
    {
        if (!DesktopWidgetLayout.TryHitMode(point, Width, out int mode))
        {
            return false;
        }

        SetMode(mode);
        return true;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        PixelPoint preferred = TryReadPosition(out PixelPoint saved)
            ? saved
            : Kms.App.Platform.OverlayPlacement.BottomRight(this, 24);
        PlaceOnScreen(preferred);
        _surface.UpdateLiveValues();
    }

    protected override void OnClosed(EventArgs e)
    {
        ThemeManager.Changed -= OnThemeChanged;
        _timer.Stop();
        _pulseTimer.Stop();
        base.OnClosed(e);
    }

    private void OnThemeChanged(ThemeTokens theme) => _surface.SetTheme(theme);

    private bool TryReadPosition(out PixelPoint position)
    {
        if (int.TryParse(_stats.Data.Settings.GetValueOrDefault("widget_x"), out int x)
            && int.TryParse(_stats.Data.Settings.GetValueOrDefault("widget_y"), out int y))
        {
            position = new PixelPoint(x, y);
            return true;
        }

        position = default;
        return false;
    }

    private void SavePosition()
    {
        if (!IsVisible)
        {
            return;
        }

        _stats.Data.Settings["widget_x"] = Position.X.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _stats.Data.Settings["widget_y"] = Position.Y.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class WidgetSurface : Control
    {
        private readonly LoadedStats _stats;
        private readonly Func<long>? _liveApm;
        private readonly Func<StorageFootprintSnapshot>? _storageSnapshot;
        private readonly Func<DateTime> _clock;
        private ThemeTokens _theme;
        private int _mode;
        private long _apm;
        private StorageFootprintSnapshot _storage = StorageFootprintSnapshot.Empty;

        public WidgetSurface(
            LoadedStats stats,
            Func<long>? liveApm,
            Func<StorageFootprintSnapshot>? storageSnapshot,
            Func<DateTime>? clock,
            ThemeTokens theme)
        {
            _stats = stats;
            _liveApm = liveApm;
            _storageSnapshot = storageSnapshot;
            _clock = clock ?? (() => DateTime.Now);
            _theme = theme;
        }

        public int ThemeId => _theme.Id;

        public Color ThemeAccent => _theme.Accent;

        public string ModeSubtitle => DesktopWidgetLayout.Subtitle(_mode, _clock());

        public void SetTheme(ThemeTokens theme)
        {
            _theme = theme;
            InvalidateVisual();
        }

        public void SetMode(int mode)
        {
            _mode = Math.Clamp(mode, 0, 3);
            InvalidateVisual();
        }

        public void UpdateLiveValues()
        {
            _apm = Math.Max(0, _liveApm?.Invoke() ?? Today()?.PeakApm ?? 0);
            _storage = _storageSnapshot?.Invoke() ?? StorageFootprintSnapshot.Empty;
            InvalidateVisual();
        }

        public void InvalidatePulse() => InvalidateVisual();

        public override void Render(DrawingContext context)
        {
            base.Render(context);

            Rect bounds = new(0, 0, Bounds.Width, Bounds.Height);
            CardGeometry card = Card.Layout(bounds, _theme, padding: 14, radius: 18);
            DrawGlass(context, card);

            IBrush text = new SolidColorBrush(_theme.Text);
            IBrush muted = new SolidColorBrush(_theme.Muted);
            IBrush accent = new SolidColorBrush(_theme.Accent);

            PrimitiveText.DrawText(
                context,
                "键鼠统计",
                new Point(card.Content.X, card.Content.Y + 1),
                12,
                text,
                PrimitiveText.DefaultFamily,
                FontWeight.SemiBold,
                maxWidth: card.Content.Width / 2);
            PrimitiveText.DrawText(
                context,
                ModeSubtitle,
                new Point(card.Content.X + card.Content.Width / 2, card.Content.Y + 3),
                10,
                muted,
                PrimitiveText.DefaultFamily,
                maxWidth: card.Content.Width / 2,
                alignment: TextAlignment.Right);
            context.DrawLine(
                new Pen(new SolidColorBrush(ColorMath.Mix(_theme.Card, _theme.Text, 0.14)), 0.7),
                new Point(card.Content.X, 39.5), new Point(card.Content.Right, 39.5));
            DrawModeIndicators(context, bounds.Width);

            Rect body = new(card.Content.X, DesktopWidgetLayout.BodyTop, card.Content.Width,
                Math.Max(0, card.Content.Bottom - DesktopWidgetLayout.BodyTop));
            DayRecord? day = Today();
            switch (_mode)
            {
                case 1:
                    DrawTargets(context, day, body, text, muted);
                    break;
                case 2:
                    DrawTotals(context, body, text, muted);
                    break;
                case 3:
                    DrawStorage(context, body, text, muted);
                    break;
                default:
                    DrawToday(context, day, body, text, muted, accent);
                    break;
            }

        }

        private void DrawGlass(DrawingContext context, CardGeometry card)
        {
            Color top = ColorMath.Mix(_theme.Card, _theme.Raised, 0.42);
            Color bottom = ColorMath.Mix(_theme.Background, _theme.Card, 0.72);
            LinearGradientBrush glass = new()
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                [
                    new GradientStop(top, 0),
                    new GradientStop(ColorMath.Mix(_theme.Card, _theme.Accent, 0.07), 0.48),
                    new GradientStop(bottom, 1)
                ]
            };
            LinearGradientBrush edge = new()
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops =
                [
                    new GradientStop(WithAlpha(_theme.Text, 92), 0),
                    new GradientStop(WithAlpha(_theme.Accent, 150), 0.52),
                    new GradientStop(WithAlpha(_theme.Text, 42), 1)
                ]
            };
            context.DrawRectangle(glass, new Pen(edge, 1), card.Surface, default);

            Rect inset = card.Bounds.Deflate(1.5);
            context.DrawRectangle(
                null,
                new Pen(new SolidColorBrush(WithAlpha(_theme.Text, 20)), 0.7),
                new RoundedRect(inset, Math.Max(1, card.Radius - 1.5), Math.Max(1, card.Radius - 1.5)),
                default);

            context.DrawLine(
                new Pen(new SolidColorBrush(WithAlpha(_theme.Text, 76)), 1),
                new Point(card.Bounds.X + card.Radius, card.Bounds.Y + 1),
                new Point(card.Bounds.Right - card.Radius, card.Bounds.Y + 1));
        }

        private void DrawModeIndicators(DrawingContext context, double width)
        {
            for (int mode = 0; mode < 4; mode++)
            {
                Point center = DesktopWidgetLayout.ModeCenter(mode, width);
                if (mode == _mode)
                {
                    context.DrawEllipse(
                        new SolidColorBrush(WithAlpha(_theme.Accent, 44)),
                        null,
                        center,
                        7,
                        7);
                    context.DrawEllipse(new SolidColorBrush(_theme.Accent), null, center, 3.5, 3.5);
                }
                else
                {
                    context.DrawEllipse(
                        new SolidColorBrush(WithAlpha(_theme.Muted, 176)),
                        null,
                        center,
                        2.5,
                        2.5);
                }
            }
        }

        private void DrawToday(
            DrawingContext context,
            DayRecord? day,
            Rect body,
            IBrush text,
            IBrush muted,
            IBrush accent)
        {
            DrawApmBadge(context, body.Right - 70, body.Y + 91);

            IReadOnlyList<Rect> columns = Card.SplitColumns(body, 2, 12);
            Rect keys = columns[0];
            Rect clicks = columns[1];
            DrawMetric(context, keys, day?.Keys ?? 0, "击键", text, _theme.Accent, 36);
            DrawMetric(context, clicks, day?.Clicks ?? 0, "点击", text, _theme.Cyan, 36);

            long keyTotal = day?.Keys ?? 0;
            long clickTotal = day?.Clicks ?? 0;
            long inputs = keyTotal + clickTotal;
            double keyboardRatio = inputs == 0 ? 0 : keyTotal / (double)inputs;
            double barY = body.Y + 79;
            context.FillRectangle(new SolidColorBrush(_theme.Raised), new Rect(body.X, barY, body.Width, 7), 3.5f);
            if (inputs > 0)
            {
                double keyboardWidth = Math.Clamp(body.Width * keyboardRatio, 0, body.Width);
                context.FillRectangle(accent, new Rect(body.X, barY, keyboardWidth, 7), 3.5f);
                context.FillRectangle(
                    new SolidColorBrush(_theme.Cyan),
                    new Rect(body.X + keyboardWidth, barY, body.Width - keyboardWidth, 7),
                    3.5f);
            }

            PrimitiveText.DrawText(
                context,
                inputs == 0 ? "暂无键鼠比例" : $"键 {keyboardRatio:P0}  ·  鼠 {1 - keyboardRatio:P0}",
                new Point(body.X, barY + 11),
                9,
                muted,
                PrimitiveText.DefaultFamily,
                maxWidth: body.Width - 78);

            DrawFooterMetric(context, body.X, body.Y + 120, "活跃", FormatDuration(day?.ActiveSeconds ?? 0), _theme.Accent, body.Width / 3.0 - 4);
            DrawFooterMetric(context, body.X + body.Width / 3.0, body.Y + 120, "连续段", (day?.Sessions.Count ?? 0).ToString(), _theme.Green, body.Width / 3.0 - 4);
            DrawFooterMetric(context, body.X + body.Width * 2 / 3.0, body.Y + 120, "滚轮", FormatCompact(day?.Wheel ?? 0), _theme.Orange, body.Width / 3.0 - 4);
        }

        private void DrawApmBadge(DrawingContext context, double x, double y)
        {
            string label = $"{_apm} APM";
            Rect pill = new(x, y, 70, 21);
            context.FillRectangle(
                new SolidColorBrush(WithAlpha(_theme.Accent, 35)),
                pill,
                10.5f);
            context.DrawEllipse(
                new SolidColorBrush(WithAlpha(_theme.Accent, (byte)(110 + 60 * ((Math.Sin(_clock().TimeOfDay.TotalMilliseconds / 700.0) + 1) / 2)))),
                null,
                new Point(x + 10, y + 10.5),
                5,
                5);
            context.DrawEllipse(new SolidColorBrush(_theme.Accent), null, new Point(x + 10, y + 10.5), 2.5, 2.5);
            PrimitiveText.DrawText(
                context,
                label,
                new Point(x + 19, y + 4),
                10,
                new SolidColorBrush(_theme.Accent),
                PrimitiveText.NumericFamily,
                FontWeight.SemiBold,
                maxWidth: 48);
        }

        private void DrawTargets(DrawingContext context, DayRecord? day, Rect body, IBrush text, IBrush muted)
        {
            (long averageKeys, long averageClicks) = SevenDayAverage();
            long targetKeys = ReadTarget("widget_target_keys", averageKeys > 0 ? averageKeys : 10_000);
            long targetClicks = ReadTarget("widget_target_clicks", averageClicks > 0 ? averageClicks : 3_000);

            DrawTargetRow(context, body, "击键", day?.Keys ?? 0, targetKeys, averageKeys, body.Y + 8, _theme.Accent, text);
            DrawTargetRow(context, body, "点击", day?.Clicks ?? 0, targetClicks, averageClicks, body.Y + 72, _theme.Cyan, text);

            PrimitiveText.DrawText(
                context,
                $"7 日均值  键 {FormatCompact(averageKeys)}  ·  鼠 {FormatCompact(averageClicks)}",
                new Point(body.X, body.Y + 142),
                9,
                muted,
                PrimitiveText.DefaultFamily,
                maxWidth: body.Width);
        }

        private void DrawTargetRow(
            DrawingContext context,
            Rect body,
            string label,
            long value,
            long target,
            long average,
            double y,
            Color tone,
            IBrush text)
        {
            double ratio = target <= 0 ? 0 : Math.Clamp(value / (double)target, 0, 1);
            bool achieved = target > 0 && value >= target;
            IBrush fill = new SolidColorBrush(achieved ? _theme.Green : tone);
            PrimitiveText.DrawText(
                context,
                $"{label}  {FormatCompact(value)} / {FormatCompact(target)}",
                new Point(body.X, y),
                11,
                text,
                PrimitiveText.DefaultFamily,
                FontWeight.Medium,
                maxWidth: body.Width - 44);
            PrimitiveText.DrawText(
                context,
                achieved ? "达成" : $"{ratio:P0}",
                new Point(body.X, y),
                10,
                fill,
                PrimitiveText.DefaultFamily,
                FontWeight.SemiBold,
                maxWidth: body.Width,
                alignment: TextAlignment.Right);

            Rect track = new(body.X, y + 23, body.Width, 10);
            context.FillRectangle(new SolidColorBrush(_theme.Raised), track, 5);
            if (ratio > 0)
            {
                LinearGradientBrush progress = new()
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops =
                    [
                        new GradientStop(ColorMath.Mix(tone, _theme.Text, 0.12), 0),
                        new GradientStop(achieved ? _theme.Green : tone, 1)
                    ]
                };
                context.FillRectangle(progress, new Rect(track.X, track.Y, Math.Max(5, track.Width * ratio), track.Height), 5);
            }

            if (target > 0 && average > 0)
            {
                double markerX = track.X + track.Width * Math.Clamp(average / (double)target, 0, 1);
                context.DrawLine(
                    new Pen(new SolidColorBrush(_theme.Text), 1.4),
                    new Point(markerX, track.Y - 2),
                    new Point(markerX, track.Bottom + 2));
            }
        }

        private void DrawTotals(DrawingContext context, Rect body, IBrush text, IBrush muted)
        {
            IReadOnlyList<Rect> columns = Card.SplitColumns(body, 2, 12);
            DrawMetric(context, columns[0], _stats.Data.Totals.Keys, "累计击键", text, _theme.Accent, 34);
            DrawMetric(context, columns[1], _stats.Data.Totals.Clicks, "累计点击", text, _theme.Cyan, 34);

            PrimitiveText.DrawText(
                context,
                "近 7 日活动",
                new Point(body.X, body.Y + 91),
                9,
                muted,
                PrimitiveText.DefaultFamily);
            DrawSparkline(context, RecentDays(), new Rect(body.X, body.Y + 108, body.Width, 38));
            PrimitiveText.DrawText(
                context,
                $"已记录 {_stats.Data.History.Count} 天",
                new Point(body.X, body.Y + 153),
                9,
                muted,
                PrimitiveText.DefaultFamily);
        }

        private void DrawStorage(DrawingContext context, Rect body, IBrush text, IBrush muted)
        {
            StorageFootprintSnapshot storage = _storage;
            PrimitiveText.DrawText(context, "本程序共占用", new Point(body.X, body.Y), 10, muted);
            string total = storage.IsMeasured ? StorageFootprintText.Size(storage.TotalBytes) : "统计中…";
            double size = DesktopWidgetLayout.FitValueFontSize(total, body.Width * 0.57, 27, 17);
            PrimitiveText.DrawText(context, total, new Point(body.X, body.Y + 15), size, text,
                PrimitiveText.NumericFamily, FontWeight.Bold, maxWidth: body.Width * 0.57);
            DrawGrowth(context, body, "今日", storage.TodayGrowthBytes, body.Y + 17, muted);
            DrawGrowth(context, body, "昨日", storage.YesterdayGrowthBytes, body.Y + 34, muted);

            Rect track = new(body.X, body.Y + 56, body.Width, 10);
            context.FillRectangle(new SolidColorBrush(_theme.Raised), track, 5);
            double gap = 1 / Math.Max(1, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
            IReadOnlyList<Rect> segments = DesktopWidgetLayout.StorageSegments(storage, track, gap);
            using (context.PushClip(new RoundedRect(track, 5)))
            {
                for (int index = 0; index < storage.Parts.Length; index++)
                {
                    if (segments[index].Width > 0)
                    {
                        context.FillRectangle(new SolidColorBrush(StorageColor(storage.Parts[index].Category)), segments[index]);
                    }
                }
            }

            for (int index = 0; index < storage.Parts.Length; index++)
            {
                StorageFootprintPart part = storage.Parts[index];
                double y = body.Y + 76 + index * 19;
                context.DrawEllipse(new SolidColorBrush(StorageColor(part.Category)), null, new Point(body.X + 4, y + 6.5), 2.5, 2.5);
                PrimitiveText.DrawText(context, StorageFootprintText.Name(part.Category), new Point(body.X + 14, y),
                    10, muted, maxWidth: 94);
                PrimitiveText.DrawText(context, StorageFootprintText.Size(part.Bytes), new Point(body.X + 108, y),
                    10, text, PrimitiveText.MonoFamily, maxWidth: body.Width - 164, alignment: TextAlignment.Right);
                PrimitiveText.DrawText(context, $"{part.Percentage:0.0}%", new Point(body.Right - 51, y),
                    10, muted, PrimitiveText.MonoFamily, maxWidth: 51, alignment: TextAlignment.Right);
            }

            if (storage.CharacterExists)
            {
                context.DrawLine(new Pen(new SolidColorBrush(_theme.Line), 0.6),
                    new Point(body.X, body.Y + 151), new Point(body.Right, body.Y + 151));
                PrimitiveText.DrawText(context,
                    $"* 字符日志 {storage.CharacterBytes / (1024d * 1024):0.00} MB 外部只读，未计入",
                    new Point(body.X, body.Y + 157), 8.5, muted, maxWidth: body.Width);
            }
        }

        private void DrawGrowth(DrawingContext context, Rect body, string label, long? bytes, double y, IBrush muted)
        {
            IBrush brush = bytes is > 0 ? new SolidColorBrush(StorageColor(StorageFootprintCategory.Core)) : muted;
            PrimitiveText.DrawText(context, $"{label} {StorageFootprintText.Delta(bytes)}",
                new Point(body.X + body.Width * 0.59, y), 9, brush, PrimitiveText.DefaultFamily,
                maxWidth: body.Width * 0.41, alignment: TextAlignment.Right);
        }

        private Color StorageColor(StorageFootprintCategory category)
        {
            Color tone = category switch
            {
                StorageFootprintCategory.Program => _theme.Accent,
                StorageFootprintCategory.Core => _theme.Green,
                StorageFootprintCategory.Backup => _theme.Orange,
                _ => _theme.Purple
            };
            return ColorMath.ContrastRatio(tone, _theme.Card) >= 3 ? tone : ColorMath.Mix(tone, _theme.Text, 0.45);
        }

        private void DrawMetric(
            DrawingContext context,
            Rect cell,
            long value,
            string label,
            IBrush text,
            Color labelColor,
            double maximumSize)
        {
            string number = FormatCompact(value);
            double fontSize = DesktopWidgetLayout.FitValueFontSize(number, cell.Width - 4, maximumSize);
            FormattedText formatted = PrimitiveText.Create(
                number,
                fontSize,
                text,
                PrimitiveText.NumericFamily,
                FontWeight.SemiBold,
                maxWidth: Math.Max(1, cell.Width - 4),
                alignment: TextAlignment.Center);
            context.DrawText(formatted, new Point(cell.X + 2, cell.Y + 16));
            PrimitiveText.DrawText(
                context,
                label,
                new Point(cell.X + 2, cell.Y + 58),
                10,
                new SolidColorBrush(labelColor),
                PrimitiveText.DefaultFamily,
                maxWidth: cell.Width - 4);
        }

        private void DrawFooterMetric(DrawingContext context, double x, double y, string label, string value, Color tone, double width)
        {
            PrimitiveText.DrawText(context, label, new Point(x, y), 9, new SolidColorBrush(_theme.Muted));
            PrimitiveText.DrawText(
                context,
                value,
                new Point(x, y + 17),
                12,
                new SolidColorBrush(tone),
                PrimitiveText.NumericFamily,
                FontWeight.SemiBold,
                maxWidth: width);
        }

        private void DrawSparkline(DrawingContext context, IReadOnlyList<DayRecord> days, Rect plot)
        {
            long maximum = days.Count == 0 ? 0 : days.Max(static day => day.Keys + day.Clicks);
            double gap = 7;
            double barWidth = Math.Max(3, (plot.Width - gap * 6) / 7);
            for (int i = 0; i < 7; i++)
            {
                DayRecord? day = i < days.Count ? days[i] : null;
                double amount = maximum <= 0 || day is null ? 0 : (day.Keys + day.Clicks) / (double)maximum;
                double height = Math.Max(3, plot.Height * amount);
                double x = plot.X + i * (barWidth + gap);
                double y = plot.Bottom - height;
                Color color = day?.Date.Date == _clock().Date ? _theme.Accent : ColorMath.Mix(_theme.Accent, _theme.Raised, 0.48);
                context.FillRectangle(new SolidColorBrush(color), new Rect(x, y, barWidth, height), (float)Math.Min(barWidth / 2, 3));
            }
        }

        private IReadOnlyList<DayRecord> RecentDays() => _stats.Data.History.Values
            .Where(day => day.Date.Date <= _clock().Date)
            .OrderByDescending(static day => day.Date)
            .Take(7)
            .OrderBy(static day => day.Date)
            .ToArray();

        private (long Keys, long Clicks) SevenDayAverage()
        {
            DayRecord[] recent = _stats.Data.History.Values
                .Where(day => day.Date.Date < _clock().Date)
                .OrderByDescending(static day => day.Date)
                .Take(7)
                .ToArray();
            return recent.Length == 0
                ? (0, 0)
                : ((long)recent.Average(static day => day.Keys), (long)recent.Average(static day => day.Clicks));
        }

        private DayRecord? Today()
        {
            string key = _clock().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            return _stats.Data.History.GetValueOrDefault(key);
        }

        private long ReadTarget(string key, long fallback)
        {
            string? raw = _stats.Data.Settings.GetValueOrDefault(key);
            return long.TryParse(raw, out long value) && value > 0 ? value : fallback;
        }
    }

    private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    private static string FormatCompact(long value) =>
        value >= 1_000_000 ? $"{value / 1_000_000.0:0.#}m"
        : value >= 1_000 ? $"{value / 1_000.0:0.#}k"
        : value.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);

    private static string FormatDuration(double seconds) =>
        seconds < 60 ? $"{seconds:0}s"
        : seconds < 3600 ? $"{seconds / 60:0.#} 分"
        : $"{seconds / 3600:0.##} 小时";
}

/// <summary>悬浮微件的列宽/模式命中纯逻辑，供布局回归测试复用。</summary>
internal static class DesktopWidgetLayout
{
    public const double ModeSlotWidth = 20;
    public const double IndicatorY = 50;
    public const double BodyTop = 64;

    public static Point ModeCenter(int mode, double width) =>
        new(width / 2 + (mode - 1.5) * ModeSlotWidth, IndicatorY);

    public static string Subtitle(int mode, DateTime date) => mode == 3 ? "存储 · 占用"
        : $"{(mode == 1 ? "目标" : mode == 2 ? "累计" : "今日")} · {date:MM-dd}";

    public static IReadOnlyList<Rect> StorageSegments(StorageFootprintSnapshot snapshot, Rect track, double gap)
    {
        Rect[] segments = new Rect[4];
        if (snapshot.TotalBytes == 0)
        {
            return segments;
        }

        double x = track.X;
        int remaining = snapshot.Parts.Count(part => part.Bytes > 0);
        foreach (int index in Enumerable.Range(0, 4))
        {
            long bytes = snapshot.Parts[index].Bytes;
            if (bytes == 0)
            {
                continue;
            }

            remaining--;
            double right = remaining == 0 ? track.Right : Math.Min(track.Right, x + track.Width * bytes / snapshot.TotalBytes);
            double inset = remaining == 0 ? 0 : Math.Min(Math.Max(0, gap), (right - x) / 2);
            segments[index] = new Rect(x, track.Y, Math.Max(0, right - x - inset), track.Height);
            x = right;
        }

        return segments;
    }

    public static double FitValueFontSize(string value, double availableWidth, double maximumSize, double minimumSize = 18)
    {
        if (string.IsNullOrEmpty(value) || !double.IsFinite(availableWidth) || availableWidth <= 0)
        {
            return minimumSize;
        }

        double low = Math.Min(minimumSize, maximumSize);
        double high = Math.Max(low, maximumSize);
        for (int i = 0; i < 14; i++)
        {
            double candidate = (low + high) / 2;
            double width = PrimitiveText.Create(
                value,
                candidate,
                Brushes.White,
                PrimitiveText.NumericFamily,
                FontWeight.SemiBold).Width;
            if (width <= availableWidth)
            {
                low = candidate;
            }
            else
            {
                high = candidate;
            }
        }

        return Math.Clamp(low, Math.Min(minimumSize, maximumSize), maximumSize);
    }

    public static bool TryHitMode(Point point, double width, out int mode)
    {
        const double top = IndicatorY - 9;
        const double height = 18;
        double left = (width - 4 * ModeSlotWidth) / 2;
        double relativeX = point.X - left;
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(width)
            || point.Y < top || point.Y > top + height || relativeX < 0 || relativeX >= 4 * ModeSlotWidth)
        {
            mode = -1;
            return false;
        }

        mode = Math.Clamp((int)(relativeX / ModeSlotWidth), 0, 3);
        return true;
    }
}
