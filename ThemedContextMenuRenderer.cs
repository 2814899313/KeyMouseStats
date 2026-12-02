using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KeyMouseStats
{
    /// <summary>
    /// 统一自绘右键菜单：圆角主题底板、柔和分隔线、主题色勾选徽标与悬停高亮。
    /// 深浅主题共用同一套绘制，只从 ArtTheme.Current 取色。
    /// </summary>
    internal sealed class ThemedContextMenuRenderer : ToolStripRenderer
    {
        private const int CornerRadius = 10;

        private static ArtTheme Theme { get { return ArtTheme.Current; } }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            ArtTheme theme = Theme;
            bool dark = IsDark(theme);
            ToolStripDropDown drop = e.ToolStrip as ToolStripDropDown;
            if (drop != null && drop.Region == null && drop.IsHandleCreated)
            {
                try
                {
                    drop.BeginInvoke((MethodInvoker)delegate
                    {
                        if (drop != null && !drop.IsDisposed) ApplyRoundedRegion(drop);
                    });
                }
                catch (Exception) { }
            }
            Rectangle bounds = new Rectangle(Point.Empty, e.ToolStrip.Size);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Rounded(bounds, CornerRadius))
            {
                if (dark)
                {
                    using (LinearGradientBrush fill = new LinearGradientBrush(
                        new RectangleF(0, 0, Math.Max(1, bounds.Width), Math.Max(1, bounds.Height)),
                        theme.Card, theme.Raised, 90f))
                        e.Graphics.FillPath(fill, path);
                }
                else
                {
                    using (SolidBrush fill = new SolidBrush(theme.Card)) e.Graphics.FillPath(fill, path);
                }
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            ArtTheme theme = Theme;
            Rectangle bounds = new Rectangle(0, 0, Math.Max(1, e.ToolStrip.Width - 1), Math.Max(1, e.ToolStrip.Height - 1));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Rounded(bounds, CornerRadius))
            using (Pen edge = new Pen(theme.Line, 1f)) e.Graphics.DrawPath(edge, path);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            ArtTheme theme = Theme;
            Rectangle bounds = e.AffectedBounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(IsDark(theme) ? 58 : 40, theme.Raised)))
                e.Graphics.FillRectangle(fill, bounds);
            using (Pen line = new Pen(Color.FromArgb(38, theme.Line)))
                e.Graphics.DrawLine(line, bounds.Right - 1, bounds.Top + 8, bounds.Right - 1, bounds.Bottom - 8);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            ArtTheme theme = Theme;
            bool dark = IsDark(theme);
            Rectangle bounds = new Rectangle(2, 1, Math.Max(1, e.Item.Width - 4), Math.Max(1, e.Item.Height - 2));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Rounded(bounds, 6))
            {
                using (SolidBrush fill = new SolidBrush(ArtTheme.Mix(theme.Card, theme.Accent, dark ? .22 : .13)))
                    e.Graphics.FillPath(fill, path);
                using (Pen edge = new Pen(Color.FromArgb(dark ? 90 : 48, theme.Accent)))
                    e.Graphics.DrawPath(edge, path);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            ArtTheme theme = Theme;
            Color ink = e.Item.ForeColor;
            bool dark = IsDark(theme);
            if (dark && ink.GetBrightness() < .45f) ink = theme.Text;
            if (!dark && ink.GetBrightness() > .80f) ink = theme.Text;
            if (!e.Item.Enabled) e.TextColor = Color.FromArgb(130, theme.Muted);
            else if (e.Item.Selected) e.TextColor = theme.Text;
            else e.TextColor = ink;
            e.TextFormat |= TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            ArtTheme theme = Theme;
            int y = e.Item.Height / 2;
            int left = e.Vertical ? e.Item.Height / 2 : 12;
            int right = e.Vertical ? y : e.Item.Width - 12;
            using (Pen soft = new Pen(Color.FromArgb(54, theme.Line), 1f))
            {
                if (e.Vertical) e.Graphics.DrawLine(soft, y, 6, y, e.Item.Height - 6);
                else e.Graphics.DrawLine(soft, left, y, right, y);
            }
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            ArtTheme theme = Theme;
            Rectangle area = e.ImageRectangle;
            if (area.Width <= 0 || area.Height <= 0)
                area = new Rectangle(6, (e.Item.Height - 16) / 2, 16, 16);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float size = Math.Min(16f, Math.Min(area.Width, area.Height));
            RectangleF circle = new RectangleF(
                area.X + (area.Width - size) / 2f,
                area.Y + (area.Height - size) / 2f,
                size, size);
            using (SolidBrush fill = new SolidBrush(theme.Accent)) e.Graphics.FillEllipse(fill, circle);
            using (Pen check = new Pen(theme.OnAccent, 1.7f))
            {
                check.StartCap = LineCap.Round; check.EndCap = LineCap.Round; check.LineJoin = LineJoin.Round;
                float cx = circle.X + size * .26f, cy = circle.Y + size * .53f;
                e.Graphics.DrawLines(check, new[]
                {
                    new PointF(cx, cy),
                    new PointF(cx + size * .17f, cy + size * .18f),
                    new PointF(cx + size * .50f, cy - size * .18f)
                });
            }
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            ArtTheme theme = Theme;
            Color ink = e.Item.Enabled ? (e.Item.Selected ? theme.Text : theme.Muted) : Color.FromArgb(120, theme.Muted);
            Rectangle b = e.ArrowRectangle;
            float cx = b.X + b.Width / 2f, cy = b.Y + b.Height / 2f;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen pen = new Pen(ink, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                e.Graphics.DrawLines(pen, new[]
                {
                    new PointF(cx - 3, cy - 5),
                    new PointF(cx + 2, cy),
                    new PointF(cx - 3, cy + 5)
                });
        }

        /// <summary>给下拉菜单套圆角 Region；每次尺寸变化重建，旧 Region 立即释放。</summary>
        internal static void ApplyRoundedRegion(ToolStripDropDown menu)
        {
            if (menu == null || menu.Width <= 0 || menu.Height <= 0) return;
            Region old = menu.Region;
            using (GraphicsPath path = Rounded(new Rectangle(0, 0, menu.Width, menu.Height), CornerRadius))
                menu.Region = new Region(path);
            if (old != null) old.Dispose();
        }

        private static bool IsDark(ArtTheme theme)
        {
            return ArtTheme.RelativeLuminance(theme.Card) < .42;
        }

        private static GraphicsPath Rounded(Rectangle rect, int radius)
        {            GraphicsPath path = new GraphicsPath();
            int d = Math.Max(0, Math.Min(radius * 2, Math.Min(rect.Width, rect.Height)));
            if (d <= 0)
            {
                path.AddRectangle(rect);
                return path;
            }
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
