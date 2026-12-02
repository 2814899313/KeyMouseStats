using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>Offline synthetic collection only; no hooks, application Main, user store or user log.</summary>
internal static class HanziWallRender
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Set(object target, string name, object value) { target.GetType().GetField(name, Private).SetValue(target, value); }
    private static object Call(object target, string name, params object[] args) { return target.GetType().GetMethod(name, Private).Invoke(target, args); }
    [STAThread]
    private static void Main() { Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("HanziWallRender", Run); }
    private static void Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "HanziWallRender-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir); Store.DataDirectory = dir; RimeTextStats.PathOverride = Path.Combine(dir, "not-a-real-log.csv");
        string output = Environment.GetEnvironmentVariable("CLICKHEAT_PREVIEW_DIR");
        if (string.IsNullOrEmpty(output)) output = Path.Combine("previews", "hanzi-wall");
        Directory.CreateDirectory(output);
        try
        {
            List<RimeCommit> commits = new List<RimeCommit>();
            int[] counts = { 0, 1, 32, 245, 980, 13, 4, 0, 115, 19 };
            for (int i = 0; i < 1700; i++)
                if (i == 4)
                {
                    int[] increments = { 1, 9, 90, 880 }, days = { 34, 33, 27, 13 };
                    for (int tier = 0; tier < increments.Length; tier++)
                        commits.Add(new RimeCommit { Time = DateTime.Today.AddDays(-days[tier]),
                            Text = new string((char)HanziAchievementCatalog.CodePoints[i], increments[tier]) });
                }
                else if (counts[i % 10] > 0) commits.Add(new RimeCommit { Time = DateTime.Today.AddDays(-1 - i % 300), Text = new string((char)HanziAchievementCatalog.CodePoints[i], counts[i % 10]) });
            commits.Add(new RimeCommit { Time = DateTime.Today, Text = "曦澜淬龘𠮷" });
            HanziCollectionSnapshot snapshot = HanziCollectionSnapshot.Build(commits, DateTime.Today);
            using (Dashboard form = new Dashboard())
            {
                Set(form, "_hanziClosed", 1); Set(form, "_textPageMode", 1);
                Set(form, "_tab", Enum.ToObject(typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 6));
                Set(form, "_hanziSnapshot", snapshot); Set(form, "_hanziStatus", "合成夹具 · 全历史投影 · 不含用户数据");
                Call(form, "RebuildFonts"); Call(form, "RebuildHanziView", true);
                Store.ThemeId = 0; Render(form, output, "dark", new Size(1072, 724), 1);
                HanziWallLayout layout = (HanziWallLayout)form.GetType().GetField("_hanziLayout", Private).GetValue(form);
                RectangleF cell = layout.CellRect(0, 4);
                Set(form, "_mouse", new Point((int)(176 + cell.X + 18), (int)(64 + cell.Y + 20)));
                Render(form, output, "dark-tooltip", new Size(1072, 724), 1);
                Store.ThemeId = 1; Render(form, output, "light-tooltip", new Size(1072, 724), 1);
                Store.ThemeId = 0; Render(form, output, "compact-tooltip", new Size(950, 620), 1);
                Render(form, output, "dpi150-tooltip", new Size(1608, 1086), 1.5f);
                Set(form, "_mouse", new Point(-100, -100));
                Store.ThemeId = 1; Render(form, output, "light", new Size(1072, 724), 1);
                Store.ThemeId = 2; Render(form, output, "wallpaper", new Size(1072, 724), 1);
                Store.ThemeId = 0; Render(form, output, "dpi150", new Size(1608, 1086), 1.5f);
                Render(form, output, "wide", new Size(1600, 1000), 1);
                Render(form, output, "compact", new Size(950, 620), 1);
                Call(form, "ApplyTextChip", 463); Render(form, output, "rare", new Size(1072, 724), 1);
                Call(form, "ApplyTextChip", 464); Call(form, "ApplyTextChip", 454);
                Render(form, output, "locked", new Size(1072, 724), 1);
                Call(form, "OnFormClosed", new FormClosedEventArgs(CloseReason.None));
            }
            Console.WriteLine("HanziWallRender: 12 offline previews in " + Path.GetFullPath(output));
        }
        finally
        {
            RimeTextStats.PathOverride = null;
            foreach (string file in Directory.GetFiles(dir)) File.Delete(file);
            Directory.Delete(dir);
        }
    }
    private static void Render(Dashboard form, string output, string name, Size size, float scale)
    {
        Set(form, "_s", scale); form.ClientSize = size; Call(form, "ClearHoverCache");
        using (Bitmap bitmap = new Bitmap(size.Width, size.Height))
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            Call(form, "OnPaint", new PaintEventArgs(g, new Rectangle(Point.Empty, size)));
            if (name.EndsWith("-tooltip", StringComparison.Ordinal))
            {
                HanziWallLayout layout = (HanziWallLayout)form.GetType().GetField("_hanziLayout", Private).GetValue(form);
                RectangleF cell = layout.CellRect(0, 4);
                Set(form, "_mouse", new Point((int)((176 + cell.X + 18) * scale), (int)((64 + cell.Y + 20) * scale)));
                Call(form, "OnPaint", new PaintEventArgs(g, new Rectangle(Point.Empty, size)));
            }
            bitmap.Save(Path.Combine(output, "hanzi-" + name + ".png"), ImageFormat.Png);
        }
    }
}
