using System;
using System.Drawing;

namespace KeyMouseStats
{
    /// <summary>
    /// sRGB 相对亮度 / 对比度 / 合成工具。与 ArtTheme 中的旧实现同口径，
    /// 供语义颜色解析和独立测试共用；不持有任何 GDI 资源。
    /// </summary>
    internal static class ColorContrast
    {
        internal static double LinearChannel(int value)
        {
            double v = Math.Max(0, Math.Min(255, value)) / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        internal static double RelativeLuminance(Color c)
        {
            return 0.2126 * LinearChannel(c.R) + 0.7152 * LinearChannel(c.G) + 0.0722 * LinearChannel(c.B);
        }

        internal static double ContrastRatio(Color a, Color b)
        {
            double la = RelativeLuminance(a), lb = RelativeLuminance(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        internal static bool IsLight(Color c)
        {
            return RelativeLuminance(c) > 0.5;
        }

        internal static Color Composite(Color foreground, int alpha, Color background)
        {
            int a = Math.Max(0, Math.Min(255, alpha));
            return Color.FromArgb(
                (foreground.R * a + background.R * (255 - a)) / 255,
                (foreground.G * a + background.G * (255 - a)) / 255,
                (foreground.B * a + background.B * (255 - a)) / 255);
        }

        /// <summary>
        /// 把前景色朝安全方向微调，直到达到目标对比度；只在解析层使用，
        /// 不修改主题原始字段，也不会把颜色简单压成纯黑/纯白。
        /// </summary>
        internal static Color Ensure(Color foreground, Color background, double target)
        {
            if (ContrastRatio(foreground, background) >= target) return foreground;
            Color targetColor = IsLight(background)
                ? Color.FromArgb(22, 24, 29)
                : Color.FromArgb(245, 247, 252);
            Color current = foreground;
            for (int i = 0; i < 24; i++)
            {
                current = ArtTheme.Mix(current, targetColor, 0.12);
                if (ContrastRatio(current, background) >= target) break;
            }
            return current;
        }

        internal static double Distance(Color a, Color b)
        {
            double dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
            return Math.Sqrt(dr * dr + dg * dg + db * db);
        }
    }

    /// <summary>
    /// 时间洞察的语义颜色解析结果。值只包含 Color，不持有 Brush/Bitmap/Graphics。
    /// 解析优先级：显式主题覆盖 → 现有主题字段派生 → 明暗安全回退。
    /// </summary>
    internal sealed class InsightSemanticColors
    {
        public Color Background;
        public Color Card;
        /// <summary>卡片底色与背景合成后的近似承载面，用于对比度解析。</summary>
        public Color Surface;
        public Color Text;
        public Color Muted;
        public Color Line;

        public Color DataActive;
        public Color DataObservedIdle;
        public Color DataUnrecorded;
        public Color DataUnrecordedHatch;
        public Color DataFuture;

        public Color FlowDeep;
        public Color FlowNormal;
        public Color FlowFragmented;
        public Color FlowIdle;
        public Color FlowDeepHighlight;

        public Color InteractionHover;
        public Color InteractionSelected;
        public Color InteractionSelectedFill;
        public Color InteractionFocus;

        public Color TimelineNow;
        public Color TimelineCursor;
        public Color DisabledText;

        public Color ChartTrack;
        public Color ChartGrid;
        public Color ChartText;
        public Color InsightHighlight;
        public Color InsightMuted;

        /// <summary>
        /// 状态色。原先成功/失败提示各自直接取主题的 Green / Red,于是「保存失败」会画在绿色胶囊里。
        /// 三个状态统一从这里取,并各自保证 4.5:1 —— 状态语义不再取决于调用方挑了哪个主题字段。
        /// </summary>
        public Color StatusSuccess;
        public Color StatusWarning;
        public Color StatusDanger;

        /// <summary>
        /// 卡片描边。原先同一个「抬起来的面」在总览是实色 Line、在提醒/胶囊里是 90~110 的半透明 Line、
        /// 在筛选托盘里又掺了正文色 —— 同一个产品里三种边线。现在一律从这里取。
        /// </summary>
        public Color CardEdge;

        private static InsightSemanticColors _cached;
        private static ArtTheme _cachedTheme;
        private static int _cachedThemeId = int.MinValue;
        private static InsightSemanticColors _legacyCached;
        private static ArtTheme _legacyTheme;
        private static int _legacyThemeId = int.MinValue;
        private static bool _legacyForTests;
        internal static int BuildCount;

        /// <summary>仅验收 harness 用于生成 Phase 2.1 的“改造前”对比图；生产路径永不打开。</summary>
        internal static void UseLegacyColorsForTests(bool enabled)
        {
            _legacyForTests = enabled;
            _legacyCached = null;
            _legacyTheme = null;
            _legacyThemeId = int.MinValue;
        }

        /// <summary>当前主题的语义色。只有主题对象或 ThemeId 真正变化时才重新解析。</summary>
        internal static InsightSemanticColors Current
        {
            get
            {
                ArtTheme theme = ArtTheme.Current;
                int id = Store.ThemeId;
                if (_legacyForTests)
                {
                    if (_legacyCached == null || _legacyThemeId != id
                        || !object.ReferenceEquals(_legacyTheme, theme))
                    {
                        _legacyCached = BuildLegacy(theme);
                        _legacyTheme = theme;
                        _legacyThemeId = id;
                    }
                    return _legacyCached;
                }
                if (_cached == null || _cachedThemeId != id || !object.ReferenceEquals(_cachedTheme, theme))
                {
                    _cached = Build(theme, id);
                    _cachedTheme = theme;
                    _cachedThemeId = id;
                    BuildCount++;
                }
                return _cached;
            }
        }

        internal static void Invalidate()
        {
            _cached = null;
            _cachedTheme = null;
            _cachedThemeId = int.MinValue;
        }

        internal Color DataColor(RhythmIntervalKind kind)
        {
            if (kind == RhythmIntervalKind.Active) return DataActive;
            if (kind == RhythmIntervalKind.ObservedIdle) return DataObservedIdle;
            if (kind == RhythmIntervalKind.Future) return DataFuture;
            return DataUnrecorded;
        }

        internal Color FlowColor(FlowState state)
        {
            if (state == FlowState.Deep) return FlowDeep;
            if (state == FlowState.Normal) return FlowNormal;
            if (state == FlowState.Idle) return FlowIdle;
            return FlowFragmented;
        }

        internal static InsightSemanticColors Build(ArtTheme theme, int themeId)
        {
            if (theme == null) theme = ArtTheme.All[0];
            InsightSemanticColors p = new InsightSemanticColors();
            p.Background = theme.Background;
            p.Card = theme.Card;
            p.Text = theme.Text;
            p.Muted = theme.Muted;
            p.Line = theme.Line;
            p.Surface = EffectiveSurface(theme, themeId);
            p.CardEdge = theme.Line;
            Color surface = p.Surface;

            // 数据状态：保留每个主题原有的 Green / Orange，只在对比不足时做安全提亮/压暗。
            // 给实际截图中的半透明卡片留一点余量，不只卡在 3.0/4.5 的临界线上。
            p.DataActive = ColorContrast.Ensure(theme.Green, surface, 3.3);
            p.DataObservedIdle = ColorContrast.Ensure(theme.Orange, surface, 3.4);

            bool light = ColorContrast.IsLight(p.Background);
            p.DataUnrecorded = ArtTheme.Mix(p.Card, p.Text, light ? 0.18 : 0.13);
            p.DataUnrecordedHatch = Color.FromArgb(70,
                ArtTheme.Mix(p.Text, p.Background, light ? 0.22 : 0.12));
            p.DataFuture = light
                ? ArtTheme.Mix(p.Background, p.Card, 0.30)
                : ArtTheme.Mix(p.Background, p.Card, 0.55);

            // 交互色与数据色分离：选中、焦点、当前线、游标各有独立令牌。
            p.InteractionSelected = ColorContrast.Ensure(theme.Cyan, surface, 3.0);
            p.InteractionSelectedFill = Color.FromArgb(40, p.InteractionSelected);
            p.InteractionHover = ColorContrast.Ensure(p.Text, surface, 3.0);
            p.InteractionFocus = ColorContrast.Ensure(p.Text, surface, 4.5);
            p.TimelineNow = ColorContrast.Ensure(theme.Cyan, surface, 3.0);
            p.TimelineCursor = ColorContrast.Ensure(theme.Purple, surface, 3.0);
            p.DisabledText = ArtTheme.Mix(p.Muted, p.Card, 0.58);

            p.ChartText = ColorContrast.Ensure(p.Muted, surface, 5.0);
            p.InsightMuted = p.ChartText;
            p.ChartTrack = Color.FromArgb(22, p.Text);
            p.ChartGrid = Color.FromArgb(48, p.Text);
            p.InsightHighlight = ColorContrast.Ensure(
                ArtTheme.Mix(theme.Orange, theme.Text, 0.18), surface, 4.5);

            p.StatusSuccess = ColorContrast.Ensure(theme.Green, surface, 4.5);
            p.StatusWarning = ColorContrast.Ensure(theme.Orange, surface, 4.5);
            p.StatusDanger = ColorContrast.Ensure(theme.Red, surface, 4.5);

            // 心流三态从主题的 Cyan / Green / Orange 派生，保持主题血统但不等同于强调色。
            Color blue = Color.FromArgb(74, 122, 214);
            p.FlowDeep = ColorContrast.Ensure(ArtTheme.Mix(theme.Cyan, blue, 0.46), surface, 3.2);
            p.FlowNormal = ColorContrast.Ensure(ArtTheme.Mix(theme.Green, theme.Cyan, 0.35), surface, 3.2);
            p.FlowFragmented = ColorContrast.Ensure(theme.Orange, surface, 3.2);
            p.FlowIdle = Color.FromArgb(18, p.Muted);
            p.FlowDeepHighlight = Color.FromArgb(70,
                ArtTheme.Mix(p.FlowNormal, Color.White, 0.25));

            ApplyPriorityOverrides(theme, p);
            return p;
        }

        /// <summary>
        /// 美术主题的卡片是半透明渐变；用卡片色与背景色按 216/176 alpha 合成，
        /// 得到比原始 Card 更接近实际承载面的颜色。普通主题直接使用 Card。
        /// </summary>
        private static Color EffectiveSurface(ArtTheme theme, int themeId)
        {
            bool art = themeId == 2 || themeId == 5 || themeId == 6 || themeId == 7
                || themeId == 8 || themeId == 9 || themeId == 10 || themeId == 11 || themeId == 12;
            bool builtIn = false;
            for (int i = 0; i < ArtTheme.All.Length; i++)
                if (object.ReferenceEquals(ArtTheme.All[i], theme)) { builtIn = true; break; }
            if (!builtIn) art = true;
            if (!art) return theme.Card;
            int alpha = themeId == 5 ? 176 : 216;
            return ColorContrast.Composite(theme.Card, alpha, theme.Background);
        }

        /// <summary>只覆盖确有需要的主题；其余主题继续使用派生规则。</summary>
        private static void ApplyPriorityOverrides(ArtTheme theme, InsightSemanticColors p)
        {
            string name = theme == null ? "" : theme.Name;
            if (name == "午夜蓝")
            {
                p.FlowDeep = Hex("648DE6");
                p.FlowNormal = Hex("40BEBB");
                p.FlowFragmented = Hex("E3A24C");
                p.InsightHighlight = Hex("F0C46A");
            }
            else if (name == "古剑奇谭 · 琴心剑魄")
            {
                p.FlowDeep = Hex("779ACB");
                p.FlowNormal = Hex("5FBCA9");
                p.FlowFragmented = Hex("D5A657");
                p.InsightHighlight = Hex("E2B86A");
            }
            else if (name == "奶油手账")
            {
                p.FlowDeep = Hex("4C6DA5");
                p.FlowNormal = Hex("327E70");
                p.FlowFragmented = Hex("AD741F");
                p.InsightHighlight = Hex("8A5A12");
            }
            else
            {
                return;
            }

            // 候选色也必须过安全线；不为了“好看”牺牲可读性。
            p.FlowDeep = ColorContrast.Ensure(p.FlowDeep, p.Surface, 3.2);
            p.FlowNormal = ColorContrast.Ensure(p.FlowNormal, p.Surface, 3.2);
            p.FlowFragmented = ColorContrast.Ensure(p.FlowFragmented, p.Surface, 3.2);
            p.FlowDeepHighlight = Color.FromArgb(70,
                ArtTheme.Mix(p.FlowNormal, Color.White, 0.25));
        }

        /// <summary>Phase 2.1 的旧取值快照，仅用于前后对比；不参与生产解析。</summary>
        private static InsightSemanticColors BuildLegacy(ArtTheme theme)
        {
            if (theme == null) theme = ArtTheme.All[0];
            InsightSemanticColors p = new InsightSemanticColors();
            p.Background = theme.Background;
            p.Card = theme.Card;
            p.Surface = theme.Card;
            p.Text = theme.Text;
            p.Muted = theme.Muted;
            p.Line = theme.Line;
            p.CardEdge = theme.Line;
            p.DataActive = theme.Green;
            p.DataObservedIdle = theme.Orange;
            p.DataUnrecorded = ArtTheme.Mix(theme.Card, theme.Text, 0.10);
            p.DataUnrecordedHatch = Color.FromArgb(38, theme.Text);
            p.DataFuture = ArtTheme.Mix(theme.Background, theme.Card, 0.55);
            p.FlowDeep = Color.FromArgb(74, 122, 214);
            p.FlowNormal = Color.FromArgb(64, 196, 190);
            p.FlowFragmented = Color.FromArgb(226, 160, 72);
            p.FlowIdle = Color.FromArgb(18, 128, 138, 152);
            p.FlowDeepHighlight = Color.FromArgb(70, 64, 220, 180);
            p.InteractionSelected = theme.Cyan;
            p.InteractionSelectedFill = Color.FromArgb(34, theme.Cyan);
            p.InteractionHover = Color.FromArgb(180, theme.Text);
            p.InteractionFocus = Color.FromArgb(210, theme.Text);
            p.TimelineNow = theme.Cyan;
            p.TimelineCursor = theme.Accent;
            p.DisabledText = Color.FromArgb(84, theme.Muted);
            p.ChartTrack = Color.FromArgb(22, theme.Text);
            p.ChartGrid = Color.FromArgb(48, theme.Text);
            p.ChartText = theme.Muted;
            p.InsightMuted = theme.Muted;
            p.InsightHighlight = Color.FromArgb(190, 140, 42);
            return p;
        }

        private static Color Hex(string value)
        {
            return Color.FromArgb(255, Color.FromArgb(Convert.ToInt32(value, 16)));
        }
    }
}
