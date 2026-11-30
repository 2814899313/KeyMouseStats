using Avalonia;
using Kms.App;
using Kms.App.Widgets;
using Kms.Render.Theming;
using Kms.Render.Tokens;
using Kms.Storage.Footprint;

namespace Kms.Golden.Tests;

/// <summary>悬浮窗 4 模式 × 3 主题的整窗基线（默认/浅色/末尾深色主题）。</summary>
[Collection("page-golden")]
public sealed class WidgetGoldenTests
{
    internal static readonly DateTime FixedNow = new(2026, 11, 30, 12, 0, 0);
    internal static readonly StorageFootprintSnapshot Storage = new(
        81_200_000, 6_800_000, 4_200_000, 340_000,
        characterExists: true, characterBytes: 179_200,
        todayGrowthBytes: 1_850_000, yesterdayGrowthBytes: 460_000,
        measuredAt: new DateTimeOffset(FixedNow, TimeSpan.FromHours(8)));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 4)]
    [InlineData(0, 12)]
    [InlineData(1, 0)]
    [InlineData(1, 4)]
    [InlineData(1, 12)]
    [InlineData(2, 0)]
    [InlineData(2, 4)]
    [InlineData(2, 12)]
    [InlineData(3, 0)]
    [InlineData(3, 4)]
    [InlineData(3, 12)]
    public void Widget_MatchesBaseline(int mode, int themeId)
    {
        GoldenHarness.EnsureAvalonia();
        Application app = Application.Current
            ?? throw new InvalidOperationException("Headless Avalonia 未初始化。");
        ThemeManager.Apply(app, themeId);

        try
        {
            LoadedStats stats = new(GoldenFixture.LoadStats(), "v4 文本 · golden", "实时采集中");
            var today = stats.Data.GetOrCreate(FixedNow);
            today.Keys = 9420;
            today.Clicks = 3280;
            today.Wheel = 865;
            today.ActiveSeconds = 10520;
            WidgetWindow widget = new(stats, () => 183, () => Storage, () => FixedNow);
            widget.SetMode(mode);
            byte[] actual = GoldenHarness.CaptureWindow(widget);
            GoldenHarness.AssertPng($"widget-m{mode}-t{themeId}", actual);
        }
        finally
        {
            ThemeManager.Apply(app, 0);
        }
    }

    [Theory]
    [InlineData(0, 96)]
    [InlineData(4, 144)]
    [InlineData(12, 192)]
    public void Storage_HighDpiMatchesBaseline(int themeId, int dpi)
    {
        GoldenHarness.EnsureAvalonia();
        Application app = Application.Current!;
        ThemeManager.Apply(app, themeId);
        try
        {
            WidgetWindow widget = new(LoadedStats.Empty("测试"), storageSnapshot: () => Storage, clock: () => FixedNow);
            widget.SetMode(3);
            GoldenHarness.AssertPng($"widget-storage-t{themeId}-{dpi}", GoldenHarness.CaptureWindow(widget, dpi));
        }
        finally
        {
            ThemeManager.Apply(app, 0);
        }
    }
}
