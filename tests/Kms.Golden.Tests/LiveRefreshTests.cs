using Kms.App;
using Kms.App.Pages;
using Kms.App.Views;
using Kms.Core.Input;
using Kms.Core.Model;
using Kms.Core.Time;
using Kms.Input.Counting;

namespace Kms.Golden.Tests;

[Collection("page-golden")]
public sealed class LiveRefreshTests
{
    [Fact]
    public void InputRevision_RefreshesCurrentPageOnce_AndProjectsLatestCount()
    {
        GoldenHarness.EnsureAvalonia();
        StatsRevision.ResetForTest();
        DateTime today = DateTime.Today;
        StatsData data = new();
        LoadedStats loaded = new(data, "test", "实时采集中");
        MainViewModel viewModel = new(
            loaded,
            null,
            new GlobalTimeScopeService(() => today));
        ShellView shell = new(viewModel, GoldenLayouts.Empty);
        CountingInputSink sink = new(
            data,
            new EventRing(64),
            new FakeClock(today.AddHours(12)));

        OverviewPage page = Assert.IsType<OverviewPage>(shell.ActivePage);
        Assert.Equal(0, page.Model.RangeTotals.Keys);
        Assert.False(shell.RefreshLiveForTest());

        sink.KeyEx(0x41, 0x1E, 0, down: true, ticks: 0);

        Assert.True(shell.RefreshLiveForTest());
        Assert.Equal(1, page.LiveRefreshCount);
        Assert.Equal(1, page.Model.RangeTotals.Keys);
        Assert.False(shell.RefreshLiveForTest());
        Assert.Equal(1, page.LiveRefreshCount);

        shell.SelectPage(1);
        TrendPage trend = Assert.IsType<TrendPage>(shell.ActivePage);
        sink.KeyEx(0x42, 0x30, 0, down: true, ticks: 2 * System.Diagnostics.Stopwatch.Frequency);
        Assert.True(shell.RefreshLiveForTest());
        Assert.Equal(1, trend.LiveRefreshCount);
        Assert.Equal(2, trend.Model.Projection(0).Values[12]);

        shell.SelectPage(2);
        HoursPage hours = Assert.IsType<HoursPage>(shell.ActivePage);
        sink.KeyEx(0x43, 0x2E, 0, down: true, ticks: 3 * System.Diagnostics.Stopwatch.Frequency);
        Assert.True(shell.RefreshLiveForTest());
        Assert.Equal(1, hours.LiveRefreshCount);
        Assert.Equal(3, hours.Model.Values(0)[12]);

        shell.SelectPage(3);
        KeysPage keys = Assert.IsType<KeysPage>(shell.ActivePage);
        sink.KeyEx(0x44, 0x20, 0, down: true, ticks: 4 * System.Diagnostics.Stopwatch.Frequency);
        Assert.True(shell.RefreshLiveForTest());
        Assert.Equal(1, keys.LiveRefreshCount);
        Assert.Equal(1, keys.Model.Aggregate.Keys[0x44]);
    }

    [Fact]
    public void RefreshPolicy_SkipsUnchangedHiddenAndMinimizedSurfaces()
    {
        Assert.False(LiveRefreshPolicy.ShouldRefresh(
            visible: true, containsToday: true, rendered: 7, current: 7));
        Assert.False(LiveRefreshPolicy.ShouldRefresh(
            visible: false, containsToday: true, rendered: 7, current: 8));
        Assert.False(LiveRefreshPolicy.ShouldRefresh(
            visible: true, containsToday: false, rendered: 7, current: 8));
        Assert.True(LiveRefreshPolicy.ShouldRefresh(
            visible: true, containsToday: true, rendered: 7, current: 8));

        Assert.False(LiveRefreshPolicy.ShouldRun(
            attached: true, visible: false, Avalonia.Controls.WindowState.Normal, active: true));
        Assert.False(LiveRefreshPolicy.ShouldRun(
            attached: true, visible: true, Avalonia.Controls.WindowState.Minimized, active: true));
        Assert.False(LiveRefreshPolicy.ShouldRun(
            attached: true, visible: true, Avalonia.Controls.WindowState.Normal, active: false));
        Assert.True(LiveRefreshPolicy.ShouldRun(
            attached: true, visible: true, Avalonia.Controls.WindowState.Normal, active: true));
    }

    private sealed class FakeClock(DateTime local) : IClock
    {
        public DateTime UtcNow { get; } = local.ToUniversalTime();

        public long MonotonicTicks => System.Diagnostics.Stopwatch.GetTimestamp();
    }
}
