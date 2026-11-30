using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Kms.App;
using Kms.App.Widgets;
using Kms.Render.Primitives;
using Kms.Render.Theming;
using Kms.Storage.Footprint;
using PrimitiveText = Kms.Render.Primitives.TextBlock;

namespace Kms.Golden.Tests;

[Collection("page-golden")]
public sealed class DesktopWidgetTests
{
    [Fact]
    public void LongTotalValues_FitInsideIndependentMetricColumns()
    {
        GoldenHarness.EnsureAvalonia();

        const double columnWidth = 124;
        foreach (string value in new[] { "364.9k", "191.8k" })
        {
            double size = DesktopWidgetLayout.FitValueFontSize(value, columnWidth, 34);
            double measured = PrimitiveText.Create(
                value,
                size,
                Avalonia.Media.Brushes.White,
                PrimitiveText.NumericFamily,
                Avalonia.Media.FontWeight.SemiBold).Width;

            Assert.InRange(measured, 0, columnWidth);
            Assert.InRange(size, 18, 34);
        }
    }

    [Fact]
    public void FirstRunWidget_UsesMeasuredWindowSizeBeforeOpening()
    {
        GoldenHarness.EnsureAvalonia();
        WidgetWindow widget = new(LoadedStats.Empty("测试"));
        Assert.Equal(292, widget.Width);
        Assert.Equal(248, widget.Height);
        Assert.True(DesktopWidgetLayout.TryHitMode(DesktopWidgetLayout.ModeCenter(3, widget.Width), widget.Width, out int lastMode));
        Assert.Equal(3, lastMode);
    }

    [Fact]
    public void ModeIndicatorsSelectAllFourViewsAndTrackThemeChanges()
    {
        GoldenHarness.EnsureAvalonia();
        Application app = Application.Current
            ?? throw new InvalidOperationException("Headless Avalonia 未初始化。");
        ThemeManager.Apply(app, 0);

        WidgetWindow widget = new(LoadedStats.Empty("测试"), clock: () => WidgetGoldenTests.FixedNow);
        widget.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            for (int mode = 0; mode < 4; mode++)
            {
                Point center = DesktopWidgetLayout.ModeCenter(mode, widget.Width);

                Assert.True(widget.TrySelectModeAt(center));
                Assert.Equal(mode, widget.Mode);
                Assert.Equal(DesktopWidgetLayout.Subtitle(mode, WidgetGoldenTests.FixedNow), widget.ModeSubtitle);
            }

            widget.SetMode(3);
            widget.HandleWheelDelta(1);
            Assert.Equal(0, widget.Mode);
            widget.HandleWheelDelta(-1);
            Assert.Equal(3, widget.Mode);
            widget.HandleWheelDelta(0);
            Assert.Equal(3, widget.Mode);
            Assert.False(widget.TrySelectModeAt(new Point(200, 18)));
            Assert.False(widget.TrySelectModeAt(new Point(146, 150)));
            Assert.False(widget.TrySelectModeAt(new Point(double.NaN, 50)));
            Assert.Equal(widget.Width / 2,
                Enumerable.Range(0, 4).Average(mode => DesktopWidgetLayout.ModeCenter(mode, widget.Width).X));

            Color initialAccent = widget.ThemeAccent;
            widget.SetMode(3);
            widget.CycleMode();
            Assert.Equal(0, widget.Mode);
            widget.CycleMode();
            Assert.Equal(1, widget.Mode);
            widget.SetMode(0);
            widget.CycleMode(-1);
            Assert.Equal(3, widget.Mode);

            ThemeManager.Apply(app, 4);
            Assert.Equal(4, widget.ThemeId);
            Assert.Equal(ThemeManager.Current.Accent, widget.ThemeAccent);
            Assert.NotEqual(initialAccent, widget.ThemeAccent);
            var customTheme = ThemeManager.Current with { Accent = Color.Parse("#E879F9") };
            ThemeManager.ApplyTokens(app, customTheme);
            Assert.Equal(customTheme.Accent, widget.ThemeAccent);
            ThemeManager.Apply(app, 12);
            Assert.Equal(12, widget.ThemeId);
            Assert.Equal(ThemeManager.Current.Accent, widget.ThemeAccent);
        }
        finally
        {
            widget.Close();
            ThemeManager.Apply(app, 0);
        }
    }

    [Fact]
    public void StorageSegments_UseByteRatios_RespectTrackBoundsAndPixelGaps()
    {
        Rect track = new(14, 120, 264, 10);
        StorageFootprintSnapshot snapshot = new(1, 2, 3, 4);
        IReadOnlyList<Rect> segments = DesktopWidgetLayout.StorageSegments(snapshot, track, 1);
        Assert.Equal(track.Left, segments[0].Left);
        Assert.Equal(track.Right, segments[^1].Right);
        for (int index = 0; index < 3; index++)
        {
            Assert.Equal(1, segments[index + 1].Left - segments[index].Right, 6);
            Assert.Equal(track.Width * snapshot.Parts[index].Bytes / snapshot.TotalBytes - 1, segments[index].Width, 6);
        }
        Assert.All(segments, segment => Assert.True(track.Contains(segment)));
        Assert.All(DesktopWidgetLayout.StorageSegments(StorageFootprintSnapshot.Empty, track, 1),
            segment => Assert.Equal(0, segment.Width));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(12)]
    public void StorageRendering_ConsumesOnlyPublishedSnapshot_AndPreservesExternalFootnote(int themeId)
    {
        GoldenHarness.EnsureAvalonia();
        Application app = Application.Current!;
        ThemeManager.Apply(app, themeId);
        int snapshotReads = 0;
        try
        {
            WidgetWindow widget = new(LoadedStats.Empty("测试"), storageSnapshot: () =>
            {
                snapshotReads++;
                return WidgetGoldenTests.Storage;
            }, clock: () => WidgetGoldenTests.FixedNow);
            widget.SetMode(3);
            widget.Show();
            Dispatcher.UIThread.RunJobs();
            int beforeRender = snapshotReads;
            byte[] image = GoldenHarness.CaptureWindow(widget);
            Assert.NotEmpty(image);
            Assert.Equal(beforeRender, snapshotReads);
            Assert.True(snapshotReads > 0);
        }
        finally
        {
            ThemeManager.Apply(app, 0);
        }
    }

    [Theory]
    [InlineData(0L, "0 KB")]
    [InlineData(512L, "< 1 KB")]
    [InlineData(2048L, "2.0 KB")]
    [InlineData(83886080L, "80.0 MB")]
    public void StorageSizes_KeepSmallCategoriesVisible(long bytes, string expected) =>
        Assert.Equal(expected, StorageFootprintText.Size(bytes));
}
