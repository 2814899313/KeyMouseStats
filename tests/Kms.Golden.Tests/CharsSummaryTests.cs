using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kms.App.Layout;
using Kms.App.Pages;
using Kms.App.Widgets;
using Kms.Core.Apps;
using Kms.Core.Model;
using Kms.Core.Text;
using Kms.Core.Time;
using Kms.Render.Theming;
using PrimitiveText = Kms.Render.Primitives.TextBlock;

namespace Kms.Golden.Tests;

[Collection("page-golden")]
public sealed class CharsSummaryTests
{
    private static readonly DateTime Day = new(2026, 11, 24);
    private static readonly string[] Labels =
    [
        "总上屏次数", "纯中文上屏字数", "编码样本数", "平均编码键长", "活跃录入天数", "候选翻页率"
    ];

    [Fact]
    public void Summary_UsesComplementaryMetricsWithinDateAndApplicationScope()
    {
        PrepareTheme();
        WidgetContext context = new()
        {
            Data = new StatsData(),
            Scope = TimeScopeRange.Create(TimeScope.ThisWeek, Day),
            AppFilter = AppFilterScope.ByApp("code.exe"),
            VariantId = "strip",
            Rime = RimeLog.ParseCsv("""
                2026-11-20 09:00:00,2,区外,code.exe,rime_ice,12,1
                2026-11-23 09:00:00,3,你好，,code.exe,rime_ice,8,0
                2026-11-23 09:00:05,3,世界你,code.exe,rime_ice,6,0
                2026-11-23 09:00:10,3,abc,code.exe,rime_ice,3,0
                2026-11-23 09:00:15,1,。,code.exe,rime_ice,1,0
                2026-11-24 09:00:00,1,好,code.exe,rime_ice,3,2
                2026-11-24 09:00:05,2,再见,code.exe,rime_ice,9,
                2026-11-24 09:00:10,2,中文,editor.exe,rime_ice,10,1
                """)
        };
        WidgetView summary = CharsWidgets.CreateSummary(context);
        Window window = Show(summary.Content, 880, 80);
        try
        {
            MicroKpiCard[] cells = summary.Content.GetVisualDescendants().OfType<MicroKpiCard>().ToArray();
            Assert.Equal(Labels, cells.Select(Label));
            Assert.Equal(new[] { "6", "8", "4", "3.25 键／字", "2", "20%" }, cells.Select(Value));

            WidgetView[] kpis =
            [
                CharsWidgets.CreateKpiTotal(context), CharsWidgets.CreateKpiAverageLength(context),
                CharsWidgets.CreateKpiDistinct(context), CharsWidgets.CreateKpiFirstRate(context)
            ];
            foreach (WidgetView kpi in kpis)
            {
                MicroKpiCard card = Assert.IsType<MicroKpiCard>(kpi.Content);
                Assert.DoesNotContain(Label(card), Labels);
            }

            // 指标语义互补；不同口径的数字偶然相同不代表重复指标。
            Assert.Equal(new[] { "13", "2.17 字", "6", "80%" },
                kpis.Select(kpi => Value(Assert.IsType<MicroKpiCard>(kpi.Content))));
        }
        finally
        {
            window.Content = null;
            window.Close();
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026-11-20 09:00:00,2,区外,code.exe,rime_ice,12,0")]
    [InlineData("2026-11-24 09:00:00,3,abc,code.exe,rime_ice,3,")]
    public void Summary_MissingEfficiencySamplesRemainUnknown(string csv)
    {
        PrepareTheme();
        WidgetView summary = CharsWidgets.CreateSummary(Context(RimeLog.ParseCsv(csv)));
        Window window = Show(summary.Content, 880, 60);
        try
        {
            MicroKpiCard[] cells = summary.Content.GetVisualDescendants().OfType<MicroKpiCard>().ToArray();
            Assert.Equal(Labels, cells.Select(Label));
            Assert.Equal("0", Value(cells[1]));
            Assert.Equal("0", Value(cells[2]));
            Assert.Equal("--", Value(cells[3]));
            Assert.Equal("--", Value(cells[5]));
        }
        finally
        {
            window.Content = null;
            window.Close();
        }
    }

    [Theory]
    [InlineData(0, 96, 720, 632, 1)]
    [InlineData(0, 144, 928, 730, 1)]
    [InlineData(0, 192, 720, 632, 2)]
    [InlineData(4, 96, 928, 730, 2)]
    [InlineData(4, 144, 720, 632, 1)]
    [InlineData(4, 192, 928, 730, 2)]
    public async Task MixedLayout_UsesMicroKpiTypographyWithoutOverflow(
        int theme, double dpi, int width, int height, int summaryRows)
    {
        PrepareTheme(theme);
        string root = Path.Combine(Path.GetTempPath(), "kms-chars-summary-" + Guid.NewGuid().ToString("N"));
        try
        {
            TextPage page = await MixedPage(root, summaryRows);
            Window window = Show(page, width, height, dpi);
            try
            {
                MicroKpiCard[] cards = page.GetVisualDescendants().OfType<MicroKpiCard>().ToArray();
                Assert.Equal(10, cards.Length);
                Assert.DoesNotContain(page.GetVisualDescendants(), visual => visual is ScrollViewer);
                foreach (MicroKpiCard card in cards)
                {
                    TextBlock label = card.GetVisualDescendants().OfType<TextBlock>().First();
                    Assert.Equal(PageKit.T.Muted, Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color);
                    Assert.Equal(FontWeight.Medium, label.FontWeight);
                    Assert.Equal(card.Bounds.Height >= 150 ? 11 : 9.8, label.FontSize);
                    HeroValue hero = Assert.Single(card.GetVisualDescendants().OfType<HeroValue>());
                    TextBlock text = Assert.Single(hero.GetVisualDescendants().OfType<TextBlock>());
                    Assert.Contains(text.FontFeatures!, feature => feature.Tag == "tnum");
                    Assert.All(text.Inlines!.OfType<Run>().Where(run => run.FontWeight == FontWeight.Bold), run =>
                    {
                        Assert.Equal(PageKit.T.Text, Assert.IsAssignableFrom<ISolidColorBrush>(run.Foreground).Color);
                        Assert.Equal(PrimitiveText.NumericFamily, run.FontFamily!.Name);
                    });
                    if (hero.Value.Contains('／'))
                    {
                        Run unit = text.Inlines!.OfType<Run>().Last();
                        Assert.Equal(" 键／字", unit.Text);
                        Assert.Equal(FontWeight.Medium, unit.FontWeight);
                    }

                    foreach (Layoutable child in card.GetVisualDescendants().OfType<Layoutable>()
                                 .Where(static child => child.IsVisible))
                    {
                        Point origin = child.TranslatePoint(default, card)!.Value;
                        Assert.True(origin.X >= -0.5 && origin.Y >= -0.5, child.GetType().Name);
                        Assert.True(origin.X + child.Bounds.Width <= card.Bounds.Width + 0.5, child.GetType().Name);
                        Assert.True(origin.Y + child.Bounds.Height <= card.Bounds.Height + 0.5, child.GetType().Name);
                    }
                }

                foreach (Layoutable visual in page.GetVisualDescendants().OfType<Layoutable>()
                             .Where(static visual => visual.IsVisible))
                {
                    Point origin = visual.TranslatePoint(default, page)!.Value;
                    Assert.True(origin.X >= -0.5 && origin.Y >= -0.5, visual.GetType().Name);
                    Assert.True(origin.X + visual.Bounds.Width <= page.Bounds.Width + 0.5, visual.GetType().Name);
                    Assert.True(origin.Y + visual.Bounds.Height <= page.Bounds.Height + 0.5, visual.GetType().Name);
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
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(96, 1)]
    [InlineData(144, 2)]
    public async Task MixedLayout_MatchesBaseline(double dpi, int summaryRows)
    {
        PrepareTheme();
        string root = Path.Combine(Path.GetTempPath(), "kms-chars-summary-" + Guid.NewGuid().ToString("N"));
        try
        {
            TextPage page = await MixedPage(root, summaryRows);
            GoldenHarness.AssertMatches($"chars-summary-mixed-{(int)dpi}", page, 928, 730, dpi, hostInWindow: true);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static async Task<TextPage> MixedPage(string root, int summaryRows)
    {
        LayoutConfigService layouts = new(root);
        List<WidgetPlacement> placements =
        [
            new() { ModuleId = "chars.input_summary", VariantId = "strip", ColSpan = 12, RowSpan = summaryRows }
        ];
        WidgetDescriptor[] kpis = WidgetRegistry.ForPage(PageId.Chars)
            .Where(descriptor => descriptor.ModuleId.StartsWith("chars.kpi.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(4, kpis.Length);
        placements.AddRange(kpis.Select((descriptor, index) => new WidgetPlacement
        {
            ModuleId = descriptor.ModuleId, VariantId = descriptor.DefaultVariantId,
            Col = index * 3, Row = summaryRows, ColSpan = 3, RowSpan = 1
        }));
        await layouts.SavePageLayoutAsync("chars", placements, TestContext.Current.CancellationToken);
        RimeLogStats stats = RimeLog.Load(
            Path.Combine(GoldenFixture.RepoRoot(), "tests", "Fixtures", "rime-log-sample.csv"), completeOnly: true);
        return new TextPage("字符内容", "输入过程与编码效率 · 产出与候选质量", stats,
            new TimeScopeRange(TimeScope.ThisMonth, stats.FirstDay!.Value, stats.LastDay!.Value), layouts, new StatsData());
    }

    private static WidgetContext Context(RimeLogStats stats) => new()
    {
        Data = new StatsData(), Scope = TimeScopeRange.Create(TimeScope.ThisWeek, Day), VariantId = "strip", Rime = stats
    };

    private static string Label(MicroKpiCard card) =>
        ((Grid)card.Content!).Children.OfType<TextBlock>().First().Text!;

    private static string Value(MicroKpiCard card) =>
        ((Grid)card.Content!).Children.OfType<HeroValue>().Single().Value;

    private static Window Show(Control content, int width, int height, double dpi = 96)
    {
        Window window = new()
        {
            Width = width, Height = height, CanResize = false,
            WindowDecorations = WindowDecorations.None, Content = content
        };
        window.SetRenderScaling(dpi / 96.0);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void PrepareTheme(int theme = 0)
    {
        GoldenHarness.EnsureAvalonia();
        if (Application.Current is { } application)
        {
            ThemeManager.Apply(application, theme);
        }
    }
}
