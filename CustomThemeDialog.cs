// ============================================================================
//  键鼠统计 - 自定义壁纸皮肤配置浮层  CustomThemeDialog.cs
//
//  固定深色原生窗口:壁纸画廊、压暗滑杆、删除/导入、AI 提示词模板器。
//  所有缩略图在打开浮层时一次性读入内存,OnPaint 只绘制内存位图。
//  3.1: 按系统 DPI 缩放全部逻辑像素;压暗滑轨与预览框改为自绘深色控件。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KeyMouseStats
{
    internal sealed class CustomThemeDialog : Form
    {
        // 配色一律取自 ArtTheme.Current:自定义皮肤对话框过去写死一套深色值,
        // 换个浅色主题再打开它就是全窗口里最突兀的一块。
        private static Color ShellBg { get { return ArtTheme.Current.Background; } }
        private static Color ShellBg2 { get { return ArtTheme.Current.Sidebar; } }
        private static Color PanelBg { get { return ArtTheme.Current.Card; } }
        private static Color PanelEdge { get { return InsightSemanticColors.Current.CardEdge; } }
        private static Color RaisedBg { get { return ArtTheme.Current.Raised; } }
        private static Color InputBg { get { return ArtTheme.Current.Background; } }
        private static Color LineColor { get { return ArtTheme.Current.Line; } }
        private static Color TextColor { get { return ArtTheme.Current.Text; } }
        private static Color MutedColor { get { return ArtTheme.Current.Muted; } }
        private static Color FaintColor { get { return ArtTheme.Mix(ArtTheme.Current.Muted, ArtTheme.Current.Background, .25); } }
        private static Color DangerColor { get { return InsightSemanticColors.Current.StatusDanger; } }
        // 禁用态不再交给系统灰化:按主题折算,深浅两套底上都得看得清。
        private static Color DisabledText { get { return ArtTheme.Mix(ArtTheme.Current.Muted, ArtTheme.Current.Background, .5); } }
        private static Color DisabledBorder { get { return ArtTheme.Mix(ArtTheme.Current.Line, ArtTheme.Current.Background, .4); } }
        private static Color DisabledFill { get { return ArtTheme.Mix(ArtTheme.Current.Background, ArtTheme.Current.Card, .5); } }

        /// <summary>测试用:强制逻辑缩放倍率,模拟 150% 实机。</summary>
        internal static float DpiScaleOverrideForTests = 0f;

        private readonly float _uiScale;
        private readonly SkinGallery _gallery = new SkinGallery();
        private readonly DimSlider _dim = new DimSlider();
        private readonly FieldPanel _previewPanel = new FieldPanel();
        private readonly ToolTip _toolTip = new ToolTip();
        private readonly Label _dimValue = new Label();
        private readonly Label _current = new Label();
        private readonly Label _status = new Label();
        private readonly TextBox _subject = new TextBox();
        private readonly TextBox _colors = new TextBox();
        private readonly TextBox _preview = new TextBox();
        private readonly FieldPanel _subjectField = new FieldPanel();
        private readonly FieldPanel _colorsField = new FieldPanel();
        private readonly Button _delete = new DarkButton();
        private readonly Button _openFolder = new DarkButton();
        private readonly Button _copyZh = new DarkButton();
        private readonly Button _copyEn = new DarkButton();
        private readonly Button _close = new DarkButton();
        private readonly Button[] _presetButtons = new Button[4];
        private readonly Button[] _scopeButtons = new Button[10];
        private readonly Button _restoreScope = new DarkButton();
        private readonly Button _modeWallpaper = new DarkButton();
        private readonly Button _modeIcon = new DarkButton();
        private readonly DarkSelect _iconSlot = new DarkSelect();
        private readonly DarkSelect _iconStyle = new DarkSelect();
        private readonly DarkSelect _iconMatte = new DarkSelect();
        private readonly Button _iconImport = new DarkButton();
        private readonly Button _iconReset = new DarkButton();
        private readonly Button _iconApplyAll = new DarkButton();
        private readonly Label _iconStatus = new Label();
        private readonly IconPreview _iconPreview = new IconPreview();
        private readonly Dictionary<string, Image> _thumbImages = new Dictionary<string, Image>(StringComparer.Ordinal);
        private readonly List<Rectangle> _cards = new List<Rectangle>();
        private readonly List<SectionGlyph> _glyphs = new List<SectionGlyph>();
        private int _presetIndex;
        private int _scopeIndex;
        private int _promptMode;
        private bool _syncingDim;
        private bool _syncingIcon;
        private bool _importing;

        public CustomThemeDialog()
        {
            float systemScale = DetectSystemScale();
            _uiScale = DpiScaleOverrideForTests > 0f
                ? LayoutFrame.Clamp(DpiScaleOverrideForTests, 1f, 2.5f) : systemScale;

            Text = "自定义壁纸皮肤";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            Font = TextFont(9f);
            BackColor = ShellBg;
            ForeColor = TextColor;
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

            // 880×790 逻辑尺寸:100% / 125% / 150% 下都能一屏放下,不再出现窗体级滚动条。
            Size desired = new Size(S(880), S(790));
            ClientSize = desired;
            ClientSize = FitToWorkingArea(desired);
            AutoScroll = false;
            AutoScrollMinSize = Size.Empty;

            // 三张卡片直接在窗体背景上绘制,控件仍全部是窗体的直接子控件:
            // 标签用 CardFill 实底、卡片外的标签用透明底,避免透明采样在圆角处露馅。
            _cards.Add(new Rectangle(S(20), S(52), S(840), S(264)));    // 壁纸
            _cards.Add(new Rectangle(S(20), S(324), S(840), S(234)));   // 图标与徽章
            _cards.Add(new Rectangle(S(20), S(566), S(840), S(192)));   // AI 提示词

            Label title = new Label();
            title.Text = "自定义壁纸皮肤";
            title.Font = TextFont(14f, FontStyle.Bold);
            title.SetBounds(S(24), S(4), S(480), S(28));
            Label subtitle = new Label();
            subtitle.Text = "本地图片保存在数据目录 themes/；壁纸、图标与徽章全部离线烘焙，不上传。";
            subtitle.ForeColor = FaintColor;
            subtitle.Font = TextFont(8.5f);
            subtitle.SetBounds(S(24), S(30), S(640), S(16));

            _close.Text = "完成";
            _close.SetBounds(S(748), S(6), S(108), S(30));
            _close.DialogResult = DialogResult.OK;
            ((DarkButton)_close).Tone = ButtonTone.Primary;

            // ---------------- 卡片一:壁纸 ----------------
            SectionGlyph wallGlyph = AddSectionTitle(0, 0, "壁纸", "点选缩略图即切换；页面可单独指定自己的壁纸");

            int slot = 0;
            for (int i = 0; i < _scopeButtons.Length; i++)
            {
                int scope = i;
                Button button = new DarkButton();
                button.Text = i == 0 ? "全局" : CustomThemeStore.PageLabel(i - 1);
                // 「洞察」已并入「时间」页,不再单列;按钮保留在数组里只为让下标仍等于 PageKeys + 1。
                button.Visible = i - 1 != CustomThemeStore.LegacyInsightsPage;
                button.SetBounds(S(36 + slot * 78), S(100), S(72), S(24));
                if (button.Visible) slot++;
                button.Click += delegate { SetScope(scope); };
                _scopeButtons[i] = button;
            }
            _restoreScope.Text = "跟随全局";
            _restoreScope.SetBounds(S(748), S(100), S(96), S(24));
            _restoreScope.Click += delegate { RestoreScope(); };

            _gallery.UiScale = _uiScale;
            _gallery.SetBounds(S(36), S(132), S(536), S(172));

            _current.SetBounds(S(588), S(132), S(256), S(18));
            _current.ForeColor = MutedColor;
            _current.Font = TextFont(8.5f);
            _current.AutoEllipsis = true;
            Label dimTitle = new Label();
            dimTitle.Text = "背景压暗";
            dimTitle.Font = TextFont(10f, FontStyle.Bold);
            dimTitle.SetBounds(S(588), S(156), S(150), S(22));
            _dimValue.SetBounds(S(748), S(156), S(96), S(22));
            _dimValue.ForeColor = TextColor;
            _dimValue.Font = NumberFont(10f, FontStyle.Bold);
            _dimValue.TextAlign = ContentAlignment.MiddleRight;
            _dim.UiScale = _uiScale;
            _dim.SetBounds(S(588), S(182), S(256), S(26));
            Label dimHint = new Label();
            dimHint.Text = "50% 透亮 · 85% 沉稳（默认 70%）";
            dimHint.ForeColor = FaintColor;
            dimHint.Font = TextFont(8.5f);
            dimHint.SetBounds(S(588), S(210), S(256), S(16));

            _delete.Text = "删除当前";
            _delete.SetBounds(S(588), S(240), S(256), S(28));
            ((DarkButton)_delete).Tone = ButtonTone.Danger;
            _openFolder.Text = "打开壁纸文件夹";
            _openFolder.SetBounds(S(588), S(276), S(256), S(28));
            _toolTip.SetToolTip(_openFolder, "支持 PNG / JPG / BMP · 仅本地离线保存，不上传");

            // ---------------- 卡片二:图标与徽章 ----------------
            SectionGlyph iconGlyph = AddSectionTitle(1, 1, "图标与徽章", "四个槽位各自独立；自定义图标会离线抠底并缓存到 themes/icons/");

            Label iconSlotLabel = new Label();
            iconSlotLabel.Text = "槽位";
            iconSlotLabel.ForeColor = MutedColor;
            iconSlotLabel.SetBounds(S(36), S(396), S(38), S(20));
            for (int i = 0; i < IconPack.SlotLabels.Length; i++) _iconSlot.Items.Add(IconPack.SlotLabels[i]);
            _iconSlot.UiScale = _uiScale;
            _iconSlot.SetBounds(S(78), S(392), S(132), S(32));
            _iconSlot.SelectedIndexChanged += delegate { OnIconSlotChanged(); };
            Label iconStyleLabel = new Label();
            iconStyleLabel.Text = "风格";
            iconStyleLabel.ForeColor = MutedColor;
            iconStyleLabel.SetBounds(S(218), S(396), S(34), S(20));
            for (int i = 0; i < IconPack.Styles.Length; i++) _iconStyle.Items.Add(IconPack.Styles[i].Name);
            _iconStyle.Items.Add("自定义图片");
            _iconStyle.UiScale = _uiScale;
            _iconStyle.SetBounds(S(256), S(392), S(146), S(32));
            _iconStyle.SelectedIndexChanged += delegate { OnIconStyleChanged(); };
            _iconApplyAll.Text = "应用到全部槽位";
            _iconApplyAll.SetBounds(S(410), S(392), S(118), S(32));
            _iconApplyAll.Click += delegate { ApplyIconStyleToAll(); };
            Label iconMatteLabel = new Label();
            iconMatteLabel.Text = "导入抠图";
            iconMatteLabel.ForeColor = MutedColor;
            iconMatteLabel.SetBounds(S(36), S(440), S(58), S(20));
            for (int i = 0; i < IconPack.MatteLabels.Length; i++) _iconMatte.Items.Add(IconPack.MatteLabels[i]);
            _iconMatte.UiScale = _uiScale;
            _iconMatte.SetBounds(S(98), S(436), S(150), S(32));
            _iconImport.Text = "导入图标";
            _iconImport.SetBounds(S(256), S(436), S(132), S(32));
            _iconImport.Click += delegate { ChooseIconImport(); };
            _iconReset.Text = "恢复默认";
            _iconReset.SetBounds(S(396), S(436), S(132), S(32));
            _iconReset.Click += delegate { ResetIcon(); };
            _iconStatus.SetBounds(S(36), S(480), S(492), S(18));
            _iconStatus.ForeColor = MutedColor;
            _iconStatus.Font = TextFont(8.5f);
            _iconStatus.AutoEllipsis = true;
            Label iconHint = new Label();
            iconHint.Text = "导入后立即生效，可随时「恢复默认」回到内置矢量图标。";
            iconHint.ForeColor = FaintColor;
            iconHint.Font = TextFont(8.5f);
            iconHint.SetBounds(S(36), S(504), S(492), S(18));
            _iconPreview.SetBounds(S(544), S(372), S(300), S(170));
            _iconPreview.UiScale = _uiScale;

            // ---------------- 卡片三:AI 提示词 ----------------
            SectionGlyph promptGlyph = AddSectionTitle(2, 2, "AI 生图提示词", "下方为中文预览；改主题与主色会同步更新");
            _copyZh.Text = "复制中文 Prompt";
            _copyZh.SetBounds(S(622), S(580), S(108), S(28));
            _copyZh.Click += delegate { CopyPrompt(false); };
            _copyEn.Text = "复制英文 Prompt";
            _copyEn.SetBounds(S(736), S(580), S(108), S(28));
            _copyEn.Click += delegate { CopyPrompt(true); };
            _toolTip.SetToolTip(_copyZh, "适配即梦 / 豆包 / 可灵");
            _toolTip.SetToolTip(_copyEn, "适配 Midjourney / Flux");

            _modeWallpaper.Text = "壁纸提示词";
            _modeWallpaper.SetBounds(S(36), S(612), S(92), S(26));
            _modeWallpaper.Click += delegate { SetPromptMode(0); };
            _modeIcon.Text = "图标徽章";
            _modeIcon.SetBounds(S(132), S(612), S(92), S(26));
            _modeIcon.Click += delegate { SetPromptMode(1); };

            for (int i = 0; i < SkinPrompt.Presets.Length && i < _presetButtons.Length; i++)
            {
                int index = i;
                Button button = new DarkButton();
                button.Text = SkinPrompt.Presets[i].Name;
                button.SetBounds(S(236 + i * 154), S(612), S(146), S(26));
                button.Click += delegate { ApplyPreset(index); };
                _presetButtons[i] = button;
            }

            Label subjectLabel = new Label();
            subjectLabel.Text = "画面主题";
            subjectLabel.ForeColor = MutedColor;
            subjectLabel.SetBounds(S(36), S(648), S(56), S(18));
            _subject.Font = TextFont(9f);
            _subjectField.UiScale = _uiScale;
            _subjectField.SetBounds(S(96), S(642), S(330), S(30));
            _subjectField.Attach(_subject);
            Label colorLabel = new Label();
            colorLabel.Text = "主色调";
            colorLabel.ForeColor = MutedColor;
            colorLabel.SetBounds(S(440), S(648), S(48), S(18));
            _colors.Font = TextFont(9f);
            _colorsField.UiScale = _uiScale;
            _colorsField.SetBounds(S(492), S(642), S(352), S(30));
            _colorsField.Attach(_colors);

            _preview.Font = TextFont(8f);
            _preview.Multiline = true;
            _preview.ReadOnly = true;
            _preview.ScrollBars = ScrollBars.None;
            _previewPanel.UiScale = _uiScale;
            _previewPanel.SetBounds(S(36), S(678), S(808), S(72));
            _previewPanel.Attach(_preview);

            // ---------------- 底部状态条 ----------------
            _status.Text = "就绪";
            _status.SetBounds(S(24), S(772), S(560), S(16));
            _status.ForeColor = MutedColor;
            _status.Font = TextFont(8.5f);
            _status.AutoEllipsis = true;
            Label closeHint = new Label();
            closeHint.Text = "切换后立即生效，关闭即刷新主界面";
            closeHint.ForeColor = FaintColor;
            closeHint.Font = TextFont(8.5f);
            closeHint.TextAlign = ContentAlignment.MiddleRight;
            closeHint.SetBounds(S(600), S(772), S(256), S(16));

            Controls.AddRange(new Control[]
            {
                title, subtitle, _close,
                wallGlyph, _gallery, _current, dimTitle, _dimValue, _dim, dimHint, _delete, _openFolder,
                iconGlyph, iconSlotLabel, _iconSlot, iconStyleLabel, _iconStyle, _iconApplyAll,
                iconMatteLabel, _iconMatte, _iconImport, _iconReset, _iconStatus, iconHint, _iconPreview,
                promptGlyph, _modeWallpaper, _modeIcon,
                _presetButtons[0], _presetButtons[1], _presetButtons[2], _presetButtons[3],
                subjectLabel, _subjectField, colorLabel, _colorsField, _copyZh, _copyEn, _previewPanel,
                _status, closeHint
            });
            Controls.AddRange(_scopeButtons);
            Controls.Add(_restoreScope);
            AcceptButton = _close;
            CancelButton = _close;

            _subject.TextChanged += delegate { UpdatePromptPreview(); };
            _colors.TextChanged += delegate { UpdatePromptPreview(); };
            _dim.ValueChanged += delegate { OnDimChanged(); };
            _gallery.SelectionChanged += delegate { OnGallerySelected(); };
            _gallery.ImportRequested += delegate { ChooseImport(); };
            _delete.Click += delegate { DeleteCurrent(); };
            _openFolder.Click += delegate { OpenThemeFolder(); };

            ApplyThemeStyle(this);
            // 卡片内的控件落在 PanelFill 上,标签直接用实底;卡片外仍走透明采样拿到渐变。
            foreach (Control control in Controls)
            {
                DarkButton scaled = control as DarkButton;
                if (scaled != null) scaled.UiScale = _uiScale;
                if (!InsideCard(control)) continue;
                Label label = control as Label;
                if (label != null) label.BackColor = PanelBg;
                DarkButton button = control as DarkButton;
                if (button != null) button.BackdropColor = PanelBg;
                DarkSelect select = control as DarkSelect;
                if (select != null) select.BackdropColor = PanelBg;
                DimSlider slider = control as DimSlider;
                if (slider != null) slider.BackdropColor = PanelBg;
                SkinGallery gallery = control as SkinGallery;
                if (gallery != null) gallery.BackdropColor = PanelBg;
            }
            ApplyPreset(0);
            SetScope(0);
            SetPromptMode(0);
            _syncingIcon = true;
            _iconSlot.SelectedIndex = 0;
            _iconMatte.SelectedIndex = 0;
            _syncingIcon = false;
            RefreshIconEditor();
            RefreshGallery();
            UpdatePresetStyles();
        }

        /// <summary>卡片标题:强调色图标块 + 粗体标题 + 一行灰字说明。</summary>
        private SectionGlyph AddSectionTitle(int cardIndex, int kind, string name, string hint)
        {
            Rectangle card = _cards[cardIndex];
            int pad = S(UiPrimitives.Metrics.SpaceLg);
            int gap = S(UiPrimitives.Metrics.SpaceSm);
            int glyphSize = S(22);
            int top = card.Top + pad;
            SectionGlyph glyph = new SectionGlyph();
            glyph.Kind = kind;
            glyph.UiScale = _uiScale;
            glyph.SetBounds(card.Left + pad, top + S(1), glyphSize, glyphSize);
            _glyphs.Add(glyph);

            Label nameLabel = new Label();
            nameLabel.Text = name;
            nameLabel.Font = TextFont(10.5f, FontStyle.Bold);
            int nameWidth = TextRenderer.MeasureText(name, nameLabel.Font).Width + S(6);
            nameLabel.SetBounds(card.Left + pad + glyphSize + gap, top, nameWidth, S(24));

            Label hintLabel = new Label();
            hintLabel.Text = hint;
            hintLabel.ForeColor = FaintColor;
            hintLabel.Font = TextFont(8.5f);
            hintLabel.SetBounds(nameLabel.Right + gap, top + S(2), S(420), S(20));

            Controls.Add(nameLabel);
            Controls.Add(hintLabel);
            return glyph;
        }

        private bool InsideCard(Control control)
        {
            Point center = new Point(control.Left + control.Width / 2, control.Top + control.Height / 2);
            foreach (Rectangle card in _cards)
                if (card.Contains(center)) return true;
            return false;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyTitleBarTheme(Handle, true);
        }

        internal static void ApplyTitleBarTheme(IntPtr handle, bool useDark)
        {
            // 原生标题栏也压成深色(Windows 10 1809+);旧系统忽略返回值即可。
            try
            {
                int dark = useDark ? 1 : 0;
                if (DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)) != 0)
                    DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
            }
            catch
            {
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (ClientRectangle.Width <= 0 || ClientRectangle.Height <= 0) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (LinearGradientBrush brush = new LinearGradientBrush(ClientRectangle, ShellBg, ShellBg2, 90f))
                g.FillRectangle(brush, ClientRectangle);

            foreach (Rectangle card in _cards)
            {
                using (GraphicsPath path = UiPrimitives.RoundedRect(card.X, card.Y, card.Width - 1f, card.Height - 1f, S(12)))
                {
                    using (SolidBrush fill = new SolidBrush(PanelBg)) g.FillPath(fill, path);
                    using (Pen pen = new Pen(PanelEdge, 1f)) g.DrawPath(pen, path);
                }
                // 顶部一道渐隐的高光,让卡片有受光面而不是一块死平的色块。
                Rectangle shine = new Rectangle(card.X + S(18), card.Y + 1, card.Width - S(36), 1);
                if (shine.Width > 0)
                    using (LinearGradientBrush glow = new LinearGradientBrush(shine,
                        Color.FromArgb(0, 255, 255, 255), Color.FromArgb(30, 255, 255, 255), 0f))
                    {
                        ColorBlend blend = new ColorBlend(3);
                        blend.Colors = new Color[]
                        {
                            Color.FromArgb(0, 255, 255, 255),
                            Color.FromArgb(30, 255, 255, 255),
                            Color.FromArgb(0, 255, 255, 255)
                        };
                        blend.Positions = new float[] { 0f, 0.5f, 1f };
                        glow.InterpolationColors = blend;
                        g.FillRectangle(glow, shine);
                    }
            }

            // 底部状态条与内容区之间的分隔线。
            int footerY = S(768);
            if (footerY < ClientRectangle.Height)
                using (Pen rule = new Pen(Color.FromArgb(120, PanelEdge), 1f))
                    g.DrawLine(rule, S(24), footerY, ClientRectangle.Width - S(24), footerY);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _gallery.Thumbs.Clear();
            foreach (Image image in _thumbImages.Values) image.Dispose();
            _thumbImages.Clear();
            _toolTip.Dispose();
            base.OnFormClosed(e);
        }

        private int S(float value)
        {
            return (int)Math.Round(value * _uiScale);
        }

        private Font TextFont(float pt)
        {
            return TextFont(pt, FontStyle.Regular);
        }

        private Font TextFont(float pt, FontStyle style)
        {
            return UiPrimitives.Metrics.TextFont(pt, _uiScale, style);
        }

        private Font NumberFont(float pt, FontStyle style)
        {
            return UiPrimitives.Metrics.NumberFont(pt, _uiScale, style);
        }

        private static float DetectSystemScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                    return LayoutFrame.Clamp(g.DpiX / 96f, 1f, 2.5f);
            }
            catch
            {
                return 1f;
            }
        }

        private Size FitToWorkingArea(Size desired)
        {
            if (DpiScaleOverrideForTests > 0f) return desired;
            try
            {
                Screen screen = Screen.PrimaryScreen;
                if (screen == null) return desired;
                Rectangle work = screen.WorkingArea;
                // ClientSize 已按 desired 设过一次,这里能拿到真实的标题栏/边框厚度;
                // 只夹客户区会让窗口底部被任务栏盖住。
                int nonClientW = Math.Max(0, Width - ClientSize.Width);
                int nonClientH = Math.Max(0, Height - ClientSize.Height);
                int width = Math.Min(desired.Width, Math.Max(S(720), work.Width - nonClientW - S(4)));
                int height = Math.Min(desired.Height, Math.Max(S(560), work.Height - nonClientH - S(4)));
                return new Size(width, height);
            }
            catch
            {
                return desired;
            }
        }

        private void ApplyThemeStyle(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                Label label = control as Label;
                if (label != null)
                {
                    label.BackColor = Color.Transparent;
                    if (label.ForeColor != MutedColor && label.ForeColor != FaintColor) label.ForeColor = TextColor;
                }
                Button button = control as Button;
                if (button != null)
                {
                    button.FlatStyle = FlatStyle.Flat;
                    button.FlatAppearance.BorderSize = 1;
                    button.FlatAppearance.BorderColor = LineColor;
                    button.BackColor = RaisedBg;
                    button.ForeColor = TextColor;
                    button.UseVisualStyleBackColor = false;
                    button.Cursor = Cursors.Hand;
                }
                // 文本框一律由 FieldPanel 接管:这里不能再把 BorderStyle 改回原生方框。
                DarkSelect select = control as DarkSelect;
                if (select != null) select.ForeColor = TextColor;
                ApplyThemeStyle(control);
            }
        }

        private static Color Accent
        {
            get { return ArtTheme.Current.Accent; }
        }

        private void ApplyPreset(int index)
        {
            if (_promptMode == 1)
            {
                if (index < 0 || index >= SkinPrompt.IconPresets.Length) index = 0;
                _presetIndex = index;
                IconPromptPreset preset = SkinPrompt.IconPresets[index];
                _subject.Text = preset.SubjectZh;
                _colors.Text = preset.ColorsZh;
            }
            else
            {
                if (index < 0 || index >= SkinPrompt.Presets.Length) index = 0;
                _presetIndex = index;
                SkinPromptPreset preset = SkinPrompt.Presets[index];
                _subject.Text = preset.SubjectZh;
                _colors.Text = preset.ColorsZh;
            }
            UpdatePresetStyles();
            UpdatePromptPreview();
        }

        private void SetPromptMode(int mode)
        {
            _promptMode = mode == 1 ? 1 : 0;
            for (int i = 0; i < _presetButtons.Length; i++)
            {
                Button button = _presetButtons[i];
                if (button == null) continue;
                if (_promptMode == 1)
                {
                    button.Visible = i < SkinPrompt.IconPresets.Length;
                    if (button.Visible) button.Text = SkinPrompt.IconPresets[i].Name;
                }
                else
                {
                    button.Visible = true;
                    button.Text = SkinPrompt.Presets[i].Name;
                }
            }
            SetSelected(_modeWallpaper, _promptMode == 0);
            SetSelected(_modeIcon, _promptMode == 1);
            ApplyPreset(0);
        }

        private void UpdatePresetStyles()
        {
            for (int i = 0; i < _presetButtons.Length; i++)
            {
                Button button = _presetButtons[i];
                if (button == null) continue;
                bool visible = _promptMode == 0 || i < SkinPrompt.IconPresets.Length;
                button.Visible = visible;
                SetSelected(button, visible && i == _presetIndex);
            }
        }

        /// <summary>分段控件的选中态:强调色实底 + 深色字,和主操作按钮同一套语言。</summary>
        private static void SetSelected(Button button, bool selected)
        {
            DarkButton dark = button as DarkButton;
            if (dark == null) return;
            dark.Tone = selected ? ButtonTone.Primary : ButtonTone.Normal;
            dark.Invalidate();
        }

        private void UpdatePromptPreview()
        {
            SkinPromptPair pair = _promptMode == 1
                ? SkinPrompt.BuildIcon(SkinPrompt.IconPresets[_presetIndex], _subject.Text.Trim(), _colors.Text.Trim())
                : SkinPrompt.Build(SkinPrompt.Presets[_presetIndex], _subject.Text.Trim(), _colors.Text.Trim());
            _preview.Text = pair.Chinese;
            _preview.SelectionStart = 0;
            _preview.SelectionLength = 0;
        }

        private void SetScope(int index)
        {
            _scopeIndex = Math.Max(0, Math.Min(9, index));
            UpdateScopeStyles();
            RefreshGallery();
        }

        private void UpdateScopeStyles()
        {
            for (int i = 0; i < _scopeButtons.Length; i++)
            {
                Button button = _scopeButtons[i];
                if (button == null) continue;
                SetSelected(button, i == _scopeIndex);
            }
            _restoreScope.Enabled = _scopeIndex > 0 && CustomThemeStore.IsPageBound(_scopeIndex - 1);
        }

        private void RestoreScope()
        {
            if (_scopeIndex <= 0) return;
            int page = _scopeIndex - 1;
            if (CustomThemeStore.BindPageSkin(page, null))
            {
                _status.Text = "已恢复跟随全局壁纸";
                RefreshGallery();
                if (Owner != null) Owner.Invalidate();
            }
        }

        private CustomThemeSkin CurrentScopeSkin
        {
            get
            {
                return _scopeIndex <= 0 ? CustomThemeStore.ActiveSkin : CustomThemeStore.EffectiveSkin(_scopeIndex - 1);
            }
        }

        private bool ScopeCanDim
        {
            get { return _scopeIndex <= 0 ? CustomThemeStore.ActiveSkin != null : CustomThemeStore.IsPageBound(_scopeIndex - 1); }
        }

        private void OnDimChanged()
        {
            if (_syncingDim) return;
            int value = CustomThemeStore.NormalizeDim(_dim.Value);
            if (value != _dim.Value)
            {
                _syncingDim = true;
                _dim.Value = value;
                _syncingDim = false;
            }
            _dimValue.Text = value.ToString() + "%";
            CustomThemeSkin scopeSkin = CurrentScopeSkin;
            if (scopeSkin != null) CustomThemeStore.SetDim(scopeSkin.Id, value);
            else CustomThemeStore.SetActiveDim(value);
            if (Owner != null) Owner.Invalidate();
        }

        private void OnGallerySelected()
        {
            string id = _gallery.SelectedId;
            if (string.IsNullOrEmpty(id)) return;
            if (_scopeIndex <= 0)
            {
                if (!CustomThemeStore.Activate(id)) return;
            }
            else
            {
                if (!CustomThemeStore.BindPageSkin(_scopeIndex - 1, id)) return;
            }
            RefreshGallery();
            _status.Text = _scopeIndex <= 0 ? "已切换全局壁纸" : "已为「" + CustomThemeStore.PageLabel(_scopeIndex - 1) + "」指定壁纸";
            if (Owner != null) Owner.Invalidate();
        }

        private void ChooseImport()
        {
            if (_importing) return;
            string path;
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "导入自定义壁纸";
                dialog.Filter = "图片 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp";
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                path = dialog.FileName;
            }
            _importing = true;
            _gallery.Enabled = false;
            _status.Text = "正在解码并生成缓存…";
            CustomThemeStore.ImportAsync(path, delegate(CustomThemeSkin skin, string error)
            {
                try
                {
                    BeginInvoke(new MethodInvoker(delegate { OnImportCompleted(skin, error); }));
                }
                catch
                {
                }
            });
        }

        private void OnImportCompleted(CustomThemeSkin skin, string error)
        {
            if (IsDisposed) return;
            _importing = false;
            _gallery.Enabled = true;
            if (skin == null)
            {
                _status.Text = "导入失败：" + (string.IsNullOrEmpty(error) ? "未知错误" : error);
                return;
            }
            if (_scopeIndex <= 0) CustomThemeStore.Activate(skin.Id);
            else CustomThemeStore.BindPageSkin(_scopeIndex - 1, skin.Id);
            RefreshGallery();
            _status.Text = _scopeIndex <= 0 ? ("已导入并启用「" + skin.Name + "」")
                : ("已导入并绑定到「" + CustomThemeStore.PageLabel(_scopeIndex - 1) + "」");
            if (Owner != null) Owner.Invalidate();
        }

        private void DeleteCurrent()
        {
            int page = _scopeIndex - 1;
            string id = page < 0 ? Store.CustomThemeId : (CustomThemeStore.IsPageBound(page) ? CustomThemeStore.EffectiveSkinId(page) : null);
            if (string.IsNullOrEmpty(id))
            {
                _status.Text = page < 0 ? "当前没有启用自定义壁纸" : "当前页面跟随全局，没有独立壁纸可删";
                return;
            }
            CustomThemeSkin active = page < 0 ? CustomThemeStore.ActiveSkin : CustomThemeStore.EffectiveSkin(page);
            string name = active == null ? "当前壁纸" : active.Name;
            DialogResult confirm = ThemeMessage.Show(this,
                "删除「" + name + "」？\n原始图片、缩略图与背景缓存会一起移除。",
                "自定义皮肤", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;
            if (CustomThemeStore.Delete(id))
            {
                RefreshGallery();
                _status.Text = "已删除壁纸";
                if (Owner != null) Owner.Invalidate();
            }
        }

        private void OpenThemeFolder()
        {
            try
            {
                Directory.CreateDirectory(CustomThemeStore.RootDirectory);
                Process.Start("explorer.exe", CustomThemeStore.RootDirectory);
            }
            catch
            {
                _status.Text = "无法打开壁纸文件夹";
            }
        }

        private void CopyPrompt(bool english)
        {
            SkinPromptPair pair = _promptMode == 1
                ? SkinPrompt.BuildIcon(SkinPrompt.IconPresets[_presetIndex], _subject.Text.Trim(), _colors.Text.Trim())
                : SkinPrompt.Build(SkinPrompt.Presets[_presetIndex], _subject.Text.Trim(), _colors.Text.Trim());
            string text = english ? pair.English : pair.Chinese;
            try
            {
                Clipboard.SetText(text);
                _status.Text = english ? "已复制英文 Prompt" : "已复制中文 Prompt";
            }
            catch
            {
                _status.Text = "复制失败，请手动选择预览文本";
            }
        }

        private string CurrentIconSlot
        {
            get
            {
                int index = _iconSlot.SelectedIndex;
                if (index < 0 || index >= IconPack.SlotKeys.Length) index = 0;
                return IconPack.SlotKeys[index];
            }
        }

        private void OnIconSlotChanged()
        {
            if (_syncingIcon) return;
            RefreshIconEditor();
        }

        private void OnIconStyleChanged()
        {
            if (_syncingIcon) return;
            int index = _iconStyle.SelectedIndex;
            if (index < 0) return;
            if (index >= IconPack.Styles.Length)
            {
                _iconStatus.Text = "自定义图片请使用「导入图标」选择文件";
                RefreshIconEditor();
                return;
            }
            string slot = CurrentIconSlot;
            IconPack.SetStyle(slot, IconPack.Styles[index].Key);
            _iconStatus.Text = "已将「" + IconPack.SlotLabels[_iconSlot.SelectedIndex] + "」切换为 " + IconPack.Styles[index].Name;
            _iconPreview.Invalidate();
            if (Owner != null) Owner.Invalidate();
        }

        private void ApplyIconStyleToAll()
        {
            int index = _iconStyle.SelectedIndex;
            if (index < 0) return;
            if (index >= IconPack.Styles.Length)
            {
                _iconStatus.Text = "自定义图片不能批量套用，请逐槽位导入";
                return;
            }
            IconPack.ApplyStyleToAll(IconPack.Styles[index].Key);
            _iconStatus.Text = "四个槽位已统一为 " + IconPack.Styles[index].Name;
            _iconPreview.Invalidate();
            if (Owner != null) Owner.Invalidate();
        }

        private void RefreshIconEditor()
        {
            _syncingIcon = true;
            string slot = CurrentIconSlot;
            string style = IconPack.StyleKey(slot);
            int styleIndex = -1;
            for (int i = 0; i < IconPack.Styles.Length; i++)
                if (string.Equals(IconPack.Styles[i].Key, style, StringComparison.Ordinal)) { styleIndex = i; break; }
            if (styleIndex < 0) styleIndex = IconPack.Styles.Length;   // 自定义图片
            _iconStyle.SelectedIndex = styleIndex;
            int matte = IconPack.MatteMode(slot);
            _iconMatte.SelectedIndex = Math.Max(0, Math.Min(2, matte));
            _syncingIcon = false;
            _iconPreview.Invalidate();
        }

        private void ChooseIconImport()
        {
            if (_importing) return;
            string path;
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "导入图标 / 徽章";
                dialog.Filter = "图片 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp";
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                path = dialog.FileName;
            }
            _importing = true;
            _iconImport.Enabled = false;
            _iconStatus.Text = "正在离线抠底并烘焙图标…";
            IconMatte matte = (IconMatte)Math.Max(0, Math.Min(2, _iconMatte.SelectedIndex));
            string slot = CurrentIconSlot;
            IconPack.ImportAsync(slot, path, matte, delegate(bool ok, string error)
            {
                try
                {
                    BeginInvoke(new MethodInvoker(delegate { OnIconImportCompleted(ok, error); }));
                }
                catch
                {
                }
            });
        }

        private void OnIconImportCompleted(bool ok, string error)
        {
            if (IsDisposed) return;
            _importing = false;
            _iconImport.Enabled = true;
            if (!ok)
            {
                _iconStatus.Text = "图标导入失败：" + (string.IsNullOrEmpty(error) ? "未知错误" : error);
                return;
            }
            _iconStatus.Text = "已导入并应用到「" + IconPack.SlotLabels[_iconSlot.SelectedIndex] + "」";
            RefreshIconEditor();
            if (Owner != null) Owner.Invalidate();
        }

        private void ResetIcon()
        {
            string slot = CurrentIconSlot;
            IconPack.ClearSlot(slot);
            _iconStatus.Text = "已恢复「" + IconPack.SlotLabels[_iconSlot.SelectedIndex] + "」默认样式";
            RefreshIconEditor();
            if (Owner != null) Owner.Invalidate();
        }

        private void RefreshGallery()
        {
            List<CustomThemeSkin> skins = CustomThemeStore.Skins;
            _gallery.Skins.Clear();
            _gallery.Skins.AddRange(skins);
            int page = _scopeIndex - 1;
            bool bound = page >= 0 && CustomThemeStore.IsPageBound(page);
            string effectiveId = page < 0 ? (Store.CustomThemeId ?? "") : (CustomThemeStore.EffectiveSkinId(page) ?? "");
            CustomThemeSkin active = page < 0 ? CustomThemeStore.ActiveSkin : CustomThemeStore.EffectiveSkin(page);
            _gallery.ActiveId = effectiveId;
            _gallery.SelectedId = effectiveId;

            foreach (Image image in _thumbImages.Values) image.Dispose();
            _thumbImages.Clear();
            _gallery.Thumbs.Clear();
            for (int i = 0; i < skins.Count; i++)
            {
                CustomThemeSkin skin = skins[i];
                string path = skin.ThumbPath;
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) path = skin.CachePath;
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                try
                {
                    using (Image source = Image.FromFile(path))
                    {
                        Bitmap copy = new Bitmap(source);
                        _thumbImages[skin.Id] = copy;
                        _gallery.Thumbs[skin.Id] = copy;
                    }
                }
                catch
                {
                }
            }
            _gallery.RefreshLayout();

            if (page < 0)
                _current.Text = active == null ? "全局：未启用自定义壁纸" : "全局：" + active.Name;
            else if (bound)
                _current.Text = CustomThemeStore.PageLabel(page) + "：" + (active == null ? "独立壁纸" : active.Name) + "（独立）";
            else
                _current.Text = CustomThemeStore.PageLabel(page) + "：跟随全局" + (active == null ? "" : " · " + active.Name);
            _delete.Enabled = page < 0 ? active != null : bound && active != null;

            _syncingDim = true;
            if (!ScopeCanDim || active == null)
            {
                _dim.Enabled = false;
                _dim.Value = CustomThemeStore.DefaultDim;
                _dimValue.Text = "--";
            }
            else
            {
                _dim.Enabled = true;
                _dim.Value = Math.Max(CustomThemeStore.MinimumDim, Math.Min(CustomThemeStore.MaximumDim, active.Dim));
                _dimValue.Text = active.Dim.ToString() + "%";
            }
            _syncingDim = false;
            UpdateScopeStyles();
            UpdatePresetStyles();
            foreach (SectionGlyph glyph in _glyphs) glyph.Invalidate();
        }

        internal enum ButtonTone { Normal, Primary, Danger }

        /// <summary>卡片标题前的图标块:淡强调色底 + 强调色矢量图标。</summary>
        private sealed class SectionGlyph : Control
        {
            internal int Kind;
            internal float UiScale = 1f;

            internal SectionGlyph()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                using (SolidBrush brush = new SolidBrush(PanelBg)) e.Graphics.FillRectangle(brush, ClientRectangle);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = UiPrimitives.RoundedRect(0, 0, Width - 1f, Height - 1f, Math.Max(3f, 6f * UiScale)))
                using (SolidBrush tile = new SolidBrush(ArtTheme.Mix(PanelBg, Accent, 0.22)))
                    g.FillPath(tile, path);

                float u = Width / 16f;
                float ox = (Width - 16f * u) / 2f;
                float oy = (Height - 16f * u) / 2f;
                using (Pen pen = new Pen(Accent, Math.Max(1.2f, 1.3f * UiScale)))
                using (SolidBrush dot = new SolidBrush(Accent))
                {
                    pen.LineJoin = LineJoin.Round;
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    if (Kind == 0)
                    {
                        // 壁纸:相框 + 远山 + 太阳
                        using (GraphicsPath frame = UiPrimitives.RoundedRect(ox + 1.5f * u, oy + 3f * u, 13f * u, 10f * u, 1.6f * u))
                            g.DrawPath(pen, frame);
                        g.DrawLines(pen, new PointF[]
                        {
                            new PointF(ox + 2.6f * u, oy + 11f * u),
                            new PointF(ox + 6f * u, oy + 7.4f * u),
                            new PointF(ox + 8.4f * u, oy + 9.6f * u),
                            new PointF(ox + 10.8f * u, oy + 7.2f * u),
                            new PointF(ox + 13.4f * u, oy + 9.8f * u)
                        });
                        g.FillEllipse(dot, ox + 10.4f * u, oy + 4.4f * u, 2.2f * u, 2.2f * u);
                    }
                    else if (Kind == 1)
                    {
                        // 图标:2×2 圆角方块
                        for (int i = 0; i < 4; i++)
                        {
                            float x = ox + (i % 2 == 0 ? 2f : 8.6f) * u;
                            float y = oy + (i / 2 == 0 ? 2f : 8.6f) * u;
                            using (GraphicsPath cell = UiPrimitives.RoundedRect(x, y, 5.4f * u, 5.4f * u, 1.5f * u))
                                g.DrawPath(pen, cell);
                        }
                    }
                    else
                    {
                        // AI:一大一小两颗四角星
                        using (GraphicsPath big = Sparkle(ox + 6.8f * u, oy + 8.2f * u, 5.6f * u)) g.FillPath(dot, big);
                        using (GraphicsPath small = Sparkle(ox + 12.4f * u, oy + 3.6f * u, 2.6f * u)) g.FillPath(dot, small);
                    }
                }
            }

            private static GraphicsPath Sparkle(float cx, float cy, float r)
            {
                float k = r * 0.24f;
                GraphicsPath path = new GraphicsPath();
                path.AddPolygon(new PointF[]
                {
                    new PointF(cx, cy - r), new PointF(cx + k, cy - k),
                    new PointF(cx + r, cy), new PointF(cx + k, cy + k),
                    new PointF(cx, cy + r), new PointF(cx - k, cy + k),
                    new PointF(cx - r, cy), new PointF(cx - k, cy - k)
                });
                path.CloseFigure();
                return path;
            }
        }

        /// <summary>圆角输入框外壳:自绘底与描边,内部挂无边框 TextBox,不再是原生方框。</summary>
        private sealed class FieldPanel : Panel
        {
            internal float UiScale = 1f;
            private TextBox _box;
            private bool _focused;

            internal FieldPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            internal void Attach(TextBox box)
            {
                _box = box;
                box.BorderStyle = BorderStyle.None;
                box.BackColor = InputBg;
                box.ForeColor = TextColor;
                box.GotFocus += delegate { _focused = true; Invalidate(); };
                box.LostFocus += delegate { _focused = false; Invalidate(); };
                Controls.Add(box);
                LayoutBox();
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                LayoutBox();
            }

            private void LayoutBox()
            {
                if (_box == null) return;
                int padX = Math.Max(3, (int)Math.Round(9f * UiScale));
                if (_box.Multiline)
                {
                    int padY = Math.Max(2, (int)Math.Round(4f * UiScale));
                    _box.SetBounds(padX, padY, Math.Max(1, Width - padX * 2), Math.Max(1, Height - padY * 2));
                }
                else
                {
                    int height = _box.PreferredHeight;
                    _box.SetBounds(padX, Math.Max(1, (Height - height) / 2), Math.Max(1, Width - padX * 2), height);
                }
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                using (SolidBrush brush = new SolidBrush(PanelBg)) e.Graphics.FillRectangle(brush, ClientRectangle);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = UiPrimitives.RoundedRect(0, 0, Width - 1f, Height - 1f, Math.Max(2f, 7f * UiScale)))
                {
                    using (SolidBrush fill = new SolidBrush(InputBg)) e.Graphics.FillPath(fill, path);
                    using (Pen pen = new Pen(_focused ? Accent : LineColor, 1f)) e.Graphics.DrawPath(pen, path);
                }
            }
        }

        /// <summary>四槽位 2×2 实时预览。只读 IconPack 内存位图 / 矢量,不读写文件。</summary>
        private sealed class IconPreview : Control
        {
            internal float UiScale = 1f;
            internal IconPreview()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                BackColor = InputBg;
            }

            private int S(int value)
            {
                return (int)Math.Round(value * UiScale);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush bg = new SolidBrush(InputBg)) g.FillRectangle(bg, ClientRectangle);
                using (Pen edge = new Pen(LineColor)) g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
                TextRenderer.DrawText(g, "实时预览 · 4 槽位", Font,
                    new Rectangle(S(12), S(6), Width - S(24), S(20)), MutedColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                for (int i = 0; i < IconPack.SlotKeys.Length; i++)
                {
                    int col = i % 2, row = i / 2;
                    RectangleF cell = new RectangleF(S(8 + col * 146), S(30 + row * 69), S(138), S(63));
                    using (SolidBrush cellBg = new SolidBrush(PanelBg))
                        g.FillRectangle(cellBg, cell);
                    using (Pen cellEdge = new Pen(LineColor))
                        g.DrawRectangle(cellEdge, cell.X, cell.Y, cell.Width - 1, cell.Height - 1);
                    RectangleF rect = new RectangleF(cell.X + S(8), cell.Y + S(16), S(30), S(30));
                    if (!IconPack.Draw(g, IconPack.SlotKeys[i], i, rect, Accent, TextColor))
                    {
                        using (Pen ring = new Pen(Accent, 1.4f))
                        using (SolidBrush dot = new SolidBrush(Accent))
                        {
                            g.DrawEllipse(ring, rect.X + 3, rect.Y + 3, rect.Width - 6, rect.Height - 6);
                            g.FillEllipse(dot, rect.X + rect.Width / 2f - 2, rect.Y + rect.Height / 2f - 2, 4, 4);
                        }
                    }
                    Rectangle label = new Rectangle((int)cell.X + S(44), (int)cell.Y + S(11),
                        (int)cell.Width - S(50), S(20));
                    TextRenderer.DrawText(g, IconPack.SlotLabels[i], Font, label, TextColor,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    Rectangle style = new Rectangle(label.X, label.Y + S(21), label.Width, S(18));
                    TextRenderer.DrawText(g, ShortStyle(IconPack.StyleKeyCached(IconPack.SlotKeys[i])), Font, style, MutedColor,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            }

            private static string ShortStyle(string key)
            {
                if (string.Equals(key, "cyber", StringComparison.Ordinal)) return "赛博仪表";
                if (string.Equals(key, "seal", StringComparison.Ordinal)) return "古风印章";
                if (string.Equals(key, "pixel", StringComparison.Ordinal)) return "像素复古";
                if (string.Equals(key, "compass", StringComparison.Ordinal)) return "星轨罗盘";
                if (string.Equals(key, "custom", StringComparison.Ordinal)) return "自定义图片";
                return "默认风格";
            }
        }

        /// <summary>深色自绘按钮:禁用态使用 #68768A,不再依赖系统灰化。</summary>
        private sealed class DarkButton : Button
        {
            private bool _hover;
            private bool _pressed;

            /// <summary>落在卡片上时由窗体指定实底,空值时仍按窗体渐变推算。</summary>
            internal Color BackdropColor = Color.Empty;
            /// <summary>主操作 / 普通 / 危险,决定填充与描边。</summary>
            internal ButtonTone Tone = ButtonTone.Normal;
            /// <summary>圆角随窗体缩放,否则高分屏上按钮会比同排控件更方。</summary>
            internal float UiScale = 1f;

            internal DarkButton()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 1;
                FlatAppearance.MouseOverBackColor = Color.Empty;
                FlatAppearance.MouseDownBackColor = Color.Empty;
                UseVisualStyleBackColor = false;
                Cursor = Cursors.Hand;
            }

            private Color Backdrop()
            {
                if (!BackdropColor.IsEmpty) return BackdropColor;
                Control parent = Parent;
                if (parent == null || parent.ClientSize.Height <= 0) return ShellBg;
                double position = (Top + Height / 2.0) / parent.ClientSize.Height;
                return ArtTheme.Mix(ShellBg, ShellBg2, position);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(Backdrop());
                g.SmoothingMode = SmoothingMode.AntiAlias;

                Color fill, border, ink;
                if (!Enabled)
                {
                    fill = DisabledFill;
                    border = DisabledBorder;
                    ink = DisabledText;
                }
                else if (Tone == ButtonTone.Primary)
                {
                    Color accent = Accent;
                    fill = _pressed ? ArtTheme.Mix(accent, Color.Black, 0.20)
                        : _hover ? ArtTheme.Mix(accent, Color.White, 0.16) : accent;
                    border = fill;
                    ink = ArtTheme.Current.OnAccent;
                }
                else if (Tone == ButtonTone.Danger)
                {
                    fill = _pressed ? ArtTheme.Mix(RaisedBg, DangerColor, 0.30)
                        : _hover ? ArtTheme.Mix(RaisedBg, DangerColor, 0.18) : RaisedBg;
                    border = ArtTheme.Mix(LineColor, DangerColor, _hover || _pressed ? 0.80 : 0.42);
                    ink = DangerColor;
                }
                else
                {
                    fill = BackColor;
                    border = FlatAppearance.BorderColor;
                    if (_pressed)
                    {
                        fill = ArtTheme.Mix(BackColor, Accent, 0.36);
                        border = Accent;
                    }
                    else if (_hover)
                    {
                        fill = ArtTheme.Mix(BackColor, Accent, 0.22);
                    }
                    ink = ForeColor;
                }

                float radius = 6f * UiScale;
                using (GraphicsPath path = UiPrimitives.RoundedRect(0f, 0f, Width - 1f, Height - 1f, radius))
                {
                    using (SolidBrush brush = new SolidBrush(fill)) g.FillPath(brush, path);
                    using (Pen pen = new Pen(border, 1f)) g.DrawPath(pen, path);
                }
                TextRenderer.DrawText(g, Text, Font, new Rectangle(2, 0, Width - 4, Height), ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (Focused && Enabled)
                    UiPrimitives.FocusRing(g, new RectangleF(3f, 3f, Width - 7f, Height - 7f),
                        Math.Max(1f, radius - 3f), InsightSemanticColors.Current.InteractionFocus);
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                _hover = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                _hover = false;
                _pressed = false;
                Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                _pressed = true;
                Invalidate();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                _pressed = false;
                Invalidate();
            }

            protected override void OnEnabledChanged(EventArgs e)
            {
                base.OnEnabledChanged(e);
                Cursor = Enabled ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        /// <summary>紧凑深色下拉选择器。完全自绘,不再出现原生 ComboBox 的白色按钮方块。</summary>
        internal sealed class DarkSelect : Control
        {
            internal readonly List<string> Items = new List<string>();
            internal event EventHandler SelectedIndexChanged;
            internal float UiScale = 1f;
            internal bool FollowAppTheme { get; set; }
            /// <summary>落在卡片上时由窗体指定实底,空值时仍按窗体渐变推算。</summary>
            internal Color BackdropColor = Color.Empty;
            private int _selectedIndex = -1;
            private bool _hover;
            private bool _pressed;
            private bool _open;
            private bool _disposing;
            private ContextMenuStrip _menu;
            private string _search = "";
            private int _lastSearchTick;

            internal DarkSelect()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                BackColor = InputBg;
                ForeColor = TextColor;
                AccessibleRole = AccessibleRole.ComboBox;
                TabStop = true;
                Cursor = Cursors.Hand;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && _menu != null)
                {
                    // 绝不能在 ContextMenuStrip.Closed 里 Dispose 自己:
                    // ToolStrip 关闭过程中还会访问句柄,原生会抛 ObjectDisposedException。
                    _disposing = true;
                    _menu.Dispose();
                    _menu = null;
                }
                base.Dispose(disposing);
            }

            internal int SelectedIndex
            {
                get { return _selectedIndex; }
                set
                {
                    int next = value;
                    if (next < -1) next = -1;
                    if (next >= Items.Count) next = Items.Count - 1;
                    if (next == _selectedIndex) return;
                    _selectedIndex = next;
                    Text = SelectedText;
                    AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
                    Invalidate();
                    if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
                }
            }

            internal string SelectedText
            {
                get { return _selectedIndex >= 0 && _selectedIndex < Items.Count ? Items[_selectedIndex] : ""; }
            }

            protected override AccessibleObject CreateAccessibilityInstance()
            {
                return new SelectAccessibleObject(this);
            }

            private sealed class SelectAccessibleObject : ControlAccessibleObject
            {
                private readonly DarkSelect _owner;
                internal SelectAccessibleObject(DarkSelect owner) : base(owner) { _owner = owner; }
                public override string Value
                {
                    get { return _owner.SelectedText; }
                    set
                    {
                        int index = _owner.Items.IndexOf(value);
                        if (_owner.Enabled && index >= 0) _owner.SelectedIndex = index;
                    }
                }
                public override string DefaultAction { get { return _owner._open ? "收起" : "展开"; } }
                public override AccessibleStates State
                {
                    get { return base.State | (_owner._open ? AccessibleStates.Expanded : AccessibleStates.Collapsed); }
                }
                public override void DoDefaultAction() { if (_owner.Enabled) _owner.ShowMenu(); }
            }

            private int S(int value)
            {
                return (int)Math.Round(value * UiScale);
            }

            private Color Backdrop()
            {
                if (!BackdropColor.IsEmpty) return BackdropColor;
                if (FollowAppTheme) return Parent == null ? ArtTheme.Current.Background : Parent.BackColor;
                Control parent = Parent;
                if (parent == null || parent.ClientSize.Height <= 0) return ShellBg;
                double position = (Top + Height / 2.0) / parent.ClientSize.Height;
                return ArtTheme.Mix(ShellBg, ShellBg2, position);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(Backdrop());
                g.SmoothingMode = SmoothingMode.AntiAlias;
                ArtTheme theme = ArtTheme.Current;
                Color fill = FollowAppTheme ? theme.Card : InputBg;
                Color accent = FollowAppTheme ? theme.Accent : Accent;
                Color muted = FollowAppTheme ? theme.Muted : MutedColor;
                Color ink = FollowAppTheme ? theme.Text : ForeColor;
                Color line = FollowAppTheme ? theme.Line : LineColor;
                Color disabled = FollowAppTheme ? ArtTheme.Mix(fill, theme.Text, .04) : DisabledFill;
                if (Enabled && (_hover || _pressed || _open))
                    fill = ArtTheme.Mix(fill, accent, _pressed ? .24 : .12);
                Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath path = UiPrimitives.RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, S(8)))
                {
                    using (SolidBrush brush = new SolidBrush(Enabled ? fill : disabled)) g.FillPath(brush, path);
                    Color border = !Enabled ? (FollowAppTheme ? line : DisabledBorder)
                        : _open || Focused ? accent : _hover ? muted : line;
                    using (Pen pen = new Pen(border, 1f)) g.DrawPath(pen, path);
                }
                Rectangle textRect = new Rectangle(S(9), 0, Math.Max(1, Width - S(30)), Height);
                TextRenderer.DrawText(g, SelectedText, Font, textRect, Enabled ? ink : FollowAppTheme ? muted : DisabledText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                int cx = Width - S(13), cy = Height / 2;
                using (Pen arrow = new Pen(Enabled || FollowAppTheme ? muted : DisabledBorder, Math.Max(1f, 1.4f * UiScale)))
                {
                    arrow.StartCap = arrow.EndCap = LineCap.Round;
                    g.DrawLine(arrow, cx - S(3), cy - S(2), cx, cy + S(2));
                    g.DrawLine(arrow, cx, cy + S(2), cx + S(3), cy - S(2));
                }
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                _hover = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                _hover = false;
                Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (!Enabled || e.Button != MouseButtons.Left) return;
                Focus();
                _pressed = true;
                ShowMenu();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                _pressed = false;
                Invalidate();
            }

            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                base.OnMouseCaptureChanged(e);
                _pressed = false;
                Invalidate();
            }

            protected override void OnEnabledChanged(EventArgs e)
            {
                base.OnEnabledChanged(e);
                if (!Enabled && _menu != null) _menu.Close();
                Cursor = Enabled ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }

            protected override void OnVisibleChanged(EventArgs e)
            {
                base.OnVisibleChanged(e);
                if (!Visible && _menu != null) _menu.Close();
            }

            protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
            {
                if (FollowAppTheme) UiScale *= factor.Width;
                base.ScaleControl(factor, specified);
            }

            protected override bool IsInputKey(Keys keyData)
            {
                Keys key = keyData & Keys.KeyCode;
                if (key == Keys.F4 && (keyData & Keys.Modifiers) != Keys.None) return base.IsInputKey(keyData);
                if (key == Keys.Space || key == Keys.Enter || key == Keys.Up || key == Keys.Down
                    || key == Keys.Home || key == Keys.End || key == Keys.PageUp || key == Keys.PageDown || key == Keys.F4) return true;
                return base.IsInputKey(keyData);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (!Enabled) return;
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || (e.KeyCode == Keys.F4 && e.Modifiers == Keys.None)
                    || (e.Alt && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)))
                {
                    ShowMenu();
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Down)
                {
                    SelectedIndex = Math.Min(Items.Count - 1, _selectedIndex + 1);
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Up)
                {
                    SelectedIndex = Math.Max(0, _selectedIndex - 1);
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Home || e.KeyCode == Keys.End)
                {
                    SelectedIndex = e.KeyCode == Keys.Home ? 0 : Items.Count - 1;
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.PageUp || e.KeyCode == Keys.PageDown)
                {
                    SelectedIndex = Math.Max(0, Math.Min(Items.Count - 1,
                        _selectedIndex + (e.KeyCode == Keys.PageUp ? -7 : 7)));
                    e.Handled = true;
                }
                if (e.Handled) e.SuppressKeyPress = true;
            }

            protected override void OnKeyPress(KeyPressEventArgs e)
            {
                base.OnKeyPress(e);
                if (!Enabled || char.IsControl(e.KeyChar) || Items.Count == 0) return;
                int tick = Environment.TickCount;
                string letter = e.KeyChar.ToString();
                _search = unchecked(tick - _lastSearchTick) > 1000 ? letter : _search + letter;
                _lastSearchTick = tick;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    for (int offset = 1; offset <= Items.Count; offset++)
                    {
                        int index = (_selectedIndex + offset) % Items.Count;
                        if (!Items[index].StartsWith(_search, StringComparison.CurrentCultureIgnoreCase)) continue;
                        SelectedIndex = index;
                        e.Handled = true;
                        return;
                    }
                    _search = letter;
                }
                e.Handled = true;
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                if (Focused && Enabled && !_open && e.Delta != 0)
                {
                    SelectedIndex = Math.Max(0, Math.Min(Items.Count - 1,
                        _selectedIndex - Math.Sign(e.Delta)));
                    HandledMouseEventArgs handled = e as HandledMouseEventArgs;
                    if (handled != null) handled.Handled = true;
                }
                base.OnMouseWheel(e);
            }

            private void ShowMenu()
            {
                if (!Enabled || Items.Count == 0 || IsDisposed || _disposing) return;
                if (_menu != null && _menu.Visible)
                {
                    _menu.Close();
                    return;
                }
                if (_open && _menu != null)
                {
                    _menu.Close();
                    return;
                }
                if (_menu == null)
                {
                    _menu = new SelectMenu(this);
                    _menu.ShowImageMargin = false;
                    _menu.ShowCheckMargin = false;
                    _menu.AutoSize = false;
                    _menu.Closed += delegate
                    {
                        _open = false;
                        _pressed = false;
                        if (!IsDisposed && !_disposing) Invalidate();
                    };
                }
                _menu.Renderer = FollowAppTheme ? (ToolStripRenderer)new ThemedContextMenuRenderer() : new DarkMenuRenderer();
                _menu.BackColor = FollowAppTheme ? ArtTheme.Current.Card : InputBg;
                _menu.ForeColor = FollowAppTheme ? ArtTheme.Current.Text : TextColor;
                _menu.Font = Font;
                _menu.Width = Math.Max(Width, S(80));
                int itemHeight = S(26);
                int visibleItems = FollowAppTheme
                    ? Math.Max(1, (Screen.FromControl(this).WorkingArea.Height - S(32)) / itemHeight) : 7;
                _menu.Height = Math.Min(Items.Count, visibleItems) * itemHeight + 4;
                // Clear 不释放旧菜单项及其 Click 委托;反复展开时逐项释放。
                while (_menu.Items.Count > 0) _menu.Items[0].Dispose();
                for (int i = 0; i < Items.Count; i++)
                {
                    int index = i;
                    ToolStripMenuItem item = new ToolStripMenuItem(Items[i]);
                    item.Tag = index;
                    item.AutoSize = false;
                    item.Width = _menu.Width - 2;
                    item.Height = itemHeight;
                    item.ForeColor = _menu.ForeColor;
                    item.BackColor = _menu.BackColor;
                    item.Font = Font;
                    item.Click += delegate
                    {
                        if (!IsDisposed && !_disposing) SelectedIndex = index;
                    };
                    _menu.Items.Add(item);
                }
                _open = true;
                Invalidate();
                _menu.Show(this, new Point(0, Height + 2));
                if (_selectedIndex >= 0) _menu.Items[_selectedIndex].Select();
            }

            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            /// <summary>菜单的 Tab 在 KeyDown 前就被处理,必须在对话键入口转交给窗体。</summary>
            private sealed class SelectMenu : ContextMenuStrip
            {
                private readonly DarkSelect _owner;
                internal SelectMenu(DarkSelect owner) { _owner = owner; }

                protected override bool ProcessDialogKey(Keys keyData)
                {
                    Keys key = keyData & Keys.KeyCode;
                    if (key == Keys.Tab)
                    {
                        Close(ToolStripDropDownCloseReason.Keyboard);
                        Control container = (Control)_owner.FindForm() ?? _owner.Parent;
                        if (container != null)
                            container.SelectNextControl(_owner, (keyData & Keys.Shift) == 0, true, true, true);
                        return true;
                    }
                    if (keyData == Keys.F4 || ((keyData & Keys.Alt) != 0 && (key == Keys.Up || key == Keys.Down)))
                    {
                        Close(ToolStripDropDownCloseReason.Keyboard);
                        _owner.Focus();
                        return true;
                    }
                    return base.ProcessDialogKey(keyData);
                }
            }
        }

        private sealed class DarkMenuRenderer : ToolStripRenderer
        {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                using (SolidBrush brush = new SolidBrush(InputBg)) e.Graphics.FillRectangle(brush, e.AffectedBounds);
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                using (Pen pen = new Pen(LineColor, 1f))
                    e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected) return;
                using (SolidBrush brush = new SolidBrush(ArtTheme.Mix(RaisedBg, Accent, 0.24)))
                    e.Graphics.FillRectangle(brush, new Rectangle(1, 0, e.Item.Width - 2, e.Item.Height));
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Selected ? TextColor : MutedColor;
                base.OnRenderItemText(e);
            }
        }

        /// <summary>自绘深色细圆角滑轨。替代原生 TrackBar 的浅灰底与白边。</summary>
        private sealed class DimSlider : Control
        {
            internal event EventHandler ValueChanged;
            internal float UiScale = 1f;
            /// <summary>落在卡片上时由窗体指定实底,空值时仍按窗体渐变推算。</summary>
            internal Color BackdropColor = Color.Empty;
            internal int Minimum = CustomThemeStore.MinimumDim;
            internal int Maximum = CustomThemeStore.MaximumDim;
            internal int Step = 5;
            private int _value = CustomThemeStore.DefaultDim;

            internal DimSlider()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                BackColor = ShellBg;
                ForeColor = TextColor;
                TabStop = true;
                Cursor = Cursors.Hand;
            }

            internal int Value
            {
                get { return _value; }
                set
                {
                    int next = CustomThemeStore.NormalizeDim(value);
                    if (next < Minimum) next = Minimum;
                    if (next > Maximum) next = Maximum;
                    if (next == _value) return;
                    _value = next;
                    Invalidate();
                    if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                }
            }

            private int S(int value)
            {
                return (int)Math.Round(value * UiScale);
            }

            private Color Backdrop()
            {
                if (!BackdropColor.IsEmpty) return BackdropColor;
                Control parent = Parent;
                if (parent == null || parent.ClientSize.Height <= 0) return ShellBg;
                double position = (Top + Height / 2.0) / parent.ClientSize.Height;
                return ArtTheme.Mix(ShellBg, ShellBg2, position);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Color backdrop = Backdrop();
                e.Graphics.Clear(backdrop);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int pad = Math.Max(8, S(10));
                int trackHeight = Math.Max(3, S(4));
                int centerY = Height / 2;
                Rectangle track = new Rectangle(pad, centerY - trackHeight / 2, Math.Max(1, Width - pad * 2), trackHeight);
                using (GraphicsPath path = UiPrimitives.RoundedRect(track.X, track.Y, track.Width, track.Height, trackHeight / 2f))
                using (SolidBrush brush = new SolidBrush(LineColor))
                    e.Graphics.FillPath(brush, path);

                double fraction = (Value - Minimum) / (double)(Maximum - Minimum);
                if (fraction < 0) fraction = 0;
                if (fraction > 1) fraction = 1;
                int fillWidth = (int)Math.Round(track.Width * fraction);
                if (fillWidth > 0)
                {
                    Rectangle fill = new Rectangle(track.X, track.Y, fillWidth, track.Height);
                    using (GraphicsPath path = UiPrimitives.RoundedRect(fill.X, fill.Y, fill.Width, fill.Height, track.Height / 2f))
                    using (SolidBrush brush = new SolidBrush(Enabled ? Accent : MutedColor))
                        e.Graphics.FillPath(brush, path);
                }

                // 50 / 55 / ... / 85 的细刻度,让步进在滑轨上仍然可读。
                using (SolidBrush tick = new SolidBrush(ArtTheme.Mix(LineColor, MutedColor, 0.45)))
                {
                    for (int value = Minimum; value <= Maximum; value += Step)
                    {
                        double position = (value - Minimum) / (double)(Maximum - Minimum);
                        int x = track.X + (int)Math.Round(track.Width * position);
                        int y = track.Bottom + Math.Max(3, S(4));
                        e.Graphics.FillRectangle(tick, x, y, Math.Max(1, S(1)), Math.Max(2, S(2)));
                    }
                }

                int radius = Math.Max(5, S(7));
                int thumbX = track.X + (int)Math.Round(track.Width * fraction);
                using (SolidBrush thumb = new SolidBrush(Enabled ? Accent : MutedColor))
                    e.Graphics.FillEllipse(thumb, thumbX - radius, centerY - radius, radius * 2, radius * 2);
                using (Pen edge = new Pen(backdrop, Math.Max(1f, S(2))))
                    e.Graphics.DrawEllipse(edge, thumbX - radius, centerY - radius, radius * 2, radius * 2);
                if (Focused)
                    UiPrimitives.FocusRing(e.Graphics, new RectangleF(.5f, .5f, Width - 1f, Height - 1f),
                        UiPrimitives.Metrics.ChipRadius, InsightSemanticColors.Current.InteractionFocus);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (!Enabled || e.Button != MouseButtons.Left) return;
                Focus();
                Capture = true;
                SetFromX(e.X);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (Capture && (e.Button & MouseButtons.Left) != 0) SetFromX(e.X);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                Capture = false;
            }

            protected override bool IsInputKey(Keys keyData)
            {
                if (keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Up
                    || keyData == Keys.Down || keyData == Keys.Home || keyData == Keys.End) return true;
                return base.IsInputKey(keyData);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (!Enabled) return;
                if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) { Value = Value - Step; e.Handled = true; }
                else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) { Value = Value + Step; e.Handled = true; }
                else if (e.KeyCode == Keys.Home) { Value = Minimum; e.Handled = true; }
                else if (e.KeyCode == Keys.End) { Value = Maximum; e.Handled = true; }
            }

            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            private void SetFromX(int x)
            {
                int pad = Math.Max(8, S(10));
                int width = Math.Max(1, Width - pad * 2);
                double fraction = (x - pad) / (double)width;
                if (fraction < 0) fraction = 0;
                if (fraction > 1) fraction = 1;
                Value = Minimum + (int)Math.Round(fraction * (Maximum - Minimum));
            }
        }

        /// <summary>缩略图画廊:3 列自绘卡片,末尾是「导入图片」虚线卡。</summary>
        private sealed class SkinGallery : ScrollableControl
        {
            internal readonly List<CustomThemeSkin> Skins = new List<CustomThemeSkin>();
            internal readonly Dictionary<string, Image> Thumbs = new Dictionary<string, Image>(StringComparer.Ordinal);
            internal event EventHandler SelectionChanged;
            internal event EventHandler ImportRequested;
            internal float UiScale = 1f;
            internal string ActiveId;
            /// <summary>落在卡片上时由窗体指定实底,空值时仍按窗体渐变推算。</summary>
            internal Color BackdropColor = Color.Empty;
            private string _selectedId = "";
            private int _hover = -1;

            internal string SelectedId
            {
                get { return _selectedId; }
                set { _selectedId = value ?? ""; }
            }

            internal SkinGallery()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                AutoScroll = true;
                BackColor = ShellBg;
                ForeColor = TextColor;
            }

            private int S(int value)
            {
                return (int)Math.Round(value * UiScale);
            }

            private float Sf(float value)
            {
                return value * UiScale;
            }

            internal void RefreshLayout()
            {
                int rows = (Skins.Count + 1 + 2) / 3;
                // 2 行恰好落在 172 px 画廊内,不再触发控件级纵向滚动条。
                AutoScrollMinSize = new Size(0, S(4) + rows * S(84));
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                PaintBackdrop(e.Graphics);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int scroll = -AutoScrollPosition.Y;
                int slots = Skins.Count + 1;
                for (int i = 0; i < slots; i++)
                {
                    int col = i % 3;
                    int row = i / 3;
                    RectangleF card = new RectangleF(col * S(176), S(4) + row * S(84) - scroll, S(168), S(80));
                    if (card.Bottom < 0 || card.Top > Height) continue;
                    bool import = i == Skins.Count;
                    bool active = !import && string.Equals(Skins[i].Id, ActiveId, StringComparison.Ordinal);
                    bool selected = !import && string.Equals(Skins[i].Id, _selectedId, StringComparison.Ordinal);
                    DrawCard(e.Graphics, card, import ? null : Skins[i], active, selected, i == _hover);
                }
            }

            private void DrawCard(Graphics g, RectangleF card, CustomThemeSkin skin, bool active, bool selected, bool hover)
            {
                if (skin == null)
                {
                    // 导入卡:虚线框 + 圆形加号,和真实缩略图明显区分开。
                    using (GraphicsPath path = UiPrimitives.RoundedRect(card.X, card.Y, card.Width, card.Height, Sf(10f)))
                    {
                        using (SolidBrush brush = new SolidBrush(hover
                            ? ArtTheme.Mix(InputBg, Accent, 0.10) : InputBg)) g.FillPath(brush, path);
                        using (Pen pen = new Pen(ArtTheme.Mix(LineColor, Accent, hover ? 0.75 : 0.40), Math.Max(1f, Sf(1f))))
                        {
                            pen.DashStyle = DashStyle.Dash;
                            g.DrawPath(pen, path);
                        }
                    }
                    float cx = card.X + card.Width / 2f;
                    float cy = card.Y + card.Height / 2f - Sf(10f);
                    float ring = Sf(13f);
                    using (Pen pen = new Pen(Accent, Math.Max(1.3f, Sf(1.6f))))
                    {
                        g.DrawEllipse(pen, cx - ring, cy - ring, ring * 2f, ring * 2f);
                        g.DrawLine(pen, cx - Sf(5.5f), cy, cx + Sf(5.5f), cy);
                        g.DrawLine(pen, cx, cy - Sf(5.5f), cx, cy + Sf(5.5f));
                    }
                    Rectangle text = Rectangle.Round(new RectangleF(card.X, cy + ring + Sf(6f), card.Width, Sf(20f)));
                    TextRenderer.DrawText(g, "导入图片", Font, text, hover ? TextColor : MutedColor,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    return;
                }

                // 缩略图铺满整张卡,名字压在底部渐隐遮罩上,比「图 + 下方一行字」更像画廊。
                using (GraphicsPath path = UiPrimitives.RoundedRect(card.X, card.Y, card.Width, card.Height, Sf(10f)))
                {
                    g.FillPath(new SolidBrush(InputBg), path);
                    GraphicsState state = g.Save();
                    g.SetClip(path);
                    Image image;
                    if (Thumbs.TryGetValue(skin.Id, out image) && image != null)
                    {
                        double cover = Math.Max(card.Width / image.Width, card.Height / image.Height);
                        float srcW = (float)(card.Width / cover);
                        float srcH = (float)(card.Height / cover);
                        g.DrawImage(image, Rectangle.Round(card),
                            (image.Width - srcW) / 2f, (image.Height - srcH) / 2f, srcW, srcH, GraphicsUnit.Pixel);
                    }
                    else
                    {
                        using (SolidBrush brush = new SolidBrush(ShellBg)) g.FillRectangle(brush, card);
                        TextRenderer.DrawText(g, "缩略图不可用", Font, Rectangle.Round(card), MutedColor,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                    float scrim = Math.Max(18f, Sf(34f));
                    RectangleF shade = new RectangleF(card.X, card.Bottom - scrim, card.Width, scrim);
                    // 遮罩恒定压暗,底下的壁纸缩略图什么亮度都有;所以名字墨色也必须恒定偏亮,
                    // 不能跟着主题正文色走——浅色主题的深棕字在这条黑带上根本看不见。
                    using (LinearGradientBrush brush = new LinearGradientBrush(shade,
                        Color.FromArgb(0, 4, 7, 12), Color.FromArgb(215, 4, 7, 12), 90f))
                        g.FillRectangle(brush, shade);
                    if (hover && !active)
                        using (SolidBrush wash = new SolidBrush(Color.FromArgb(40, Accent)))
                            g.FillRectangle(wash, card);
                    g.Restore(state);

                    Color border = active ? Accent : selected ? ArtTheme.Mix(LineColor, Accent, 0.7) : hover ? MutedColor : LineColor;
                    using (Pen pen = new Pen(border, active ? Math.Max(2f, Sf(2f)) : Math.Max(1f, Sf(1f))))
                        g.DrawPath(pen, path);
                }

                Rectangle nameRect = Rectangle.Round(new RectangleF(card.X + Sf(8f), card.Bottom - Sf(22f),
                    card.Width - Sf(16f), Sf(18f)));
                Color nameInk = active ? ArtTheme.Mix(Color.White, Accent, 0.35) : Color.FromArgb(240, 255, 255, 255);
                TextRenderer.DrawText(g, ReadableName(skin), Font, nameRect, nameInk,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                if (active)
                {
                    // 启用中:右上角一枚强调色对勾徽标。
                    float size = Sf(16f);
                    float bx = card.Right - size - Sf(6f), by = card.Y + Sf(6f);
                    using (SolidBrush badge = new SolidBrush(Accent))
                        g.FillEllipse(badge, bx, by, size, size);
                    using (Pen check = new Pen(ArtTheme.Current.OnAccent, Math.Max(1.4f, Sf(1.7f))))
                    {
                        check.StartCap = check.EndCap = LineCap.Round;
                        check.LineJoin = LineJoin.Round;
                        g.DrawLines(check, new PointF[]
                        {
                            new PointF(bx + size * 0.28f, by + size * 0.52f),
                            new PointF(bx + size * 0.44f, by + size * 0.68f),
                            new PointF(bx + size * 0.73f, by + size * 0.36f)
                        });
                    }
                }
            }

            /// <summary>卡片优先展示可读文件名;旧配置里残留的机器 ID 回退成中性名称。</summary>
            private static string ReadableName(CustomThemeSkin skin)
            {
                string name = skin.Name;
                if (string.IsNullOrEmpty(name)) return "自定义壁纸";
                if (string.Equals(name, skin.Id, StringComparison.Ordinal)) return "自定义壁纸";
                int machines = 0;
                bool machineLike = true;
                for (int i = 0; i < name.Length; i++)
                {
                    char c = name[i];
                    if (c >= '0' && c <= '9') { machines++; continue; }
                    if ((c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F') || c == '-') continue;
                    machineLike = false;
                    break;
                }
                if (machineLike && machines >= 10) return "自定义壁纸";
                return name;
            }

            private void PaintBackdrop(Graphics g)
            {
                if (!BackdropColor.IsEmpty)
                {
                    using (SolidBrush brush = new SolidBrush(BackdropColor))
                        g.FillRectangle(brush, ClientRectangle);
                    return;
                }
                Control parent = Parent;
                if (parent == null || parent.ClientSize.Height <= 0)
                {
                    g.Clear(ShellBg);
                    return;
                }
                double top = Top / (double)parent.ClientSize.Height;
                double bottom = (Top + Height) / (double)parent.ClientSize.Height;
                Color first = ArtTheme.Mix(ShellBg, ShellBg2, top);
                Color last = ArtTheme.Mix(ShellBg, ShellBg2, bottom);
                using (LinearGradientBrush brush = new LinearGradientBrush(ClientRectangle, first, last, 90f))
                    g.FillRectangle(brush, ClientRectangle);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int index = IndexAt(e.X, e.Y);
                if (index != _hover)
                {
                    _hover = index;
                    Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
                    Invalidate();
                }
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (_hover != -1) { _hover = -1; Cursor = Cursors.Default; Invalidate(); }
            }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                if (e.Button != MouseButtons.Left) return;
                int index = IndexAt(e.X, e.Y);
                if (index < 0) return;
                if (index == Skins.Count)
                {
                    if (ImportRequested != null) ImportRequested(this, EventArgs.Empty);
                    return;
                }
                _selectedId = Skins[index].Id;
                Invalidate();
                if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
            }

            private int IndexAt(int clientX, int clientY)
            {
                int scroll = -AutoScrollPosition.Y;
                int logicalY = clientY + scroll - S(4);
                int col = clientX / Math.Max(1, S(176));
                int row = logicalY / Math.Max(1, S(84));
                if (col < 0 || col > 2 || row < 0) return -1;
                int localX = clientX - col * S(176);
                int localY = logicalY - row * S(84);
                if (localX < 0 || localX > S(168) || localY < 0 || localY > S(80)) return -1;
                int index = row * 3 + col;
                if (index > Skins.Count) return -1;
                return index;
            }
        }
    }
}
