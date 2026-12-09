using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using KeyMouseStats;

internal static class PeripheralBatteryRender
{
    private static readonly BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Set(object o, string name, object value) { o.GetType().GetField(name, Hidden).SetValue(o, value); }
    [STAThread]
    private static void Main()
    { Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("PeripheralBatteryRender", Run); }
    private static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "kms-battery-render-" + Guid.NewGuid().ToString("N"));
        string output = Environment.GetEnvironmentVariable("CLICKHEAT_PREVIEW_DIR"); if (string.IsNullOrEmpty(output)) output = "previews";
        Directory.CreateDirectory(root); Directory.CreateDirectory(output);
        Store.DataDirectory = root; Store.DailyReportDay = DateTime.Today; Store.ThemeId = 0; Store.MouseDpi = 800;
        BatteryHistoryStore store = new BatteryHistoryStore(root, true);
        BatteryDevice mouse = new BatteryDevice { Id = "render:mouse", Name = "无线鼠标 · 2.4G", Kind = "mouse", Source = "VXE / ATK / Compx", Supported = true, Online = true, MouseBinding = "mouse:test" };
        BatteryDevice keys = new BatteryDevice { Id = "render:keys", Name = "无线键盘 · 2.4G", Kind = "keyboard", Source = "Compx 键盘", Supported = true, Online = true, KeyBinding = "key:test" };
        BatteryDevice reconnect = new BatteryDevice { Id = "render:reconnect", Name = "无线鼠标 · 休眠重连", Kind = "mouse", Source = "VXE / ATK / Compx", Supported = true, Online = true, MouseBinding = "mouse:test" };
        store.Devices[mouse.Id] = mouse; store.Devices[keys.Id] = keys; store.Devices[reconnect.Id] = reconnect; store.SaveDevices();
        long start = BatteryAnalysis.NowMs - 8L * 3600000;
        for (int i = 0; i <= 96; i++)
        {
            store.Append(mouse, new BatterySample { UtcMs = start + i * 300000, Level = i < 25 ? 88 - i / 4 : i < 37 ? 82 + (i - 25) : 94 - (i - 37) / 3, Charging = i >= 25 && i < 37 ? 1 : 0, Clicks = i * 270, DistanceMeters = i * 12.75, Binding = "mouse:test", BreakBefore = i == 55 });
            store.Append(keys, new BatterySample { UtcMs = start + i * 300000, Level = 68 - i / 12, Charging = 0, Keys = i * 450, Binding = "key:test" });
        }
        long recent = BatteryAnalysis.NowMs - 2400000;
        for (int i = 0; i < 6; i++)
            store.Append(reconnect, new BatterySample { UtcMs = recent + new long[] { 0, 300000, 600000, 900000, 2100000, 2400000 }[i],
                Level = new int[] { 50, 50, 45, 45, 44, 43 }[i], Clicks = 10000 + i * 700, Charging = 0,
                Binding = "mouse:test", BreakBefore = i == 3 || i == 4 });
        try
        {
            using (Dashboard form = new Dashboard())
            {
                form.ShowInTaskbar = false; form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-20000,-20000);
                form.Show(); Application.DoEvents();
                Set(form, "_tab", Enum.ToObject(typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 3));
                typeof(Dashboard).GetMethod("ApplyChip", Hidden).Invoke(form, new object[] { Dashboard.KeySubviewHealthChipId });
                Set(form, "_batterySelected", mouse.Id);
                List<BatteryDevice> snapshots = (List<BatteryDevice>)typeof(Dashboard).GetField("_batteryDevices", Hidden).GetValue(form);
                foreach (BatteryDevice d in snapshots) { d.Online = true; d.Supported = true; d.Status = "使用中"; }
                Draw(form, output, "battery-time-100", 1072,724,1);
                Set(form, "_batteryAxis", 1); Draw(form, output, "battery-clicks-100",1072,724,1);
                Set(form, "_batteryAxis", BatteryAnalysis.DistanceAxis); Draw(form, output, "battery-distance-100",1072,724,1);
                Set(form, "_batteryAxis", BatteryAnalysis.KeyAxis); Draw(form, output, "battery-mouse-axis-fallback",1072,724,1);
                if ((int)typeof(Dashboard).GetField("_batteryAxis", Hidden).GetValue(form) != BatteryAnalysis.TimeAxis)
                    throw new Exception("Mouse must reject a keyboard axis after switching devices");
                Set(form, "_batteryAxis", 0); Draw(form, output, "battery-time-150",1608,1000,1.5f);
                Draw(form, output, "battery-time-175",1876,1000,1.75f);
                Draw(form, output, "battery-2k",2560,1528,1.5f);
                Set(form, "_batteryFullScale", true); Draw(form, output, "battery-full-scale-100",1072,724,1);
                Set(form, "_batteryFullScale", false);
                Draw(form, output, "battery-small",911,485,1);
                Set(form, "_batterySelected", reconnect.Id); Set(form, "_batteryAxis", 1); Draw(form, output, "battery-reconnect-clicks-100",1072,724,1);
                Set(form, "_batteryAxis", 0); Draw(form, output, "battery-reconnect-time-100",1072,724,1);
                Store.MouseDpi = 0; Set(form, "_batteryAxis", BatteryAnalysis.DistanceAxis); Draw(form, output, "battery-distance-unavailable",1072,724,1); Store.MouseDpi = 800;
                Set(form, "_batterySelected", keys.Id); Set(form, "_batteryAxis", BatteryAnalysis.DistanceAxis); Draw(form, output, "battery-keyboard-axis-fallback",1072,724,1);
                Set(form, "_batterySelected", keys.Id); Set(form, "_batteryAxis", 2); Draw(form, output, "battery-keys-100",1072,724,1);
                Store.ThemeId = 1; Draw(form, output, "battery-light",1072,724,1);
                snapshots.Clear(); Draw(form, output, "battery-empty",1072,724,1);
                form.Hide();
            }
            Console.WriteLine("Peripheral battery previews written");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    private static void Draw(Dashboard form, string output, string name, int width, int height, float scale)
    {
        Set(form, "_s", scale); form.MinimumSize = Size.Empty; form.ClientSize = new Size(width,height);
        Set(form, "_paintedTheme", Store.ThemeId); Set(form, "_themeScrim", Color.Empty);
        Set(form, "_sceneCacheValid", false);
        using (Bitmap b = new Bitmap(width,height)) using (Graphics g = Graphics.FromImage(b))
        {
            typeof(Dashboard).GetMethod("OnPaint", Hidden).Invoke(form,new object[] { new PaintEventArgs(g,new Rectangle(0,0,width,height)) });
            b.Save(Path.Combine(output,name + ".png"),ImageFormat.Png);
        }
        List<int> ids = (List<int>)typeof(Dashboard).GetField("_chipIds", Hidden).GetValue(form);
        if (ids.Contains(Dashboard.HealthKeyboardEditChipId) || ids.Contains(Dashboard.HealthResetConfirmChipId)) throw new Exception("Old wear controls remain visible");
        BatteryDevice selected = (BatteryDevice)typeof(Dashboard).GetMethod("SelectedBattery", Hidden).Invoke(form, null);
        if (selected != null && ids.Contains(Dashboard.BatteryAxisBase))
        {
            bool mouse = selected.Kind == "mouse";
            if (ids.Contains(Dashboard.BatteryAxisBase + BatteryAnalysis.KeyAxis) == mouse
                || ids.Contains(Dashboard.BatteryAxisBase + BatteryAnalysis.ClickAxis) != mouse
                || ids.Contains(Dashboard.BatteryAxisBase + BatteryAnalysis.DistanceAxis) != mouse)
                throw new Exception("Only the selected device's own usage axes may be visible");
        }
    }
}
