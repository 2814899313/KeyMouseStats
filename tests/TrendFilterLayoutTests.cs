using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using KeyMouseStats;

internal static class TrendFilterLayoutTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int checks;

    [STAThread]
    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("TrendFilterLayoutTests", Run);
    }

    private static void Run()
    {
        string sandbox = Path.Combine(Path.GetTempPath(), "opencode", "kms-trend-filters-" + Guid.NewGuid().ToString("N"));
        string oldDirectory = Store.DataDirectory;
        Directory.CreateDirectory(sandbox);
        try
        {
            Store.DataDirectory = sandbox;
            Store.PersistenceArmed = false;
            Store.ThemeId = 0;
            Store.CustomThemeId = "";
            Store.MotionLevel = Motion.LevelOff;
            Store.MotionFollowSystem = false;
            Motion.ResetForTests();
            Store.History.Clear();
            Store.Total = new Counters();
            for (int i = 14; i >= 0; i--)
            {
                DayRecord day = new DayRecord { Date = DateTime.Today.AddDays(-i), Keys = 1200 + i * 80, Clicks = 300 };
                day.HourKeys[10] = day.Keys;
                day.HourClicks[10] = day.Clicks;
                Store.History[day.Date] = day;
            }
            Store.RollDay(DateTime.Today);

            foreach (int width in new int[] { 1072, 1024, 960, 880, 800, 768, 640, 560 })
                CheckWindow(new Size(width, 724), 1f);
            CheckWindow(new Size(1608, 1086), 1.5f);
            CheckWindow(new Size(1280, 1024), 1.5f);
            Console.WriteLine("TrendFilterLayoutTests: " + checks + " assertions passed (daily/hourly, baseline/narrow, 96/144 DPI)");
        }
        finally
        {
            Motion.ResetForTests();
            CustomThemeStore.InvalidateForDataDirectoryChange();
            Store.DataDirectory = oldDirectory;
            try { Directory.Delete(sandbox, true); } catch { }
        }
    }

    private static void CheckWindow(Size size, float scale)
    {
        using (Dashboard form = new Dashboard())
        using (Bitmap bitmap = new Bitmap(size.Width, size.Height))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            try
            {
                form.ClientSize = size;
                Set(form, "_s", scale);
                Set(form, "_mouse", new Point(-100, -100));
                Set(form, "_tab", Enum.ToObject(Get(form, "_tab").GetType(), 1));
                Call(form, "RebuildFonts");
                foreach (bool hourly in new bool[] { false, true })
                {
                    Set(form, "_trendHourly", hourly);
                    Set(form, "_trendCompare", true);
                    Set(form, "_hourlyTrendDay", DateTime.Today.AddDays(-1));
                    Set(form, "_hourlyMenuOpen", false);
                    Paint(form, graphics, bitmap.Size);
                    string label = size + " @" + scale + (hourly ? " hourly" : " daily");
                    List<int> controls = new List<int>(new int[] { 300, 301 });
                    if (hourly) controls.AddRange(new int[] { 310, 311, 312, 313, 314, 320, 321, 322, 326 });
                    else controls.AddRange(new int[] { 100, 101, 102, 103, 90, 91, 92, 93, 94, 95, 96 });

                    float right = LayoutFrame.ContentRight(form.ClientSize.Width, scale);
                    float chartTop = hourly ? ((RectangleF)Get(form, "_hourlyTrendHoverRect")).Top
                        : ((RectangleF)Get(form, "_trendHoverRect")).Top;
                    foreach (int id in controls)
                    {
                        RectangleF rect = Rect(form, id);
                        Check(rect.Width >= 42f && rect.Height == Dashboard.ToggleChipHeight, label + " control visible: " + id);
                        Check(rect.Left >= LayoutFrame.PageX && rect.Right <= right + 0.01f, label + " control within content: " + id);
                        Check(rect.Bottom + 8f <= chartTop + 0.01f, label + " control clears chart: " + id);
                    }
                    for (int i = 0; i < controls.Count; i++)
                        for (int j = i + 1; j < controls.Count; j++)
                            Check(!Rect(form, controls[i]).IntersectsWith(Rect(form, controls[j])),
                                label + " controls do not overlap: " + controls[i] + "/" + controls[j]);

                    if (!hourly)
                    {
                        RectangleF chart = (RectangleF)Get(form, "_trendHoverRect");
                        Check(!Rect(form, 96).IntersectsWith(chart), label + " compare never covers chart");
                        for (int i = 0; i < 6; i++)
                        {
                            PointF center = Center(Rect(form, 90 + i));
                            Check(Hit(form, center) == 90 + i, label + " range button remains reachable: " + i);
                            Call(form, "ApplyChip", 90 + i);
                            Check((int)Get(form, "_trendRange") == i, label + " range dispatch: " + i);
                        }
                        Check(Hit(form, Center(Rect(form, 96))) == 96, label + " compare hit is independent of ranges");
                    }
                    else
                    {
                        RectangleF date = Rect(form, 323);
                        Check(date.Left >= LayoutFrame.PageX && date.Right <= right,
                            label + " hourly date chip remains visible within content");
                        Check(!date.IntersectsWith((RectangleF)Get(form, "_hourlyTrendHoverRect")),
                            label + " hourly date chip does not cover the plot");
                        Set(form, "_hourlyMenuOpen", true);
                        Paint(form, graphics, bitmap.Size);
                        RectangleF compare = Rect(form, 326), menu = Rect(form, 327);
                        Check(menu.Left >= LayoutFrame.PageX && menu.Right <= right, label + " comparison menu stays in content");
                        Check(menu.Top > compare.Bottom && menu.Left >= compare.Left, label + " comparison menu follows its button");
                    }
                }
            }
            finally { Call(form, "OnFormClosed", new FormClosedEventArgs(CloseReason.None)); }
        }
    }

    private static void Paint(Dashboard form, Graphics graphics, Size size)
    {
        Call(form, "OnPaint", new PaintEventArgs(graphics, new Rectangle(Point.Empty, size)));
    }

    private static RectangleF Rect(Dashboard form, int id)
    {
        List<int> ids = (List<int>)Get(form, "_chipIds");
        int index = ids.IndexOf(id);
        Check(index >= 0 && ids.LastIndexOf(id) == index, "control registered exactly once: " + id);
        return ((List<RectangleF>)Get(form, "_chips"))[index];
    }

    private static int Hit(Dashboard form, PointF point)
    {
        List<int> ids = (List<int>)Get(form, "_chipIds");
        List<RectangleF> rects = (List<RectangleF>)Get(form, "_chips");
        for (int i = 0; i < rects.Count; i++) if (rects[i].Contains(point)) return ids[i];
        return -1;
    }

    private static PointF Center(RectangleF rect) { return new PointF(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f); }
    private static object Get(Dashboard form, string name) { return typeof(Dashboard).GetField(name, Private).GetValue(form); }
    private static void Set(Dashboard form, string name, object value) { typeof(Dashboard).GetField(name, Private).SetValue(form, value); }
    private static object Call(Dashboard form, string name, params object[] args) { return typeof(Dashboard).GetMethod(name, Private).Invoke(form, args); }
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
        checks++;
    }
}
