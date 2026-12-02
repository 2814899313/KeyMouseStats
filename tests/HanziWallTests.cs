using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using KeyMouseStats;

internal static class HanziWallTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int _checks;
    private static object Field(object target, string name) { return target.GetType().GetField(name, Private).GetValue(target); }
    private static void Set(object target, string name, object value) { target.GetType().GetField(name, Private).SetValue(target, value); }
    private static object Call(object target, string name, params object[] args) { return target.GetType().GetMethod(name, Private).Invoke(target, args); }
    private static void Check(bool value, string name) { if (!value) throw new Exception(name); _checks++; }
    [STAThread]
    private static void Main() { Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("HanziWallTests", Run); }

    private static HanziCollectionSnapshot Fixture()
    {
        List<RimeCommit> commits = new List<RimeCommit>();
        int[] counts = { 0, 1, 15, 155, 650 };
        for (int i = 0; i < 180; i++)
            if (counts[i % 5] > 0) commits.Add(new RimeCommit { Time = DateTime.Today.AddDays(-i % 11), Text = new string((char)HanziAchievementCatalog.CodePoints[i], counts[i % 5]) });
        commits.Add(new RimeCommit { Time = DateTime.Today, Text = "龘𠮷曦" });
        return HanziCollectionSnapshot.Build(commits, DateTime.Today);
    }

    private static void Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "HanziWallTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir); Store.DataDirectory = dir;
        RimeTextStats.PathOverride = Path.Combine(dir, "missing.csv"); Store.ThemeId = 0; Motion.Live = false;
        try
        {
            PaletteAndAtlas();
            using (Dashboard form = new Dashboard())
            {
                form.ClientSize = new Size(1072, 724); Set(form, "_s", 1f); Call(form, "RebuildFonts");
                Set(form, "_tab", Enum.ToObject(typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 6));
                Set(form, "_textPageMode", 1); Set(form, "_hanziClosed", 1); // no worker or real IO in a render/hover test
                HanziCollectionSnapshot snapshot = Fixture(); Set(form, "_hanziSnapshot", snapshot); Call(form, "RebuildHanziView", true);
                using (Bitmap canvas = new Bitmap(1072, 724, PixelFormat.Format32bppArgb))
                {
                    Paint(form, canvas, new Rectangle(Point.Empty, canvas.Size));
                    HanziWallLayout layout = (HanziWallLayout)Field(form, "_hanziLayout");
                    List<HanziAchievement> visible = (List<HanziAchievement>)Field(form, "_hanziVisible");
                    Check(visible.Count >= 100 && visible.Count <= 180, "baseline registers only the viewport's roughly 120-180 tiles");
                    Check(((List<RectangleF>)Field(form, "_textBars")).Count == visible.Count, "offscreen glyphs have no hit geometry");
                    Check(form.Controls.Count == 0, "3500-slot wall creates no child controls");
                    HanziWallRenderer renderer = (HanziWallRenderer)Field(form, "_hanziRenderer");
                    Check(renderer.DrawnCells == visible.Count, "first full paint draws only visible glyphs");
                    HoverAndDirtyPixels(form, canvas, layout);
                    ScrollAndFilters(form, canvas, snapshot);
                    StableHoverCost(form, canvas);
                }
                Call(form, "OnFormClosed", new FormClosedEventArgs(CloseReason.None));
                Check(Field(form, "_hanziRenderer") == null, "closing releases the tile atlas");
            }
            ForgeTooltipFrames();
        }
        finally
        {
            RimeTextStats.PathOverride = null;
            foreach (string file in Directory.GetFiles(dir)) File.Delete(file);
            Directory.Delete(dir);
        }
        Console.WriteLine("HanziWallTests: " + _checks + " assertions passed");
    }

    private static void PaletteAndAtlas()
    {
        foreach (ArtTheme theme in ArtTheme.All)
        {
            HanziWallPalette palette = new HanziWallPalette(theme.Card, theme.Text, theme.Accent);
            for (int level = 1; level <= 4; level++)
            {
                Check(ArtTheme.ContrastRatio(palette.Fill[level], palette.Ink[level]) >= 4.5, "readable unlocked glyph in every built-in theme");
                Color material = HanziWallPalette.Readable(palette.Material[level], theme.Card);
                Check(ArtTheme.ContrastRatio(material, theme.Card) >= 4.5, "earned promotion material remains readable in every theme");
                if (level > 1) Check(material != HanziWallPalette.Readable(palette.Material[level - 1], theme.Card),
                    "adjacent promotion tiers retain distinct material colors");
            }
            Check(ArtTheme.ContrastRatio(ArtTheme.Mix(palette.Fill[4], palette.Gold, 0.20), palette.Ink[4]) >= 4.5,
                "diamond gradient's brightest endpoint also preserves glyph contrast");
            Check(palette.Surface.A == 255, "opaque tile substrate protects against bright wallpaper");
        }
        HanziWallPalette light = new HanziWallPalette(Color.White, Color.FromArgb(32, 32, 32), Color.Gold);
        Check(ArtTheme.ContrastRatio(light.Ink[4], light.Fill[4]) >= 4.5, "bright wallpaper / pale accent contrast");
        using (HanziWallRenderer atlas = new HanziWallRenderer(light, 1.5f))
        using (Bitmap bitmap = new Bitmap(64, 70))
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            HanziCollectionSnapshot snapshot = HanziCollectionSnapshot.Build(null, DateTime.Today);
            for (int i = 0; i < 700; i++) atlas.Draw(g, snapshot.Entries[i], new RectangleF(0, 0, 38, 42), false);
            Check(atlas.CachedTiles == 512, "physical-pixel atlas has a fixed 512-tile bound");
            atlas.BeginFrame(); g.SetClip(new Rectangle(50, 50, 5, 5));
            atlas.Draw(g, snapshot.Entries[0], new RectangleF(0, 0, 38, 42), false);
            Check(atlas.DrawnCells == 0, "dirty-clip rejects a tile before lookup/rasterization");
        }
    }

    private static void HoverAndDirtyPixels(Dashboard form, Bitmap canvas, HanziWallLayout layout)
    {
        RectangleF cell = layout.CellRect(0, 0);
        Point before = new Point(-100, -100);
        Point next = new Point((int)(176 + cell.X + 12), (int)(64 + cell.Y + 16));
        Set(form, "_mouse", before); Set(form, "_hoverSignature", -1);
        Call(form, "ProcessMouseMove", before, next);
        Check(Convert.ToInt32(Field(form, "_textHoverKind")) == 8, "leading move hits a Hanzi via the shared published index");
        Rectangle dirty = (Rectangle)Field(form, "_hoverCacheDirty");
        Check(!dirty.IsEmpty && dirty.Width * dirty.Height < canvas.Width * canvas.Height / 3, "Hanzi hover requests only a local dirty rectangle");
        Check((string)Field(form, "_textHoverText") == ((List<HanziAchievement>)Field(form, "_hanziVisible"))[0].Detail, "hover returns immutable preformatted details");
        Paint(form, canvas, dirty);
        RectangleF tip = (RectangleF)Field(form, "_textTooltipRect");
        Check(!tip.IsEmpty && tip.Bottom <= layout.Viewport.Bottom + 20, "real detail card stays inside page bounds");
        HanziWallRenderer renderer = (HanziWallRenderer)Field(form, "_hanziRenderer");
        Check(renderer.DrawnCells < 50, "hover paint skips tiles outside WM_PAINT's local clip");
        using (Bitmap full = new Bitmap(canvas.Width, canvas.Height, PixelFormat.Format32bppArgb))
        {
            Paint(form, full, new Rectangle(Point.Empty, full.Size));
            Rectangle compare = new Rectangle(190, 150, 860, 490);
            Check(SamePixels(canvas, full, compare), "clipped hover is pixel-identical to a fresh full frame, no ghost or black region");
        }
        Point outside = new Point(190, 670);
        Call(form, "ProcessMouseMove", next, outside);
        dirty = (Rectangle)Field(form, "_hoverCacheDirty");
        Paint(form, canvas, dirty);
        Check(((RectangleF)Field(form, "_textTooltipRect")).IsEmpty, "leave tile removes actual previous tooltip");
        for (int edge = 0; edge < 4; edge++)
        {
            PointF p = new PointF(edge % 2 == 0 ? layout.Viewport.Left : layout.Viewport.Right, edge / 2 == 0 ? layout.Viewport.Top : layout.Viewport.Bottom);
            RectangleF bounds = (RectangleF)Call(form, "HanziTooltipBounds", p);
            Check(bounds.X >= 24 && bounds.Right <= 856 && bounds.Top >= 98 && bounds.Bottom <= 590, "detail bounds clamp at each corner");
        }
    }

    private static void ScrollAndFilters(Dashboard form, Bitmap canvas, HanziCollectionSnapshot snapshot)
    {
        HanziWallLayout layout = (HanziWallLayout)Field(form, "_hanziLayout");
        Call(form, "ScrollHanzi", layout.MaxScroll);
        Check(Convert.ToInt32(Field(form, "_textHoverKind")) == -1, "scroll clears stale hover immediately");
        Paint(form, canvas, new Rectangle(Point.Empty, canvas.Size));
        List<HanziAchievement> visible = (List<HanziAchievement>)Field(form, "_hanziVisible");
        bool rareVisible = false; foreach (HanziAchievement entry in visible) rareVisible |= entry.Volume == 4;
        Check(rareVisible && visible.Count < 200, "bottom scroll reaches final rare volume without scanning all cells");
        Call(form, "ApplyTextChip", 463);
        Paint(form, canvas, new Rectangle(Point.Empty, canvas.Size));
        Check(((HanziCollectionView)Field(form, "_hanziView")).Count == snapshot.Volumes[3].Total, "volume badge filters rare holdings");
        Call(form, "ApplyTextChip", 464); Call(form, "ApplyTextChip", 456);
        Paint(form, canvas, new Rectangle(Point.Empty, canvas.Size));
        foreach (HanziAchievement entry in (List<HanziAchievement>)Field(form, "_hanziVisible"))
            Check(entry.Level >= HanziForgeLevel.Gold, "gold-plus filter feeds only gold/diamond tiles");
        Set(form, "_hanziQuery", "𠮷"); Call(form, "ApplyTextChip", 452);
        Paint(form, canvas, new Rectangle(Point.Empty, canvas.Size));
        Check(((List<HanziAchievement>)Field(form, "_hanziVisible")).Count == 1, "supplementary glyph search renders one result");
        Set(form, "_hanziQuery", ""); Call(form, "RebuildHanziView", true);
        Call(form, "ApplyTextChip", 450);
        Check(Convert.ToInt32(Field(form, "_textPageMode")) == 0, "one-click return to charts");
        Call(form, "ApplyTextChip", 451);
        Check(Convert.ToInt32(Field(form, "_textPageMode")) == 1 && object.ReferenceEquals(snapshot, Field(form, "_hanziSnapshot")), "mode switch remembers the collection snapshot");
        Paint(form, canvas, new Rectangle(Point.Empty, canvas.Size));
    }

    private static void StableHoverCost(Dashboard form, Bitmap canvas)
    {
        List<HanziAchievement> visible = (List<HanziAchievement>)Field(form, "_hanziVisible");
        string detail = visible[0].Detail;
        Stopwatch watch = Stopwatch.StartNew();
        for (int i = 0; i < 20000; i++) Check(object.ReferenceEquals(detail, Call(form, "TextHoverText", 8, 0)), "hot hover reuses one string");
        watch.Stop();
        Console.WriteLine("Hanzi hot hover n=20000: " + watch.Elapsed.TotalMilliseconds.ToString("0.000") + " ms (reflection included)");
        RectangleF first = ((HanziWallLayout)Field(form, "_hanziLayout")).CellRect(0, 0);
        Point old = new Point(176 + (int)first.X + 4, 64 + (int)first.Y + 12);
        Set(form, "_mouse", new Point(-100, -100)); Call(form, "ProcessMouseMove", new Point(-100, -100), old);
        Paint(form, canvas, (Rectangle)Field(form, "_hoverCacheDirty"));
        double[] frames = new double[80];
        for (int i = 0; i < frames.Length; i++)
        {
            Point next = new Point(old.X + (i % 2 == 0 ? 1 : -1), old.Y);
            watch.Restart(); Call(form, "ProcessMouseMove", old, next);
            Paint(form, canvas, (Rectangle)Field(form, "_hoverCacheDirty"));
            watch.Stop(); frames[i] = watch.Elapsed.TotalMilliseconds; old = next;
        }
        Array.Sort(frames);
        Console.WriteLine("Hanzi local hover frames: p50=" + frames[40].ToString("0.000") + " ms p95=" + frames[76].ToString("0.000") + " ms");
    }

    private static void ForgeTooltipFrames()
    {
        Size[] sizes = { new Size(1072, 724), new Size(950, 620), new Size(1608, 1086) };
        float[] scales = { 1, 1, 1.5f };
        HanziCollectionSnapshot snapshot = Fixture();
        for (int setting = 0; setting < sizes.Length; setting++)
        {
            Store.ThemeId = setting == 1 ? 1 : 0;
            float scale = scales[setting];
            using (Dashboard form = new Dashboard())
            using (Bitmap canvas = new Bitmap(sizes[setting].Width, sizes[setting].Height, PixelFormat.Format32bppArgb))
            using (Bitmap full = new Bitmap(canvas.Width, canvas.Height, PixelFormat.Format32bppArgb))
            {
                form.ClientSize = sizes[setting]; Set(form, "_s", scale); Call(form, "RebuildFonts");
                Set(form, "_tab", Enum.ToObject(typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 6));
                Set(form, "_textPageMode", 1); Set(form, "_hanziClosed", 1);
                Set(form, "_hanziSnapshot", snapshot); Call(form, "RebuildHanziView", true);
                Paint(form, canvas, new Rectangle(Point.Empty, canvas.Size));
                Point old = new Point(-100, -100); Set(form, "_mouse", old);
                Rectangle previousTip = Rectangle.Empty;
                for (int step = 0; step < 7; step++)
                {
                    List<RectangleF> hits = (List<RectangleF>)Field(form, "_textBars");
                    int index = step < 5 ? step : step == 5 ? hits.Count - 1 : 0;
                    RectangleF hit = hits[index];
                    Point next = new Point((int)((176 + hit.X + hit.Width / 2) * scale),
                        (int)((64 + hit.Y + hit.Height / 2) * scale));
                    Call(form, "ProcessMouseMove", old, next);
                    Check(Convert.ToInt32(Field(form, "_textHoverKind")) == 8, "promotion card follows the pointer immediately");
                    Rectangle dirty = (Rectangle)Field(form, "_hoverCacheDirty");
                    Check(previousTip.IsEmpty || dirty.Contains(previousTip), "dirty region clears the entire previous expanded card");
                    Paint(form, canvas, dirty);
                    RectangleF tip = (RectangleF)Field(form, "_textTooltipRect");
                    Rectangle clientTip = Rectangle.Ceiling(new RectangleF((176 + tip.X) * scale, (64 + tip.Y) * scale,
                        tip.Width * scale, tip.Height * scale));
                    Check(tip.Height >= 210 && dirty.Contains(clientTip), "dirty region includes both promotion rows and the phrase below");
                    Check(new Rectangle(Point.Empty, canvas.Size).Contains(clientTip), "expanded card fits compact and high-DPI windows");
                    HanziAchievement entry = (HanziAchievement)Call(form, "HoveredHanzi");
                    using (Graphics g = Graphics.FromImage(canvas))
                    {
                        Font font = (Font)Field(form, "_fSmall");
                        foreach (string label in new[] { entry.SilverLabel, entry.BronzeLabel, entry.GoldLabel, entry.DiamondLabel })
                        {
                            SizeF measured = g.MeasureString(label, font);
                            Check(measured.Width <= (tip.Width - 40) / 2 && measured.Height <= 20,
                                "complete tier label and ISO date fit a grid cell without ellipsis or overlap");
                        }
                    }
                    Paint(form, full, new Rectangle(Point.Empty, full.Size));
                    Rectangle compare = Rectangle.FromLTRB((int)(200 * scale), (int)(158 * scale),
                        canvas.Width - (int)(16 * scale), canvas.Height - (int)(82 * scale));
                    Check(SamePixels(canvas, full, compare), "expanded-card moves and edge flips match a full repaint at each DPI");
                    previousTip = clientTip; old = next;
                }
                Call(form, "OnFormClosed", new FormClosedEventArgs(CloseReason.None));
            }
        }
        Store.ThemeId = 0;
    }

    private static void Paint(Dashboard form, Bitmap canvas, Rectangle clip)
    {
        using (Graphics g = Graphics.FromImage(canvas))
        {
            g.SetClip(clip); Call(form, "OnPaint", new PaintEventArgs(g, clip));
        }
    }
    private static bool SamePixels(Bitmap a, Bitmap b, Rectangle rect)
    {
        BitmapData left = a.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        BitmapData right = b.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] x = new byte[rect.Width * 4], y = new byte[rect.Width * 4];
            for (int row = 0; row < rect.Height; row++)
            {
                Marshal.Copy(IntPtr.Add(left.Scan0, row * left.Stride), x, 0, x.Length);
                Marshal.Copy(IntPtr.Add(right.Scan0, row * right.Stride), y, 0, y.Length);
                for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
            }
            return true;
        }
        finally { a.UnlockBits(left); b.UnlockBits(right); }
    }
}
