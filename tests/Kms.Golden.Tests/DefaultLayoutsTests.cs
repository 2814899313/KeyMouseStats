using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kms.App.Layout;
using Kms.App.Pages;
using Kms.App.Widgets;
using Kms.Core.Model;
using Kms.Core.Text;
using Kms.Core.Time;
using Kms.Render.Theming;

namespace Kms.Golden.Tests;

[Collection("page-golden")]
public sealed class DefaultLayoutsTests
{
    public static IEnumerable<object[]> Matrix() =>
        from style in LayoutScenarios.Styles
        from page in DefaultLayouts.Pages
        select new object[] { style.Id, page };

    [Fact]
    public void Catalog_HasExactlySixStylesAcrossNinePages()
    {
        Assert.Equal(new[] { "standard", "zen", "telemetry", "gallery", "creator", "compact" },
            LayoutScenarios.Styles.Select(style => style.Id));
        Assert.Equal(9, DefaultLayouts.Pages.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(54, Matrix().Count());
        foreach (string page in DefaultLayouts.Pages)
        {
            Assert.Equal(LayoutScenarios.Styles.Select(style => style.Id),
                LayoutScenarios.ForPage(page).Select(scenario => scenario.Id));
        }

        Assert.All(LayoutScenarios.Styles, style =>
        {
            Assert.False(string.IsNullOrWhiteSpace(style.Name));
            Assert.False(string.IsNullOrWhiteSpace(style.Description));
            Assert.False(string.IsNullOrWhiteSpace(style.Badge));
        });
        Assert.Empty(LayoutScenarios.ForPage("unknown"));
        Assert.Throws<ArgumentException>(() => DefaultLayouts.Create("unknown", PageIds.Overview));
        Assert.Throws<ArgumentException>(() => DefaultLayouts.Create(DefaultLayouts.Zen, "unknown"));
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void All54Layouts_HaveLegalRawReferencesBoundsAndNoOverlap(string style, string page)
    {
        PageLayoutConfig layout = DefaultLayouts.Create(style, page);
        Assert.Equal(page, layout.PageId);
        Assert.NotEmpty(layout.Placements);
        Assert.Equal(layout.Placements.Count, layout.Placements.Select(p => p.ModuleId).Distinct().Count());
        bool[,] occupied = new bool[12, 6];
        foreach (WidgetPlacement placement in layout.Placements)
        {
            // 先检查原始 ID，不能让 TryNormalize 的合法回退掩盖拼写错误。
            Assert.True(WidgetRegistry.TryGetForPage(PageIds.Parse(page), placement.ModuleId, out IStatWidgetModule module),
                $"{style}/{page}: 非法模块域 {placement.ModuleId}");
            Assert.Contains(placement.VariantId, module.Descriptor.SupportedVariants);
            Assert.Contains(module.Descriptor.VariantRenderers, r => r.VariantId == placement.VariantId);
            Assert.Contains(new WidgetSpan(placement.ColSpan, placement.RowSpan), module.Descriptor.SupportedSpans);
            Assert.InRange(placement.Col, 0, 11);
            Assert.InRange(placement.Row, 0, 5);
            Assert.InRange(placement.ColSpan, 1, 12 - placement.Col);
            Assert.InRange(placement.RowSpan, 1, 6 - placement.Row);
            for (int x = placement.Col; x < placement.Col + placement.ColSpan; x++)
            {
                for (int y = placement.Row; y < placement.Row + placement.RowSpan; y++)
                {
                    Assert.False(occupied[x, y], $"{style}/{page}/{placement.ModuleId} 重叠于 {x},{y}");
                    occupied[x, y] = true;
                }
            }
        }

        Assert.True(layout.Placements.Max(p => p.Row + p.RowSpan) <= 6);
        Assert.True(LayoutValidation.TryNormalize(layout, out PageLayoutConfig normalized, out string? error), error);
        Assert.Equal(Json(layout), Json(normalized));
        Assert.Equal(Json(layout), Json(LayoutScenarios.ForPage(page).Single(s => s.Id == style).Create()));
        PageLayoutConfig restored = Assert.IsType<PageLayoutConfig>(
            JsonSerializer.Deserialize(Json(layout), LayoutJsonContext.Default.PageLayoutConfig));
        Assert.Equal(Json(layout), Json(restored));

        string original = Json(layout);
        PageLayoutConfig independent = DefaultLayouts.Create(style, page);
        independent.Placements[0].VariantId = "mutated";
        independent.Placements.Clear();
        Assert.Equal(original, Json(DefaultLayouts.Create(style, page)));
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task All54Layouts_RenderWithoutScrollOrBoundaryOverflow(string style, string pageId)
    {
        GoldenHarness.EnsureAvalonia();
        using TemporaryLayouts temporary = new();
        await temporary.Service.SavePageLayoutsAsync(DefaultLayouts.CreateAll(style), TestContext.Current.CancellationToken);
        foreach ((double width, double height, double scaling) in Viewports(style))
        {
            Control page = CreatePage(pageId, temporary.Service);
            Window window = new()
            {
                Width = width, Height = height, WindowDecorations = WindowDecorations.None, Content = page,
                Background = new Avalonia.Media.SolidColorBrush(ThemeManager.Current.Background)
            };
            try
            {
                window.SetRenderScaling(scaling);
                window.Show();
                Dispatcher.UIThread.RunJobs();
                string label = $"{style}/{pageId}@{width}×{height}/{scaling}";
                Assert.DoesNotContain(page.GetVisualDescendants(), visual => visual is ScrollViewer);
                BentoGridPanel grid = Assert.Single(page.GetVisualDescendants().OfType<BentoGridPanel>());
                Assert.Equal(DefaultLayouts.Create(style, pageId).Placements.Count, grid.Children.Count);
                foreach (Control card in grid.Children)
                {
                    Assert.True(card.Bounds.Width > 0 && card.Bounds.Height > 0, label);
                    AssertBounds(card, grid, label);
                    foreach (Visual child in card.GetVisualDescendants())
                    {
                        if (child is Layoutable { IsVisible: true })
                        {
                            AssertBounds(child, grid, label);
                        }
                    }
                }

                Assert.True(page.Bounds.Width <= width + 0.5 && page.Bounds.Height <= height + 0.5, label);
                Assert.NotNull(window.CaptureRenderedFrame());
                if (Environment.GetEnvironmentVariable("KMS_DUMP_PRESETS") is string dump && Directory.Exists(dump))
                {
                    using MemoryStream stream = new();
                    window.CaptureRenderedFrame()!.Save(stream, PngBitmapEncoderOptions.Default);
                    File.WriteAllBytes(Path.Combine(dump, $"{style}-{pageId}-{width}-{scaling}.png"), stream.ToArray());
                }
            }
            finally
            {
                window.Content = null;
                window.Close();
            }
        }
    }

    [Fact]
    public void Styles_KeepDistinctCompositionsAndAdvancedVisuals()
    {
        foreach (string page in DefaultLayouts.Pages)
        {
            Assert.Equal(6, LayoutScenarios.Styles.Select(style => Json(DefaultLayouts.Create(style.Id, page))).Distinct().Count());
            Assert.All(DefaultLayouts.Create(DefaultLayouts.Compact, page).Placements, p => Assert.True(p.ColSpan >= 6));
        }

        string?[] variants = Matrix().SelectMany(pair => DefaultLayouts.Create((string)pair[0], (string)pair[1]).Placements)
            .Select(p => p.VariantId).Distinct().ToArray();
        foreach (string variant in new[] { "treemap", "bubbles", "matrix", "polar", "area", "impulse", "keycaps", "histogram" })
        {
            Assert.Contains(variant, variants);
        }

        Assert.Contains(DefaultLayouts.Create(DefaultLayouts.Telemetry, PageIds.Hourly).Placements,
            p => p.ModuleId == "hourly.distribution_chart" && p.VariantId == "matrix");
        Assert.Contains(DefaultLayouts.Create(DefaultLayouts.Telemetry, PageIds.Apps).Placements,
            p => p.ModuleId == "apps.key_composition" && p.VariantId == "matrix");
        Assert.Contains(DefaultLayouts.Create(DefaultLayouts.Creator, PageIds.Overview).Placements,
            p => p.ModuleId == "chars.kpi.total");
        Assert.Contains(DefaultLayouts.Create(DefaultLayouts.Creator, PageIds.Chars).Placements,
            p => p.ModuleId == "chars.input_summary");
    }

    [Fact]
    public async Task BatchSave_ReloadsAllNinePagesAndLeavesStatsUntouched()
    {
        using TemporaryLayouts temporary = new();
        Directory.CreateDirectory(temporary.Root);
        string stats = Path.Combine(temporary.Root, "stats.txt");
        File.WriteAllText(stats, "sentinel");
        foreach (LayoutStyle style in LayoutScenarios.Styles)
        {
            await temporary.Service.SavePageLayoutsAsync(DefaultLayouts.CreateAll(style.Id), TestContext.Current.CancellationToken);
            LayoutConfigService reloaded = new(temporary.Root);
            foreach (string page in DefaultLayouts.Pages)
            {
                Assert.Equal(Json(DefaultLayouts.Create(style.Id, page)), Json(reloaded.GetPageLayout(page)));
            }

            Assert.Equal("sentinel", File.ReadAllText(stats));
        }
    }

    [Fact]
    public async Task InvalidBatch_DoesNotPartiallySaveDiskOrMemory()
    {
        using TemporaryLayouts temporary = new();
        await temporary.Service.SavePageLayoutsAsync(DefaultLayouts.CreateAll(DefaultLayouts.Zen), TestContext.Current.CancellationToken);
        string before = File.ReadAllText(temporary.Service.LayoutPath);
        PageLayoutConfig[] invalid = DefaultLayouts.CreateAll(DefaultLayouts.Gallery).ToArray();
        invalid[^1].Placements[0].ModuleId = "missing.module";
        await Assert.ThrowsAsync<ArgumentException>(() => temporary.Service.SavePageLayoutsAsync(invalid, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(() => temporary.Service.SavePageLayoutsAsync([invalid[0], invalid[0]], TestContext.Current.CancellationToken));
        Assert.Equal(before, File.ReadAllText(temporary.Service.LayoutPath));
        foreach (string page in DefaultLayouts.Pages)
        {
            Assert.Equal(Json(DefaultLayouts.Create(DefaultLayouts.Zen, page)), Json(temporary.Service.GetPageLayout(page)));
        }
    }

    private static IEnumerable<(double, double, double)> Viewports(string style)
    {
        yield return (928, 730, 1);
        yield return (928, 730, 1.5);
        if (style == DefaultLayouts.Compact)
        {
            yield return (560, 640, 1);
            yield return (560, 640, 1.5);
        }
    }

    private static void AssertBounds(Visual child, Visual root, string label)
    {
        Point? origin = child.TranslatePoint(default, root);
        Assert.NotNull(origin);
        Assert.True(origin.Value.X >= -0.5 && origin.Value.Y >= -0.5
            && origin.Value.X + child.Bounds.Width <= root.Bounds.Width + 0.5
            && origin.Value.Y + child.Bounds.Height <= root.Bounds.Height + 0.5,
            $"{label}: {child.GetType().Name} {origin} / {child.Bounds} 超出 {root.Bounds}");
    }

    private static Control CreatePage(string pageId, LayoutConfigService layouts)
    {
        StatsData data = GoldenFixture.LoadStats();
        DateTime day = data.History.Values.Max(record => record.Date);
        TimeScopeRange scope = TimeScopeRange.Create(pageId == PageIds.Daily ? TimeScope.Today : TimeScope.ThisWeek, day);
        RimeLogStats rime = RimeLog.Load(Path.Combine(GoldenFixture.RepoRoot(), "tests", "Fixtures", "rime-log-sample.csv"), completeOnly: true);
        return pageId switch
        {
            PageIds.Overview => new OverviewPage(data, "总览", "精选预设", scope: scope, layouts: layouts),
            PageIds.Apps => new AppsPage(data, "应用统计", "精选预设", scope, layouts),
            PageIds.Trends => new TrendPage(data, "趋势", "精选预设", scope, layouts),
            PageIds.Hourly => new HoursPage(data, "时段分布", "精选预设", scope, layouts),
            PageIds.Keys => new KeysPage(data, "按键排行", "精选预设", scope, layouts),
            PageIds.Insights => new InsightsPage(data, "使用洞察", "精选预设", scope, layouts),
            PageIds.Chars => new TextPage("字符内容", "精选预设", rime, scope, layouts, data),
            PageIds.Daily => new DayPage(data, "日报", "精选预设", scope, layouts: layouts),
            PageIds.Heatmap => new HeatPage(data, "点击热区", "精选预设", scope, layouts),
            _ => throw new ArgumentOutOfRangeException(nameof(pageId))
        };
    }

    private static string Json(PageLayoutConfig layout) =>
        JsonSerializer.Serialize(layout, LayoutJsonContext.Default.PageLayoutConfig);

    private sealed class TemporaryLayouts : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "kms-presets-" + Guid.NewGuid().ToString("N"));
        public LayoutConfigService Service { get; }

        public TemporaryLayouts() => Service = new(Root);

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}
