using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>
/// 偏好设置中心五个分组的离屏渲染冒烟：临时数据目录、合成历史，不读取真实存档。
/// 100% 与 150% 各出一套，确认布局与自绘控件都跟着比例走。
/// </summary>
internal static class PreferencesRender
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [STAThread]
    private static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "kms-prefs-render-" + Guid.NewGuid().ToString("N"));
        string output = Path.Combine(Environment.CurrentDirectory, "previews");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(output);
        try
        {
            Seed(root);
            Store.DataDirectory = root;
            Render(root, output, 1f, "");
            Render(root, output, 1.5f, "-150");
            Console.WriteLine("Preferences render: previews/preferences-0..4.png written");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (Exception) { }
        }
    }

    private static void Render(string root, string output, float scale, string suffix)
    {
        PreferencesCenter.DpiScaleOverrideForTests = scale;
        try
        {
            using (PreferencesCenter dialog = new PreferencesCenter(new PreferencesHooks()))
            {
                dialog.StartPosition = FormStartPosition.Manual;
                dialog.Location = new Point(-32000, -32000);
                dialog.ShowInTaskbar = false;
                dialog.Show();
                Application.DoEvents();
                MethodInfo select = typeof(PreferencesCenter).GetMethod("SelectGroup", Private);
                for (int group = 0; group < 5; group++)
                {
                    select.Invoke(dialog, new object[] { group });
                    dialog.PerformLayout();
                    Application.DoEvents();
                    if (group == 3)
                    {
                        Label storageTotal = (Label)typeof(PreferencesCenter).GetField("_storageTotal", Private).GetValue(dialog);
                        if (storageTotal.Text.IndexOf(root, StringComparison.OrdinalIgnoreCase) < 0)
                            throw new Exception("Storage summary no longer contains the fixture path");
                        storageTotal.Text = storageTotal.Text.Replace(root, "（示例路径）");
                    }
                    using (Bitmap bitmap = new Bitmap(dialog.ClientSize.Width, dialog.ClientSize.Height))
                    {
                        dialog.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                        bitmap.Save(Path.Combine(output, "preferences-" + group + suffix + ".png"), ImageFormat.Png);
                    }
                }
                dialog.Close();
            }
        }
        finally
        {
            PreferencesCenter.DpiScaleOverrideForTests = 0f;
        }
    }

    private static void Seed(string root)
    {
        DateTime today = DateTime.Today;
        Store.History.Clear();
        Store.Total = new Counters();
        Store.Archives.Clear();
        Store.KeepDays = 0;
        Store.RollDay(today);
        for (int i = 0; i < 120; i++)
        {
            DateTime date = today.AddDays(-i);
            DayRecord day = i == 0 ? Store.Today : new DayRecord { Date = date };
            day.Keys = 1200 + i * 37;
            day.Clicks = 80 + i;
            day.KeyCounts[65] = day.Keys;
            day.ActiveSeconds = 3200;
            Store.History[date] = day;
        }
        File.WriteAllText(Path.Combine(root, "stats.txt"), new string('x', 4096));
        string year = today.AddYears(-1).Year.ToString("0000");
        Directory.CreateDirectory(Path.Combine(root, year));
        File.WriteAllText(Path.Combine(root, year, year + "-01.txt"), new string('y', 2048));
        File.WriteAllText(Path.Combine(root, "medal-ledger-v1.txt"), "# ledger\nm=23|1|1|2026-01-01|||\n");
    }
}
