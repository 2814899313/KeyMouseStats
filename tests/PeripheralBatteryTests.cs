using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using KeyMouseStats;

internal static class PeripheralBatteryTests
{
    private static int _checks;
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); _checks++; }
    private static void Main(string[] args)
    {
        if (Array.IndexOf(args, "--battery-list") >= 0) { BatteryProbeWorker.ListChannels(); return; }
        if (Array.IndexOf(args, "--battery-probe") >= 0)
        {
            try { BatteryProbeWorker.Run(); }
            catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
            return;
        }
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("PeripheralBatteryTests", Run);
    }
    private static BatterySample Point(long time, int level, long clicks, int charging)
    { return new BatterySample { UtcMs = time, Level = level, Clicks = clicks, Charging = charging, Binding = "mouse:test" }; }
    private static string Join(string[] parts, int count)
    { string[] cut = new string[count]; Array.Copy(parts, cut, count); return string.Join("|", cut); }
    private static void CheckWindowedProbe()
    {
        ProcessStartInfo info = new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PeripheralBatteryWindowedProbe.exe"));
        info.UseShellExecute = false; info.CreateNoWindow = true; info.RedirectStandardOutput = true; info.RedirectStandardError = true;
        info.StandardOutputEncoding = System.Text.Encoding.UTF8; info.StandardErrorEncoding = System.Text.Encoding.UTF8;
        using (Process child = Process.Start(info))
        {
            bool completed = child.WaitForExit(5000);
            if (!completed) child.Kill();
            Check(completed, "windowed probe exits within its deadline");
            string output = child.StandardOutput.ReadToEnd(), errors = child.StandardError.ReadToEnd();
            Check(child.ExitCode == 0, "windowed probe can write redirected output without a console: " + errors);
            BatteryDevice row;
            Check(BatteryProbeWorker.TryDecode(output.Trim(), out row) && row.Name == "电量输出测试" && row.Last != null && row.Last.Level == 0,
                "windowed probe preserves UTF-8 battery reports and valid zero capacity");
            Check(errors.Trim() == "电量诊断测试", "windowed probe preserves UTF-8 diagnostics");
        }
    }
    private static void CheckUsageContinuity(long now)
    {
        List<BatterySample> rows = new List<BatterySample> {
            Point(now, 50, 10000, 0), Point(now + 300000, 48, 11000, 0),
            Point(now + 600000, 46, 12000, 0), Point(now + 900000, 45, 12500, 0),
            Point(now + 3600000, 45, 14000, 0), Point(now + 3900000, 44, 14500, 0)
        };
        rows[3].BreakBefore = true; rows[4].BreakBefore = true;
        List<BatterySample> plotted = BatteryAnalysis.UsageRows(rows, false);
        Check(plotted.Count == 6 && plotted[0].Level == 50,
            "sleep, restart and a long observation gap preserve the earlier battery drop");
        Check(plotted[plotted.Count - 1].Clicks - plotted[0].Clicks == 4500,
            "usage range includes the counters on both sides of observation gaps");
        Check(!BatteryAnalysis.Continuous(plotted[2], plotted[3]) && !BatteryAnalysis.Continuous(plotted[3], plotted[4]),
            "retained observation gaps still require an estimated chart connection");
        Check(Math.Abs(BatteryAnalysis.DrainPerThousand(plotted, false).Value - 2) < 0.001,
            "drain estimates exclude gap counters while retaining observed discharge intervals");
        Check(rows.Count == 6 && rows[3].BreakBefore && rows[4].BreakBefore && rows[0].Clicks == 10000,
            "display continuity does not rewrite the raw history");

        rows.Add(Point(now + 4200000, 46, 15000, 1));
        rows.Add(Point(now + 4500000, 55, 15000, 1));
        plotted = BatteryAnalysis.UsageRows(rows, false);
        Check(plotted.Count == 2 && plotted[0].Level == 46 && plotted[1].Level == 55,
            "charging retains its measured curve even without additional clicks");
        Check(!BatteryAnalysis.DrainPerThousand(plotted, false).HasValue, "charging curve never produces a discharge rate");
        rows.Add(Point(now + 4800000, 55, 15100, 0));
        rows.Add(Point(now + 5100000, 54, 16100, 0));
        plotted = BatteryAnalysis.UsageRows(rows, false);
        Check(plotted.Count == 2 && plotted[0].Level == 55, "discharge after charging starts a new usage range");

        List<BatterySample> changed = new List<BatterySample> {
            Point(now, 50, 10000, 0), Point(now + 300000, 45, 12000, 0),
            Point(now + 600000, 80, 13000, 0), Point(now + 900000, 79, 14000, 0)
        };
        plotted = BatteryAnalysis.UsageRows(changed, false);
        Check(plotted.Count == 2 && plotted[0].Level == 80, "battery recovery starts a new discharge range");
        changed[2].Level = 44; changed[3].Level = 43;
        changed[2].Binding = changed[3].Binding = "mouse:other";
        Check(BatteryAnalysis.UsageRows(changed, false).Count == 2, "different counter bindings are not combined");
        changed[2].Binding = changed[3].Binding = "mouse:test";
        changed[2].Clicks = 10; changed[3].Clicks = 100;
        Check(BatteryAnalysis.UsageRows(changed, false).Count == 2, "counter rollback still starts a new range");
        changed[3].Clicks = -1;
        Check(BatteryAnalysis.UsageRows(changed, false).Count == 0, "missing current usage has no comparable range");

        List<BatterySample> keyboard = new List<BatterySample> {
            Point(now, 90, -1, 0), Point(now + 300000, 89, -1, 0), Point(now + 600000, 89, -1, 0)
        };
        for (int i = 0; i < keyboard.Count; i++) keyboard[i].Keys = 6000 + i * 500;
        keyboard[2].BreakBefore = true;
        Check(BatteryAnalysis.UsageRows(keyboard, true).Count == 3, "keyboard history survives reconnection independently of mouse counts");
        Check(BatteryAnalysis.UsageRows(keyboard, false).Count == 0, "unbound mouse counts do not form a keyboard usage range");
        Check(BatteryAnalysis.UsageRows(new List<BatterySample>(), false).Count == 0, "empty usage history remains empty");
    }
    private static void CheckDeviceKinds()
    {
        BatteryDevice mouse = new BatteryDevice { Kind = "mouse" }, keyboard = new BatteryDevice { Kind = "keyboard" };
        Check(BatteryAnalysis.SupportsAxis(mouse, BatteryAnalysis.TimeAxis) && BatteryAnalysis.SupportsAxis(mouse, BatteryAnalysis.ClickAxis)
            && BatteryAnalysis.SupportsAxis(mouse, BatteryAnalysis.DistanceAxis) && !BatteryAnalysis.SupportsAxis(mouse, BatteryAnalysis.KeyAxis),
            "mouse axes are time, clicks and distance only");
        Check(BatteryAnalysis.SupportsAxis(keyboard, BatteryAnalysis.TimeAxis) && BatteryAnalysis.SupportsAxis(keyboard, BatteryAnalysis.KeyAxis)
            && !BatteryAnalysis.SupportsAxis(keyboard, BatteryAnalysis.ClickAxis) && !BatteryAnalysis.SupportsAxis(keyboard, BatteryAnalysis.DistanceAxis),
            "keyboard axes are time and key presses only");
        Check(!BatteryAnalysis.IsInputDevice(new BatteryDevice { Kind = "headset" }) && !BatteryAnalysis.IsInputDevice(new BatteryDevice()),
            "other and unresolved devices are outside the input-device list");
        List<BatteryChannel> composite = new List<BatteryChannel> {
            new BatteryChannel { Page = 1, Usage = 6 }, new BatteryChannel { Page = 1, Usage = 2 }
        };
        Check(BatteryProtocols.InferKind(composite, "mouse") == "mouse", "protocol mouse type overrides its synthetic keyboard collection");
        Check(BatteryProtocols.InferKind(composite, "keyboard") == "keyboard", "protocol keyboard type overrides its pointing collection");
        Check(BatteryProtocols.InferKind(composite, "") == "", "ambiguous shared receiver is not guessed from enumeration order");
        composite[0].Name = "Wireless Gaming KBD";
        Check(BatteryProtocols.InferKind(composite, "") == "keyboard", "kbd product name identifies a composite keyboard");
        composite[0].Name = "Wireless Gaming Mouse";
        Check(BatteryProtocols.InferKind(composite, "") == "mouse", "mouse product name identifies a composite mouse");
        composite[0].Name = "2.4G Receiver"; composite[0].Vendor = 0x320f; composite[0].Product = 0x5088;
        Check(BatteryProtocols.InferKind(composite, "") == "keyboard", "Rainy75 receiver is identified by its model even without a descriptive name");
        Check(BatteryProtocols.InferKind(new List<BatteryChannel> { new BatteryChannel { Page = 1, Usage = 6 } }, "") == "keyboard",
            "unambiguous keyboard HID usage identifies an unnamed device");
        Check(BatteryProtocols.KindFromClasses(2) == "mouse" && BatteryProtocols.KindFromClasses(1) == "keyboard"
            && BatteryProtocols.KindFromClasses(3) == "", "Windows class aggregation rejects ambiguous composites");
    }
    private static void CheckDistanceUsage(long now)
    {
        List<BatterySample> rows = new List<BatterySample> {
            Point(now, 90, 0, 0), Point(now + 300000, 89, 0, 0), Point(now + 600000, 88, 0, 0)
        };
        Check(BatteryAnalysis.UsageRows(rows, BatteryAnalysis.DistanceAxis).Count == 0, "old battery readings have no invented distance");
        rows[1].DistanceMeters = 20.25; rows[2].DistanceMeters = 220.75;
        List<BatterySample> plotted = BatteryAnalysis.UsageRows(rows, BatteryAnalysis.DistanceAxis);
        Check(plotted.Count == 2 && plotted[0] == rows[1], "distance history begins at its first real per-device measurement");
        Check(!BatteryAnalysis.DrainPerUnit(plotted, BatteryAnalysis.DistanceAxis).HasValue,
            "a single observed step is too coarse to publish a distance drain rate");

        List<BatterySample> far = new List<BatterySample>();
        for (int i = 0; i < 5; i++) far.Add(Point(now + i * 300000, 90 - i, 0, 0));
        for (int i = 0; i < far.Count; i++) far[i].DistanceMeters = 20.25 + i * 200.0;
        Check(Math.Abs(BatteryAnalysis.DrainPerUnit(BatteryAnalysis.UsageRows(far, BatteryAnalysis.DistanceAxis), BatteryAnalysis.DistanceAxis).Value - 0.5) < 0.000001,
            "distance drain uses percentage points per hundred meters, preserving fractional meters");

        List<BatterySample> split = new List<BatterySample>();
        for (int i = 0; i < 4; i++) split.Add(Point(now + i * 300000, 90 - i, 0, 0));
        for (int i = 0; i < split.Count; i++) split[i].DistanceMeters = i * 200.0;
        Check(BatteryAnalysis.DrainPerUnit(BatteryAnalysis.UsageRows(split, BatteryAnalysis.DistanceAxis), BatteryAnalysis.DistanceAxis).HasValue,
            "three observed steps are enough for a distance drain rate");
        split[2].BreakBefore = true;
        Check(!BatteryAnalysis.DrainPerUnit(BatteryAnalysis.UsageRows(split, BatteryAnalysis.DistanceAxis), BatteryAnalysis.DistanceAxis).HasValue,
            "unobserved distance intervals cannot produce a drain rate");

        rows[2].DistanceMeters = 1;
        Check(BatteryAnalysis.UsageRows(rows, BatteryAnalysis.DistanceAxis).Count == 1, "distance reset starts a new range");
        string id; BatterySample parsed;
        rows[1].Dpi = 800;
        string line = BatteryHistoryStore.Serialize("distance:test", rows[1]);
        Check(BatteryHistoryStore.TryParse(line, out id, out parsed) && parsed.DistanceMeters == 20.25 && parsed.Dpi == 800,
            "battery history roundtrips fractional distance and the DPI it was converted with");
        string[] parts = line.Split('|');
        Check(BatteryHistoryStore.TryParse(Join(parts, 9), out id, out parsed) && parsed.DistanceMeters == 20.25 && parsed.Dpi == -1,
            "nine-field battery history remains compatible");
        string old = Join(parts, 8);
        Check(BatteryHistoryStore.TryParse(old, out id, out parsed) && parsed.DistanceMeters == -1 && parsed.Dpi == -1,
            "eight-field battery history remains compatible");
        Check(BatteryHistoryStore.TryParse(Join(parts, 7), out id, out parsed) && parsed.DistanceMeters == -1,
            "seven-field battery history remains compatible");
        Check(!BatteryHistoryStore.TryParse(old + "|NaN", out id, out parsed) && !BatteryHistoryStore.TryParse(old + "|Infinity", out id, out parsed),
            "nonfinite persisted distances are rejected");
        Check(!BatteryHistoryStore.TryParse(old + "|-0.5", out id, out parsed), "negative persisted distances other than missing are rejected");
        Check(!BatteryHistoryStore.TryParse(Join(parts, 9) + "|NaN", out id, out parsed) && !BatteryHistoryStore.TryParse(Join(parts, 9) + "|0", out id, out parsed),
            "nonfinite and zero persisted DPI values are rejected");
        BatteryDevice mouse = new BatteryDevice { Kind = "mouse", Name = "mouse" }, keyboard = new BatteryDevice { Kind = "keyboard", Name = "keyboard" };
        string mouseCsv = BatteryAnalysis.Csv(mouse, rows), keyboardCsv = BatteryAnalysis.Csv(keyboard, rows);
        Check(mouseCsv.Contains("累计移动距离(m)") && mouseCsv.Contains("换算DPI") && mouseCsv.Contains("20.25") && !mouseCsv.Contains("累计击键"),
            "mouse CSV contains only clicks, distance and the DPI used to convert it");
        Check(keyboardCsv.Contains("累计击键") && !keyboardCsv.Contains("累计点击") && !keyboardCsv.Contains("移动距离"),
            "keyboard CSV contains only its key-press usage column");
    }
    private static void CheckDpiScale(long now)
    {
        List<BatterySample> rows = new List<BatterySample>();
        for (int i = 0; i < 4; i++) rows.Add(Point(now + i * 300000, 90 - i, i * 200, 0));
        for (int i = 0; i < rows.Count; i++) { rows[i].DistanceMeters = i * 200.0; rows[i].Dpi = 800; }
        Check(BatteryAnalysis.UsageRows(rows, BatteryAnalysis.DistanceAxis).Count == 4, "one DPI keeps the whole distance range");
        rows[2].Dpi = 1600; rows[3].Dpi = 1600;
        Check(BatteryAnalysis.UsageRows(rows, BatteryAnalysis.DistanceAxis).Count == 2, "a DPI change starts a new distance range");
        Check(BatteryAnalysis.UsageRows(rows, BatteryAnalysis.ClickAxis).Count == 4, "a DPI change does not split click ranges");
        Check(!BatteryAnalysis.Continuous(rows[1], rows[2], BatteryAnalysis.DistanceAxis)
            && BatteryAnalysis.Continuous(rows[1], rows[2], BatteryAnalysis.ClickAxis),
            "only the distance axis treats a DPI change as an observation gap");
        Check(!BatteryAnalysis.DrainPerUnit(BatteryAnalysis.UsageRows(rows, BatteryAnalysis.DistanceAxis), BatteryAnalysis.DistanceAxis).HasValue,
            "a DPI change cannot produce a distance drain rate");
    }
    private static void CheckForecast(long now)
    {
        // 40 points down over 4 hours of 6-minute readings, so 10 %/h and a 5 h forecast at 50%.
        List<BatterySample> rows = new List<BatterySample>();
        for (int i = 0; i <= 40; i++) rows.Add(Point(now - (40 - i) * 360000L, 90 - i, i * 100, 0));
        double hours, drop;
        int steps;
        BatteryAnalysis.Discharge(rows, out hours, out drop, out steps);
        Check(Math.Abs(hours - 4) < 1e-9 && Math.Abs(drop - 40) < 1e-9 && steps == 40,
            "discharge totals the observed discharging time, drop and steps");
        double? rate = BatteryAnalysis.ForecastRate(hours, drop, steps);
        Check(rate.HasValue && Math.Abs(rate.Value - 10) < 1e-9, "hourly rate divides the observed drop by observed hours");

        List<BatterySample> brief = new List<BatterySample>();
        for (int i = 0; i <= 3; i++) brief.Add(Point(now - (3 - i) * 300000L, 60 - i, i * 100, 0));
        BatteryAnalysis.Discharge(brief, out hours, out drop, out steps);
        Check(steps == 3 && hours < BatteryAnalysis.MinForecastHours,
            "three steps inside a quarter hour still pass the quantisation guard");
        Check(!BatteryAnalysis.ForecastRate(hours, drop, steps).HasValue,
            "a quarter hour of observation must not be extrapolated into a forecast");
        Check(BatteryAnalysis.ForecastRate(BatteryAnalysis.MinForecastHours, 0, 10) == null,
            "a forecast needs a real drop, not just enough observed time");

        List<BatterySample> charged = new List<BatterySample>();
        for (int i = 0; i <= 3; i++) charged.Add(Point(now - (3 - i) * 360000L, 50 + i * 10, i * 100, 1));
        BatteryAnalysis.Discharge(charged, out hours, out drop, out steps);
        Check(hours == 0 && drop == 0 && steps == 0, "charging intervals contribute no discharge");

        List<BatterySample> cycle = new List<BatterySample>();
        cycle.Add(Point(now - 20 * 3600000L, 20, 0, 1));
        cycle.Add(Point(now - 19 * 3600000L, 60, 100, 1));
        for (int i = 0; i <= 4; i++) cycle.Add(Point(now - (4 - i) * 3600000L, 60 - i * 10, 100 + i * 1000, 0));
        Check(BatteryAnalysis.CurrentCycle(cycle).Count == 5, "the current cycle stops at the last charging sample");
        Check(BatteryAnalysis.LastChargeEndMs(cycle) == now - 19 * 3600000L, "last charge end is the last charging sample before discharge");
        cycle[cycle.Count - 1].Charging = 1;
        Check(BatteryAnalysis.LastChargeEndMs(cycle) == now - 19 * 3600000L, "a still-charging tail does not hide the previous charge end");
        Check(BatteryAnalysis.LastChargeEndMs(new List<BatterySample>()) == -1, "no charge transition reports unknown");
    }
    private static void CheckCapturedUsage()
    {
        PeripheralWear.BeginLoad();
        KeyboardProfile keys = PeripheralWear.ResolvePending(PeripheralWear.CreatePendingProfile(new IntPtr(0x701)),
            new KeyboardIdentity { Id = "key:capture", InstanceKey = "TEST\\KEY", FriendlyName = "Keyboard" });
        MouseProfile first = PeripheralMouseWear.ResolvePending(PeripheralMouseWear.CreatePendingProfile(new IntPtr(0x702)),
            new MouseIdentity { Id = "mouse:capture", InstanceKey = "TEST\\MOUSE", FriendlyName = "Mouse" });
        MouseProfile other = PeripheralMouseWear.ResolvePending(PeripheralMouseWear.CreatePendingProfile(new IntPtr(0x703)),
            new MouseIdentity { Id = "mouse:other", InstanceKey = "TEST\\OTHER", FriendlyName = "Other mouse" });
        keys.CountKey(65); first.Count(1, DateTime.Today); first.AddMovement(12.75); other.AddMovement(99);
        double oldDpi = Store.MouseDpi; Store.MouseDpi = 800;
        try
        {
            BatteryDevice mouse = new BatteryDevice { Kind = "mouse", MouseBinding = first.Id, KeyBinding = keys.Id };
            BatteryDevice keyboard = new BatteryDevice { Kind = "keyboard", MouseBinding = first.Id, KeyBinding = keys.Id };
            BatterySample sample = new BatterySample(); PeripheralBattery.CaptureUsage(mouse, sample);
            Check(sample.Keys == -1 && sample.Clicks == 1 && sample.DistanceMeters == 12.75 && sample.Dpi == 800,
                "mouse capture excludes keyboard counts and other mice's distance even with a stale cross-type binding");
            PeripheralBattery.CaptureUsage(keyboard, sample);
            Check(sample.Keys == 1 && sample.Clicks == -1 && sample.DistanceMeters == -1 && sample.Dpi == -1,
                "keyboard capture excludes mouse clicks and distance even with a stale cross-type binding");
            Store.MouseDpi = 0; PeripheralBattery.CaptureUsage(mouse, sample);
            Check(sample.Clicks == 1 && sample.DistanceMeters == -1 && sample.Dpi == -1, "unset DPI leaves distance unavailable while preserving mouse clicks");
        }
        finally { Store.MouseDpi = oldDpi; PeripheralWear.BeginLoad(); }
    }
    private static void Run()
    {
        CheckWindowedProbe();
        string root = Path.Combine(Path.GetTempPath(), "kms-battery-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            long now = BatteryAnalysis.NowMs;
            CheckUsageContinuity(now);
            CheckDeviceKinds(); CheckDistanceUsage(now); CheckDpiScale(now); CheckForecast(now); CheckCapturedUsage();
            BatteryHistoryStore store = new BatteryHistoryStore(root, true);
            BatteryDevice d = new BatteryDevice { Id = "test:设备|1", Name = "鼠标\n中文", Source = "test", Kind = "mouse", Online = true };
            store.Devices[d.Id] = d; store.SaveDevices();
            Check(store.Append(d, Point(now, 90, 0, 0)), "first point saved");
            Check(!store.Append(d, Point(now + 60000, 90, 100, 0)), "flat reading deduplicated");
            Check(store.Append(d, Point(now + 120000, 89, 1000, 0)), "level change saved immediately");
            Check(store.Append(d, Point(now + 420000, 89, 2000, 0)), "heartbeat saved with matching counter");
            Check(store.Append(d, Point(now + 480000, 89, 2010, 1)), "charging transition saved even if level unchanged");
            Check(store.Append(d, Point(now + 540000, 88, 10, 0)), "counter reset saved");
            Check(d.History[d.History.Count - 1].BreakBefore, "counter reset breaks comparison");
            BatteryHistoryStore reopened = new BatteryHistoryStore(root, true);
            Check(reopened.Devices[d.Id].Name == d.Name, "unicode/device ids roundtrip");
            Check(reopened.Devices[d.Id].History.Count == 5, "persistent samples survive restart");
            BatteryDevice recovered = reopened.Devices[d.Id]; recovered.Online = true;
            reopened.Append(recovered, Point(now + 600000, 88, 100, 0));
            Check(recovered.Last.BreakBefore, "application restart starts new observed interval");
            string id; BatterySample parsed;
            Check(BatteryHistoryStore.TryParse(BatteryHistoryStore.Serialize(d.Id, d.Last), out id, out parsed) && id == d.Id, "sample encoding roundtrip");
            Check(!BatteryHistoryStore.TryParse("nonsense", out id, out parsed), "corrupt sample skipped");
            Check(!BatteryHistoryStore.TryParse(BatteryHistoryStore.Enc("x") + "|1|101|0|0|0|", out id, out parsed), "invalid capacity rejected");
            Check(!BatteryHistoryStore.TryParse(BatteryHistoryStore.Enc("x") + "|999999999999999999999999999999|5|0|0|0|", out id, out parsed), "overflow rejected");
            List<BatterySample> rows = new List<BatterySample> {
                Point(now, 90, 0, 0), Point(now + 300000, 89, 1000, 0),
                Point(now + 600000, 88, 2000, 0), Point(now + 900000, 87, 3000, 0)
            };
            Check(Math.Abs(BatteryAnalysis.DrainPerThousand(rows, false).Value - 1) < 0.001, "percentage points per thousand uses device counters");
            rows[3].Charging = 1;
            Check(!BatteryAnalysis.DrainPerThousand(rows, false).HasValue, "charging excluded"); rows[3].Charging = 0;
            rows[3].UtcMs = now + 3600000;
            Check(!BatteryAnalysis.DrainPerThousand(rows, false).HasValue, "unobserved gap excluded"); rows[3].UtcMs = now + 900000;
            rows[3].Binding = "other";
            Check(!BatteryAnalysis.DrainPerThousand(rows, false).HasValue, "binding changes excluded");
            string csv = BatteryAnalysis.Csv(d, d.History);
            Check(csv.Contains("\"鼠标\n中文\"") && csv.Contains("未知") == false, "CSV names quoted and charge state preserved");
            BatteryDevice wire;
            d.Supported = true; d.Last = Point(now, 0, 100, -1);
            Check(BatteryProbeWorker.TryDecode(BatteryProbeWorker.Encode(d), out wire) && wire.Last.Level == 0 && wire.Last.Charging == -1, "IPC preserves valid zero and unknown charging");
            Check(!BatteryProbeWorker.TryDecode("BAT1|bad", out wire), "invalid IPC ignored");
            Dictionary<string, BatteryDevice> merged = new Dictionary<string, BatteryDevice>();
            BatteryProbeWorker.MergeProbeDevice(merged, new BatteryDevice { Id = "same", Name = "multi-interface", Kind = "mouse", Status = "unmatched" });
            BatteryProbeWorker.MergeProbeDevice(merged, new BatteryDevice { Id = "same", Name = "multi-interface", Kind = "mouse", Supported = true, Online = true, Last = Point(now, 55, 0, 0) });
            Check(merged.Count == 1 && merged["same"].Supported && merged["same"].Last.Level == 55, "multi-interface probe keeps the supported reading");
            BatteryProbeWorker.MergeProbeDevice(merged, new BatteryDevice { Id = "headset", Kind = "headset", Supported = true });
            BatteryProbeWorker.MergeProbeDevice(merged, new BatteryDevice { Id = "unknown", Supported = true });
            Check(merged.Count == 1, "battery probe publishes only mouse and keyboard devices");
            Check(BatteryProtocols.ParseKysona(new byte[] { 8,4,0,0,0,0,77,1,15,1 }).Level == 77, "VXE battery response");
            Check(BatteryProtocols.ParseKysona(new byte[] { 8,3,0,0,0,0,77,1 }) == null, "VXE status is not capacity");
            Check(BatteryProtocols.ParseKysona(new byte[] { 8,4 }) == null, "truncated VXE ignored");
            Check(BatteryProtocols.ParseCompx(new byte[] { 0x13,0x4a,1,0,2,63,0x10,0 }).Charging == 1, "Compx charge flag");
            Check(BatteryProtocols.ParseCompx(new byte[] { 0x13,5,1,0,10,3,100,0 }) == null, "receiver session ack is not battery");
            Check(BatteryProtocols.ParseBeken(new byte[] { 3,0x10,0x40,1,7 }, 0xfa60).Level == 70, "Beken model-specific scale");
            Check(BatteryProtocols.ParseBeken(new byte[] { 3,0x10,1,0,0 }, 0xfa60) == null, "Beken link status ignored");
            Check(BatteryProtocols.ParseLogi(0x1004, new byte[] { 0,2,0 }).Level == 20, "HID++ coarse levels");
            Check(BatteryProtocols.ParseLogi(0x1000, new byte[] { 0,0,3 }).Level == 100, "HID++ full charging state");
            Check(BatteryProtocols.ParseLogi(0x1001, new byte[] { 0x0f,0xdc,0 }).Level == 90, "HID++ voltage curve");
            BatteryChannel unknown = new BatteryChannel { Vendor = 0xffff, Product = 1, Page = 0xff02, Usage = 2, Name = "Wireless test", Instance = "TEST" };
            Check(!Array.Exists(BatteryProtocols.Rules, delegate(BatteryProtocols.Rule r) { return r.Matches(unknown); }), "unrecognised receiver never receives known protocol commands");
            Check(!Array.Exists(BatteryProtocols.Rules, delegate(BatteryProtocols.Rule r) { return r.Matches(new BatteryChannel { Vendor = 0x0c45, Product = 0xfefe, Page = 1, Usage = 6 }); }), "standard typing collection never mistaken for SONiX channel");
            foreach (Size size in new Size[] { new Size(1072,724), new Size(1608,1000), new Size(1876,1000), new Size(911,485) })
            {
                float scale = size.Width == 1608 ? 1.5f : size.Width == 1876 ? 1.75f : 1;
                float bottom = LayoutFrame.ContentBottom(size.Height, scale) - 4;
                BatteryPageLayout l = BatteryPageLayout.Compute(24, LayoutFrame.Cw(size.Width, scale), 104, bottom);
                Check(l.Card.Bottom <= bottom + 0.1f && l.Card.Height >= 0, "card respects footer at " + size);
                if (l.Card.Height >= 196) Check(l.Plot.Bottom < l.Card.Bottom && l.Plot.Y > l.Card.Y + 130, "plot respects summary and footer at " + size);
                if (l.Compact) Check(l.Kpis.IsEmpty, "compact layout drops the KPI row at " + size);
                else Check(l.Kpis.Width >= 300 && l.Kpis.Height >= 40 && l.Kpis.Bottom <= l.Plot.Y
                    && l.Kpis.X >= l.Card.X && l.Kpis.Right <= l.Card.Right, "KPI row sits inside the card above the plot at " + size);
            }
            Store.DataDirectory = root;
            File.WriteAllText(Path.Combine(root, "stats.txt"), "test", new System.Text.UTF8Encoding(false));
            PeripheralBattery.Bind(d.Id, "mouse:test", false);
            BatteryDevice bound = PeripheralBattery.Snapshot().Find(delegate(BatteryDevice row) { return row.Id == d.Id; });
            Check(bound != null && bound.MouseBinding == "mouse:test", "counter binding persists with the device");
            PeripheralBattery.Bind(d.Id, "key:wrong", true);
            Check(PeripheralBattery.Snapshot().Find(delegate(BatteryDevice row) { return row.Id == d.Id; }).KeyBinding.Length == 0,
                "mouse rejects a keyboard binding");
            string backup = DataManagement.BackupNow();
            string monthFile = "history-" + DateTime.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".txt";
            string sidecar = Path.Combine(DataManagement.BackupFolder, Path.GetFileNameWithoutExtension(backup) + "-battery");
            Check(File.Exists(backup) && File.Exists(Path.Combine(sidecar, monthFile)), "manual backup includes battery-history sidecar");
            PeripheralBattery.Refresh();
            Check(!PeripheralBattery.Busy, "test/preview never spawns hardware query");
            Console.WriteLine("PeripheralBatteryTests: " + _checks + " checks");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
