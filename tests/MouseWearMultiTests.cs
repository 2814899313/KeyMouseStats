// ============================================================================
//  tests/MouseWearMultiTests.cs  ·  v3.4.1 多鼠标档案/迁移/聚合
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using KeyMouseStats;

internal static class MouseWearMultiTests
{
    private static int _checks;
    private static void Check(bool value, string name) { if (!value) throw new Exception(name); _checks++; }
    private static void Equal(long actual, long expected, string name)
    {
        Check(actual == expected, name + " (expected " + expected + ", got " + actual + ")");
    }
    private static string HeaderPrefix(string text, int fields)
    {
        string[] parts = text.Split('|');
        string[] prefix = new string[fields];
        Array.Copy(parts, prefix, fields);
        return string.Join("|", prefix);
    }

    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("MouseWearMultiTests", Run);
    }

    private static MouseProfile Add(string id, string alias, long ratedLeft, long ratedRight, long handle)
    {
        MouseProfile pending = PeripheralMouseWear.CreatePendingProfile(new IntPtr(handle));
        pending.Alias = alias;
        pending.RatedLeft = ratedLeft;
        pending.RatedRight = ratedRight;
        pending.Since = new DateTime(2026, 1, 1);
        MouseIdentity identity = new MouseIdentity();
        identity.Id = id;
        identity.InstanceKey = "MTEST\\" + id;
        identity.HardwareKey = "MTEST\\" + id;
        identity.DevicePath = "MTEST\\" + id;
        identity.FriendlyName = alias + " friendly";
        MouseProfile profile = PeripheralMouseWear.ResolvePending(pending, identity);
        profile.Alias = alias;
        profile.RatedLeft = ratedLeft;
        profile.RatedRight = ratedRight;
        profile.Since = new DateTime(2026, 1, 1);
        profile.Seeded = true;
        return profile;
    }

    private static void Clicks(MouseProfile p, DateTime day, int left, int right, int middle, int x)
    {
        for (int i = 0; i < left; i++) PeripheralMouseWear.CountClick(p, 1, day);
        for (int i = 0; i < right; i++) PeripheralMouseWear.CountClick(p, 2, day);
        for (int i = 0; i < middle; i++) PeripheralMouseWear.CountClick(p, 3, day);
        for (int i = 0; i < x; i++) PeripheralMouseWear.CountClick(p, 4, day);
    }

    private static void Run()
    {
        ProfilesAndAggregate();
        ResetIsolation();
        Persistence();
        Legacy();
        Days();
        Seeding();
        Distances();
        DeviceDpi();
        DpiCompatibility();
        DpiLifecycle();
        DpiStore();
        Console.WriteLine("MouseWearMultiTests: " + _checks + " 项断言通过");
    }

    private static void ProfilesAndAggregate()
    {
        PeripheralMouseWear.BeginLoad();
        MouseProfile home = Add("mouse:first", "家里", 100, 100, 0x401);
        MouseProfile office = Add("mouse:second", "公司", 100, 100, 0x402);
        Clicks(home, DateTime.Today, 60, 30, 5, 2);
        Clicks(office, DateTime.Today, 20, 10, 1, 1);
        Equal(home.Read(1), 60, "第一只鼠标左键");
        Equal(office.Read(2), 10, "第二只鼠标右键");
        MouseWearSnapshot all = MouseWearSnapshot.CaptureAggregate();
        Equal(all.WorstLeft == 0 ? 0 : 1, 1, "聚合最高左键存在");
        Check(Math.Abs(all.WorstLeft - 0.6) < 0.0001, "聚合最高左键取单设备 60%");
        Check(all.WorstLeftSource == "家里", "聚合最高左键来源");
        Equal(all.Left, 60, "聚合展示最高设备的计数");
        Equal(all.Middle, 6, "聚合中键合计");
        Check(all.Contributions != null && all.Contributions.Count == 2, "聚合设备贡献");
        MouseWearSnapshot one = MouseWearSnapshot.Capture(home.Id);
        Equal(one.Left, 60, "单设备快照左键");
        Equal(one.Days[6], 97, "单设备近 7 天最后一天");
    }

    private static void ResetIsolation()
    {
        PeripheralMouseWear.BeginLoad();
        MouseProfile first = Add("mouse:first", "家里", 100, 100, 0x411);
        MouseProfile second = Add("mouse:second", "公司", 100, 100, 0x412);
        Clicks(first, DateTime.Today, 10, 5, 0, 0);
        Clicks(second, DateTime.Today, 8, 4, 0, 0);
        PeripheralMouseWear.Reset(first.Id, new DateTime(2026, 2, 2));
        Equal(first.Read(1), 0, "重置第一只鼠标");
        Equal(second.Read(1), 8, "第二只鼠标不受影响");
        Check(first.Since == new DateTime(2026, 2, 2), "重置起始日期");
        long[] resetDays = new long[7];
        first.CopyDaysTo(resetDays);
        Equal(resetDays[6], 0, "重置清空近 7 天");
    }

    private static void Persistence()
    {
        PeripheralMouseWear.BeginLoad();
        MouseProfile first = Add("mouse:first", "键盘旁", 50000000, 60000000, 0x421);
        MouseProfile second = Add("mouse:second", "包里", 70000000, 80000000, 0x422);
        first.Since = new DateTime(2025, 5, 1);
        second.Since = new DateTime(2025, 6, 1);
        Clicks(second, DateTime.Today, 7, 3, 2, 1);
        StringBuilder sb = new StringBuilder();
        PeripheralMouseWear.Append(sb);
        List<string> headers = new List<string>();
        List<string> buttons = new List<string>();
        List<string> days = new List<string>();
        string[] lines = sb.ToString().Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("mouse_v1=")) headers.Add(lines[i].Substring(9));
            else if (lines[i].StartsWith("mouse_buttons_v1=")) buttons.Add(lines[i].Substring(17));
            else if (lines[i].StartsWith("mouse_days_v1=")) days.Add(lines[i].Substring(14));
        }
        Check(headers.Count == 2 && buttons.Count == 2 && days.Count == 2, "多鼠标行数");
        PeripheralMouseWear.BeginLoad();
        PeripheralMouseWear.LoadRaw("", 0, 0, DateTime.MinValue, "0|0|0|0", true, headers, buttons, days);
        MouseProfile restored = PeripheralMouseWear.Find("mouse:second");
        Check(restored != null, "第二只鼠标回读");
        Equal(restored.Read(1), 7, "第二只鼠标左键回读");
        Equal(restored.Read(4), 1, "第二只鼠标侧键回读");
        Check(restored.RatedLeft == 70000000 && restored.Since == new DateTime(2025, 6, 1), "第二只鼠标配置回读");
        long[] restoredDays = new long[7];
        restored.CopyDaysTo(restoredDays);
        Check(restoredDays[6] == 13, "第二只鼠标近 7 天回读");
    }

    private static void Legacy()
    {
        PeripheralMouseWear.ResetForTest();
        PeripheralWear.MouseName = "旧鼠标";
        PeripheralWear.MouseRatedLeft = 50000000;
        PeripheralWear.MouseRatedRight = 40000000;
        PeripheralWear.MouseSince = new DateTime(2024, 1, 1);
        PeripheralWear.CountClick(1);
        PeripheralWear.CountClick(2);
        PeripheralWear.CountClick(2);
        string profile = PeripheralWear.EncodeProfile();
        string mouse = PeripheralWear.EncodeMouse();
        PeripheralWear.BeginLoad();
        PeripheralWear.LoadRaw(profile, "", mouse, false, true);
        MouseProfile legacy = PeripheralMouseWear.Find(PeripheralMouseWear.LegacyId);
        Check(legacy != null && legacy.Legacy, "旧版单鼠标成为 legacy");
        Equal(legacy.Read(1), 1, "legacy 左键保留");
        Equal(legacy.Read(2), 2, "legacy 右键保留");
        MouseProfile target = Add("mouse:new", "新鼠标", 50000000, 50000000, 0x431);
        Check(PeripheralMouseWear.MergeLegacyInto(target.Id), "legacy 可归入当前鼠标");
        Equal(target.Read(1), 1, "归并后左键保留");
        Equal(target.Read(2), 2, "归并后右键保留");
        Check(PeripheralMouseWear.Find(PeripheralMouseWear.LegacyId) == null, "归并后 legacy 移除");
    }

    private static void Days()
    {
        PeripheralMouseWear.BeginLoad();
        MouseProfile home = Add("mouse:first", "家里", 100, 100, 0x441);
        Clicks(home, DateTime.Today.AddDays(-2), 4, 2, 0, 0);
        Clicks(home, DateTime.Today.AddDays(-1), 6, 3, 0, 0);
        Clicks(home, DateTime.Today, 2, 1, 0, 0);
        MouseWearSnapshot snapshot = MouseWearSnapshot.Capture(home.Id);
        Equal(snapshot.Days[6], 3, "近 7 天最后一天");
        Equal(snapshot.Days[5], 9, "近 7 天前一天");
        Equal(snapshot.Days[4], 6, "近 7 天前两天");
    }

    private static void Seeding()
    {
        PeripheralWear.BeginLoad();
        List<DayRecord> history = new List<DayRecord>();
        DayRecord day = new DayRecord();
        day.Date = new DateTime(2025, 3, 4);
        day.Left = 10; day.Right = 6; day.Middle = 2; day.XButtons = 1;
        history.Add(day);
        Counters total = new Counters();
        total.Left = 12; total.Right = 7; total.Middle = 2; total.XButtons = 1;
        PeripheralWear.LoadRaw("", "", "", false, false);
        PeripheralPrewearSeed(history, total);
        MouseProfile legacy = PeripheralMouseWear.Find(PeripheralMouseWear.LegacyId);
        Check(legacy != null && legacy.Legacy, "历史鼠标升级为 legacy");
        Equal(legacy.Read(1), 12, "历史左键取 Total 较大值");
        Equal(legacy.Read(2), 7, "历史右键取 Total 较大值");
        Check(PeripheralMouseWear.Find(PeripheralMouseWear.LegacyId) != null, "历史 legacy 保留");
    }

    private static void PeripheralPrewearSeed(List<DayRecord> history, Counters total)
    {
        PeripheralMouseWear.EnsureSeeded(history, total);
    }
    private static void Distances()
    {
        PeripheralMouseWear.BeginLoad();
        MouseProfile first = Add("mouse:distance1", "家里", 100, 100, 0x451);
        MouseProfile second = Add("mouse:distance2", "公司", 100, 100, 0x452);
        Check(first.TotalMoveMeters == -1, "旧鼠标档案的距离标为未记录");
        first.AddMovement(0.0254); first.AddMovement(2.5); second.AddMovement(10);
        Check(Math.Abs(first.TotalMoveMeters - 2.5254) < 0.000001 && second.TotalMoveMeters == 10, "每只鼠标独立累计距离且保留精度");
        first.AddMovement(double.NaN); first.AddMovement(double.PositiveInfinity); first.AddMovement(-1);
        Check(Math.Abs(first.TotalMoveMeters - 2.5254) < 0.000001, "无效位移不污染距离");
        MouseProfile restored = MouseProfile.DecodeHeader(first.EncodeHeader());
        Check(Math.Abs(restored.TotalMoveMeters - 2.5254) < 0.000001, "鼠标距离随档案往返保存");
        string current = first.EncodeHeader();
        restored = MouseProfile.DecodeHeader(HeaderPrefix(current, 13));
        Check(Math.Abs(restored.TotalMoveMeters - 2.5254) < 0.000001 && restored.Dpi == 0,
            "兼容旧版十三字段档案并保留距离、不给设备伪造 DPI");
        restored = MouseProfile.DecodeHeader(HeaderPrefix(current, 12));
        Check(restored.TotalMoveMeters == -1, "兼容十二字段旧档案且不伪造距离");
        MouseProfile pending = PeripheralMouseWear.CreatePendingProfile(new IntPtr(0x453)); pending.AddMovement(0.5);
        MouseProfile merged = PeripheralMouseWear.ResolvePending(pending, new MouseIdentity {
            Id = first.Id, InstanceKey = first.InstanceKey, HardwareKey = first.HardwareKey, FriendlyName = "家里" });
        Check(merged == first && Math.Abs(first.TotalMoveMeters - 3.0254) < 0.000001, "设备身份解析后保留待识别阶段的距离");
        PeripheralMouseWear.ResolvePending(pending, new MouseIdentity {
            Id = first.Id, InstanceKey = first.InstanceKey, HardwareKey = first.HardwareKey, FriendlyName = "家里" });
        Check(Math.Abs(first.TotalMoveMeters - 3.0254) < 0.000001, "重复身份回调不会重复归并移动距离");
        PeripheralMouseWear.Reset(first.Id, DateTime.Today);
        Check(first.TotalMoveMeters == -1 && second.TotalMoveMeters == 10, "重置单只鼠标距离不影响其它鼠标");
    }

    private static void DeviceDpi()
    {
        double previousGlobal = Store.MouseDpi;
        try
        {
            PeripheralMouseWear.BeginLoad();
            MouseProfile first = Add("mouse:dpi-first", "家里", 100, 100, 0x461);
            MouseProfile second = Add("mouse:dpi-second", "公司", 100, 100, 0x462);
            Store.MouseDpi = 1600;

            Check(first.Dpi == 0 && !first.UsesLegacyDpi && first.EffectiveDpi(Store.MouseDpi) == 0,
                "新设备未校准时不会继承旧全局 DPI");
            Check(PeripheralMouseWear.SetDpi(first.Id, 800.125)
                && PeripheralMouseWear.SetDpi(second.Id, 3200), "可分别设置两只鼠标的 DPI");
            Check(first.EffectiveDpi(Store.MouseDpi) == 800.125 && second.EffectiveDpi(Store.MouseDpi) == 3200,
                "设备 DPI 覆盖全局值且彼此隔离");
            foreach (double invalid in new double[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1, .5, 1000001 })
                Check(!PeripheralMouseWear.SetDpi(first.Id, invalid) && first.Dpi == 800.125,
                    "拒绝无效 DPI 且不丢失已有校准 " + invalid);

            StringBuilder encoded = new StringBuilder();
            PeripheralMouseWear.Append(encoded);
            List<string> headers = new List<string>();
            string[] lines = encoded.ToString().Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].StartsWith("mouse_v1=")) headers.Add(lines[i].Substring(9));
            PeripheralMouseWear.BeginLoad();
            PeripheralMouseWear.LoadRaw("", 0, 0, DateTime.MinValue, "0|0|0|0", true,
                headers, null, null);
            first = PeripheralMouseWear.Find("mouse:dpi-first");
            second = PeripheralMouseWear.Find("mouse:dpi-second");
            Check(first != null && second != null && first.Dpi == 800.125 && second.Dpi == 3200,
                "设备 DPI 随 mouse_v1 编码并独立回读");
            Check(Store.MouseDpi == 1600, "读取设备 DPI 不覆盖旧全局 DPI");
            Check(PeripheralMouseWear.SetDpi(first.Id, 0) && first.Dpi == 0
                && !first.UsesLegacyDpi && first.EffectiveDpi(Store.MouseDpi) == 0,
                "清除设备 DPI 会停止校准而不会误用全局值");
            MouseProfile cleared = MouseProfile.DecodeHeader(first.EncodeHeader());
            Check(cleared.Dpi == 0 && !cleared.UsesLegacyDpi && cleared.EffectiveDpi(Store.MouseDpi) == 0,
                "未校准状态往返保存后仍不借用全局设置");
        }
        finally
        {
            Store.MouseDpi = previousGlobal;
            PeripheralMouseWear.BeginLoad();
        }
    }

    private static void DpiCompatibility()
    {
        MouseProfile source = new MouseProfile { Id = "mouse:old-dpi" };
        source.AddMovement(12.75);
        string header = source.EncodeHeader();
        Check(header.Split('|').Length == 14, "DPI 只追加为第十四字段");
        foreach (int count in new int[] { 12, 13 })
        {
            MouseProfile old = MouseProfile.DecodeHeader(HeaderPrefix(header, count));
            Check(old.Dpi == 0 && old.UsesLegacyDpi && old.EffectiveDpi(1600) == 1600,
                count + " 字段旧档案保留全局兼容语义而不伪造独立校准");
            MouseProfile copy = MouseProfile.DecodeHeader(old.EncodeHeader());
            Check(copy.UsesLegacyDpi && copy.Dpi == 0 && copy.EffectiveDpi(3200) == 3200,
                "旧档案保存后仍沿用调用时的全局值");
            Check(copy.TotalMoveMeters == (count == 12 ? -1 : 12.75), "旧档案米数不因校准模型迁移而重算");
            Check(old.EffectiveDpi(0) == 0 && old.EffectiveDpi(double.NaN) == 0
                && old.EffectiveDpi(double.PositiveInfinity) == 0, "无效全局 DPI 不被兼容模式采用");
            old.Dpi = 800;
            Check(!old.UsesLegacyDpi && old.EffectiveDpi(1600) == 800, "编辑旧档案后转为设备独立 DPI");
            old.Dpi = 0;
            Check(!old.UsesLegacyDpi && old.EffectiveDpi(1600) == 0, "显式未设置与旧档案缺字段有不同含义");
        }

        foreach (string invalid in new string[] { "", "bad", "NaN", "Infinity", "-Infinity", "-2", "0.5", "1000001" })
        {
            MouseProfile copy = MouseProfile.DecodeHeader(HeaderPrefix(header, 13) + "|" + invalid);
            Check(copy != null && copy.Dpi == 0 && !copy.UsesLegacyDpi && copy.EffectiveDpi(1600) == 0
                && copy.TotalMoveMeters == 12.75, "损坏 DPI 按未校准处理且保留米数: " + invalid);
        }
        foreach (double valid in new double[] { 1, 800.123456789, 1000000 })
        {
            source.Dpi = valid;
            MouseProfile copy = MouseProfile.DecodeHeader(source.EncodeHeader() + "|future");
            Check(copy.Dpi == valid && !copy.UsesLegacyDpi && copy.TotalMoveMeters == 12.75,
                "DPI 范围边界、小数精度与后续可选字段兼容 " + valid);
        }
        source.Dpi = double.NaN;
        Check(source.Dpi == 0 && !source.UsesLegacyDpi, "直接赋值也不会保存非有限 DPI");
        CultureInfo previousCulture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
            source.Dpi = 800.125;
            MouseProfile copy = MouseProfile.DecodeHeader(source.EncodeHeader());
            Check(source.EncodeHeader().EndsWith("|12.75|800.125") && copy.Dpi == 800.125,
                "DPI 与距离编码不依赖系统小数分隔符");
        }
        finally { Thread.CurrentThread.CurrentCulture = previousCulture; }
    }

    private static void DpiLifecycle()
    {
        PeripheralMouseWear.BeginLoad();
        MouseProfile first = Add("mouse:dpi-reconnect", "家里", 100, 100, 0x471);
        MouseProfile second = Add("mouse:dpi-other", "公司", 100, 100, 0x472);
        PeripheralMouseWear.SetDpi(first.Id, 800); PeripheralMouseWear.SetDpi(second.Id, 3200);
        first.AddMovement(10); second.AddMovement(20);
        MouseProfile pending = PeripheralMouseWear.CreatePendingProfile(new IntPtr(0x473));
        Check(!PeripheralMouseWear.SetDpi(pending.Id, 6400), "识别中的档案不能被设置 DPI");
        pending.AddMovement(2);
        MouseProfile reconnected = PeripheralMouseWear.ResolvePending(pending, new MouseIdentity {
            Id = first.Id, InstanceKey = first.InstanceKey, HardwareKey = first.HardwareKey, FriendlyName = "家里" });
        Check(reconnected == first && first.Dpi == 800 && first.TotalMoveMeters == 12 && second.Dpi == 3200,
            "重连合并只转移既有米数并保留目标设备校准");
        PeripheralMouseWear.Reset(first.Id, DateTime.Today);
        Check(first.Dpi == 800 && first.TotalMoveMeters == -1 && second.Dpi == 3200 && second.TotalMoveMeters == 20,
            "重置统计保留设备校准且不影响其它鼠标");
        Check(!PeripheralMouseWear.SetDpi("missing", 800)
            && !PeripheralMouseWear.SetDpi(PeripheralMouseWear.UnknownProfile.Id, 800), "不存在和未知聚合鼠标拒绝独立 DPI");

        PeripheralMouseWear.LoadRaw("旧鼠标", 100, 100, DateTime.Today, "1|0|0|0", true, null, null, null);
        Check(!PeripheralMouseWear.SetDpi(PeripheralMouseWear.LegacyId, 800), "旧版聚合档案不能伪装成已识别设备");
        first = Add("mouse:dpi-merge", "当前", 100, 100, 0x474);
        PeripheralMouseWear.SetDpi(first.Id, 1600);
        Check(PeripheralMouseWear.MergeLegacyInto(first.Id) && first.Dpi == 1600 && first.TotalMoveMeters == -1,
            "合并旧版计数不借用校准或编造移动距离");
        PeripheralMouseWear.ResetForTest();
        Check(!PeripheralMouseWear.SetDpi(PeripheralMouseWear.PrimaryMouse.Id, 800), "无硬件身份的默认占位档案拒绝校准");
        PeripheralMouseWear.BeginLoad();
    }

    private static void DpiStore()
    {
        double previousDpi = Store.MouseDpi;
        string root = Path.Combine(Path.GetTempPath(), "kms-mouse-dpi-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Store.DataDirectory = root;
        try
        {
            MouseProfile old = new MouseProfile { Id = "mouse:stored-old", InstanceKey = "TEST\\STORED-OLD" };
            old.AddMovement(12.75);
            string date = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string path = Path.Combine(root, "stats.txt");
            File.WriteAllText(path, "format=13\nkeep_days=0\nmouse_dpi=1600\nmouse_v1="
                + HeaderPrefix(old.EncodeHeader(), 13) + "\ntotal_move=1920\ntotal_move_m=12.75\n[day=" + date
                + "]\nmove=1920\nmove_m=12.75\n", Encoding.UTF8);
            Store.Load();
            old = PeripheralMouseWear.Find(old.Id);
            Check(!Store.LoadFailed && old != null && old.UsesLegacyDpi && old.Dpi == 0
                && old.EffectiveDpi(Store.MouseDpi) == 1600, "Store.Load 兼容旧全局 DPI 和十三字段设备档案");
            Check(Store.MouseDpi == 1600 && Store.Today.MovePx == 1920 && Store.Today.MoveMeters == 12.75
                && Store.Total.MoveMeters == 12.75 && old.TotalMoveMeters == 12.75, "旧路程保持像素与米数各自口径");

            MouseProfile first = Add("mouse:stored-first", "家里", 100, 100, 0x481);
            MouseProfile second = Add("mouse:stored-second", "公司", 100, 100, 0x482);
            PeripheralMouseWear.SetDpi(first.Id, 800.125); PeripheralMouseWear.SetDpi(second.Id, 3200);
            first.AddMovement(2.5); second.AddMovement(5);
            Store.Save();
            Store.Parsed parsed = Store.ParseText(File.ReadAllText(path, Encoding.UTF8));
            Check(parsed.MouseProfiles.Count == 3 && parsed.HasMouseDpi && parsed.MouseDpi == 1600,
                "Store.Save 同时持久化每设备 DPI 与原全局 DPI");
            Store.MouseDpi = 0; PeripheralMouseWear.BeginLoad(); Store.Load();
            first = PeripheralMouseWear.Find(first.Id); second = PeripheralMouseWear.Find(second.Id);
            old = PeripheralMouseWear.Find(old.Id);
            Check(first.Dpi == 800.125 && second.Dpi == 3200 && old.UsesLegacyDpi && Store.MouseDpi == 1600,
                "Store.Save/Load 保留独立校准与旧兼容标记");
            Check(first.TotalMoveMeters == 2.5 && second.TotalMoveMeters == 5 && old.TotalMoveMeters == 12.75
                && Store.Total.MoveMeters == 12.75, "保存校准不重算、不分配全局历史路程");
            PeripheralMouseWear.SetDpi(old.Id, 6400);
            Check(!old.UsesLegacyDpi && old.Dpi == 6400 && old.TotalMoveMeters == 12.75,
                "旧设备可编辑为独立 DPI 且历史米数不变");
            MouseProfile imported = new MouseProfile { Id = first.Id, Dpi = 10000 };
            Store.ApplyParsed(Store.ParseText("mouse_dpi=400\nmouse_v1=" + imported.EncodeHeader()
                + "\n[day=" + date + "]\nkeys=1\n"), true, false);
            Check(PeripheralMouseWear.Find(first.Id) == first && first.Dpi == 800.125 && old.Dpi == 6400,
                "跨机器替换导入仍不覆盖本机硬件 DPI");
        }
        finally
        {
            Store.MouseDpi = previousDpi;
            // Keep Store redirected until this test process exits; restoring the real
            // directory would leave its write permission armed by the redirect flag.
            PeripheralMouseWear.BeginLoad();
            foreach (string name in new string[] { "stats.txt", "stats.txt.tmp", "stats.txt.bak" })
            {
                string ownedFile = Path.Combine(root, name);
                if (File.Exists(ownedFile)) File.Delete(ownedFile);
            }
            Directory.Delete(root);
        }
    }
}
