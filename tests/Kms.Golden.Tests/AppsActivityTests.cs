using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.VisualTree;
using Kms.App.Apps;
using Kms.App.Pages;
using Kms.App.Widgets;
using Kms.Core.Apps;
using Kms.Core.Model;
using Kms.Core.Time;
using Kms.Render.Theming;

namespace Kms.Golden.Tests;

[Collection("page-golden")]
public sealed class AppsActivityTests
{
    private static readonly DateTime Date = new(2026, 11, 30);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Snapshot_AccumulatesWindowAndDaySecondsWithoutOverwriting(bool byWindow)
    {
        StatsData data = new();
        Add(data, Date, "editor.exe", "first", 60.25, 60, 5);
        Add(data, Date, "editor.exe", "second", 30.5, 30, 10);
        Add(data, Date.AddDays(1), "editor.exe", "first", 90.25, 90, 15);
        Add(data, Date.AddDays(2), "editor.exe", "first", 0, 10, 0);
        Add(data, Date.AddDays(3), "editor.exe", "first", 1000, 1000, 0);

        AppSnapshot snapshot = AppSnapshot.Build(data, Date, Date.AddDays(2), byWindow);
        Assert.Equal(3, snapshot.Days);
        Assert.Equal(181, snapshot.AttributedSeconds, 8);
        Assert.Equal(181, snapshot.ObservedSeconds, 8);
        Assert.Equal(190, snapshot.TotalKeys);
        Assert.Equal(30, snapshot.TotalClicks);
        Assert.Equal(byWindow ? 2 : 1, snapshot.Apps.Count);
        AppRow first = snapshot.Apps[0];
        Assert.Equal(byWindow ? 150.5 : 181, first.Seconds, 8);
        Assert.Equal(first.Interactions / (first.Seconds / 60.0), first.Apm!.Value, 8);
        Assert.Equal(first.Keys / (first.Seconds / 60.0), first.KeyApm!.Value, 8);
        Assert.Equal(90.75, AppSnapshot.Build(data, Date, Date).AttributedSeconds, 8);
        Assert.Equal(181, AppSnapshot.Build(data, Date, Date.AddDays(2), byWindow).AttributedSeconds, 8);
        Assert.Equal(90.25, data.GetOrCreate(Date.AddDays(1)).Apps.Values.Single().ActiveSeconds, 8);
    }

    [Fact]
    public void DayMerge_PreservesApplicationAndObservationSeconds()
    {
        StatsData left = new();
        StatsData right = new();
        Add(left, Date, "editor.exe", "first", 10.25, 10, 1);
        Add(right, Date, "editor.exe", "first", 20.5, 20, 2);
        Add(right, Date, "editor.exe", "second", 5.25, 5, 3);
        left.GetOrCreate(Date).AddFrom(right.GetOrCreate(Date));

        AppSnapshot snapshot = AppSnapshot.Build(left, Date, Date);
        Assert.Equal(36, snapshot.AttributedSeconds, 8);
        Assert.Equal(36, snapshot.ObservedSeconds, 8);
        Assert.Equal(35, snapshot.TotalKeys);
        Assert.Equal(6, snapshot.TotalClicks);
    }

    [Fact]
    public void DurationRanking_UsesKeysPlusClicksWhenDurationIsMissing()
    {
        StatsData data = new();
        Add(data, Date, "a-empty.exe", "", 0, 0, 0);
        Add(data, Date, "b-keys.exe", "", 0, 100, 0);
        Add(data, Date, "z-clicks.exe", "", 0, 1, 200);
        AppSnapshot snapshot = AppSnapshot.Build(data, Date, Date);

        Assert.Equal("z-clicks.exe", snapshot.Apps[0].Name);
        Assert.Equal("z-clicks.exe", snapshot.Ranking().Rows[0].App.Name);
        Assert.Equal(1, snapshot.Ranking().Rows[0].RankFraction, 8);
        Assert.Equal(100 / 201.0, snapshot.Ranking().Rows[1].RankFraction, 8);
        Assert.Equal("b-keys.exe", snapshot.Ranking(1).Rows[0].App.Name);
        Assert.Equal("z-clicks.exe", snapshot.Ranking(2).Rows[0].App.Name);
        Assert.All(snapshot.Apps, app => Assert.Null(app.Apm));
    }

    [Fact]
    public void DurationRanking_KeepsMeasuredDurationAheadOfHistoricalInteractions()
    {
        StatsData data = new();
        Add(data, Date, "editor.exe", "", 30, 10, 5);
        Add(data, Date, "history.exe", "", 0, 1_000_000, 1_000_000);
        AppSnapshot snapshot = AppSnapshot.Build(data, Date, Date);
        Assert.Equal("editor.exe", snapshot.Ranking().Rows[0].App.Name);
        Assert.Equal(30, snapshot.Apps[0].Apm!.Value, 8);
        Assert.Null(snapshot.Apps[1].Apm);
    }

    [Fact]
    public void CategoryFallback_UsesTotalInteractionsAcrossDaysAndIgnoresWheel()
    {
        StatsData data = HistoricalData();
        AppCategoryService categories = new(null, data, loadFromDisk: false);
        CategorySnapshot snapshot = CategorySnapshot.Build(data, Date, Date.AddDays(1), categories);

        Assert.True(snapshot.UsesInteractions);
        Assert.Equal(0, snapshot.AttributedSeconds);
        Assert.Equal(200, snapshot.TotalInteractions);
        Assert.Equal(200, snapshot.CompositionTotal);
        Assert.Equal(AppCategoryBuiltins.Coding, snapshot.Categories[0].Key);
        Assert.Equal(0.5, Share(AppCategoryBuiltins.Coding), 8);
        Assert.Equal(0.3, Share(AppCategoryBuiltins.Office), 8);
        Assert.Equal(0.15, Share(AppCategoryBuiltins.Ai), 8);
        Assert.Equal(0.05, Share(AppCategoryBuiltins.Uncategorized), 8);
        Assert.Equal(1, snapshot.Categories.Sum(snapshot.CompositionValue) / snapshot.CompositionTotal, 8);

        double Share(string category) => snapshot.CompositionValue(snapshot.Categories.Single(row => row.Key == category))
            / snapshot.CompositionTotal;
    }

    [Fact]
    public void CategoryFallback_UsesDurationAsSoonAsSelectedRangeHasMeasuredTime()
    {
        StatsData data = HistoricalData();
        Add(data, Date.AddDays(2), "editor.exe", "live", 120, 1, 0);
        AppCategoryService categories = new(null, data, loadFromDisk: false);
        CategorySnapshot history = CategorySnapshot.Build(data, Date, Date.AddDays(1), categories);
        CategorySnapshot mixed = CategorySnapshot.Build(data, Date, Date.AddDays(2), categories);

        Assert.True(history.UsesInteractions);
        Assert.False(mixed.UsesInteractions);
        Assert.Equal(120, mixed.CompositionTotal);
        Assert.Equal(120, mixed.CompositionValue(mixed.Categories[0]));
        Assert.Equal(0, mixed.CompositionValue(mixed.Categories.Single(row => row.Key == AppCategoryBuiltins.Office)));
    }

    [Fact]
    public void CategoryFallback_EmptyOrWheelOnlyDataHasNoInventedOtherSlice()
    {
        StatsData data = new();
        AppUsage wheel = Add(data, Date, "wheel.exe", "", 0, 0, 0);
        wheel.Wheel = 1000;
        CategorySnapshot snapshot = CategorySnapshot.Build(data, Date, Date, null);
        Assert.False(snapshot.UsesInteractions);
        Assert.Equal(0, snapshot.CompositionTotal);

        GoldenHarness.EnsureAvalonia();
        AppsCategoryView view = new(new AppsWidgetModel(data, Scope()), "donut", new WidgetSpan(4, 3));
        GoldenHarness.RenderHosted(view, 340, 180);
        Assert.Empty(view.GetVisualDescendants().OfType<PageKit.Ring>());
    }

    [Theory]
    [InlineData("donut")]
    [InlineData("bars")]
    [InlineData("treemap")]
    public void CategoryViews_RenderHistoricalInteractionShares(string variant)
    {
        GoldenHarness.EnsureAvalonia();
        ApplyTheme();
        StatsData data = HistoricalData();
        AppCategoryService categories = new(null, data, loadFromDisk: false);
        AppPageContext context = AppPageContext.Create(AppFilterScope.All, null, categoryService: categories);
        AppsWidgetModel model = new(data, Scope(), context);
        AppsCategoryView view = new(model, variant, new WidgetSpan(4, 3));
        byte[] png = GoldenHarness.RenderHosted(view, 380, 220, 144);
        string artifact = Path.Combine(GoldenHarness.BaselineDirectory, "..", "..", "artifacts", $"apps-history-{variant}-144.png");
        File.WriteAllBytes(artifact, png);
        if (variant == "donut")
        {
            PageKit.Ring ring = Assert.Single(view.GetVisualDescendants().OfType<PageKit.Ring>());
            Assert.Contains("按交互占比", Assert.IsType<string>(ToolTip.GetTip(ring)), StringComparison.Ordinal);
            string[] labels = view.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text ?? "").ToArray();
            Assert.Contains(labels, text => text.Contains("编程 50%", StringComparison.Ordinal));
            Assert.Contains(labels, text => text.Contains("其他 5%", StringComparison.Ordinal));
            Assert.DoesNotContain(labels, text => text.Contains("其他 100%", StringComparison.Ordinal));
        }
        else if (variant == "bars")
        {
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "按交互占比");
        }
    }

    [Fact]
    public void Summary_FirstFourValuesUseThemeTextAndTabularFigures()
    {
        GoldenHarness.EnsureAvalonia();
        ApplyTheme();
        WidgetView widget = AppsWidgets.CreateSummary(new WidgetContext
        {
            Data = HistoricalData(), Scope = Scope(), VariantId = "default"
        });
        GoldenHarness.RenderHosted(widget.Content!, 900, 76);
        HeroValue[] values = widget.Content!.GetVisualDescendants().OfType<HeroValue>().Take(4).ToArray();
        Assert.Equal(4, values.Length);
        foreach (HeroValue value in values)
        {
            TextBlock text = Assert.Single(value.GetVisualDescendants().OfType<TextBlock>());
            Assert.Equal(FontFeatureCollection.Parse("tnum").ToArray(), text.FontFeatures!.ToArray());
            Run numeric = text.Inlines!.OfType<Run>().First();
            Assert.Equal(PageKit.T.Text, Assert.IsType<SolidColorBrush>(numeric.Foreground).Color);
        }
    }

    [Theory]
    [InlineData(220, 96)]
    [InlineData(150, 144)]
    public void KeyComposition_ShowsAtMostSixRowsAndLeavesLegendSpace(int height, double dpi)
    {
        GoldenHarness.EnsureAvalonia();
        ApplyTheme();
        StatsData data = new();
        for (int index = 0; index < 12; index++)
        {
            Add(data, Date, $"app{index:00}.exe", "", 12 - index, 10, 1);
        }

        AppsKeyCompositionView view = new(new AppsWidgetModel(data, Scope()));
        GoldenHarness.RenderHosted(view, 320, height, dpi);
        TextBlock[] texts = view.GetVisualDescendants().OfType<TextBlock>().ToArray();
        TextBlock[] apps = texts.Where(text => text.Text?.EndsWith(".exe", StringComparison.Ordinal) == true).ToArray();
        Assert.InRange(apps.Length, 1, 6);
        if (height >= 220)
        {
            Assert.Equal(6, apps.Length);
        }

        TextBlock legend = texts.Single(text => text.Text == "移动");
        Point origin = legend.TranslatePoint(default, view)!.Value;
        double rowsBottom = apps.Max(text => text.TranslatePoint(default, view)!.Value.Y + text.Bounds.Height);
        Assert.True(origin.Y - rowsBottom >= 8, $"图例间距不足：{origin.Y - rowsBottom:0.##}");
        Assert.True(origin.Y + legend.Bounds.Height <= height);
    }

    private static StatsData HistoricalData()
    {
        StatsData data = new();
        data.AppRules.Add(new AppRule("app:" + AppIdentity.NormalizeKey(@"C:\Apps\editor.exe"), 0, AppCategoryBuiltins.Coding));
        data.AppRules.Add(new AppRule("app:" + AppIdentity.NormalizeKey(@"C:\Apps\office.exe"), 5, AppCategoryBuiltins.Office));
        data.AppRules.Add(new AppRule("app:" + AppIdentity.NormalizeKey(@"C:\Apps\assistant.exe"), 10, AppCategoryBuiltins.Ai));
        Add(data, Date, "editor.exe", "code", 0, 60, 10);
        Add(data, Date.AddDays(1), "editor.exe", "code", 0, 20, 10);
        Add(data, Date, "office.exe", "sheet", 0, 10, 50);
        Add(data, Date.AddDays(1), "assistant.exe", "chat", 0, 5, 25);
        Add(data, Date, "unknown.exe", "other", 0, 3, 7).Wheel = 10_000;
        return data;
    }

    private static AppUsage Add(StatsData data, DateTime date, string name, string title, double seconds, long keys, long clicks)
    {
        DayRecord day = data.GetOrCreate(date);
        AppUsage app = new()
        {
            ProcessPath = @"C:\Apps\" + name, Title = title,
            ActiveSeconds = seconds, Keys = keys, Clicks = clicks
        };
        day.Apps[app.Id] = app;
        day.AppObservedSeconds += seconds;
        return app;
    }

    private static TimeScopeRange Scope() => new(TimeScope.ThisWeek, Date, Date.AddDays(1));

    private static void ApplyTheme()
    {
        if (Application.Current is { } application)
        {
            ThemeManager.Apply(application, 0);
        }
    }
}
