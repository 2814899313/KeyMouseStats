using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace KeyMouseStats
{
    /// <summary>Four section offsets + arithmetic viewport clipping, independent of corpus size.</summary>
    internal sealed class HanziWallLayout
    {
        internal const float CellWidth = 38, CellHeight = 42, ColumnPitch = 42, RowPitch = 46, HeaderHeight = 28;
        internal readonly RectangleF Viewport;
        internal readonly HanziCollectionView View;
        internal readonly int Columns;
        internal readonly float[] SectionTops;
        internal readonly float TotalHeight, MaxScroll, Scroll;

        internal HanziWallLayout(HanziCollectionView view, RectangleF viewport, float scroll)
        {
            View = view; Viewport = viewport;
            Columns = Math.Max(1, (int)((Math.Max(0, viewport.Width) + 4) / ColumnPitch));
            SectionTops = new float[view.Sections.Length];
            float top = 0;
            for (int i = 0; i < view.Sections.Length; i++)
            {
                SectionTops[i] = top;
                int rows = (view.Sections[i].Entries.Length + Columns - 1) / Columns;
                top += HeaderHeight + rows * RowPitch + 12;
            }
            TotalHeight = top;
            MaxScroll = Math.Max(0, top - Math.Max(0, viewport.Height));
            Scroll = float.IsNaN(scroll) ? 0 : Math.Max(0, Math.Min(MaxScroll, scroll));
        }

        internal void VisibleRange(int section, out int first, out int end)
        {
            first = end = 0;
            if (section < 0 || section >= View.Sections.Length || Viewport.Width <= 0 || Viewport.Height <= 0) return;
            int count = View.Sections[section].Entries.Length;
            float top = SectionTops[section] + HeaderHeight;
            int firstRow = Math.Max(0, (int)Math.Floor((Scroll - top - CellHeight) / RowPitch) + 1);
            int endRow = Math.Max(0, (int)Math.Ceiling((Scroll + Viewport.Height - top) / RowPitch));
            first = Math.Min(count, firstRow * Columns);
            end = Math.Max(first, Math.Min(count, endRow * Columns));
        }

        internal RectangleF CellRect(int section, int index)
        {
            return new RectangleF(Viewport.X + index % Columns * ColumnPitch,
                Viewport.Y + SectionTops[section] + HeaderHeight + index / Columns * RowPitch - Scroll,
                CellWidth, CellHeight);
        }
    }

    internal sealed class HanziWallPalette
    {
        internal readonly Color Surface, Text, Accent, Gold;
        internal readonly Color[] Fill = new Color[5], Ink = new Color[5], Edge = new Color[5];
        internal readonly Color[] Material = new Color[5];
        internal HanziWallPalette(Color surface, Color text, Color accent)
        {
            Surface = Color.FromArgb(255, surface); Text = Color.FromArgb(255, text); Accent = Color.FromArgb(255, accent);
            bool light = ArtTheme.RelativeLuminance(Surface) > 0.45;
            Gold = light ? Color.FromArgb(151, 94, 20) : Color.FromArgb(240, 193, 100);
            Material[1] = light ? Color.FromArgb(99, 112, 128) : Color.FromArgb(191, 202, 215);
            Material[2] = light ? Color.FromArgb(151, 91, 48) : Color.FromArgb(210, 153, 105);
            Material[3] = Gold;
            Material[4] = light ? Color.FromArgb(27, 113, 142) : Color.FromArgb(134, 219, 236);
            Fill[0] = ArtTheme.Mix(Surface, Color.Black, light ? 0.065 : 0.25);
            Fill[1] = ArtTheme.Mix(Surface, text, 0.035);
            Fill[2] = ArtTheme.Mix(Surface, accent, 0.105);
            Fill[3] = ArtTheme.Mix(Surface, Gold, 0.11);
            Fill[4] = ArtTheme.Mix(Surface, accent, light ? 0.23 : 0.29);
            Ink[0] = ArtTheme.Mix(Fill[0], text, light ? 0.28 : 0.25);
            Edge[0] = ArtTheme.Mix(Fill[0], text, 0.10);
            for (int i = 1; i < 5; i++)
            {
                if (i == 4)
                {
                    // The diamond tile uses a second, brighter gradient endpoint.
                    // Select ink against both endpoints; checking only Fill[4] lets
                    // the glyph fall below WCAG AA after the gradient is applied.
                    Color brightest = ArtTheme.Mix(Fill[4], Gold, 0.20);
                    Ink[i] = Readable(Gold, Fill[4], brightest);
                }
                else Ink[i] = Readable(i >= 3 ? Gold : text, Fill[i]);
                Edge[i] = i >= 3 ? Gold : ArtTheme.Mix(Fill[i], i == 2 ? accent : text, i == 2 ? 0.50 : 0.23);
            }
        }

        internal static Color Readable(Color preferred, Color background)
        {
            if (ArtTheme.ContrastRatio(preferred, background) >= 4.5) return preferred;
            Color target = ArtTheme.ContrastRatio(Color.White, background) > ArtTheme.ContrastRatio(Color.Black, background)
                ? Color.White : Color.Black;
            for (int i = 1; i <= 10; i++)
            {
                Color ink = ArtTheme.Mix(preferred, target, i / 10.0);
                if (ArtTheme.ContrastRatio(ink, background) >= 4.5) return ink;
            }
            return target;
        }

        private static Color Readable(Color preferred, Color firstBackground, Color secondBackground)
        {
            if (ArtTheme.ContrastRatio(preferred, firstBackground) >= 4.5
                && ArtTheme.ContrastRatio(preferred, secondBackground) >= 4.5) return preferred;

            Color target = ArtTheme.ContrastRatio(Color.White, firstBackground) >= ArtTheme.ContrastRatio(Color.Black, firstBackground)
                && ArtTheme.ContrastRatio(Color.White, secondBackground) >= ArtTheme.ContrastRatio(Color.Black, secondBackground)
                ? Color.White : Color.Black;
            Color candidate = preferred;
            for (int i = 1; i <= 100; i++)
            {
                candidate = ArtTheme.Mix(preferred, target, i / 100.0);
                if (ArtTheme.ContrastRatio(candidate, firstBackground) >= 4.5
                    && ArtTheme.ContrastRatio(candidate, secondBackground) >= 4.5) return candidate;
            }
            return target;
        }
    }

    /// <summary>
    /// Bounded physical-pixel tile atlas. Glyph layout/materials are cached across hover/scroll frames.
    /// Never creates child controls; never enumerates the full collection from Paint or MouseMove.
    /// </summary>
    internal sealed class HanziWallRenderer : IDisposable
    {
        private const int CacheLimit = 512;
        private readonly Dictionary<int, Bitmap> _tiles = new Dictionary<int, Bitmap>();
        private readonly Queue<int> _order = new Queue<int>();
        private readonly Font _glyph = new Font("Microsoft YaHei UI", 21, FontStyle.Bold, GraphicsUnit.Pixel);
        private readonly Font _count = new Font("Segoe UI", 8, FontStyle.Bold, GraphicsUnit.Pixel);
        private readonly StringFormat _center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        private readonly StringFormat _right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        internal readonly HanziWallPalette Palette;
        internal readonly float Scale;
        internal int CachedTiles { get { return _tiles.Count; } }
        internal int DrawnCells { get; private set; }

        internal HanziWallRenderer(HanziWallPalette palette, float scale)
        {
            Palette = palette; Scale = Math.Max(0.5f, Math.Min(4, scale));
        }

        internal void BeginFrame() { DrawnCells = 0; }

        internal void Draw(Graphics graphics, HanziAchievement entry, RectangleF bounds, bool hover)
        {
            if (!graphics.IsVisible(bounds)) return; // includes the WM_PAINT dirty clip, not only the scroll viewport
            Bitmap tile;
            if (!_tiles.TryGetValue(entry.CodePoint, out tile))
            {
                if (_tiles.Count >= CacheLimit)
                {
                    int expired = _order.Dequeue(); _tiles[expired].Dispose(); _tiles.Remove(expired);
                }
                tile = MakeTile(entry); _tiles.Add(entry.CodePoint, tile); _order.Enqueue(entry.CodePoint);
            }
            graphics.DrawImage(tile, bounds);
            DrawnCells++;
            if (hover)
            {
                using (Pen pen = new Pen(HanziWallPalette.Readable(Palette.Accent, Palette.Fill[(int)entry.Level]), 1.5f))
                using (GraphicsPath path = Rounded(bounds.X + 0.8f, bounds.Y + 0.8f, bounds.Width - 1.6f, bounds.Height - 1.6f, 5))
                    graphics.DrawPath(pen, path);
            }
        }

        private Bitmap MakeTile(HanziAchievement entry)
        {
            int width = (int)Math.Ceiling(HanziWallLayout.CellWidth * Scale);
            int height = (int)Math.Ceiling(HanziWallLayout.CellHeight * Scale);
            Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.Clear(Palette.Surface); g.ScaleTransform(Scale, Scale);
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                int level = (int)entry.Level;
                RectangleF rect = new RectangleF(0.5f, 0.5f, 37, 41);
                using (GraphicsPath path = Rounded(rect.X, rect.Y, rect.Width, rect.Height, 5))
                {
                    if (level == 4)
                    {
                        using (LinearGradientBrush fill = new LinearGradientBrush(rect,
                            ArtTheme.Mix(Palette.Fill[4], Palette.Gold, 0.20), Palette.Fill[4], 72f)) g.FillPath(fill, path);
                    }
                    else using (SolidBrush fill = new SolidBrush(Palette.Fill[level])) g.FillPath(fill, path);
                    using (Pen edge = new Pen(Palette.Edge[level])) g.DrawPath(edge, path);
                }
                if (level == 0)
                {
                    using (Pen shadow = new Pen(Color.FromArgb(35, Color.Black))) g.DrawLine(shadow, 5, 2, 32, 2);
                    using (Pen rim = new Pen(Color.FromArgb(22, Color.White))) g.DrawLine(rim, 5, 40, 32, 40);
                }
                if (level >= 3)
                {
                    using (Pen shine = new Pen(Color.FromArgb(115, Palette.Gold))) g.DrawLine(shine, 6, 2, 31, 2);
                    using (SolidBrush ink = new SolidBrush(Palette.Ink[level]))
                        g.DrawString(entry.CountLabel, _count, ink, new RectangleF(2, 30, 32, 10), _right);
                }
                using (SolidBrush ink = new SolidBrush(Palette.Ink[level]))
                    g.DrawString(entry.Glyph, _glyph, ink, new RectangleF(1, level >= 3 ? 1 : 4, 35, 31), _center);
                if (level == 4)
                {
                    using (Pen star = new Pen(Palette.Ink[4], 1.2f))
                    {
                        g.DrawLine(star, 31, 4, 31, 10); g.DrawLine(star, 28, 7, 34, 7);
                    }
                }
            }
            return bitmap;
        }

        private static GraphicsPath Rounded(float x, float y, float w, float h, float radius)
        {
            float d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(x, y, d, d, 180, 90); path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90); path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure(); return path;
        }

        public void Dispose()
        {
            foreach (Bitmap bitmap in _tiles.Values) bitmap.Dispose();
            _tiles.Clear(); _order.Clear(); _glyph.Dispose(); _count.Dispose(); _center.Dispose(); _right.Dispose();
        }
    }
}
