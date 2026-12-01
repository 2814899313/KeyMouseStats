using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using KeyMouseStats;

// V3 only: exercise the real OnPaint pipeline with fresh buffers and real Graphics clips.
internal static class TrendRepaintTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int checks;

    [STAThread]
    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("TrendRepaintTests", Run);
    }

    private static void Run()
    {
        string sandbox = Path.Combine(Path.GetTempPath(), "opencode", "kms-trend-repaint-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sandbox);
        string oldDirectory = Store.DataDirectory;
        try
        {
            Store.DataDirectory = sandbox;
            Store.PersistenceArmed = false;
            Store.CustomThemeId = "";
            Store.MotionLevel = Motion.LevelOff;
            Store.MotionFollowSystem = false;
            Motion.ResetForTests();
            Store.History.Clear();
            Store.Total = new Counters();
            for (int i = 29; i >= 0; i--)
            {
                DayRecord day = new DayRecord();
                day.Date = DateTime.Today.AddDays(-i);
                day.Keys = 5000 + i * 173 % 4000;
                day.Clicks = day.Keys / 5;
                Store.History[day.Date] = day;
                Store.Total.Keys += day.Keys;
            }
            Store.RollDay(DateTime.Today);
            foreach (int theme in new int[] { 1, 5 })
            {
                Store.ThemeId = theme;
                LoadArtwork(theme);
                CheckSize(new Size(1072, 724), 1f);
                CheckSize(new Size(1608, 1086), 1.5f);
                CheckSize(new Size(2560, 1440), 1.5f);
            }
            Console.WriteLine("TrendRepaintTests: " + checks + " assertions passed (light themes / 96 & 144 DPI / 2K)");
        }
        finally
        {
            Store.ThemeId = 0;
            NikkiArt.SyncTheme();
            CustomThemeStore.InvalidateForDataDirectoryChange();
            Store.DataDirectory = oldDirectory;
            Motion.ResetForTests();
            try { Directory.Delete(sandbox, true); } catch { }
        }
    }

    private static void LoadArtwork(int theme)
    {
        string[] resources = ThemeAssets.ForTheme(theme);
        Stopwatch watch = Stopwatch.StartNew();
        do
        {
            foreach (string name in resources) ThemeImages.Get(name);
            if (!ThemeImages.Loading) break;
            Thread.Sleep(10);
        } while (watch.ElapsedMilliseconds < 15000);
        Check(!ThemeImages.Loading, "artwork finishes loading");
        if (theme == 5) Check(NikkiArt.HasPageArtwork(1), "real light wallpaper is present");
    }

    private static void CheckSize(Size size, float scale)
    {
        using (Dashboard form = new Dashboard())
        using (Bitmap screen = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
        {
            try
            {
                form.ClientSize = size;
                Set(form, "_s", scale);
                Set(form, "_mouse", new Point(-100, -100));
                Set(form, "_tab", Enum.ToObject(Get(form, "_tab").GetType(), 1));
                Call(form, "RebuildFonts");
                ControlStyles styles = ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint;
                Check((bool)typeof(Control).GetMethod("GetStyle", Private).Invoke(form, new object[] { styles }), "double-buffered user paint stays enabled");
                Rectangle all = new Rectangle(Point.Empty, size);
                Rectangle upper = Rectangle.Round(new RectangleF(250 * scale, 240 * scale,
                    (LayoutFrame.Cw(size.Width, scale) - 110) * scale, 115 * scale));
                Rectangle clock = DashboardLiveRegions.Clock(size.Width, size.Height, scale, false);

                // A theme/page switch can arrive as a partial WM_PAINT before any full frame.
                Paint(form, screen, upper, null, Color.Black);
                Bright(screen, upper, "cold partial paint");
                CheckCache(form, upper, "cold partial cache");

                Paint(form, screen, all, null, Color.Black);
                Bright(screen, upper, "full window paint");
                CheckCache(form, upper, "full window cache");
                using (Bitmap baseline = (Bitmap)screen.Clone())
                {
                    long fullPaints = form.FullPaintCount;
                    for (int i = 0; i < 4; i++)
                    {
                        Call(form, "ApplyRefreshMode", DashboardRefreshMode.ClockOnly);
                        Paint(form, screen, clock, null, Color.Magenta);
                        Check(screen.GetPixel(upper.Left + 30, upper.Top + 30).ToArgb() == Color.Magenta.ToArgb(), "partial blit preserves pixels outside dirty rectangle");
                        CheckCache(form, upper, "timer partial cache");
                        Same(baseline, (Bitmap)Get(form, "_sceneCache"), upper, "timer leaves chart unchanged");
                    }
                    Check(form.FullPaintCount == fullPaints, "warm timer refresh does not rebuild the full scene");

                    // Disjoint invalidations and holes must survive even if their bounding box is large.
                    using (Region region = new Region(clock))
                    {
                        Rectangle patch = new Rectangle(upper.Left, upper.Top, 90, 70);
                        Rectangle hole = new Rectangle(patch.Left + 20, patch.Top + 20, 30, 25);
                        region.Union(patch);
                        region.Exclude(hole);
                        Paint(form, screen, Rectangle.Union(clock, patch), region, Color.Magenta);
                        Check(screen.GetPixel(hole.Left + 5, hole.Top + 5).ToArgb() == Color.Magenta.ToArgb(), "blit preserves holes in the actual Graphics clip");
                        Check(screen.GetPixel(patch.Left + 5, patch.Top + 5).ToArgb() == baseline.GetPixel(patch.Left + 5, patch.Top + 5).ToArgb(), "dirty chart patch is copied at device pixel coordinates");
                    }

                    // Simulate leftover clip/transform state on the reusable cache Graphics.
                    Graphics cachedGraphics = (Graphics)Get(form, "_sceneCacheGraphics");
                    cachedGraphics.SetClip(new Rectangle(0, size.Height - 20, size.Width, 20));
                    cachedGraphics.TranslateTransform(37, 29);
                    Set(form, "_sceneCacheValid", false);
                    Paint(form, screen, clock, null, Color.Magenta);
                    CheckCache(form, upper, "invalidated partial rebuild");
                    Same(baseline, (Bitmap)Get(form, "_sceneCache"), upper, "rebuild ignores the old cache clip and transform");
                }

                // Hover updates must restore wallpaper before alpha cards; repeated paints cannot darken it.
                Point next = new Point(upper.Left + 80, upper.Top + 45);
                Call(form, "ProcessMouseMove", new Point(-100, -100), next);
                Rectangle dirty = (Rectangle)Get(form, "_hoverCacheDirty");
                Check(!dirty.IsEmpty, "real mouse hover schedules a dirty region");
                Paint(form, screen, dirty, null, Color.Magenta);
                CheckCache(form, upper, "hover cache");
                using (Bitmap hover = (Bitmap)((Bitmap)Get(form, "_sceneCache")).Clone())
                {
                    Paint(form, screen, all, null, Color.Black);
                    Same(hover, screen, upper, "hover partial equals a complete repaint");
                }

                Set(form, "_loaderVisible", true);
                Rectangle loader = Rectangle.Round(new RectangleF(200 * scale, (724 - 42) * scale, 270 * scale, 32 * scale));
                Paint(form, screen, loader, null, Color.Magenta);
                CheckCache(form, upper, "loading indicator uses the same complete scene");

                // A theme switch during a local paint must populate the entire new backing surface.
                Store.ThemeId = Store.ThemeId == 5 ? 1 : 5;
                LoadArtwork(Store.ThemeId);
                Paint(form, screen, upper, null, Color.Black);
                Bright(screen, upper, "theme switch partial paint");
                CheckCache(form, upper, "theme switch cache");
                Store.ThemeId = Store.ThemeId == 5 ? 1 : 5;
                LoadArtwork(Store.ThemeId);
            }
            finally
            {
                Call(form, "OnFormClosed", new FormClosedEventArgs(CloseReason.None));
            }
        }
    }

    private static void Paint(Dashboard form, Bitmap target, Rectangle clip, Region region, Color clear)
    {
        using (Graphics g = Graphics.FromImage(target))
        {
            g.Clear(clear);
            if (region == null) g.SetClip(clip);
            else g.SetClip(region, CombineMode.Replace);
            using (Region before = g.Clip)
            {
                Call(form, "OnPaint", new PaintEventArgs(g, clip));
                using (Region delta = g.Clip)
                {
                    delta.Xor(before);
                    Check(delta.IsEmpty(g), "OnPaint restores the caller Graphics clip");
                }
            }
        }
    }

    private static void CheckCache(Dashboard form, Rectangle upper, string label)
    {
        Bitmap cache = (Bitmap)Get(form, "_sceneCache");
        Check(cache != null && (bool)Get(form, "_sceneCacheValid"), label + " is complete and valid");
        for (int y = 0; y < cache.Height; y += 13)
            for (int x = 0; x < cache.Width; x += 13)
                if (cache.GetPixel(x, y).A != 255) throw new Exception(label + " transparent backing pixel at " + x + "," + y);
        Check(true, label + " has an opaque base everywhere");
        Bright(cache, upper, label);
    }

    private static void Bright(Bitmap bitmap, Rectangle region, string label)
    {
        int total = 0, black = 0;
        long light = 0;
        for (int y = region.Top; y < region.Bottom; y += 3)
            for (int x = region.Left; x < region.Right; x += 3)
            {
                Color pixel = bitmap.GetPixel(x, y);
                total++;
                if (pixel.R == 0 && pixel.G == 0 && pixel.B == 0) black++;
                light += (299 * pixel.R + 587 * pixel.G + 114 * pixel.B) / 1000;
            }
        Check(black == 0, label + " upper chart must have no RGB(0,0,0) samples; black=" + black + "/" + total);
        Check(total > 0 && light / total > 100, label + " upper chart luminance remains normal; mean=" + (total == 0 ? 0 : light / total));
    }

    private static void Same(Bitmap expected, Bitmap actual, Rectangle area, string label)
    {
        for (int y = area.Top; y < area.Bottom; y += 5)
            for (int x = area.Left; x < area.Right; x += 5)
                if (expected.GetPixel(x, y).ToArgb() != actual.GetPixel(x, y).ToArgb())
                    throw new Exception(label + " pixel mismatch at " + x + "," + y);
        Check(true, label);
    }

    private static void Check(bool value, string label)
    {
        if (!value) throw new Exception(label);
        checks++;
    }

    private static object Get(object target, string name) { return target.GetType().GetField(name, Private).GetValue(target); }
    private static void Set(object target, string name, object value) { target.GetType().GetField(name, Private).SetValue(target, value); }
    private static object Call(object target, string name, params object[] args) { return target.GetType().GetMethod(name, Private).Invoke(target, args); }
}
