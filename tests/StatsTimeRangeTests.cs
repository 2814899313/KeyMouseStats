using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>
/// 统一时间口径、时段柱/矩阵同日、日报今日刷新、空间分段与安全清理回归。
/// 全部使用临时数据目录与内存合成数据；不读取真实存档，不调用 OnLoad。
/// </summary>
internal static class StatsTimeRangeTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int _checks;

    private static void Check(bool value, string name)
    {
        if (!value) throw new Exception(name);
        _checks++;
    }

    private static object Call(object target, string name, params object[] args)
    {
        return target.GetType().GetMethod(name, Private).Invoke(target, args);
    }

    private static object Field(object target, string name)
    {
        return target.GetType().GetField(name, Private).GetValue(target);
    }

    private static void Set(object target, string name, object value)
    {
        target.GetType().GetField(name, Private).SetValue(target, value);
    }

    [STAThread]
    private static void Main()
    {
        try
        {
            ResolverBoundaries();
            HoursBarAndMatrixShareDates();
            DailyReportTodayRefresh();
            ChipDispatchRouting();
            StorageAndSafeCleanup();
            PreferencesAndMenuSmoke();
            Console.WriteLine("PASS: " + _checks + " checks (time ranges, matrix alignment, daily report, storage, safe cleanup)");
        }
        catch (Exception error)
        {
            Console.WriteLine(error.GetType().Name + ": " + error.Message);
            Console.WriteLine(error.StackTrace);
            Environment.ExitCode = 1;
        }
    }

    // ---------------------------------------------------------------- 1. 解析器

    private static void ResolverBoundaries()
    {
        DateTime today = new DateTime(2026, 9, 9);       // 周三
        StatsDateRange range = StatsTimeRangeResolver.Resolve(StatsTimeRange.Today, today);
        Check(range.StartInclusive == today && range.EndExclusive == today.AddDays(1) && range.DayCount == 1, "Today half-open");
        Check(range.IncludesToday, "Today includes today");

        range = StatsTimeRangeResolver.Resolve(StatsTimeRange.Rolling7Days, today);
        Check(range.StartInclusive == new DateTime(2026, 9, 3) && range.DayCount == 7 && range.IncludesToday, "Rolling7 includes today");

        range = StatsTimeRangeResolver.Resolve(StatsTimeRange.Rolling30Days, today);
        Check(range.StartInclusive == new DateTime(2026, 8, 11) && range.DayCount == 30, "Rolling30 boundary");

        range = StatsTimeRangeResolver.Resolve(StatsTimeRange.Rolling90Days, today);
        Check(range.StartInclusive == today.AddDays(-89) && range.DayCount == 90, "Rolling90 boundary");

        range = StatsTimeRangeResolver.Resolve(StatsTimeRange.Rolling53Weeks, today);
        Check(range.StartInclusive == today.AddDays(-370) && range.DayCount == 371, "Rolling53Weeks boundary");

        range = StatsTimeRangeResolver.Resolve(StatsTimeRange.CalendarWeekToDate, today);
        Check(range.StartInclusive == new DateTime(2026, 9, 7) && range.DayCount == 3, "Calendar week starts Monday");
        range = StatsTimeRangeResolver.Resolve(StatsTimeRange.CalendarWeekToDate, new DateTime(2026, 9, 13));
        Check(range.StartInclusive == new DateTime(2026, 9, 7), "Calendar week crosses Sunday correctly");

        range = StatsTimeRangeResolver.Resolve(StatsTimeRange.CalendarMonthToDate, new DateTime(2026, 10, 1));
        Check(range.StartInclusive == new DateTime(2026, 10, 1) && range.DayCount == 1, "Calendar month first day");
        range = StatsTimeRangeResolver.Resolve(StatsTimeRange.CalendarMonthToDate, new DateTime(2026, 9, 30));
        Check(range.StartInclusive == new DateTime(2026, 9, 1) && range.DayCount == 30, "Calendar month end");

        range = StatsTimeRangeResolver.Resolve(StatsTimeRange.AllAvailable, today, new DateTime(2026, 1, 15));
        Check(range.StartInclusive == new DateTime(2026, 1, 15) && range.EndExclusive == today.AddDays(1), "AllAvailable starts at earliest detail and includes today");
        range = StatsTimeRangeResolver.Resolve(StatsTimeRange.AllAvailable, today, (DateTime?)null);
        Check(range.StartInclusive == today && range.DayCount == 1, "AllAvailable falls back to today when no detail");

        StatsDateRange week = StatsTimeRangeResolver.Resolve(StatsTimeRange.CalendarWeekToDate, today);
        StatsDateRange month = StatsTimeRangeResolver.Resolve(StatsTimeRange.CalendarMonthToDate, today);
        Check(month.StartInclusive <= week.StartInclusive && week.EndExclusive == month.EndExclusive, "Week range is contained in month range");
        Check(StatsTimeRangeResolver.Label(StatsTimeRange.CalendarWeekToDate) == "本周", "Range label");

        int[] orderCounts = { 1, 7, 30, -1, -1, -1 };
        for (int i = 0; i < StatsTimeRangeResolver.PrimaryOrder.Length; i++)
        {
            StatsDateRange item = StatsTimeRangeResolver.Resolve(StatsTimeRangeResolver.PrimaryOrder[i], today);
            Check(item.DayCount > 0 && item.EndExclusive == today.AddDays(1), "Primary range " + i + " ends tomorrow");
            if (orderCounts[i] > 0) Check(item.DayCount == orderCounts[i], "Primary range day count " + i);
        }
    }

    // ---------------------------------------------------------------- 2. 时段柱/矩阵同日

    private static void HoursBarAndMatrixShareDates()
    {
        DateTime today = DateTime.Today;
        Store.History.Clear();
        Store.Total = new Counters();
        Store.Archives.Clear();
        Store.KeepDays = 0;
        Store.RollDay(today);
        for (int i = 0; i < 40; i++)
        {
            DateTime date = today.AddDays(-i);
            DayRecord day = i == 0 ? Store.Today : new DayRecord { Date = date };
            day.Keys = 100 + i;
            day.HourKeys[9] = 100 + i;
            Store.History[date] = day;
        }

        using (Dashboard form = new Dashboard())
        {
            FieldInfo hourRange = typeof(Dashboard).GetField("_hourRange", Private);
            for (int index = 0; index < StatsTimeRangeResolver.PrimaryOrder.Length; index++)
            {
                hourRange.SetValue(form, index);
                IEnumerable<DayRecord> days = (IEnumerable<DayRecord>)Call(form, "HourDays");
                StatsDateRange bounds = (StatsDateRange)Call(form, "HourMatrixBounds");
                DateTime first = DateTime.MaxValue, last = DateTime.MinValue;
                int count = 0;
                foreach (DayRecord day in days)
                {
                    if (day.Date < first) first = day.Date;
                    if (day.Date > last) last = day.Date;
                    count++;
                }
                Check(count == bounds.DayCount, "Hours bar/matrix day count " + index);
                Check(first == bounds.StartInclusive && last == bounds.LastInclusive, "Hours bar/matrix exact dates " + index);
                Check(bounds.EndExclusive == today.AddDays(1), "Hours matrix includes today " + index);
            }
        }
    }

    // ---------------------------------------------------------------- 3. 日报今日刷新

    private static void DailyReportTodayRefresh()
    {
        DateTime today = DateTime.Today;
        DateTime now = new DateTime(2026, 9, 9, 12, 0, 0, DateTimeKind.Utc);
        Check(Dashboard.ShouldRefreshTodayReport(today, today, 5, 4, now, now.AddMilliseconds(-1000)),
            "Today report refreshes when revision changes");
        Check(!Dashboard.ShouldRefreshTodayReport(today, today, 5, 5, now, now.AddMilliseconds(-1000)),
            "Today report keeps cache when revision unchanged");
        Check(!Dashboard.ShouldRefreshTodayReport(today, today, 5, 4, now, now.AddMilliseconds(-200)),
            "Today report throttles high-frequency input");
        Check(!Dashboard.ShouldRefreshTodayReport(today.AddDays(-1), today.AddDays(-1), 5, 4, now, now.AddMilliseconds(-1000)),
            "Past report does not live-refresh");

        Store.History.Clear();
        Store.Total = new Counters();
        Store.RollDay(today);
        Store.Today.Keys = 10;
        DailyReport previous = new DailyReport();
        previous.Day = today;
        previous.InProgress = true;
        Store.Today.Keys = 27;
        DailyReport refreshed = DailyReport.RefreshRecord(previous);
        Check(refreshed.Keys == 27, "RefreshRecord reads the live today record");
        Check(!object.ReferenceEquals(previous, refreshed), "RefreshRecord returns a new report");
    }

    // ---------------------------------------------------------------- 4. 胶囊 id 分发

    private static void ChipDispatchRouting()
    {
        using (Dashboard form = new Dashboard())
        {
            MethodInfo apply = typeof(Dashboard).GetMethod("ApplyChip", Private);
            FieldInfo tab = typeof(Dashboard).GetField("_tab", Private);

            tab.SetValue(form, Enum.ToObject(tab.FieldType, 8));   // Heat
            Set(form, "_clickFocused", true);
            apply.Invoke(form, new object[] { 515 });              // 跨屏全览
            Check(!(bool)Field(form, "_clickFocused"), "Click gallery chip 515 still means cross-screen");
            apply.Invoke(form, new object[] { 662 });              // 近30天
            Check((int)Field(form, "_clickRange") == 2, "Click range chip 662 maps to Rolling30");
            apply.Invoke(form, new object[] { 514 });              // 单屏聚焦
            Check((bool)Field(form, "_clickFocused"), "Click focus chip 514 still means focus");

            tab.SetValue(form, Enum.ToObject(tab.FieldType, 2));   // Hours · 时间洞察
            Set(form, "_hourView", 0);
            apply.Invoke(form, new object[] { Dashboard.RhythmRangeChipBase + 3 });   // 本周
            Check((int)Field(form, "_hourRange") == 3, "Time insight range chip 1023 maps to CalendarWeekToDate");
            Set(form, "_hourRange", 1);
            Set(form, "_hourView", 2);
            apply.Invoke(form, new object[] { 33 });               // 旧 30..35 已不属于时间洞察,不得改范围
            Check((int)Field(form, "_hourRange") == 1, "Legacy chip 33 must not change hour range");
            Set(form, "_insightDay", DateTime.Today);
            apply.Invoke(form, new object[] { Dashboard.RhythmDayChipBase });   // 单日时间轴「前一天」
            Check((int)Field(form, "_hourRange") == 1 && (DateTime)Field(form, "_insightDay") == DateTime.Today.AddDays(-1),
                "Day step chip 1050 moves the timeline day without touching the range");

            tab.SetValue(form, Enum.ToObject(tab.FieldType, 3));   // Keys
            apply.Invoke(form, new object[] { 641 });
            Check((int)Field(form, "_keyRange") == 1, "Key range chip 641 maps to Rolling7");
            apply.Invoke(form, new object[] { 71 });
            Check((int)Field(form, "_keyRange") == 6, "Legacy key chip 71 maps to Rolling90");

            tab.SetValue(form, Enum.ToObject(tab.FieldType, 1));   // Trend
            apply.Invoke(form, new object[] { 94 });
            Check((int)Field(form, "_trendRange") == 4, "Trend range chip 94 maps to CalendarMonthToDate");
            bool compare = (bool)Field(form, "_trendCompare");
            apply.Invoke(form, new object[] { 96 });
            Check((bool)Field(form, "_trendCompare") != compare, "Trend compare chip 96 is independent from range chips");

            tab.SetValue(form, Enum.ToObject(tab.FieldType, 0));   // Overview
            apply.Invoke(form, new object[] { 311 });
            Check((int)Field(form, "_distributionPeriod") == 5, "Overview range chip 311 maps to AllAvailable");

            tab.SetValue(form, Enum.ToObject(tab.FieldType, 4));   // Apps
            apply.Invoke(form, new object[] { 59 });
            Check((int)Field(form, "_appDays") == 0, "Apps range chip 59 maps to AllAvailable");
        }
    }

    // ---------------------------------------------------------------- 5. 空间分段与安全清理

    private static void StorageAndSafeCleanup()
    {
        DateTime today = DateTime.Today;
        string root = Path.Combine(Path.GetTempPath(), "kms-range-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Store.DataDirectory = root;

        Store.History.Clear();
        Store.Total = new Counters();
        Store.Archives.Clear();
        Store.KeepDays = 0;
        Store.AutoPrune = false;
        Store.RollDay(today);

        long totalKeys = 0;
        long removedKeys = 0;
        long totalClicks = 0;
        DateTime oldestRetained = today.AddDays(-29);
        for (int i = 0; i < 120; i++)
        {
            DateTime date = today.AddDays(-i);
            DayRecord day = i == 0 ? Store.Today : new DayRecord { Date = date };
            day.Keys = i == 100 ? 1221 : 1000 + i;   // 倒序第 101 天:唯一一个回文击键数
            day.Clicks = 10 + i;
            day.KeyCounts[65] = day.Keys;
            day.ComboCounts["ctrl_c"] = 2;
            day.ActiveSeconds = 3600;
            day.MoveMeters = 120;
            Store.History[date] = day;
            totalKeys += day.Keys;
            totalClicks += day.Clicks;
            if (date < oldestRetained) removedKeys += day.Keys;
        }
        Store.Total.Keys = totalKeys;
        Store.Total.Clicks = totalClicks;
        Store.Save();

        // 制造旧月文件与永久台账：清理后旧月文件必须消失/重写，台账必须保留。
        DateTime oldMonth = today.AddDays(-100);
        string oldDir = Path.Combine(root, oldMonth.Year.ToString("0000"));
        Directory.CreateDirectory(oldDir);
        string oldFile = Path.Combine(oldDir, oldMonth.ToString("yyyy-MM") + ".txt");
        File.WriteAllText(oldFile, "# old monthly detail\n[day=" + oldMonth.ToString("yyyy-MM-dd") + "]\nkeys=1221\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(root, "medal-ledger-v1.txt"),
            "# KeyMouseStats medal ledger v2\nm=23|1|1|2026-01-01|||\n", new UTF8Encoding(false));

        StorageBreakdown before = StorageBreakdown.Measure(today);
        long segmentSum = 0;
        for (int i = 0; i < before.Segments.Length; i++) segmentSum += before.Segments[i].Bytes;
        Check(before.TotalBytes == segmentSum && before.TotalBytes > 0, "Storage segments sum to total");
        for (int i = 0; i < StorageBreakdown.DetailSegments; i++)
            Check(before.Segments[i].Bytes > 0, "Storage detail segment " + i + " has bytes");
        Check(before.Segments[4].Bytes >= 0, "Storage base segment is non-negative");

        RetentionPreview preview = RetentionService.Preview(30);
        Check(preview.DaysToRemove > 0 && preview.ReleasableBytes > 0, "Retention preview finds expired detail");

        RetentionResult result = RetentionService.Run(30, true, false);
        Check(result.RemovedDays == preview.DaysToRemove, "Retention removes the previewed days");
        Check(result.BackupPath.Length > 0 && Directory.Exists(result.BackupPath), "Retention creates a safety backup");
        Check(File.Exists(Path.Combine(result.BackupPath, "stats.txt")), "Safety backup contains stats.txt");
        Check(File.Exists(Path.Combine(result.BackupPath, "medal-ledger-v1.txt")), "Safety backup contains medal ledger");

        Check(Store.Total.Keys == totalKeys, "Lifetime total keys survive pruning");
        Check(Store.Total.Clicks == totalClicks, "Lifetime total clicks survive pruning");
        Check(Store.Archives.Count > 0, "Expired days fold into month archives");
        long archivedKeys = 0;
        foreach (MonthArchive archive in Store.Archives.Values) archivedKeys += archive.Keys;
        Check(archivedKeys >= removedKeys, "Month archives keep removed keys");
        foreach (DateTime date in Store.History.Keys)
            Check(date >= oldestRetained, "No day older than retained window");

        // 月文件不得残留早于保留窗口的逐日明细。
        foreach (string yearDir in Directory.GetDirectories(root))
        {
            string yearName = Path.GetFileName(yearDir);
            int year;
            if (yearName.Length != 4 || !int.TryParse(yearName, out year)) continue;
            foreach (string file in Directory.GetFiles(yearDir, "*.txt"))
                CheckNoExpiredMonthlyDetail(file, oldestRetained);
            foreach (string file in Directory.GetFiles(yearDir, "*.bak"))
                CheckNoExpiredMonthlyDetail(file, oldestRetained);
        }
        Check(!File.Exists(oldFile), "Fully expired monthly file is deleted");

        MedalLedgerSnapshot ledger = MedalLedger.Load();
        MedalHallSnapshot snapshot = MedalEvaluationService.Evaluate(
            MedalEvaluationInput.Capture(), null, null, DateTime.Now, ledger);
        MedalAchievement symmetry = snapshot.Entries[23];
        Check(symmetry.Value >= 1, "Medal progress survives pruning via ledger");
        Check((int)symmetry.Tier >= 1, "Medal tier survives pruning via ledger");
        Check(symmetry.Dates[0].HasValue && symmetry.Dates[0].Value == new DateTime(2026, 1, 1),
            "Medal four-tier date survives pruning via ledger");

        try { Directory.Delete(root, true); } catch (Exception) { }
    }

    private static void CheckNoExpiredMonthlyDetail(string file, DateTime oldestRetained)
    {
        foreach (string line in File.ReadAllLines(file))
            if (line.StartsWith("[day=", StringComparison.Ordinal))
            {
                DateTime day = DateTime.ParseExact(line.Substring(5, 10), "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture);
                Check(day >= oldestRetained, "Monthly file contains expired detail: " + file);
            }
    }

    // ---------------------------------------------------------------- 5. 设置中心与自绘菜单冒烟

    private static void PreferencesAndMenuSmoke()
    {
        using (PreferencesCenter dialog = new PreferencesCenter(new PreferencesHooks()))
        {
            dialog.CreateControl();
            Check(dialog.Handle != IntPtr.Zero, "PreferencesCenter creates its control tree");
            Check(dialog.Controls.Count >= 3, "PreferencesCenter has header, nav and content");
        }

        using (ContextMenuStrip menu = new ContextMenuStrip())
        {
            NikkiArt.Menu(menu);
            menu.Size = new Size(220, 120);
            menu.Items.Add(new ToolStripMenuItem("打开详细统计面板"));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("窗口置顶") { Checked = true });
            ThemedContextMenuRenderer.ApplyRoundedRegion(menu);
            using (Bitmap bitmap = new Bitmap(220, 120))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                ToolStripRenderEventArgs args = new ToolStripRenderEventArgs(graphics, menu,
                    new Rectangle(0, 0, 220, 120), Color.Empty);
                menu.Renderer.DrawToolStripBackground(args);
                menu.Renderer.DrawToolStripBorder(args);
                ToolStripItemRenderEventArgs item = new ToolStripItemRenderEventArgs(graphics, menu.Items[0]);
                menu.Renderer.DrawMenuItemBackground(item);
            }
            Check(menu.Region != null, "Themed menu has a rounded region");
        }
    }
}
