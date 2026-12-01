using System;
using System.Collections;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using KeyMouseStats;

internal static class ThemePixelCopyTests
{
    private static int checks;
    private static string sandbox;

    [STAThread]
    private static void Main(string[] args)
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("ThemePixelCopyTests", delegate { Run(args); });
    }

    private static void Run(string[] args)
    {
        sandbox = Path.Combine(Path.GetTempPath(), "opencode", "kms-theme-pixel-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sandbox);
        Store.DataDirectory = sandbox;
        Store.PersistenceArmed = false;
        Store.ThemeId = 0;
        try
        {
            CheckCopies();
            CheckThemeCache();
            CheckCustomComposite();
            if (args.Length > 0 && args[0] == "--bench") Benchmark();
            Console.WriteLine("PASS: " + checks + " theme pixel-copy checks");
        }
        finally
        {
            CustomThemeStore.InvalidateForDataDirectoryChange();
            Store.ThemeId = 0;
            NikkiArt.SyncTheme();
            try { Directory.Delete(sandbox, true); } catch { }
        }
    }

    private static void Check(bool condition, string label)
    {
        checks++;
        if (!condition) throw new Exception(label);
    }

    private static Bitmap Canvas(int width, int height, float dpi)
    {
        Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        bitmap.SetResolution(dpi, dpi);
        return bitmap;
    }

    private static Bitmap Pattern(int width, int height)
    {
        Bitmap bitmap = Canvas(width, height, 192f);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.CornflowerBlue);
            using (SolidBrush red = new SolidBrush(Color.Red)) g.FillRectangle(red, 0, 0, width / 2, height / 2);
            using (SolidBrush green = new SolidBrush(Color.Lime)) g.FillRectangle(green, width / 2, height / 2, width - width / 2, height - height / 2);
        }
        return bitmap;
    }

    private static void Configure(Graphics g, float scale, int clip)
    {
        g.Clear(Color.Magenta);
        g.ScaleTransform(scale, scale);
        g.TranslateTransform(13, 11);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        if (clip == 1) g.SetClip(new RectangleF(7.25f, 5.5f, 22.5f, 17.75f));
        else if (clip == 2)
        {
            using (Region r = new Region(new RectangleF(4, 4, 9, 30)))
            {
                r.Union(new RectangleF(24, 5, 15, 22));
                r.Exclude(new RectangleF(26, 9, 6, 5));
                g.SetClip(r, CombineMode.Replace);
            }
        }
        else if (clip == 3)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(5, 3, 36, 29);
                g.SetClip(p);
            }
        }
        else if (clip == 4) g.SetClip(new RectangleF(100, 100, 5, 5));
    }

    private static void Reference(Graphics g, Bitmap source, Point location)
    {
        GraphicsState state = g.Save();
        try
        {
            g.ResetTransform();
            g.PageUnit = GraphicsUnit.Pixel;
            g.PageScale = 1f;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.DrawImage(source, new Rectangle(location, source.Size), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
        }
        finally { g.Restore(state); }
    }

    private static void SamePixels(Bitmap expected, Bitmap actual, string label)
    {
        for (int y = 0; y < expected.Height; y++)
            for (int x = 0; x < expected.Width; x++)
                if (expected.GetPixel(x, y).ToArgb() != actual.GetPixel(x, y).ToArgb())
                    throw new Exception(label + " pixel " + x + "," + y + " expected=" + expected.GetPixel(x, y) + " actual=" + actual.GetPixel(x, y));
        checks++;
    }

    private static void CheckState(Graphics g, Matrix transform, Region clip, string label)
    {
        using (Matrix after = g.Transform)
        {
            float[] a = after.Elements, b = transform.Elements;
            for (int i = 0; i < a.Length; i++) Check(a[i] == b[i], label + " transform");
        }
        using (Region delta = g.Clip)
        {
            delta.Xor(clip);
            Check(delta.IsEmpty(g), label + " clip");
        }
        Check(g.InterpolationMode == InterpolationMode.HighQualityBicubic, label + " interpolation");
        Check(g.PixelOffsetMode == PixelOffsetMode.HighQuality, label + " pixel offset");
    }

    private static void CheckCopies()
    {
        foreach (float dpi in new float[] { 96f, 144f })
        foreach (float scale in new float[] { 1f, 1.5f })
        for (int clip = 0; clip < 5; clip++)
        using (Bitmap source = Pattern(48, 30))
        using (Bitmap actual = Canvas(160, 110, dpi))
        using (Bitmap expected = Canvas(160, 110, dpi))
        using (Graphics g = Graphics.FromImage(actual))
        using (Graphics r = Graphics.FromImage(expected))
        {
            Configure(g, scale, clip);
            Configure(r, scale, clip);
            Point location = new Point(20, 18);
            using (Matrix transform = g.Transform)
            using (Region region = g.Clip)
            {
                ThemePixelCopy.Draw(g, source, location);
                CheckState(g, transform, region, "physical copy");
            }
            Reference(r, source, location);
            SamePixels(expected, actual, "cropped physical copy at " + dpi + " DPI clip " + clip);
            if (clip == 0)
            {
                Check(actual.GetPixel(location.X, location.Y).R == 255, "physical left edge");
                Check(actual.GetPixel(location.X + source.Width - 1, location.Y + source.Height - 1).G == 255, "physical right edge");
                Check(actual.GetPixel(location.X + source.Width, location.Y).ToArgb() == Color.Magenta.ToArgb(), "bitmap DPI must not enlarge the copy");
            }
        }
        // A partially transparent cached surface must not be blended twice at fractional clip edges.
        using (Bitmap source = Canvas(48, 30, 192))
        using (Bitmap actual = Canvas(160, 110, 144))
        using (Bitmap expected = Canvas(160, 110, 144))
        using (Graphics ink = Graphics.FromImage(source))
        using (Graphics g = Graphics.FromImage(actual))
        using (Graphics r = Graphics.FromImage(expected))
        {
            ink.Clear(Color.FromArgb(128, 210, 120, 35));
            Configure(g, 1.5f, 1); Configure(r, 1.5f, 1);
            ThemePixelCopy.Draw(g, source, new Point(20, 18));
            Reference(r, source, new Point(20, 18));
            SamePixels(expected, actual, "fractional clip alpha");
        }
    }

    private static void CheckThemeCache()
    {
        RectangleF bounds = new RectangleF(5, 7, 32, 20);
        foreach (float dpi in new float[] { 96f, 144f })
        foreach (float scale in new float[] { 1f, 1.5f })
        using (Bitmap source = Pattern(32, 20))
        using (Bitmap actual = Canvas(160, 110, dpi))
        using (Graphics g = Graphics.FromImage(actual))
        {
            Configure(g, scale, 0);
            using (Matrix transform = g.Transform)
            using (Region region = g.Clip)
            {
                NikkiArt.DrawCached(g, source, new Rectangle(0, 0, 32, 20), bounds, 1f, "pixel-regression");
                CheckState(g, transform, region, "Nikki cache");
            }
            int x = (int)Math.Round(18 * scale), y = (int)Math.Round(18 * scale);
            int width = (int)Math.Round(32 * scale), height = (int)Math.Round(20 * scale);
            Check(actual.GetPixel(x + 3, y + 3).R > 245, "cached image translated/scaled top-left");
            Check(actual.GetPixel(x + width - 3, y + height - 3).G > 245, "cached image translated/scaled bottom-right");
            Check(actual.GetPixel(x + width, y + 3).ToArgb() == Color.Magenta.ToArgb(), "cached image keeps baked physical width");
            int builds = NikkiArt.CacheBuilds;
            NikkiArt.DrawCached(g, source, new Rectangle(0, 0, 32, 20), bounds, 1f, "pixel-regression");
            Check(NikkiArt.CacheBuilds == builds, "warm cache reused");
        }
        // Reflections and rotations need the original Graphics transform rather than a device-axis copy.
        foreach (bool rotate in new bool[] { false, true })
        using (Bitmap source = Pattern(32, 20))
        using (Bitmap actual = Canvas(160, 110, 144))
        using (Bitmap expected = Canvas(160, 110, 144))
        using (Graphics g = Graphics.FromImage(actual))
        using (Graphics r = Graphics.FromImage(expected))
        {
            g.Clear(Color.Magenta); r.Clear(Color.Magenta);
            g.TranslateTransform(80, 35); r.TranslateTransform(80, 35);
            if (rotate) { g.RotateTransform(25); r.RotateTransform(25); }
            else { g.ScaleTransform(-1f, 1f); r.ScaleTransform(-1f, 1f); }
            NikkiArt.DrawCached(g, source, new Rectangle(0, 0, 32, 20), bounds, .7f, "transformed-source");
            using (ImageAttributes alpha = new ImageAttributes())
            {
                ColorMatrix m = new ColorMatrix(); m.Matrix33 = .7f; alpha.SetColorMatrix(m);
                r.DrawImage(source, Rectangle.Round(bounds), 0, 0, 32, 20, GraphicsUnit.Pixel, alpha);
            }
            SamePixels(expected, actual, "Nikki transformed fallback");
        }
    }

    private static void CheckCustomComposite()
    {
        string path = Path.Combine(sandbox, "synthetic-wallpaper.png");
        using (Bitmap image = Pattern(80, 50)) image.Save(path, ImageFormat.Png);
        CustomThemeSkin skin = CustomThemeStore.Import(path);
        Check(CustomThemeStore.Activate(skin.Id), "activate synthetic custom skin");
        RectangleF bounds = new RectangleF(5, 7, 80, 50);
        foreach (float dpi in new float[] { 96f, 144f })
        foreach (float scale in new float[] { 1f, 1.5f })
        {
            Check(CustomThemeStore.PrepareCompositeNow((int)(80 * scale), (int)(50 * scale), scale, 0), "bake synthetic composite");
            IList entries = (IList)typeof(CustomThemeStore).GetField("Composites", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            string key = (string)typeof(CustomThemeStore).GetField("_requestedCompositeKey", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            Bitmap cached = null;
            foreach (object entry in entries)
                if ((string)entry.GetType().GetField("Key").GetValue(entry) == key)
                    cached = (Bitmap)entry.GetType().GetField("Bitmap").GetValue(entry);
            Check(cached != null, "select the requested composite, including warm-cache hits");
            cached.SetResolution(192f, 192f);
            for (int clip = 0; clip < 5; clip++)
            using (Bitmap actual = Canvas(200, 140, dpi))
            using (Bitmap expected = Canvas(200, 140, dpi))
            using (Graphics g = Graphics.FromImage(actual))
            using (Graphics r = Graphics.FromImage(expected))
            {
                Configure(g, scale, clip); Configure(r, scale, clip);
                using (Matrix transform = g.Transform)
                using (Region region = g.Clip)
                {
                    Check(CustomThemeStore.DrawActive(g, bounds, 0), "custom composite cache hit");
                    CheckState(g, transform, region, "custom composite");
                }
                Reference(r, cached, new Point((int)Math.Round(18 * scale), (int)Math.Round(18 * scale)));
                SamePixels(expected, actual, "custom translated clipped composite dpi=" + dpi + " scale=" + scale + " clip=" + clip);
            }
        }
        CustomThemeStore.ClearActive();
    }

    private static void Benchmark()
    {
        foreach (Size size in new Size[] { new Size(2560, 1440), new Size(3840, 2160) })
        foreach (float dpi in new float[] { 96f, 144f })
        using (Bitmap source = Canvas(size.Width, size.Height, 96))
        using (Bitmap target = Canvas(size.Width, size.Height, dpi))
        using (Graphics sourceGraphics = Graphics.FromImage(source))
        using (Graphics g = Graphics.FromImage(target))
        {
            sourceGraphics.Clear(Color.FromArgb(190, 81, 132, 223));
            string label = size.Width + "x" + size.Height + " target-dpi=" + dpi;
            Time(label + " old-full", delegate { g.DrawImageUnscaled(source, 0, 0); });
            Time(label + " new-full", delegate { ThemePixelCopy.Draw(g, source, Point.Empty); });
            g.SetClip(new Rectangle(35, 29, 230, 54));
            Time(label + " old-clip", delegate { g.DrawImageUnscaled(source, 0, 0); });
            Time(label + " new-clip", delegate { ThemePixelCopy.Draw(g, source, Point.Empty); });
        }
    }

    private static void Time(string name, Action draw)
    {
        for (int i = 0; i < 3; i++) draw();
        double[] times = new double[15];
        for (int i = 0; i < times.Length; i++)
        {
            long started = Stopwatch.GetTimestamp(); draw();
            times[i] = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
        }
        Array.Sort(times);
        Console.WriteLine("[bench] " + name + " p50=" + times[times.Length / 2].ToString("F4") + " ms p95=" + times[times.Length - 1].ToString("F4") + " ms");
    }
}
