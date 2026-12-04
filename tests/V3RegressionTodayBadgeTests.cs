using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using KeyMouseStats;

internal static class V3RegressionTodayBadgeTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int checks;

    private static void Check(bool ok, string what)
    {
        checks++;
        if (!ok) throw new Exception(what);
    }

    private static void Set(Dashboard form, string field, object value)
    {
        typeof(Dashboard).GetField(field, Private).SetValue(form, value);
    }

    private static bool Badge(Dashboard form)
    {
        return (bool)typeof(Dashboard).GetMethod("ShouldPaintTodayAccumulatingBadge", Private).Invoke(form, null);
    }

    private static void Expect(Dashboard form, bool value, string label)
    {
        Check(Badge(form) == value, label);
    }

    private static void Page(Dashboard form, int value)
    {
        FieldInfo tab = typeof(Dashboard).GetField("_tab", Private);
        tab.SetValue(form, Enum.ToObject(tab.FieldType, value));
    }

    private static void Run()
    {
        string sandbox = Path.Combine(Path.GetTempPath(), "kms-v3-badge-" + Guid.NewGuid().ToString("N"));
        string previousData = Store.DataDirectory;
        string previousNative = NativeBoot.RootOverride;
        string previousRime = RimeTextStats.PathOverride;
        bool previousArmed = Store.PersistenceArmed;
        HistoryMap previousHistory = Store.History;
        DayRecord previousToday = Store.Today;
        Counters previousTotal = Store.Total;
        try
        {
            Store.DataDirectory = Path.Combine(sandbox, "data");
            Store.PersistenceArmed = false;
            NativeBoot.RootOverride = Path.Combine(sandbox, "native");
            RimeTextStats.PathOverride = Path.Combine(sandbox, "missing.csv");
            Store.History = new HistoryMap();
            Store.Total = new Counters();
            Store.RollDay(DateTime.Today);
            Store.Today.Keys = 1;

            using (Dashboard form = new Dashboard())
            {
                typeof(Dashboard).GetMethod("OnLoad", Private).Invoke(form, new object[] { EventArgs.Empty });
                Set(form, "_medalHall", true);
                Expect(form, false, "medal hall suppresses the badge");
                Set(form, "_medalHall", false);

                DayRecord today = Store.Today;
                Store.Today = null;
                Expect(form, false, "null today record suppresses the badge");
                Store.Today = new DayRecord { Date = DateTime.Today.AddDays(-1), Keys = 1 };
                Expect(form, false, "record dated before today suppresses the badge");
                Store.Today = new DayRecord { Date = DateTime.Today };
                Expect(form, false, "empty today record suppresses the badge");
                Store.Today = today;

                Page(form, 0);
                Set(form, "_distributionPeriod", 0);
                Expect(form, true, "overview today range shows the badge");
                Set(form, "_distributionPeriod", 1);
                Expect(form, false, "overview rolling range hides the badge");

                Page(form, 1);
                Set(form, "_trendHourly", true);
                Set(form, "_hourlyTrendDay", DateTime.Today);
                Expect(form, true, "hourly trend for today shows the badge");
                Set(form, "_hourlyTrendDay", DateTime.Today.AddDays(-1));
                Expect(form, false, "hourly trend for another day hides the badge");
                Set(form, "_trendHourly", false);
                Set(form, "_trendRange", 0);
                Expect(form, true, "daily trend range shows the badge");
                Set(form, "_trendRange", 1);
                Expect(form, false, "non-today trend range hides the badge");

                Page(form, 3);
                Set(form, "_keySubview", 0);
                Set(form, "_keyRange", 0);
                Expect(form, true, "key statistics for today show the badge");
                Set(form, "_keyRange", 1);
                Expect(form, false, "non-today key range hides the badge");
                Set(form, "_keyRange", 0);
                Set(form, "_keySubview", 1);
                Expect(form, false, "key health subview hides the badge");

                Page(form, 4);
                Set(form, "_appDays", 1);
                Expect(form, true, "apps today range shows the badge");
                Set(form, "_appDays", 7);
                Expect(form, false, "non-today apps range hides the badge");

                Page(form, 2);
                Set(form, "_hourView", Dashboard.RhythmViewTimeline);
                Set(form, "_insightDay", DateTime.Today);
                Expect(form, true, "today timeline shows the badge");
                Set(form, "_insightDay", DateTime.Today.AddDays(-1));
                Expect(form, false, "other-day timeline hides the badge");
                Set(form, "_hourView", Dashboard.RhythmViewHours);
                Set(form, "_hourRange", 0);
                Expect(form, true, "today hourly distribution shows the badge");
                Set(form, "_hourRange", 1);
                Expect(form, false, "non-today hourly distribution hides the badge");
                Set(form, "_hourView", Dashboard.RhythmViewMatrix);
                Set(form, "_hourRange", 0);
                Set(form, "_matrixMode", 0);
                Expect(form, true, "today weekday matrix shows the badge");
                Set(form, "_hourRange", 1);
                Expect(form, false, "non-today weekday matrix hides the badge");
                Set(form, "_hourRange", 0);
                Set(form, "_matrixMode", 1);
                Expect(form, false, "date matrix mode hides the badge");
                Set(form, "_hourView", Dashboard.RhythmViewCalendar);
                Expect(form, false, "activity calendar always hides the badge");

                Page(form, 6);
                Expect(form, false, "text page hides the badge");
                Page(form, 7);
                Expect(form, false, "day report page hides the badge");
                Page(form, 8);
                Expect(form, false, "heat page hides the badge");
                typeof(Dashboard).GetMethod("OnFormClosed", Private).Invoke(form,
                    new object[] { new FormClosedEventArgs(CloseReason.None) });
            }
            Console.WriteLine("V3RegressionTodayBadgeTests: " + checks + " checks passed");
        }
        finally
        {
            Store.DataDirectory = previousData;
            Store.PersistenceArmed = previousArmed;
            NativeBoot.RootOverride = previousNative;
            RimeTextStats.PathOverride = previousRime;
            Store.History = previousHistory;
            Store.Today = previousToday;
            Store.Total = previousTotal;
            try { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, true); } catch { }
        }
    }

    [STAThread]
    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("V3RegressionTodayBadgeTests", Run);
    }
}
