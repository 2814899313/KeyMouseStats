using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kms.App.Layout;
using Kms.App.Pages;
using Kms.App.Widgets;
using Kms.Core.Model;
using Kms.Core.Time;
using Kms.Render.Theming;
using Kms.Render.Tokens;
using SkiaSharp;

namespace Kms.Golden.Tests;

[Collection("page-golden")]
public sealed class WidgetStyleTests
{
    public static IEnumerable<object[]> Styles() =>
        from surface in Enum.GetValues<CardSurface>()
        from finish in Enum.GetValues<ChartFinish>()
        from header in Enum.GetValues<CardHeaderMode>()
        select new object[] { surface, finish, header };

    [Theory]
    [MemberData(nameof(Styles))]
    public void SourceGeneratedJson_RoundTripsEveryDimension(CardSurface surface, ChartFinish finish, CardHeaderMode header)
    {
        WidgetStyleOverride style = new() { Surface = surface, AccentHex = "#A78BFA", ChartFinish = finish, HeaderMode = header };
        WidgetPlacement placement = BentoPageBuilder.Place("overview.kpi.keys", "minimal", 0, 0, 3, 1);
        placement.Style = style;
        LayoutDocument document = new() { Pages = [BentoPageBuilder.Layout(PageIds.Overview, placement)] };
        string json = JsonSerializer.Serialize(document, LayoutJsonContext.Default.LayoutDocument);
        LayoutDocument restored = Assert.IsType<LayoutDocument>(JsonSerializer.Deserialize(json, LayoutJsonContext.Default.LayoutDocument));
        Assert.Equal(style, restored.Pages[0].Placements[0].Style);
        Assert.Contains($"\"surface\": \"{surface}\"", json, StringComparison.Ordinal);
        Assert.Equal(style, JsonSerializer.Deserialize(JsonSerializer.Serialize(style, LayoutJsonContext.Default.WidgetStyleOverride),
            LayoutJsonContext.Default.WidgetStyleOverride));
        BentoItemLayout item = placement;
        Assert.Equal(style, JsonSerializer.Deserialize(JsonSerializer.Serialize(item, LayoutJsonContext.Default.BentoItemLayout),
            LayoutJsonContext.Default.BentoItemLayout)?.Style);
    }

    [Fact]
    public void LegacyJson_WithoutStylePreservesLayoutAndOmitsNullOnSave()
    {
        const string json = """{"moduleId":"overview.kpi.keys","variantId":"minimal","col":0,"row":0,"colSpan":3,"rowSpan":1}""";
        WidgetPlacement placement = Assert.IsType<WidgetPlacement>(JsonSerializer.Deserialize(json, LayoutJsonContext.Default.WidgetPlacement));
        Assert.Null(placement.Style);
        Assert.DoesNotContain("\"style\"", JsonSerializer.Serialize(placement, LayoutJsonContext.Default.WidgetPlacement), StringComparison.Ordinal);
        Assert.True(LayoutValidation.TryNormalize(BentoPageBuilder.Layout(PageIds.Overview, placement), out var normalized, out _));
        Assert.Null(normalized.Placements[0].Style);
    }

    [Theory]
    [InlineData("#abc", "#AABBCC")]
    [InlineData(" #00ffaa ", "#00FFAA")]
    [InlineData("#000000", "#000000")]
    public void AccentHex_NormalizesOpaqueColors(string input, string expected)
    {
        Assert.True(new WidgetStyleOverride { AccentHex = input }.TryNormalize(out var normalized));
        Assert.Equal(expected, normalized?.AccentHex);
    }

    [Theory]
    [InlineData("")]
    [InlineData("red")]
    [InlineData("#12345")]
    [InlineData("#80112233")]
    [InlineData("#GG0011")]
    public async Task InvalidStyle_DoesNotOverwriteSavedLayout(string hex)
    {
        using LayoutFixture fixture = new();
        await fixture.Layouts.SavePageLayoutsAsync([LayoutPresets.CreateOverview()], TestContext.Current.CancellationToken);
        string before = File.ReadAllText(fixture.Layouts.LayoutPath);
        PageLayoutConfig candidate = LayoutPresets.CreateOverview();
        candidate.Placements[0].Style = new WidgetStyleOverride { AccentHex = hex };
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Layouts.SavePageLayoutsAsync([candidate], TestContext.Current.CancellationToken));
        Assert.Equal(before, File.ReadAllText(fixture.Layouts.LayoutPath));
        Assert.False(new WidgetStyleOverride { Surface = (CardSurface)500 }.TryNormalize(out _));
        Assert.True(new WidgetStyleOverride().TryNormalize(out var empty));
        Assert.Null(empty);
    }

    [Theory]
    [InlineData(CardSurface.ElevatedGlow)]
    [InlineData(CardSurface.TintedGlass)]
    [InlineData(CardSurface.FlatMinimal)]
    [InlineData(CardSurface.TerminalGrid)]
    public void Resolve_MergesLocalPaletteMaterialAndFinishWithoutMutatingGlobal(CardSurface surface)
    {
        ThemeTokens global = ThemeCatalog.Get(0);
        CardMaterialTokens before = global.Material;
        ResolvedCardTheme card = ResolvedCardTheme.Resolve(global, new WidgetStyleOverride
        {
            Surface = surface, AccentHex = "#F472B6", ChartFinish = ChartFinish.Segmented, HeaderMode = CardHeaderMode.HoverOnly
        });
        Assert.Equal(Color.Parse("#F472B6"), card.Accent);
        Assert.True(card.HasLocalAccent);
        Assert.Equal(global.Text, card.Tokens.Text);
        Assert.Equal(global.Background, card.Tokens.Background);
        Assert.Equal(ChartFinish.Segmented, card.Tokens.ChartFinish);
        Assert.Equal(CardHeaderMode.HoverOnly, card.HeaderMode);
        Assert.Equal(before, global.Material);
        Assert.Equal(ThemeCatalog.Get(0), global);
        Assert.NotEqual(before, card.Material);
        Assert.NotEqual(global.HeatStops, card.Tokens.HeatStops);
        ThemeTokens inherited = global with { Surface = CardSurface.TerminalGrid, ChartFinish = ChartFinish.Solid };
        ResolvedCardTheme fallback = ResolvedCardTheme.Resolve(inherited, new WidgetStyleOverride());
        Assert.Equal(CardSurface.TerminalGrid, fallback.Surface);
        Assert.Equal(ChartFinish.Solid, fallback.ChartFinish);
        Assert.Equal(global.Accent, fallback.Accent);
    }

    [Fact]
    public void CardScopes_RestoreNestedThemesIncludingExceptionPaths()
    {
        GoldenHarness.EnsureAvalonia();
        ThemeTokens global = ThemeManager.Current;
        ResolvedCardTheme pink = ResolvedCardTheme.Resolve(global, new WidgetStyleOverride { AccentHex = "#F472B6" });
        ResolvedCardTheme blue = ResolvedCardTheme.Resolve(global, new WidgetStyleOverride { AccentHex = "#60A5FA" });
        using (CardThemeScope.Enter(pink))
        {
            Assert.Equal(pink.Accent, PageKit.T.Accent);
            Assert.Throws<InvalidOperationException>((Action)(() =>
            {
                using var nested = CardThemeScope.Enter(blue);
                Assert.Equal(blue.Accent, PageKit.T.Accent);
                throw new InvalidOperationException();
            }));
            Assert.Equal(pink.Accent, PageKit.T.Accent);
        }
        Assert.Null(CardThemeScope.Current);
        Assert.Same(global, ThemeManager.Current);
        Assert.Equal(global.Accent, PageKit.T.Accent);
    }

    [Fact]
    public void CategoryPalette_UsesLocalAccentAndLeavesStoredCategoryColorUnchanged()
    {
        GoldenHarness.EnsureAvalonia();
        const string category = "#34D399";
        Color original = Color.Parse(category);
        Assert.Equal(original, AppsWidgets.CategoryColor(category));
        ResolvedCardTheme theme = ResolvedCardTheme.Resolve(ThemeManager.Current,
            new WidgetStyleOverride { AccentHex = "#F472B6" });
        using (CardThemeScope.Enter(theme))
        {
            Assert.Equal(ColorMath.Mix(theme.Accent, original, 0.22), AppsWidgets.CategoryColor(category));
            Assert.NotEqual(original, AppsWidgets.CategoryColor(category));
        }
        Assert.Equal(original, AppsWidgets.CategoryColor(category));
        Assert.Null(CardThemeScope.Current);
    }

    [Fact]
    public async Task FormatBrush_MatchesKpiAndSizePreservesGeometryVariantsAndOtherPages()
    {
        GoldenHarness.EnsureAvalonia();
        using LayoutFixture fixture = new();
        PageLayoutConfig custom = BentoPageBuilder.Layout(PageIds.Overview,
            BentoPageBuilder.Place("overview.kpi.keys", "sparkline", 0, 0, 3, 1),
            BentoPageBuilder.Place("overview.kpi.clicks", "minimal", 3, 0, 3, 1),
            BentoPageBuilder.Place("chars.kpi.total", "value", 6, 0, 3, 1),
            BentoPageBuilder.Place("overview.kpi.apm", "minimal", 0, 1, 4, 2),
            BentoPageBuilder.Place("overview.distribution_ring", "bars", 4, 1, 6, 2));
        await fixture.Layouts.SavePageLayoutsAsync([custom], TestContext.Current.CancellationToken);
        BentoPageEditor editor = fixture.Editor();
        Assert.False(editor.TrySetStyle("overview.kpi.keys", new WidgetStyleOverride { Surface = CardSurface.TerminalGrid }));
        editor.EnterEditMode();
        Control originalView = editor.Built["overview.kpi.keys"].View.Content;
        Control? synchronizedView = null;
        editor.Rebuilt += () => synchronizedView = editor.Built["overview.kpi.keys"].View.Content;
        WidgetStyleOverride style = new() { Surface = CardSurface.TintedGlass, AccentHex = "#A78BFA", ChartFinish = ChartFinish.Segmented };
        Assert.True(editor.TrySetStyle("overview.kpi.keys", style));
        Assert.NotSame(originalView, synchronizedView);
        Assert.Same(editor.Built["overview.kpi.keys"].View.Content, synchronizedView);
        Assert.True(editor.CopyStyle("overview.kpi.keys"));
        Assert.True(editor.PasteStyle("overview.kpi.clicks"));
        Assert.Equal(3, editor.ApplyStyleToSimilar("overview.kpi.keys"));
        foreach (WidgetPlacement placement in editor.WorkingPlacements)
        {
            WidgetPlacement original = custom.Placements.Single(p => p.ModuleId == placement.ModuleId);
            Assert.Equal((original.Col, original.Row, original.ColSpan, original.RowSpan, original.VariantId),
                (placement.Col, placement.Row, placement.ColSpan, placement.RowSpan, placement.VariantId));
            Assert.Equal(placement.RowSpan == 1 ? style : null, placement.Style);
        }
        Assert.All(editor.CommittedPlacements, p => Assert.Null(p.Style));
        editor.CancelEdit();
        Assert.All(editor.WorkingPlacements, p => Assert.Null(p.Style));
        editor.EnterEditMode();
        Assert.True(editor.PasteStyle("overview.kpi.keys"));
        Assert.True(editor.TrySetVariant("overview.kpi.keys", "minimal"));
        Assert.Equal(style, editor.WorkingPlacements[0].Style);
        Assert.Equal(Color.Parse("#A78BFA"), editor.Built["overview.kpi.keys"].Frame.CardTheme?.Accent);
        Assert.Equal(3, editor.ApplyStyleToSimilar("overview.kpi.keys"));
        await editor.SaveAsync();
        LayoutConfigService reloaded = new(fixture.Root);
        Assert.Equal(style, reloaded.GetPageLayout(PageIds.Overview).Placements[0].Style);
        Assert.All(reloaded.GetPageLayout(PageIds.Apps).Placements, p => Assert.Null(p.Style));

        BentoPageEditor nextPage = fixture.Editor(PageIds.Apps);
        nextPage.EnterEditMode();
        Assert.True(nextPage.PasteStyle("apps.ranking_list"));
        Assert.Equal(style, nextPage.WorkingPlacements.Single(p => p.ModuleId == "apps.ranking_list").Style);
        Assert.True(nextPage.TrySetStyle("apps.ranking_list", null));
        Assert.True(nextPage.CopyStyle("apps.ranking_list"));
        Assert.False(editor.IsEditMode);
        editor.EnterEditMode();
        Assert.True(editor.PasteStyle("overview.kpi.keys"));
        Assert.Null(editor.WorkingPlacements[0].Style);
    }

    [Theory]
    [InlineData(928, 730, 1)]
    [InlineData(928, 730, 1.5)]
    [InlineData(560, 640, 1)]
    [InlineData(560, 640, 2)]
    public void HoverOnly_ReclaimsSpaceThenReservesHeaderRowWithoutOverlapOrScroll(int width, int height, double scale)
    {
        GoldenHarness.EnsureAvalonia();
        using LayoutFixture fixture = new();
        PageLayoutConfig layout = BentoPageBuilder.Layout(PageIds.Overview,
            BentoPageBuilder.Place("overview.distribution_ring", "bars", 0, 0, 6, 3),
            BentoPageBuilder.Place("keys.top5_bars", "bars", 6, 0, 6, 3));
        layout.Placements[0].Style = new WidgetStyleOverride { HeaderMode = CardHeaderMode.HoverOnly };
        BentoGridPanel grid = new();
        var built = BentoPageBuilder.Build(grid, layout, fixture.Context());
        BentoCardFrame card = built["overview.distribution_ring"].Frame;
        Window window = new() { Width = width, Height = height, WindowDecorations = WindowDecorations.None, Content = grid };
        try
        {
            window.SetRenderScaling(scale);
            window.Show();
            window.MouseMove(new Point(width - 2, height - 2));
            Dispatcher.UIThread.RunJobs();
            Grid header = card.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "card-header");
            ContentControl body = card.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "card-body");
            Assert.False(header.IsVisible);
            double idleHeight = body.Bounds.Height;
            Point point = card.TranslatePoint(new Point(30, 30), window)!.Value;
            window.MouseMove(point);
            Dispatcher.UIThread.RunJobs();
            Assert.True(header.IsVisible);
            Assert.True(body.Bounds.Height < idleHeight);
            Point headerOrigin = header.TranslatePoint(default, card)!.Value;
            Point bodyOrigin = body.TranslatePoint(default, card)!.Value;
            Assert.True(headerOrigin.Y + header.Bounds.Height <= bodyOrigin.Y + 0.5);
            Assert.DoesNotContain(grid.GetVisualDescendants(), v => v is ScrollViewer);
            foreach (Control frame in grid.Children)
            {
                Assert.True(frame.Bounds.Right <= grid.Bounds.Width + 0.5);
                Assert.True(frame.Bounds.Bottom <= grid.Bounds.Height + 0.5);
            }
            Assert.False(LayoutValidation.HasOverlap(layout.Placements));
            window.MouseMove(new Point(width - 2, height - 2));
            Dispatcher.UIThread.RunJobs();
            Assert.False(header.IsVisible);
            Assert.Equal(idleHeight, body.Bounds.Height, 1);
        }
        finally { window.Content = null; window.Close(); }
    }

    [Fact]
    public void Inspector_UpdatesLivePreviewAndFormatBrushWithoutGrowingViewportOrLiveSubscriptions()
    {
        GoldenHarness.EnsureAvalonia();
        using LayoutFixture fixture = new();
        BentoPageEditor editor = fixture.Editor();
        Window window = new() { Width = 928, Height = 730, WindowDecorations = WindowDecorations.None, Content = editor };
        try
        {
            window.Show();
            editor.EnterEditMode();
            Dispatcher.UIThread.RunJobs();
            int liveCount = fixture.Live.Count;
            double gridHeight = editor.PlacementGrid.Bounds.Height;
            Assert.True(editor.TrySelectCard("overview.kpi.keys"));
            Dispatcher.UIThread.RunJobs();
            Click("style-TerminalGrid");
            Click("style-accent-#F472B6");
            Click("style-Segmented");
            Click("style-HoverOnly");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(CardSurface.TerminalGrid, editor.Built["overview.kpi.keys"].Frame.CardTheme?.Surface);
            Assert.Equal(Color.Parse("#F472B6"), editor.Built["overview.kpi.keys"].Frame.CardTheme?.Accent);
            Assert.Equal(liveCount, fixture.Live.Count);
            Control inspector = editor.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "widget-style-inspector");
            Assert.True(inspector.Bounds.Height <= gridHeight + 0.5);
            Assert.Equal(gridHeight, editor.PlacementGrid.Bounds.Height, 1);
            Assert.All(editor.GetVisualDescendants().OfType<ScrollViewer>(), scroll =>
            {
                Assert.NotNull(scroll.FindAncestorOfType<TextBox>());
                Assert.Equal(default, scroll.Offset);
                Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 0.5);
                Assert.True(scroll.Extent.Height <= scroll.Viewport.Height + 0.5);
            });
            Assert.True(editor.CopyStyle("overview.kpi.keys"));
            Assert.True(editor.PasteStyle("overview.kpi.clicks"));
            Assert.True(editor.TrySetStyle("overview.kpi.keys", null));
            Assert.Null(editor.WorkingPlacements.Single(p => p.ModuleId == "overview.kpi.keys").Style);
            Assert.Equal(ThemeManager.Current.Accent, editor.Built["overview.kpi.keys"].Frame.CardTheme?.Accent);
            Assert.Equal(liveCount, fixture.Live.Count);
            Dump(window, "widget-style-inspector.png");
            editor.CancelEdit();
            Assert.Null(editor.SelectedModuleId);
            Assert.All(editor.WorkingPlacements, p => Assert.Null(p.Style));

            void Click(string name) => editor.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        finally { window.Content = null; window.Close(); }
    }

    [Fact]
    public void FinishAndSurface_ChangeRenderedInkAndKeepAdjacentCardsIndependent()
    {
        GoldenHarness.EnsureAvalonia();
        using LayoutFixture fixture = new();
        List<byte[]> finishes = [];
        foreach (ChartFinish finish in new[] { ChartFinish.Solid, ChartFinish.GradientGlow, ChartFinish.Segmented })
        {
            WidgetPlacement placement = BentoPageBuilder.Place("hourly.distribution_chart", "area", 0, 0, 12, 3);
            placement.Style = new WidgetStyleOverride { AccentHex = "#F472B6", ChartFinish = finish, Surface = CardSurface.ElevatedGlow };
            BentoGridPanel grid = new();
            var built = BentoPageBuilder.Build(grid, BentoPageBuilder.Layout(PageIds.Hourly, placement), fixture.Context());
            Assert.Equal(Color.Parse("#F472B6"), built[placement.ModuleId].Frame.CardTheme?.Accent);
            finishes.Add(GoldenHarness.RenderHosted(grid, 720, 400));
        }
        Assert.False(finishes[0].SequenceEqual(finishes[1]));
        Assert.False(finishes[1].SequenceEqual(finishes[2]));

        PageLayoutConfig layout = DefaultLayouts.Create(DefaultLayouts.Gallery, PageIds.Overview);
        BentoGridPanel gallery = new();
        var cards = BentoPageBuilder.Build(gallery, layout, fixture.Context());
        Assert.Equal(3, cards.Values.Select(c => c.Frame.CardTheme!.Accent).Distinct().Count());
        byte[] png = GoldenHarness.RenderHosted(gallery, 928, 610);
        using SKBitmap bitmap = SKBitmap.Decode(png);
        Assert.Equal(928, bitmap.Width);
        Assert.Null(CardThemeScope.Current);
        string? dump = Environment.GetEnvironmentVariable("KMS_DUMP_STYLES");
        if (dump is not null)
        {
            Directory.CreateDirectory(dump);
            File.WriteAllBytes(Path.Combine(dump, "widget-style-gallery.png"), png);
        }
    }

    private static void Dump(Window window, string name)
    {
        string? directory = Environment.GetEnvironmentVariable("KMS_DUMP_STYLES");
        if (directory is null) return;
        Directory.CreateDirectory(directory);
        using var frame = window.CaptureRenderedFrame();
        using MemoryStream stream = new();
        frame!.Save(stream, PngBitmapEncoderOptions.Default);
        File.WriteAllBytes(Path.Combine(directory, name), stream.ToArray());
    }

    private sealed class LayoutFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "kms-style-tests-" + Guid.NewGuid().ToString("N"));
        public LayoutConfigService Layouts { get; }
        public WidgetLiveBus Live { get; } = new();
        private readonly StatsData _data = GoldenFixture.LoadStats();
        private readonly Dictionary<string, WidgetPageModel> _models = new(StringComparer.Ordinal);
        private readonly WidgetStyleClipboard _clipboard = new();
        public LayoutFixture() => Layouts = new(Root);
        public WidgetContext Context() => new()
        {
            Data = _data, Scope = TimeScopeRange.Create(TimeScope.ThisWeek, _data.History.Values.Max(d => d.Date)),
            VariantId = "", Models = _models, Live = Live
        };
        public BentoPageEditor Editor(string page = PageIds.Overview) => new(page, Layouts, Context, _clipboard);
        public void Dispose()
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
    }
}
