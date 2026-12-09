using System.Drawing;
using System.Drawing.Drawing2D;

namespace KeyMouseStats
{
    /// <summary>
    /// 无状态绘制原语。主题层与页面层都可以引用,避免主题反向依赖 Dashboard。
    /// </summary>
    internal static class UiPrimitives
    {
        /// <summary>
        /// 间距与控件尺寸标尺。新代码一律从这里取值,不再写裸浮点;
        /// 存量硬编码按页面逐步迁移,迁移完之前两套数值并存但不允许新增第三套。
        /// </summary>
        internal static class Metrics
        {
            internal const float SpaceXs = 4f;
            internal const float SpaceSm = 8f;
            internal const float SpaceMd = 12f;
            internal const float SpaceLg = 16f;
            internal const float SpaceXl = 24f;

            internal const float ChipHeight = 30f;
            internal const float ChipRadius = 8f;

            /// <summary>焦点环:线宽 2px。主线画在控件外侧,偏好控件因自身裁剪画在内侧。</summary>
            internal const float FocusRingWidth = 2f;
            internal const float FocusRingOutset = 2f;
        }

        internal static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
        {
            GraphicsPath p = new GraphicsPath();
            if (w < r * 2) r = w / 2;
            if (h < r * 2) r = h / 2;
            if (r < 0.5f) { p.AddRectangle(new RectangleF(x, y, w, h)); return p; }
            p.AddArc(x, y, r * 2, r * 2, 180, 90);
            p.AddArc(x + w - r * 2, y, r * 2, r * 2, 270, 90);
            p.AddArc(x + w - r * 2, y + h - r * 2, r * 2, r * 2, 0, 90);
            p.AddArc(x, y + h - r * 2, r * 2, r * 2, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>
        /// 全站唯一的焦点环画法。原先主界面是实线 1.8px + 青/语义色,偏好设置是点线 1.5px + 主题强调色 ——
        /// 同一个产品里两套焦点环,键盘用户会以为切到了别的界面。
        /// 现在统一线宽与颜色;几何由调用方给(主线外扩、偏好控件内缩,因为 WinForms 控件会裁掉自身边界外的像素)。
        /// </summary>
        internal static void FocusRing(Graphics g, RectangleF rect, float radius, Color color)
        {
            using (GraphicsPath path = RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, radius))
            using (Pen pen = new Pen(color, Metrics.FocusRingWidth)) g.DrawPath(pen, path);
        }
    }
}
