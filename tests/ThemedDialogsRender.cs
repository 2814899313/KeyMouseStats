using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>
/// 继承 ThemedDialog 的设置类对话框离屏渲染:同一批窗口分别按默认深色主题与浅色主题各出一张,
/// 用来确认「配色一律跟 ArtTheme」这条规则在每个对话框里都真的落地了。
/// </summary>
internal static class ThemedDialogsRender
{
    static int checks;
    static readonly List<string> failures = new List<string>();

    [STAThread]
    static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "kms-themed-render-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory("previews");
        // 与产品进程保持一致,否则原生控件(勾选框/单选框/按钮)的画法与真实运行不同。
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Store.DataDirectory = root;
        Store.History.Clear();
        Store.Total = new Counters();
        Store.RollDay(DateTime.Today);
        Store.Today.Keys = 6388;
        Store.Today.Clicks = 1764;
        Store.Today.ActiveSeconds = 8110;
        try
        {
            foreach (int themeId in new[] { 0, 1 })
            {
                Store.ThemeId = themeId;
                string suffix = themeId == 0 ? "midnight" : "cream";
                Render(suffix, "data-settings", delegate { return new DataSettingsDialog(); });
                Render(suffix, "wellbeing", delegate { return new WellbeingSettingsDialog(); });
                Render(suffix, "activity", delegate { return new ActivitySettings(); });
                Render(suffix, "session", delegate { return new SessionDetails(); });
                Render(suffix, "shortcut", delegate { return new ShortcutSavingsSettings(); });
                Render(suffix, "range", delegate { return new RangePickerDialog(DateTime.Today.AddDays(-7), DateTime.Today); });
                Render(suffix, "distance", delegate { return new DistanceSettings(new RawMouseInput()); });
                Render(suffix, "app-category", delegate { return new AppCategoryDialog(SampleRow()); });
                Render(suffix, "notice", delegate { return new NikkiNotice("这是一条用于渲染检查的提示正文。", "提示", MessageBoxButtons.OK); });
            }
            Check(failures.Count == 0, "dialogs rendered: " + string.Join(", ", failures.ToArray()));
            Console.WriteLine("ThemedDialogsRender: " + checks + " checks; previews/themed-*.png written");
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    static void Check(bool ok, string message)
    {
        checks++;
        if (!ok) throw new Exception(message);
    }

    static AppActivity.Row SampleRow()
    {
        AppActivity.Row row = new AppActivity.Row();
        row.Id = "sample";
        row.Name = "示例应用";
        row.Detail = "sample.exe";
        row.ProcessPath = @"C:\Sample\sample.exe";
        row.Keys = 1280;
        row.Clicks = 340;
        row.Wheel = 96;
        row.ActiveSeconds = 3600;
        row.Category = 0;
        return row;
    }

    static void Render(string suffix, string name, Func<Form> factory)
    {
        try
        {
            using (Form dialog = factory())
            {
                dialog.StartPosition = FormStartPosition.Manual;
                dialog.Location = new Point(-32000, -32000);
                dialog.ShowInTaskbar = false;
                dialog.Show();
                Application.DoEvents();
                Application.DoEvents();
                int width = Math.Max(1, dialog.Width);
                int height = Math.Max(1, dialog.Height);
                using (Bitmap bitmap = new Bitmap(width, height))
                {
                    dialog.DrawToBitmap(bitmap, new Rectangle(0, 0, width, height));
                    bitmap.Save("previews/themed-" + name + "-" + suffix + ".png", ImageFormat.Png);
                }
                dialog.Close();
                Application.DoEvents();
            }
            checks++;
        }
        catch (Exception error)
        {
            failures.Add(name + "/" + suffix + ": " + error.Message);
        }
    }
}
