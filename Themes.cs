using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KeyMouseStats
{
    internal static class InteractionBadge
    {
        internal static void Draw(Graphics g,RectangleF rect,Font font,string text)
        {
            ArtTheme theme=ArtTheme.Current;
            int id=ArtTheme.Validate(Store.ThemeId);
            Color accent=id==12?theme.Cyan:id==5?theme.Purple:id==6?theme.Cyan:id==7?theme.Red:id==8?theme.Green:id==10?theme.Orange:theme.Accent;
            // Quiet status, not another outlined action button. Keep its footprint fixed across themes.
            using(GraphicsPath shape=new GraphicsPath())
            {
                float radius=id==8?2:id==6||id==7||id==4?4:rect.Height/2;
                float d=radius*2;
                shape.AddArc(rect.X,rect.Y,d,d,180,90);shape.AddArc(rect.Right-d,rect.Y,d,d,270,90);
                shape.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90);shape.AddArc(rect.X,rect.Bottom-d,d,d,90,90);shape.CloseFigure();
                using(SolidBrush bg=new SolidBrush(Color.FromArgb(id==5?230:215,ArtTheme.Mix(theme.Card,accent,id==5?.07:.045))))g.FillPath(bg,shape);
            }
            float x=rect.X+13,y=rect.Y+rect.Height/2;
            if(id==5)NikkiArt.Star(g,x,y,4,accent);
            else if(id==12)
            { GujianArt.Ornament(g,1,new RectangleF(x-6,y-6,12,12),1f); }
            else if(id==2)
            { OriArt.Ornament(g,10,new RectangleF(x-5,y-5,10,10),1f); }
            else if(id==6)
            {
                using(Pen pen=new Pen(accent,1.3f)){g.DrawArc(pen,x-4,y-4,8,8,35,280);g.DrawLine(pen,x,y,x+3,y-3);}
            }
            else if(id==7)
            {
                using(Pen pen=new Pen(accent,1.3f))g.DrawLines(pen,new[]{new PointF(x-5,y),new PointF(x-2,y),new PointF(x,y-4),new PointF(x+2,y+3),new PointF(x+4,y)});
            }
            else if(id==8)
            {
                using(SolidBrush brush=new SolidBrush(accent)){g.FillRectangle(brush,x-4,y-3,3,3);g.FillRectangle(brush,x,y-3,3,3);g.FillRectangle(brush,x-4,y+1,3,3);g.FillRectangle(brush,x,y+1,3,3);}
            }
            else if(id==10)
            { using(Pen pen=new Pen(accent,1.2f)){g.DrawEllipse(pen,x-4,y-4,8,8);g.DrawLine(pen,x-3,y,x+3,y);g.DrawLine(pen,x,y-3,x,y+3);} }
            else using(SolidBrush dot=new SolidBrush(accent))g.FillEllipse(dot,x-2.5f,y-2.5f,5,5);
            string label=text.Replace("●","").Trim();
            if(label=="今日累积中")label="今日 · 累积中";
            RectangleF labelRect=new RectangleF(rect.X+24,rect.Y,rect.Width-29,rect.Height);
            using(SolidBrush ink=new SolidBrush(ArtTheme.Mix(theme.Text,accent,.18)))
            using(StringFormat format=new StringFormat{Alignment=StringAlignment.Near,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})g.DrawString(label,font,ink,labelRect,format);
        }
    }
    internal static class HeatScale
    {
        private static readonly Color[] Stops = {
            Color.FromArgb(42,80,204), Color.FromArgb(20,180,220),
            Color.FromArgb(245,221,67), Color.FromArgb(244,131,40), Color.FromArgb(209,47,45)
        };
        private static readonly Color[] DreamStops = {Color.FromArgb(80,112,190),Color.FromArgb(83,166,189),Color.FromArgb(225,196,115),Color.FromArgb(219,133,116),Color.FromArgb(186,57,101)};
        private static readonly Color[] BalatroStops={Color.FromArgb(54,88,191),Color.FromArgb(77,189,211),Color.FromArgb(228,201,105),Color.FromArgb(233,132,91),Color.FromArgb(219,71,79)};
        private static readonly Color[] WuxiaStops={Color.FromArgb(24,67,91),Color.FromArgb(36,132,132),Color.FromArgb(213,190,107),Color.FromArgb(191,91,54),Color.FromArgb(143,35,43)};
        private static readonly Color[] OriStops={Color.FromArgb(22,52,104),Color.FromArgb(29,168,190),Color.FromArgb(210,248,255),Color.FromArgb(161,111,218),Color.FromArgb(244,190,91)};
        private static readonly Color[] GujianStops={Color.FromArgb(16,48,76),Color.FromArgb(34,151,151),Color.FromArgb(222,236,205),Color.FromArgb(213,157,78),Color.FromArgb(174,56,48)};
        private static readonly Color[] HaloStops = {Color.FromArgb(47,96,181),Color.FromArgb(57,163,201),Color.FromArgb(219,216,143),Color.FromArgb(218,153,67),Color.FromArgb(205,75,54)};
        public static Color At(double fraction)
        {
            if(GujianArt.Active){Color[] stops=GujianStops;double p=Math.Max(0,Math.Min(1,fraction))*4;int i=Math.Min(3,(int)p);return ArtTheme.Mix(stops[i],stops[i+1],p-i);}
            if(OriArt.Active){Color[] stops=OriStops;double p=Math.Max(0,Math.Min(1,fraction))*4;int i=Math.Min(3,(int)p);return ArtTheme.Mix(stops[i],stops[i+1],p-i);}
            if(WuxiaArt.Active){Color[] stops=WuxiaStops;double p=Math.Max(0,Math.Min(1,fraction))*4;int i=Math.Min(3,(int)p);return ArtTheme.Mix(stops[i],stops[i+1],p-i);}
            if(BalatroArt.Active){Color[] stops=BalatroStops;double p=Math.Max(0,Math.Min(1,fraction))*4;int i=Math.Min(3,(int)p);return ArtTheme.Mix(stops[i],stops[i+1],p-i);}
            if(HaloArt.Active)
            {
                double p=Math.Max(0,Math.Min(1,fraction))*4;int i=Math.Min(3,(int)p);
                return ArtTheme.Mix(HaloStops[i],HaloStops[i+1],p-i);
            }
            if(NikkiArt.Active)
            {
                double p=Math.Max(0,Math.Min(1,fraction))*4;int i=Math.Min(3,(int)p);
                return ArtTheme.Mix(DreamStops[i],DreamStops[i+1],p-i);
            }
            double position = Math.Max(0, Math.Min(1, fraction)) * (Stops.Length - 1);
            int index = Math.Min(Stops.Length - 2, (int)position);
            return ArtTheme.Mix(Stops[index], Stops[index + 1], position - index);
        }
        public static Color Zero { get { return ArtTheme.Mix(ArtTheme.Current.Card, ArtTheme.Current.Text, 0.12); } }
        public static void Bar(Graphics g, RectangleF rect)
        {
            int steps = Math.Max(2, (int)rect.Width);
            for (int i = 0; i < steps; i++)
                using (SolidBrush brush = new SolidBrush(At((double)i / (steps - 1))))
                    g.FillRectangle(brush, rect.X + i * rect.Width / steps, rect.Y, rect.Width / steps + 0.5f, rect.Height);
        }
    }

    /// <summary>
    /// 三键通道的独立热力色阶(Milestone 2 / 3.3)。
    ///   0 全部点击 → 直接委托经典 HeatScale,保证与 v2.4.0 逐格一致;
    ///   1 左键 = 晴空蓝青,2 右键 = 琥珀暖橙,3 中键 = 紫罗兰洋红。
    /// 三条新色阶都从**主题自身**的 Cyan / Orange / Purple 派生:
    /// 低端压向 Card(与卡片底分离)、高端提向 Text —— 对比度天然跟随 13 套主题,
    /// 不引入新的对比度风险;格子上的文字由 HeatInk 按底色亮度反选,保持可读。
    /// </summary>
    internal static class ChannelScale
    {
        internal const int All = 0, Left = 1, Right = 2, Middle = 3;
        internal const int Count = 4;
        internal static readonly string[] Names = { "全部点击", "左键", "右键", "中键" };

        internal static string NameOf(int channel)
        {
            return channel >= 0 && channel < Names.Length ? Names[channel] : Names[0];
        }

        /// <summary>该通道在主题里的主色。用于图例高亮与胶囊点缀。</summary>
        internal static Color Accent(int channel)
        {
            ArtTheme theme = ArtTheme.Current;
            if (channel == Left) return theme.Cyan;
            if (channel == Right) return theme.Orange;
            if (channel == Middle) return theme.Purple;
            return theme.Accent;
        }

        /// <summary>通道色阶。channel 0 完全等于旧 HeatScale,不做任何偏移。</summary>
        internal static Color At(int channel, double fraction)
        {
            if (channel <= All) return HeatScale.At(fraction);
            ArtTheme theme = ArtTheme.Current;
            Color accent = Accent(channel);
            double p = Math.Max(0, Math.Min(1, fraction));
            if (p < 0.5)
            {
                Color dark = ArtTheme.Mix(theme.Card, accent, 0.20);
                return ArtTheme.Mix(dark, accent, p / 0.5);
            }
            return ArtTheme.Mix(accent, theme.Text, (p - 0.5) / 0.5 * 0.34);
        }

        /// <summary>与 ClickHeat.Heat 同构:对数归一 + 0.85 gamma。channel 0 结果逐位一致。</summary>
        internal static Color For(int channel, long count, long max)
        {
            if (count <= 0 || max <= 0) return HeatScale.Zero;
            double fraction = Math.Log(1.0 + count) / Math.Log(1.0 + max);
            return At(channel, Math.Pow(Math.Min(1, fraction), 0.85));
        }

        /// <summary>图例色带:跟随当前通道渲染对应渐变。</summary>
        internal static void Bar(Graphics g, RectangleF rect, int channel)
        {
            int steps = Math.Max(2, (int)rect.Width);
            for (int i = 0; i < steps; i++)
                using (SolidBrush brush = new SolidBrush(At(channel, (double)i / (steps - 1))))
                    g.FillRectangle(brush, rect.X + i * rect.Width / steps, rect.Y, rect.Width / steps + 0.5f, rect.Height);
        }
    }
    internal sealed class ArtTheme
    {
        public string Name;
        public Color Background, Card, Raised, Line, Text, Muted, Accent, Green, Orange, Purple, Red, Cyan, Sidebar, OnAccent;
        public int Radius;
        public static readonly ArtTheme[] All = {
            Create("午夜蓝", 13, "0F141E", "18202E", "1D2737", "303F54", "E9EDF6", "A0ABBC", "729BFF", "4BD2A8", "F1BB6F", "B19DF8", "FF6B81", "4CC9F0", "0C111A", "101622"),
            Create("奶油手账", 4, "F1EBDD", "FFFCF5", "FFFCF5", "CEC1AB", "382F27", "746452", "9C4A30", "357258", "93651B", "805C82", "B73943", "336E80", "E8DECB", "FFFFFF"),
            Create("奥日 · 灵光森林", 13, "050D20", "0B1D34", "102B43", "2B6078", "F0FCFF", "9ABCCB", "54D7F0", "65D6B4", "F2C66D", "A783E8", "D75B9C", "6DEAFF", "050B19", "07111D"),
            Create("霓虹夜航", 5, "130E25", "201536", "2C1B49", "604579", "F5ECFF", "C0AED7", "E68EFF", "63E3BC", "FFCB7A", "B49BFF", "FF83B4", "62DCEE", "0D091C", "200E30"),
            Create("蓝图工坊", 0, "EAF0F7", "FFFFFF", "FFFFFF", "9BB2CD", "142C4D", "4F6581", "235DB4", "237654", "976016", "7655A7", "B73353", "176C8E", "DDE7F3", "FFFFFF"),
            Create("暖暖 · 星愿织梦", 18, "F8F4FC", "FFFCFF", "F4ECF8", "DACBE3", "473B59", "796884", "9263AA", "548F8D", "B78945", "AE75A2", "BF537B", "578BAD", "F0E8F6", "FFFFFF"),
            Create("士官长 · 战术终端", 6, "0C141C", "14212A", "1C2C35", "3C5360", "E5ECE8", "A9BABF", "ADC184", "7EB99F", "D5AF62", "A0AFBF", "E27464", "63B8D8", "0A1118", "152119"),
            Create("生化危机 · 档案", 5, "111416", "1B2326", "293236", "536366", "EBEEE9", "B7C2C1", "DA7773", "8AB9A1", "D6AE72", "ACA6BA", "E27474", "7BAEBB", "0B1012", "221113"),
            Create("我的世界 · 方块", 2, "101D18", "1B2C23", "293E2D", "617458", "EDF0DB", "B5C6A5", "9BCB70", "75BDA0", "DEB26B", "B6A2D6", "DF8573", "70C9CF", "0B1711", "16220F"),
            Create("小丑牌 · 幻彩牌桌", 7, "101F23", "193037", "25424A", "507178", "F5E9CB", "ADC5C5", "F08075", "87C3A2", "E6B964", "BB99D6", "ED6F68", "6AD3DD", "0B181C", "271316"),
            Create("大侠立志传 · 碧血丹心", 5, "091318", "122226", "1C3031", "6B6048", "F2E7CA", "BDB49D", "B7453F", "54A194", "C8A55E", "8872A4", "B74449", "62B5B3", "071014", "FFF1D2"),
            Create("欧洲卡车 · 长途之路", 7, "07111E", "0E1C2B", "14283B", "31506A", "EDF4F8", "93A9B7", "E7A23B", "58BCA5", "F0A840", "8D86C9", "E46E5C", "3CCBE7", "08131F", "16130D"),
            Create("古剑奇谭 · 琴心剑魄", 7, "07121B", "10232D", "17343D", "557070", "F1E8D3", "A8B7B3", "49BFC3", "68A98D", "D5AA58", "8F78B6", "B74E46", "62E0DD", "061018", "081416")
        };
        private static Color Hex(string value) { return Color.FromArgb(255, Color.FromArgb(Convert.ToInt32(value, 16))); }
        private static ArtTheme Create(string name, int radius, params string[] c)
        {
            return new ArtTheme { Name = name, Radius = radius, Background = Hex(c[0]), Card = Hex(c[1]), Raised = Hex(c[2]),
                Line = Hex(c[3]), Text = Hex(c[4]), Muted = Hex(c[5]), Accent = Hex(c[6]), Green = Hex(c[7]), Orange = Hex(c[8]),
                Purple = Hex(c[9]), Red = Hex(c[10]), Cyan = Hex(c[11]), Sidebar = Hex(c[12]), OnAccent = Hex(c[13]) };
        }
        public static int Validate(int id)
        {
#if CLEAN_EDITION
            return 0;
#else
            return id >= 0 && id < All.Length ? id : 0;
#endif
        }
        public static ArtTheme Current
        {
            get
            {
                ArtTheme custom = CustomThemeStore.ActiveTheme;
                return custom != null ? custom : All[Validate(Store.ThemeId)];
            }
        }
        public static Color Mix(Color a, Color b, double amount)
        {
            amount = Math.Max(0, Math.Min(1, amount));
            return Color.FromArgb((int)(a.R + (b.R - a.R) * amount), (int)(a.G + (b.G - a.G) * amount), (int)(a.B + (b.B - a.B) * amount));
        }

        // ---- 对比度工具(供筛选胶囊底板/测试共用) ------------------------------------
        // 美术主题的原画是任意像素,任何"看起来很淡"的底板都必须按最坏情况(全白亮部)
        // 算一次对比度,否则就会出现「深色主题下勉强能看、压到灯笼上就消失」的问题。

        /// <summary>把前景色按 alpha(0-255)叠到不透明背景色上,返回合成后的颜色。</summary>
        public static Color Composite(Color foreground, int alpha, Color background)
        {
            int a = Math.Max(0, Math.Min(255, alpha));
            return Color.FromArgb((foreground.R * a + background.R * (255 - a)) / 255,
                (foreground.G * a + background.G * (255 - a)) / 255,
                (foreground.B * a + background.B * (255 - a)) / 255);
        }

        /// <summary>WCAG 2.1 相对亮度(0 全黑 ~ 1 全白)。与简单的 R/G/B 加权平均不同,含 sRGB 线性化。</summary>
        public static double RelativeLuminance(Color c)
        {
            return 0.2126 * LinearChannel(c.R) + 0.7152 * LinearChannel(c.G) + 0.0722 * LinearChannel(c.B);
        }

        private static double LinearChannel(int value)
        {
            double v = value / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        /// <summary>两色对比度(1~21)。正文小字按 WCAG AA 需 ≥ 4.5:1。</summary>
        public static double ContrastRatio(Color a, Color b)
        {
            double la = RelativeLuminance(a), lb = RelativeLuminance(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        /// <summary>
        /// 筛选胶囊托盘的不透明度。纯色主题的背景是平的,7% 的近白雾足够;
        /// 美术主题的原画会从这个 alpha 里透上来,必须抬到与卡片(216~236)同一档的近不透明。
        /// </summary>
        public static int FilterPlateAlpha { get { return ThemeArt.Active ? 232 : 18; } }

        /// <summary>滤镜托盘用的底色:纯色主题沿用近白的 Ctext(轻雾),美术主题改用卡片底色。</summary>
        public static Color FilterPlateColor { get { return ThemeArt.Active ? Current.Card : Current.Text; } }

        /// <summary>美术主题下未选中胶囊的字色透明度。Csub 是按深色底调的中灰,压在亮原画上只有 1.3~1.9:1。</summary>
        public static int FilterInkAlpha { get { return ThemeArt.Active ? 214 : 255; } }
    }

    internal sealed partial class Dashboard
    {
        private readonly RectangleF[] _themeRects = new RectangleF[ArtTheme.All.Length];
        private RectangleF _customThemeRect;
        private bool _customThemeHover;
        private float ThemePickerLabelTop
        {
            get { return FrameH < 600f ? FrameH - 100f : 490f; }
        }

        private float ThemePickerDotTop
        {
            get { return FrameH < 600f ? FrameH - 68f : 522f; }
        }

        private void PaintThemePicker(Graphics g)
        {
            PointF mouse = ToBase(_mouse);
            string name = CustomArt.Active ? CustomThemeStore.ActiveNameOr("自定义皮肤")
                : GujianArt.Active ? "琴心剑魄" : EuroTruckArt.Active ? "长途之路" : WuxiaArt.Active ? "碧血丹心" : ThemeShortName(ArtTheme.Validate(Store.ThemeId));
#if CLEAN_EDITION
            AppText(g, "外观 · " + (CustomArt.Active ? name : "清爽版"), _fSmall, Ctext, new RectangleF(24, ThemePickerLabelTop, 132, 24), false);
            AppText(g, CustomArt.Active ? "自定义壁纸 · " + CustomThemeStore.ActiveDim + "%" : "轻量基础界面", _fAxis, Csub, new RectangleF(24, ThemePickerLabelTop + 23, 132, 18), false);
#else
            for (int i = 0; i < ArtTheme.All.Length; i++)
            {
                RectangleF r = new RectangleF(24 + i % 7 * 19, ThemePickerDotTop + i / 7 * 24, 14, 14);
                _themeRects[i] = new RectangleF(r.X-2,r.Y-3,18,20);
                ArtTheme theme = ArtTheme.All[i];
                bool selected=Store.ThemeId==i && !CustomArt.Active;
                using (SolidBrush b = new SolidBrush(theme.Accent)) g.FillEllipse(b, r);
                if (selected || _themeRects[i].Contains(mouse))
                    using (Pen p = new Pen(selected ? Ctext : Csub, 1.5f))
                        g.DrawEllipse(p, r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6);
                if (_themeRects[i].Contains(mouse)) name = ThemeShortName(i);
            }
            if (CustomArt.Active && !_customThemeHover) name = CustomThemeStore.ActiveNameOr("自定义皮肤");
            AppText(g, "外观 · " + name, _fSmall, Csub, new RectangleF(24, ThemePickerLabelTop, 132, 24), false);
#endif
            PaintCustomThemeDot(g, mouse);
        }
        /// <summary>调色板末尾的「+ 自定义皮肤」圆点;有自定义壁纸时实心强调色。</summary>
        private void PaintCustomThemeDot(Graphics g, PointF mouse)
        {
            int index = ArtTheme.All.Length;
            RectangleF r = new RectangleF(24 + index % 7 * 19, ThemePickerDotTop + index / 7 * 24, 14, 14);
            _customThemeRect = new RectangleF(r.X - 2, r.Y - 3, 20, 20);
            _customThemeHover = _customThemeRect.Contains(mouse);
            bool active = CustomArt.Active;
            Color accent = active ? ArtTheme.Current.Accent : Csub;
            if (active)
                using (SolidBrush fill = new SolidBrush(accent)) g.FillEllipse(fill, r);
            else
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(30, Ctext))) g.FillEllipse(fill, r);
            using (Pen ring = new Pen(accent, 1.15f))
            {
                if (!active) ring.DashStyle = DashStyle.Dash;
                g.DrawEllipse(ring, r);
            }
            Color plus = active ? ArtTheme.Current.OnAccent : Ctext;
            using (Pen pen = new Pen(plus, 1.35f))
            {
                float cx = r.X + r.Width / 2f;
                float cy = r.Y + r.Height / 2f;
                g.DrawLine(pen, cx - 3.2f, cy, cx + 3.2f, cy);
                g.DrawLine(pen, cx, cy - 3.2f, cx, cy + 3.2f);
            }
            if (active || _customThemeHover)
                using (Pen outline = new Pen(active ? Ctext : Csub, 1.5f))
                    g.DrawEllipse(outline, r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6);
        }
        private void OpenCustomThemeDialog()
        {
            using (CustomThemeDialog dialog = new CustomThemeDialog()) dialog.ShowDialog(this);
            _paintedTheme = Store.ThemeId;
            RefreshThemeSurfaces();
        }
        private void RefreshThemeSurfaces()
        {
            InsightSemanticColors.Invalidate();
            BackColor = Cbg;
            if (_healthEditHost != null) _healthEditHost.SetScale(_s);
            if (_healthInfoHost != null) _healthInfoHost.SetScale(_s);
            RequestCustomComposite();
            foreach (Form form in Application.OpenForms)
            {
                StatsWidget widget = form as StatsWidget;
                if (widget != null) widget.RefreshTheme();
                form.Invalidate();
            }
        }
        /// <summary>侧栏主题名要放进 132 px,长名字用简称。</summary>
        private static string ThemeShortName(int id)
        {
            if (id == 11) return "长途之路";
            if (id == 10) return "碧血丹心";
            if (id == 12) return "琴心剑魄";
            if (id == 2) return "灵光森林";
            ArtTheme theme = ArtTheme.All[ArtTheme.Validate(id)];
            return theme == null ? "" : theme.Name;
        }
        private bool HandleThemeClick(PointF point)
        {
            if (_customThemeRect.Contains(point))
            {
                OpenCustomThemeDialog();
                return true;
            }
#if CLEAN_EDITION
            return false;
#else
            for (int i = 0; i < _themeRects.Length; i++) if (_themeRects[i].Contains(point))
            {
                Store.ThemeId = i;
                CustomThemeStore.ClearActive();
                NikkiArt.SyncTheme();
                RefreshThemeSurfaces();
                Store.Save();
                return true;
            }
            return false;
#endif
        }
        /// <summary>当前逻辑画布:不小于设计基准,大窗口时铺满整页。</summary>
        private RectangleF CurrentPageRect()
        {
            float pageW = BW, pageH = BH;
            try
            {
                float scale = LayoutFrame.Sanitize(_s);
                if (scale > 0f)
                {
                    if (ClientSize.Width / scale > pageW) pageW = ClientSize.Width / scale;
                    if (ClientSize.Height / scale > pageH) pageH = ClientSize.Height / scale;
                }
            }
            catch { }
            return new RectangleF(0, 0, pageW, pageH);
        }

        /// <summary>请求按当前物理视口预合成壁纸背景。只在尺寸/DPI/皮肤变化时调用。</summary>
        private void RequestCustomComposite()
        {
            int page = (int)_tab;
            if (!CustomArt.ActiveForPage(page) || !IsHandleCreated) return;
            float scale = LayoutFrame.Sanitize(_s);
            if (scale <= 0f) scale = 1f;
            RectangleF pageRect = CurrentPageRect();
            int width = (int)Math.Round(pageRect.Width * scale);
            int height = (int)Math.Round(pageRect.Height * scale);
            if (width > 0 && height > 0) CustomThemeStore.RequestComposite(width, height, scale, page);
        }

        /// <summary>后台合成完成:切回 UI 线程刷新一次,避免等 1 秒定时器。</summary>
        private void OnCustomCompositeReady(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    if (IsDisposed) return;
                    _sceneCacheValid = false;
                    ClearHoverCache();
                    RequestCustomComposite();
                    Invalidate();
                }));
            }
            catch { }
        }

        /// <summary>图标/徽章配置变化:场景底板失效并整窗重绘。</summary>
        private void OnIconPackChanged(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    if (IsDisposed) return;
                    _sceneCacheValid = false;
                    ClearHoverCache();
                    Invalidate();
                }));
            }
            catch { }
        }

        private void PaintThemeTexture(Graphics g)
        {
            // 3.0:主题原画按「当前逻辑尺寸」铺,而不是设计基准 BW×BH。
            // 基准是 1072×724,窗口一旦更大(2K,或 1080p@150% 的逻辑 1280×720 之外的实际值),
            // 原画就只盖住左上角那一块,右边和下方露出纯底色 —— 也就是大屏上看到的「背景只铺了一半」。
            // 小于基准时仍按基准画,避免原画被压扁。
            RectangleF pageRect = CurrentPageRect();
            float pageW = pageRect.Width, pageH = pageRect.Height;
            if (CustomArt.ActiveForPage((int)_tab))
            {
                CustomArt.DrawPage(g, pageRect, (int)_tab);
                return;
            }
            if(GujianArt.Active)GujianArt.DrawPage(g,(int)_tab,pageRect);
            if(OriArt.Active)OriArt.DrawPage(g,(int)_tab,pageRect);
            if(EuroTruckArt.Active)EuroTruckArt.DrawPage(g,(int)_tab,pageRect);
            if(WuxiaArt.Active)WuxiaArt.DrawPage(g,(int)_tab,pageRect);
            if(BalatroArt.Active)BalatroArt.DrawPage(g,(int)_tab,pageRect);
            if(MinecraftArt.Active)MinecraftArt.DrawPage(g,(int)_tab,pageRect);
            if(ResidentArt.Active)ResidentArt.DrawPage(g,(int)_tab,pageRect);
            if(HaloArt.Active)HaloArt.DrawPage(g,(int)_tab,pageRect);
            if(NikkiArt.Active)
            {
                NikkiArt.DrawPage(g,(int)_tab,pageRect);
            }
            if (Store.ThemeId == 1)
            {
                using (Pen p = new Pen(Color.FromArgb(22, Csub)))
                    for (int y = 130; y < pageH; y += 8) g.DrawLine(p, ContentX, y, pageW, y);
            }
            if (Store.ThemeId == 3 || Store.ThemeId == 4)
            {
                using (Pen p = new Pen(Color.FromArgb(Store.ThemeId == 3 ? 15 : 23, Cblue)))
                {
                    for (int x = ContentX; x < pageW; x += 24) g.DrawLine(p, x, 0, x, pageH);
                    for (int y = 0; y < pageH; y += 24) g.DrawLine(p, ContentX, y, pageW, y);
                }
            }
            // 页脚说明栏底衬:高山/雪地/车灯这类高光原画会把底部提示文字淹掉。
            // 在内容区底部压一段向下加深的渐变(画在卡片之前,卡片仍按自己的不透明度盖上去),
            // 给页脚文字一个稳定的深色底,同时把卡片背后的原画线条再压暗一层。
            if (ThemeArt.Dark)
            {
                Color shade = ArtTheme.Current.Background;
                float top = ContentY + Cb - 74;
                RectangleF band = new RectangleF(ContentX, top, pageW - ContentX, pageH - top);
                using (LinearGradientBrush scrim = new LinearGradientBrush(band, Color.FromArgb(0, shade), Color.FromArgb(196, shade), 90f))
                {
                    ColorBlend blend = new ColorBlend(3);
                    blend.Colors = new[] { Color.FromArgb(0, shade), Color.FromArgb(132, shade), Color.FromArgb(196, shade) };
                    blend.Positions = new[] { 0f, 0.62f, 1f };
                    scrim.InterpolationColors = blend;
                    g.FillRectangle(scrim, band);
                }
            }
        }

        // ---------------------------------------------------------------- 主题切换淡入
        /// <summary>1.8.0:换主题时用旧主题的背景色做一次全窗交叉淡化。
        /// 刻意不重绘旧主题的美术层:主题图片缓存可能已经释放,而且重绘一整页正好是这个
        /// 项目最贵的操作(150% 下最重页 20+ ms)。一次全窗 alpha 填充在预算内。</summary>
        private void ThemeFadeTick()
        {
            if (_paintedTheme < 0) { _paintedTheme = Store.ThemeId; return; }   // 首帧只记状态,不做淡化
            if (_paintedTheme == Store.ThemeId) return;
            Color previous = ThemeFadeColor(_paintedTheme);
            _paintedTheme = Store.ThemeId;
            if (!Visible || previous == Color.Empty) return;
            _themeScrim = previous;
            Motion.Start("themefade", 220, Ease.OutCubic);
        }

        /// <summary>某个主题的底色;未知主题返回空色(表示不做淡化)。</summary>
        private static Color ThemeFadeColor(int theme)
        {
            if (CustomArt.Active) return ArtTheme.Current.Background;
            ArtTheme previous = ArtTheme.All[ArtTheme.Validate(theme)];
            return previous == null ? Color.Empty : previous.Background;
        }

        private void PaintThemeFade(Graphics g)
        {
            if (_themeScrim == Color.Empty) return;
            double progress = Motion.Progress("themefade");
            if (progress >= 1) { _themeScrim = Color.Empty; return; }
            int alpha = (int)(170 * (1 - progress));
            if (alpha <= 0) return;
            // 3.0:交叉淡化铺满整个客户区(原来只铺 BW×BH,大窗口下右边会残留一条旧主题)。
            float fadeW = BW, fadeH = BH;
            try
            {
                float scale = LayoutFrame.Sanitize(_s);
                if (scale > 0f)
                {
                    if (ClientSize.Width / scale > fadeW) fadeW = ClientSize.Width / scale;
                    if (ClientSize.Height / scale > fadeH) fadeH = ClientSize.Height / scale;
                }
            }
            catch { }
            using (SolidBrush scrim = new SolidBrush(Color.FromArgb(alpha, _themeScrim)))
                g.FillRectangle(scrim, 0, 0, fadeW, fadeH);
        }
    }
}
