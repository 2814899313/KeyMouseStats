using Kms.Core.Model;
using Kms.Input.Activity;

namespace Kms.Input.Tests;

public sealed class AppActivitySamplingTests
{
    private static readonly DateTime Origin = new(2026, 11, 30, 12, 0, 0);
    private static readonly WindowInfo Editor = new(@"C:\Apps\editor.exe", "editor.exe", "document");

    [Theory]
    [InlineData(250)]
    [InlineData(1000)]
    public void ForegroundHeartbeat_AccumulatesActiveAndObservedSeconds(int intervalMs)
    {
        StatsData data = new();
        ActivityTracker tracker = new(data);
        DateTime now = Origin;
        long monotonic = 0;
        ActivityMonitor monitor = new(tracker, () => 0u, () => now, () => monotonic)
        {
            Attribution = new ActivityAttribution(data)
        };

        Assert.False(monitor.Tick(60, Editor));
        for (int elapsed = intervalMs; elapsed <= 10_000; elapsed += intervalMs)
        {
            now = Origin.AddMilliseconds(elapsed);
            monotonic = elapsed;
            bool accepted = monitor.Tick(60, Editor);
            if (accepted)
            {
                DayRecord current = data.GetOrCreate(Origin);
                Assert.Equal(elapsed / 1000.0, current.AppObservedSeconds, 6);
                Assert.Equal(current.ActiveSeconds, Assert.Single(current.Apps).Value.ActiveSeconds, 6);
            }
        }

        DayRecord day = data.GetOrCreate(Origin);
        Assert.Equal(10, day.ActiveSeconds, 6);
        Assert.Equal(10, day.AppObservedSeconds, 6);
        Assert.Equal(10, Assert.Single(day.Apps).Value.ActiveSeconds, 6);
    }

    [Fact]
    public void ActivityRevision_TicksWhileActiveButStopsWhenIdle()
    {
        StatsRevision.ResetForTest();
        StatsData data = new();
        ActivityTracker tracker = new(data);
        DateTime now = Origin;
        long monotonic = 0;
        uint idle = 0;
        ActivityMonitor monitor = new(tracker, () => idle, () => now, () => monotonic)
        {
            Attribution = new ActivityAttribution(data)
        };

        monitor.Tick(60, Editor);
        long initial = StatsRevision.Value;
        now = Origin.AddSeconds(1);
        monotonic = 1000;
        Assert.True(monitor.Tick(60, Editor));
        Assert.True(StatsRevision.Value > initial);

        now = Origin.AddSeconds(2);
        monotonic = 2000;
        idle = 60_000;
        monitor.Tick(60, Editor);
        long idleRevision = StatsRevision.Value;
        Assert.False(monitor.IsActive);

        now = Origin.AddSeconds(3);
        monotonic = 3000;
        idle = 61_000;
        monitor.Tick(60, Editor);

        Assert.Equal(idleRevision, StatsRevision.Value);
    }

    [Fact]
    public void ForegroundHeartbeat_UsesOneWallClockReadPerSample()
    {
        StatsData data = new();
        ActivityTracker tracker = new(data);
        DateTime now = Origin;
        long monotonic = 0;
        int reads = 0;
        ActivityMonitor monitor = new(tracker, () => 0u, () => now.AddTicks(++reads), () => monotonic)
        {
            Attribution = new ActivityAttribution(data)
        };

        monitor.Tick(60, Editor);
        now = Origin.AddSeconds(1);
        monotonic = 1000;
        Assert.True(monitor.Tick(60, Editor));

        Assert.Equal(2, reads);
        DayRecord day = data.GetOrCreate(Origin);
        Assert.Equal(day.ActiveSeconds, Assert.Single(day.Apps).Value.ActiveSeconds, 8);
    }

    [Fact]
    public void ForegroundHeartbeat_SplitsMidnightWithoutLosingApplicationSeconds()
    {
        StatsData data = new();
        ActivityTracker tracker = new(data);
        DateTime midnight = Origin.Date.AddDays(1);
        DateTime now = midnight.AddSeconds(-1);
        long monotonic = 0;
        ActivityMonitor monitor = new(tracker, () => 0u, () => now, () => monotonic)
        {
            Attribution = new ActivityAttribution(data)
        };

        monitor.Tick(60, Editor);
        now = midnight.AddSeconds(1);
        monotonic = 2000;
        Assert.True(monitor.Tick(60, Editor));

        Assert.Equal(2, data.History.Count);
        foreach (DayRecord day in data.History.Values)
        {
            Assert.Equal(1, day.ActiveSeconds, 6);
            Assert.Equal(1, day.AppObservedSeconds, 6);
            Assert.Equal(1, Assert.Single(day.Apps).Value.ActiveSeconds, 6);
        }
    }

    [Fact]
    public void ForegroundHeartbeat_SwitchBoundaryRemainsUnattributed()
    {
        StatsData data = new();
        ActivityTracker tracker = new(data);
        DateTime now = Origin;
        long monotonic = 0;
        ActivityMonitor monitor = new(tracker, () => 0u, () => now, () => monotonic)
        {
            Attribution = new ActivityAttribution(data)
        };
        WindowInfo browser = new(@"C:\Apps\browser.exe", "browser.exe", "page");

        for (int second = 0; second <= 3; second++)
        {
            now = Origin.AddSeconds(second);
            monotonic = second * 1000L;
            monitor.Tick(60, second < 2 ? Editor : browser);
        }

        DayRecord day = data.GetOrCreate(Origin);
        Assert.Equal(3, day.AppObservedSeconds, 6);
        Assert.Equal(2, day.Apps.Count);
        Assert.All(day.Apps.Values, app => Assert.Equal(1, app.ActiveSeconds, 6));
        Assert.Equal(1, day.AppSwitches);
    }

    [Fact]
    public void ForegroundHeartbeat_IdleLockAndUnavailableInputDoNotBackfill()
    {
        StatsData data = new();
        ActivityTracker tracker = new(data);
        DateTime now = Origin;
        long monotonic = 0;
        uint idle = 0;
        ActivityMonitor monitor = new(tracker, () => idle, () => now, () => monotonic)
        {
            Attribution = new ActivityAttribution(data)
        };
        for (int second = 0; second <= 65; second++)
        {
            now = Origin.AddSeconds(second);
            monotonic = second * 1000L;
            idle = (uint)monotonic;
            monitor.Tick(60, Editor);
        }

        monitor.Message(ActivityMonitor.WM_WTSSESSION_CHANGE, ActivityMonitor.WTS_SESSION_LOCK);
        Advance(120, 0);
        Assert.False(monitor.Tick(60, Editor));
        monitor.Message(ActivityMonitor.WM_WTSSESSION_CHANGE, ActivityMonitor.WTS_SESSION_UNLOCK);
        Assert.False(monitor.Tick(60, Editor));
        Advance(121, 0);
        Assert.True(monitor.Tick(60, Editor));
        Advance(122, uint.MaxValue);
        Assert.False(monitor.Tick(60, Editor));
        Advance(123, 0);
        Assert.False(monitor.Tick(60, Editor));
        Advance(124, 0);
        Assert.True(monitor.Tick(60, Editor));

        DayRecord day = data.GetOrCreate(Origin);
        Assert.Equal(62, day.ActiveSeconds, 6);
        Assert.Equal(62, day.AppObservedSeconds, 6);
        Assert.Equal(62, Assert.Single(day.Apps).Value.ActiveSeconds, 6);
        Assert.Equal(5, day.IdleSeconds, 6);

        void Advance(int second, uint idleMs)
        {
            now = Origin.AddSeconds(second);
            monotonic = second * 1000L;
            idle = idleMs;
        }
    }

    [Fact]
    public void Attribution_ReassignmentDoesNotDuplicateIntervalsOrRemoveOtherObservers()
    {
        StatsData data = new();
        ActivityTracker tracker = new(data);
        int intervals = 0;
        tracker.OnActiveInterval = (_, _, _, _) => intervals++;
        ActivityMonitor monitor = new(tracker);
        ActivityAttribution attribution = new(data);
        monitor.Attribution = attribution;
        monitor.Attribution = attribution;
        monitor.Attribution = new ActivityAttribution(data);
        monitor.Attribution = attribution;
        attribution.Prepare(Origin, Editor);
        tracker.Sample(Origin, 0, 0, 60);
        attribution.Finish(Origin, false, true);
        attribution.Prepare(Origin.AddSeconds(1), Editor);
        tracker.Sample(Origin.AddSeconds(1), 1000, 0, 60);

        DayRecord day = data.GetOrCreate(Origin);
        Assert.Equal(1, day.AppObservedSeconds, 6);
        Assert.Equal(1, Assert.Single(day.Apps).Value.ActiveSeconds, 6);
        Assert.Equal(1, intervals);

        monitor.Attribution = null;
        tracker.Sample(Origin.AddSeconds(2), 2000, 0, 60);
        Assert.Equal(2, intervals);
        Assert.Equal(1, day.AppObservedSeconds, 6);
    }
}
