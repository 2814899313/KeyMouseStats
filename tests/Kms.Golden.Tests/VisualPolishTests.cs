using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kms.App.Pages;
using Kms.App.Platform;
using Kms.App.Theming;
using Kms.App.Widgets;
using Kms.Core.Model;
using Kms.Core.Time;
using Kms.Input.Counting;
using Kms.Render.Theming;

namespace Kms.Golden.Tests;

/// <summary>v4.2.1 / v4.3.0 排版边界、真实基准与语义/通道映射回归。</summary>
[Collection("page-golden")]
public sealed class VisualPolishTests
{
    [Fact]
    public void HeatChannelMap_UsesOneBasedLeftRightMiddleSide()
    {
        Assert.Equal("左键", HeatMatrix.ChannelName(1));
        Assert.Equal("右键", HeatMatrix.ChannelName(2));
        Assert.Equal("中键", HeatMatrix.ChannelName(3));
        Assert.Equal("侧键", HeatMatrix.ChannelName(4));
        Assert.Equal(PageKit.T.Accent, HeatChannelsView.ChannelColor(1));
        Assert.Equal(PageKit.T.Green, HeatChannelsView.ChannelColor(2));
        Assert.Equal(PageKit.T.Orange, HeatChannelsView.ChannelColor(3));
        Assert.Equal(PageKit.T.Purple, HeatChannelsView.ChannelColor(4));
    }

    [Theory]
    [InlineData(96, 420, 300)]
    [InlineData(144, 420, 300)]
    [InlineData(96, 288, 200)]
    [InlineData(144, 288, 200)]
    public void HeatZones_TwoLineTextDoesNotOverlap(double dpi, int width, int height)
    {
        GoldenHarness.EnsureAvalonia();
        ApplyTheme();
        DisplayRect previous = new(0, 0, 1920, 1080);
        DisplayLayout.Override = [previous];
        try
        {
            DateTime day = new(2026, 11, 24);
            StatsData data = new();
            DayRecord record = data.GetOrCreate(day);
            for (int i = 0; i < 9; i++)
            {
                int x = (i % 3) * 600 + 100;
                int y = (i / 3) * 300 + 100;
                long key = ((long)1 << 32) | (uint)ClickHeat.CellKey(x / ClickHeat.Cell, y / ClickHeat.Cell);
                record.ClickCellsV1[key] = i * 10 + 1;
            }

            HeatWidgetModel model = new(
                data,
                TimeScopeRange.Create(TimeScope.Today, day));
            HeatZonesView view = new(model, new WidgetSpan(4, 3));
            Window window = Show(view, width, height, dpi);
            try
            {
                TextBlock[] texts = view.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Where(static text => text.IsVisible)
                    .ToArray();
                foreach (IGrouping<StyledElement?, TextBlock> group in texts
                             .Where(static text => text.Parent is StackPanel { Parent: Border })
                             .GroupBy(static text => text.Parent))
                {
                    List<(TextBlock Text, Point Origin)> rows = group
                        .Select(text => (text, text.TranslatePoint(new Point(0, 0), view)))
                        .Where(item => item.Item2 is not null)
                        .Select(item => (item.text, item.Item2!.Value))
                        .OrderBy(item => item.Value.Y)
                        .ToList();
                    for (int i = 1; i < rows.Count; i++)
                    {
                        double previousBottom = rows[i - 1].Origin.Y + rows[i - 1].Text.Bounds.Height;
                        Assert.True(previousBottom <= rows[i].Origin.Y + 0.5,
                            $"九宫格文字重叠：{rows[i - 1].Text.Text} / {rows[i].Text.Text}");
                    }

                    Border cell = Assert.IsType<Border>(group.Key!.Parent);
                    foreach ((TextBlock text, _) in rows)
                    {
                        Point cellOrigin = text.TranslatePoint(default, cell)!.Value;
                        Assert.True(cellOrigin.Y >= -0.5 && cellOrigin.Y + text.Bounds.Height <= cell.Bounds.Height + 0.5,
                            $"九宫格文字被单元格裁切：{text.Text}");
                    }
                }
            }
            finally
            {
                window.Content = null;
                window.Close();
            }
        }
        finally
        {
            DisplayLayout.Override = null;
        }
    }

    [Fact]
    public void InsightsSummary_ContextSwitchStaysInsideCard()
    {
        GoldenHarness.EnsureAvalonia();
        ApplyTheme();
        DateTime day = new(2026, 11, 24);
        StatsData data = new();
        _ = data.GetOrCreate(day);
        InsightsWidgetModel model = new(
            data,
            TimeScopeRange.Create(TimeScope.Today, day));
        InsightsRhythmView view = new(model);
        Window window = Show(view, 450, 150);
        try
        {
            TextBlock context = Assert.Single(
                view.GetVisualDescendants().OfType<TextBlock>(),
                text => string.Equals(text.Text, "上下文切换", StringComparison.Ordinal));
            Point? origin = context.TranslatePoint(new Point(0, 0), view);
            Assert.NotNull(origin);
            Assert.True(origin.Value.Y + context.Bounds.Height <= view.Bounds.Height + 0.5,
                $"上下文切换底部越界：{origin.Value.Y + context.Bounds.Height:0.#} / {view.Bounds.Height:0.#}");
        }
        finally
        {
            window.Content = null;
            window.Close();
        }
    }

    [Theory]
    [InlineData(96)]
    [InlineData(144)]
    public void CompactKpi_LongValueDoesNotTouchIcon(double dpi)
    {
        GoldenHarness.EnsureAvalonia();
        ApplyTheme();
        DateTime day = new(2026, 11, 24);
        StatsData data = new();
        DayRecord record = data.GetOrCreate(day);
        AppUsage app = new()
        {
            ProcessPath = @"C:\Apps\Goink.exe",
            ActiveSeconds = 4 * 3600 + 34 * 60,
            Keys = 100
        };
        record.Apps[app.Id] = app;
        WidgetContext context = new()
        {
            Data = data,
            Scope = TimeScopeRange.Create(TimeScope.Today, day),
            VariantId = "sparkline"
        };
        WidgetView widget = OverviewWidgets.CreateKpi(context, KpiKind.Active);
        Window window = Show(widget.Content!, 300, 82, dpi);
        try
        {
            TextBlock value = widget.Content!.GetVisualDescendants()
                .OfType<TextBlock>()
                .OrderByDescending(static text => text.FontSize)
                .First();
            Control? icon = widget.Content.GetVisualDescendants()
                .OfType<Control>()
                .FirstOrDefault(control => control.GetType().Name == "KpiIcon");
            Assert.NotNull(icon);
            Point? valueOrigin = value.TranslatePoint(new Point(0, 0), widget.Content);
            Point? iconOrigin = icon.TranslatePoint(new Point(0, 0), widget.Content);
            Assert.NotNull(valueOrigin);
            Assert.NotNull(iconOrigin);
            double valueRight = valueOrigin.Value.X + value.Bounds.Width;
            Assert.True(valueRight <= iconOrigin.Value.X + 0.5,
                $"长数值顶到语义图标：值右缘 {valueRight:0.#}，图标左缘 {iconOrigin.Value.X:0.#}");
        }
        finally
        {
            window.Content = null;
            window.Close();
        }
    }

    [Fact]
    public void OverviewBenchmarks_ExcludeCurrentDayAndOutsideHistoryWindow()
    {
        DateTime day = new(2026, 11, 24);
        StatsData data = new();
        for (int i = 1; i <= 10; i++)
        {
            DayRecord prior = data.GetOrCreate(day.AddDays(-i));
            prior.Keys = i * 100;
            prior.Clicks = i * 10;
            prior.ActiveSeconds = i * 60;
        }

        data.GetOrCreate(day).Keys = 1_000_000;
        data.GetOrCreate(day.AddDays(-31)).Keys = 1_000_000;
        OverviewWidgetModel model = new(data, TimeScopeRange.Create(TimeScope.Today, day), null);
        KpiBenchmark keys = Assert.IsType<KpiBenchmark>(model.Benchmark(KpiKind.Keys));
        Assert.Equal(550, keys.P50);
        Assert.Equal(910, keys.P90);
        KpiBenchmark clicks = Assert.IsType<KpiBenchmark>(model.Benchmark(KpiKind.Clicks));
        Assert.Equal(55, clicks.P50);
        Assert.Equal(91, clicks.P90);
        Assert.Null(new OverviewWidgetModel(data, TimeScopeRange.Create(TimeScope.ThisWeek, day), null).Benchmark(KpiKind.Keys));
        Assert.Null(new OverviewWidgetModel(new StatsData(), TimeScopeRange.Create(TimeScope.Today, day), null).Benchmark(KpiKind.Keys));
    }

    [Theory]
    [InlineData(96)]
    [InlineData(144)]
    [InlineData(192)]
    public void HeroValue_LongDurationAndSmallUnitFitWithoutTouchingEnergy(double dpi)
    {
        GoldenHarness.EnsureAvalonia();
        ApplyTheme();
        KpiEnergy energy = new(180, 300, PageKit.T.Accent, "测试基准", new KpiBenchmark(120, 250));
        MicroKpiCard card = new("有效时长", "123 时 45 分", "历史日值基准", PageKit.T.Accent, energy);
        Window window = Show(card, 180, 88, dpi);
        try
        {
            HeroValue value = Assert.Single(card.GetVisualDescendants().OfType<HeroValue>());
            TextBlock text = Assert.Single(value.GetVisualDescendants().OfType<TextBlock>());
            Run[] runs = text.Inlines!.OfType<Run>().ToArray();
            Assert.True(runs.Max(run => run.FontSize) >= runs.Min(run => run.FontSize) * 2,
                "主数字与单位需要显著的字号对比");
            Point valueOrigin = value.TranslatePoint(default, card)!.Value;
            Point energyOrigin = energy.TranslatePoint(default, card)!.Value;
            Assert.True(valueOrigin.Y + value.Bounds.Height <= energyOrigin.Y + 0.5);
            Assert.True(valueOrigin.X + value.Bounds.Width <= card.Bounds.Width + 0.5);
            Assert.True(energyOrigin.Y + energy.Bounds.Height <= card.Bounds.Height + 0.5);
        }
        finally
        {
            window.Content = null;
            window.Close();
        }
    }

    [Fact]
    public void MicroKpiMaterial_MatchesBaseline()
    {
        GoldenHarness.EnsureAvalonia();
        ApplyTheme();
        Grid grid = new() { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 12, Margin = new Thickness(12) };
        (string Label, string Value, KpiEnergy? Energy)[] cards =
        [
            ("鼠标路程", "128.6 m", null),
            ("有效时长", "4 时 34 分", new KpiEnergy(16440, 30000, PageKit.T.Accent, "日值基准", new KpiBenchmark(14400, 25200))),
            ("操作速率", "48 APM", new KpiEnergy(48, 100, PageKit.T.Cyan, "速率 / 区间峰值"))
        ];
        for (int i = 0; i < cards.Length; i++)
        {
            WidgetView view = MicroKpi.Card(cards[i].Label, cards[i].Value, "今日累计 · 实时更新", PageKit.T.Accent, cards[i].Energy);
            BentoCardFrame frame = new() { Body = view.Content, ShowHeader = false, ContentPadding = view.ContentPadding, Elevated = true };
            Grid.SetColumn(frame, i);
            grid.Children.Add(frame);
        }

        GoldenHarness.AssertMatches("material-micro-kpis", grid, 720, 140, hostInWindow: true);
    }

    [Theory]
    [InlineData("msedge.exe")]
    [InlineData("空中")]
    [InlineData("I")]
    public void HeroValue_DescriptiveValueRemainsReadable(string description)
    {
        GoldenHarness.EnsureAvalonia();
        ApplyTheme();
        HeroValue value = new(description, PageKit.T.Text) { Height = 32 };
        value.SetSize(26);
        Window window = Show(value, 180, 36);
        try
        {
            TextBlock text = Assert.Single(value.GetVisualDescendants().OfType<TextBlock>());
            Assert.All(text.Inlines!.OfType<Run>(), run => Assert.True(run.FontSize >= 18,
                "纯文本指标不能被当作数字单位缩小"));
        }
        finally
        {
            window.Content = null;
            window.Close();
        }
    }

    private static Window Show(Control content, int width, int height, double dpi = 96)
    {
        Window window = new()
        {
            Width = width,
            Height = height,
            CanResize = false,
            WindowDecorations = WindowDecorations.None,
            Content = content
        };
        window.SetRenderScaling(dpi / 96.0);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void ApplyTheme()
    {
        if (Application.Current is { } application)
        {
            ThemeManager.Apply(application, 0);
        }
    }
}
