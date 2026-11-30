using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kms.App.Apps;
using Kms.App.Layout;
using Kms.App.Pages;
using Kms.App.Platform;
using Kms.App.Widgets;
using Kms.Core.Apps;
using Kms.Core.Model;
using Kms.Core.Stats;
using Kms.Core.Time;
using Kms.Render.Theming;

namespace Kms.Golden.Tests;

[Collection("page-golden")]
public sealed class Wave1WidgetTests
{
    [Fact]
    public void AppSnapshot_CachesSortedRankingsSharesAndTailAggregate()
    {
        DateTime day = new(2026, 11, 23);
        StatsData data = CreateData(day, 36);
        AppSnapshot snapshot = AppSnapshot.Build(data, day, day);

        Assert.Equal(36, snapshot.Apps.Count);
        Assert.Equal(36, snapshot.Ranking().Rows.Count);
        Assert.Equal("app17.exe", snapshot.Ranking().Rows[0].App.Name);
        Assert.Equal("app35.exe", snapshot.Ranking(1).Rows[0].App.Name);
        Assert.Equal("editor.exe", snapshot.Ranking(2).Rows[0].App.Name);
        Assert.Equal(1, snapshot.Ranking().Rows.Sum(static row => row.DurationShare), 8);

        AppDisplaySet display = snapshot.Ranking().Display(6);
        Assert.Equal(6, display.Items.Count);
        AppVisualItem other = display.Items[^1];
        Assert.True(other.IsOther);
        Assert.Equal(31, other.AppCount);
        Assert.Equal(snapshot.AttributedSeconds - display.Items.Take(5).Sum(static row => row.App.Seconds), other.App.Seconds);
        Assert.Equal(snapshot.TotalKeys - display.Items.Take(5).Sum(static row => row.App.Keys), other.App.Keys);
        Assert.Equal(1, display.Items.Sum(static row => row.AreaShare), 8);
    }

    [Fact]
    public void AppKeyMatrix_UsesOnlyExactVkFingerprintsAndNormalizesEachApplication()
    {
        DateTime day = new(2026, 11, 23);
        StatsData data = CreateData(day, 4);
        AppRow[] apps = AppSnapshot.Build(data, day, day).Apps.ToArray();
        AppKeyMatrix matrix = AppKeyMatrix.Build(data, day, day, apps);

        Assert.Equal(4, matrix.Rows.Count);
        Assert.Equal(6, matrix.Cells.GetLength(1));
        int editor = matrix.Rows.ToList().FindIndex(static row => row.Path.EndsWith("editor.exe", StringComparison.OrdinalIgnoreCase));
        int appOne = matrix.Rows.ToList().FindIndex(static row => row.Path.EndsWith("app01.exe", StringComparison.OrdinalIgnoreCase));
        int appThree = matrix.Rows.ToList().FindIndex(static row => row.Path.EndsWith("app03.exe", StringComparison.OrdinalIgnoreCase));
        Assert.True(editor >= 0 && appOne >= 0 && appThree >= 0,
            "精确进程路径应保留到矩阵：" + string.Join("; ", matrix.Rows.Select(static row => row.Path)));
        Assert.Equal(1, matrix.Cells[editor, 0].Share, 8);
        Assert.Equal(6, matrix.Cells[appOne, 1].Count);
        Assert.Equal(1, matrix.Cells[appOne, 1].Share, 8);
        Assert.Equal(0, matrix.Rows[appThree].RecordedKeys);
        Assert.Equal(0, matrix.Cells[appThree, 0].Share);
        Assert.Contains("尚无精确 VK 分桶", new AppKeyMatrixChart(matrix).Tooltip(appThree, 0), StringComparison.Ordinal);
    }

    [Fact]
    public void WeekdayHourProjection_HasDatedRowsAndThreeIndependentMaxima()
    {
        DateTime day = new(2026, 11, 23);
        StatsData data = CreateData(day, 1);
        DayRecord record = data.History[day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)];
        record.HourKeys[9] = 180;
        record.HourClicks[9] = 12;
        record.ActiveHours[9] = 300;
        HourlyWidgetModel model = new(data, TimeScopeRange.Create(TimeScope.Today, day));
        int row = WeekdayHourProjection.WeekdayIndex(day);
        WeekdayHourCell cell = model.WeekdayHourMatrix[row, 9];

        Assert.Equal(row, model.WeekdayHours.HighlightedWeekday);
        Assert.Equal(180, cell.Keys);
        Assert.Equal(12, cell.Clicks);
        Assert.Equal(5, cell.ActiveMinutes, 8);
        Assert.Equal(180, model.WeekdayHours.MaximumKeys);
        Assert.Equal(12, model.WeekdayHours.MaximumClicks);
        Assert.Equal(830 / 60.0, model.WeekdayHours.MaximumActiveMinutes, 8);
        Assert.Equal(1, cell.KeyIntensity, 8);
        Assert.Equal(1, cell.ClickIntensity, 8);
        Assert.Equal(5 / (830 / 60.0), cell.ActiveIntensity, 8);
    }

    [Fact]
    public void TreemapAndBubbleGeometry_IsFiniteContainedAndNonOverlappingAtBothDpis()
    {
        DateTime day = new(2026, 11, 23);
        AppSnapshot snapshot = AppSnapshot.Build(CreateData(day, 12), day, day);
        AppDisplaySet display = snapshot.Ranking().Display(12);
        foreach (double dpi in new[] { 96d, 144d })
        {
            Size size = new(640 * dpi / 96, 260 * dpi / 96);
            IReadOnlyList<AppAreaTile> tree = AppAreaGeometry.Treemap(display, size);
            IReadOnlyList<AppAreaTile> bubbles = AppAreaGeometry.Bubbles(display, size);
            Assert.Equal(display.Items.Count, tree.Count);
            Assert.Equal(display.Items.Count, bubbles.Count);
            Assert.All(tree.Concat(bubbles), tile =>
            {
                Assert.True(double.IsFinite(tile.Bounds.Width) && double.IsFinite(tile.Bounds.Height));
                Assert.True(tile.Bounds.Left >= -0.01 && tile.Bounds.Top >= -0.01);
                Assert.True(tile.Bounds.Right <= size.Width + 0.01 && tile.Bounds.Bottom <= size.Height + 0.01);
            });

            for (int first = 0; first < tree.Count; first++)
            {
                for (int second = first + 1; second < tree.Count; second++)
                {
                    Rect overlap = tree[first].Bounds.Intersect(tree[second].Bounds);
                    Assert.True(overlap.Width * overlap.Height <= 0.01, "treemap 子块不应重叠");
                }
            }

            for (int first = 0; first < bubbles.Count; first++)
            {
                for (int second = first + 1; second < bubbles.Count; second++)
                {
                    Vector delta = (Vector)(bubbles[first].Bounds.Center - bubbles[second].Bounds.Center);
                    double minimum = (bubbles[first].Bounds.Width + bubbles[second].Bounds.Width) / 2;
                    Assert.True(delta.Length >= minimum + 2.5, "气泡不重叠且有间距");
                }
            }
        }
    }

    [Fact]
    public void MatrixGeometry_HasNoCellOverlapAndHitTestingMatchesCells()
    {
        foreach (MatrixGeometry geometry in new[]
                 {
                     new MatrixGeometry(new Rect(30, 17, 840, 170), 7, 24),
                     new MatrixGeometry(new Rect(30, 17, 230, 74), 7, 24),
                     new MatrixGeometry(new Rect(100, 29, 500, 144), 8, 6)
                 })
        {
            List<Rect> cells = [];
            for (int row = 0; row < geometry.Rows; row++)
            {
                for (int column = 0; column < geometry.Columns; column++)
                {
                    Rect cell = geometry.Cell(row, column);
                    cells.Add(cell);
                    Assert.Equal((row, column), geometry.Hit(cell.Center));
                }
            }

            for (int first = 0; first < cells.Count; first++)
            {
                for (int second = first + 1; second < cells.Count; second++)
                {
                    Rect overlap = cells[first].Intersect(cells[second]);
                    Assert.True(overlap.Width * overlap.Height <= 0.01, "热力单元格不应重叠");
                }
            }
        }
    }

    [Theory]
    [InlineData("treemap")]
    [InlineData("bubbles")]
    public void AppRankingVisuals_MatchGoldenAt96And144Dpi(string variant)
    {
        GoldenHarness.EnsureAvalonia();
        ApplyTheme();
        bool iconEnabled = AppIconLoader.Enabled;
        AppIconLoader.Enabled = false;
        try
        {
            DateTime day = new(2026, 11, 23);
            AppSnapshot snapshot = AppSnapshot.Build(CreateData(day, 12), day, day);
            AppAreaChart chart = new(snapshot.Ranking(), variant == "bubbles");
            foreach (double dpi in new[] { 96d, 144d })
            {
                GoldenHarness.AssertMatches($"wave1-app-{variant}-{(int)dpi}", chart, 640, 260, dpi,
                    hostInWindow: true);
            }
        }
        finally
        {
            AppIconLoader.Enabled = iconEnabled;
        }
    }

    [Fact]
    public void BubbleRenderer_LeavesSquareCornersOutsideTheCircleUnpainted()
    {
        GoldenHarness.EnsureAvalonia();
        ApplyTheme();
        DateTime day = new(2026, 11, 23);
        AppRankingProjection projection = AppSnapshot.Build(CreateData(day, 1), day, day).Ranking();
        AppAreaChart chart = new(projection, bubbles: true);
        byte[] pixels = GoldenHarness.RenderHosted(chart, 640, 260, 96);
        using SkiaSharp.SKBitmap bitmap = SkiaSharp.SKBitmap.Decode(pixels);
        AppAreaTile tile = Assert.Single(AppAreaGeometry.Bubbles(projection.Display(1), new Size(640, 260)));
        double radius = tile.Bounds.Width / 2;
        int y = (int)(tile.Bounds.Top + radius * 0.2);
        SkiaSharp.SKColor corner = bitmap.GetPixel((int)(tile.Bounds.Left + radius * 0.1), y);
        SkiaSharp.SKColor inside = bitmap.GetPixel((int)tile.Bounds.Center.X, y);
        Assert.Equal(bitmap.GetPixel(0, 0), corner);
        Assert.NotEqual(corner, inside);
    }

    [Theory]
    [InlineData("weekday-hour")]
    [InlineData("app-key")]
    public void Matrices_MatchGoldenAt96And144Dpi(string kind)
    {
        GoldenHarness.EnsureAvalonia();
        ApplyTheme();
        DateTime day = new(2026, 11, 23);
        StatsData data = CreateData(day, 12);
        Control chart = kind == "weekday-hour"
            ? new WeekdayHourMatrixChart(new HourlyWidgetModel(data, TimeScopeRange.Create(TimeScope.Today, day)))
            : new AppKeyMatrixChart(AppSnapshot.Build(data, day, day).KeyMatrix);
        foreach (double dpi in new[] { 96d, 144d })
        {
            GoldenHarness.AssertMatches($"wave1-{kind}-{(int)dpi}", chart, 820, 220, dpi,
                hostInWindow: true);
        }
    }

    [Fact]
    public async Task CatalogVariants_ShowChineseDescriptionsAndSwitchPreviewImmediately()
    {
        GoldenHarness.EnsureAvalonia();
        using TemporaryLayouts layouts = new();
        await layouts.Service.SavePageLayoutAsync(PageIds.Apps,
            [new WidgetPlacement
            {
                ModuleId = "apps.ranking_list", VariantId = "list", Col = 0, Row = 0, ColSpan = 8, RowSpan = 5
            }], TestContext.Current.CancellationToken);
        DateTime day = new(2026, 11, 23);
        StatsData data = CreateData(day, 6);
        Dictionary<string, WidgetPageModel> models = new(StringComparer.Ordinal);
        BentoPageEditor editor = new(PageIds.Apps, layouts.Service, () => new WidgetContext
        {
            Data = data,
            Scope = TimeScopeRange.Create(TimeScope.Today, day),
            VariantId = "",
            Model = new AppsWidgetModel(data, TimeScopeRange.Create(TimeScope.Today, day)),
            Models = models
        });
        Window window = new() { Width = 928, Height = 730, WindowDecorations = WindowDecorations.None, Content = editor };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            editor.EnterEditMode();
            Button add = editor.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Content as string == "＋  添加模块");
            add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            editor.GetVisualDescendants().OfType<TextBox>()
                .Single(textBox => textBox.PlaceholderText == "搜索模块 / 分类").Text = "应用排行";
            Dispatcher.UIThread.RunJobs();
            ComboBox selector = editor.GetVisualDescendants().OfType<ComboBox>()
                .Single(combo => combo.Name == "catalog-variant-apps.ranking_list"
                    && combo.ItemsSource is WidgetVariantDescriptor[] variants
                    && variants.Any(variant => variant.VariantId == "bubbles"));
            WidgetVariantDescriptor selected = WidgetRegistry.Get("apps.ranking_list").Descriptor.Variants
                .Single(variant => variant.VariantId == "bubbles");
            Assert.Contains("气泡", selected.DisplayName, StringComparison.Ordinal);
            Assert.Contains("至少", WidgetVariantCatalog.DescribeForSelector(selected), StringComparison.Ordinal);
            selector.SelectedItem = selected;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(editor.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains("原生应用图标气泡簇", StringComparison.Ordinal) == true);
            Assert.Equal("bubbles", editor.WorkingPlacements.Single().VariantId);
            Assert.Equal("bubbles", editor.Built["apps.ranking_list"].Frame.CurrentVariant);
            Assert.IsType<AppAreaChart>(editor.Built["apps.ranking_list"].Frame.Body);
        }
        finally
        {
            window.Content = null;
            window.Close();
        }
    }

    private static StatsData CreateData(DateTime date, int appCount)
    {
        StatsData data = new();
        DayRecord day = data.GetOrCreate(date);
        for (int index = 0; index < appCount; index++)
        {
            string name = index == 0 ? "editor.exe" : $"app{index:00}.exe";
            string path = $@"C:\Apps\{name}";
            AppUsage app = new()
            {
                ProcessPath = path,
                Title = "document " + index,
                ActiveSeconds = (appCount - index) * (index + 2),
                Keys = (index + 1) * 3,
                Clicks = appCount - index,
                Wheel = index
            };
            app.KeyGroups[index % 6] = Math.Max(1, app.Keys);
            app.HasKeyGroups = true;
            day.Apps[app.Id] = app;
            if (index % 4 != 3)
            {
                long[] groups = new long[6];
                groups[index % 6] = app.Keys;
                day.AppInputGroups[path] = groups;
            }
        }

        for (int hour = 8; hour <= 17; hour++)
        {
            day.HourKeys[hour] = (hour - 7) * 17;
            day.HourClicks[hour] = hour - 7;
            day.ActiveHours[hour] = (hour - 7) * 83;
        }

        return data;
    }

    private static void ApplyTheme()
    {
        if (Application.Current is { } application)
        {
            ThemeManager.Apply(application, 0);
        }
    }

    private sealed class TemporaryLayouts : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "kms-wave1-" + Guid.NewGuid().ToString("N"));
        public LayoutConfigService Service { get; }
        public TemporaryLayouts() => Service = new LayoutConfigService(_root);
        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
    }
}
