using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace KeyMouseStats
{
    /// <summary>偏好设置中心需要宿主小组件提供的动作（DPI 校准、热键注册、重置等）。</summary>
    internal sealed class PreferencesHooks
    {
        public Action<IWin32Window> OpenDistance;
        public Action ApplyHotkey;
        public Action ThemeChanged;
        public Action<IWin32Window> ResetToday;
        public Action<IWin32Window> ResetAll;
    }

    /// <summary>
    /// 统一偏好设置中心：左侧分组导航 + 右侧内容。
    /// 数据与空间分组负责时间段占用可视化、保留策略、启动维护与安全清理。
    /// </summary>
    internal sealed class PreferencesCenter : ThemedDialog
    {
        private readonly PreferencesHooks _hooks;
        private readonly List<PrefNavButton> _nav = new List<PrefNavButton>();
        private readonly List<Panel> _pages = new List<Panel>();
        private Panel _content;
        private Panel _navPanel, _headerPanel, _actionsPanel;

        // 数据与空间
        private StorageBreakdown _storage;
        private StorageSegmentBar _storageBar;
        private readonly List<Label> _segmentLabels = new List<Label>();
        private readonly List<Panel> _segmentDots = new List<Panel>();
        private Label _storageTotal, _backupNote, _previewLabel, _policyState;
        private CustomThemeDialog.DarkSelect _retention;
        private int[] _retentionValues;
        private PrefSwitch _autoPrune;
        private PrefButton _cleanup;
        private int _pendingKeepDays;

        // 摘要标签
        private Label _calibrationSummary, _focusSummary;

        private Font _fTitle, _fSection, _fBody, _fSmall;

        /// <summary>测试用:强制逻辑缩放倍率,模拟 150% 实机。</summary>
        internal static float DpiScaleOverrideForTests = 0f;

        private readonly float _uiScale;

        internal PreferencesCenter(PreferencesHooks hooks)
        {
            _hooks = hooks ?? new PreferencesHooks();
            _uiScale = DpiScaleOverrideForTests > 0f
                ? LayoutFrame.Clamp(DpiScaleOverrideForTests, 1f, 2.5f)
                : UiPrimitives.Metrics.DpiScale();
            Text = "偏好设置";
            Font = UiPrimitives.Metrics.TextFont(9f, _uiScale, FontStyle.Regular);
            // 布局全是代码里按设计像素摆的,AutoScaleMode 不会替我们缩放,只能自己乘比例。
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(S(900), S(640));
            MinimumSize = new Size(S(860), S(580));
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            DoubleBuffered = true;
            BuildFonts();
            BuildLayout();
            SelectGroup(0);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyShellColors();
        }

        private void ApplyShellColors()
        {
            ArtTheme theme = ArtTheme.Current;
            BackColor = theme.Background;
            ForeColor = theme.Text;
            if (IsHandleCreated)
                CustomThemeDialog.ApplyTitleBarTheme(Handle, ArtTheme.RelativeLuminance(theme.Background) < .42);
            if (_headerPanel != null) _headerPanel.BackColor = theme.Background;
            if (_navPanel != null) _navPanel.BackColor = theme.Sidebar;
            if (_content != null) _content.BackColor = theme.Background;
            if (_actionsPanel != null) _actionsPanel.BackColor = theme.Background;
            for (int i = 0; i < _pages.Count; i++) _pages[i].BackColor = theme.Background;
            if (_storage != null)
            {
                Color[] colors = StorageColors();
                for (int i = 0; i < _segmentDots.Count && i < colors.Length; i++)
                    _segmentDots[i].BackColor = colors[i];
                if (_storageBar != null) _storageBar.Invalidate();
            }
            if (_cleanup != null)
                _cleanup.Primary = _pendingKeepDays > 0;
            ApplyMutedColors(this);
        }

        private static void ApplyMutedColors(Control parent)
        {
            if (parent == null) return;
            foreach (Control child in parent.Controls)
            {
                Label label = child as Label;
                if (label != null && object.Equals(label.Tag, "muted"))
                    label.ForeColor = ArtTheme.Current.Muted;
                ApplyMutedColors(child);
            }
        }

        private int S(float value)
        {
            return (int)Math.Round(value * _uiScale);
        }

        private void BuildFonts()
        {
            _fTitle = new Font("Microsoft YaHei UI", 20f * _uiScale, FontStyle.Bold, GraphicsUnit.Pixel);
            _fSection = new Font("Microsoft YaHei UI", 14f * _uiScale, FontStyle.Bold, GraphicsUnit.Pixel);
            _fBody = new Font("Microsoft YaHei UI", 12f * _uiScale, FontStyle.Regular, GraphicsUnit.Pixel);
            _fSmall = new Font("Microsoft YaHei UI", 11f * _uiScale, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        private void BuildLayout()
        {
            Panel header = new Panel { Dock = DockStyle.Top, Height = S(72), BackColor = ArtTheme.Current.Background };
            _headerPanel = header;
            Label title = new Label
            {
                Text = "偏好设置",
                Font = _fTitle,
                AutoSize = true,
                Location = new Point(S(24), S(16)),
                ForeColor = ArtTheme.Current.Text,
                BackColor = Color.Transparent
            };
            Label subtitle = new Label
            {
                Text = "采集、提醒、外观、数据空间与危险操作都在这里；右键菜单只保留高频入口。",
                Font = _fSmall,
                AutoSize = true,
                Location = new Point(S(26), S(46)),
                ForeColor = ArtTheme.Current.Muted,
                BackColor = Color.Transparent,
                Tag = "muted"
            };
            header.Controls.Add(title);
            header.Controls.Add(subtitle);

            Panel nav = new Panel { Dock = DockStyle.Left, Width = S(214), BackColor = ArtTheme.Current.Sidebar };
            _navPanel = nav;
            string[] names = { "采集与校准", "目标与提醒", "外观与动效", "数据与空间", "重置与危险操作" };
            string[] glyphs = { "⌁", "◎", "◈", "▤", "⚠" };
            for (int i = 0; i < names.Length; i++)
            {
                PrefNavButton button = new PrefNavButton
                {
                    Text = names[i],
                    Glyph = glyphs[i],
                    Location = new Point(S(10), S(16 + i * 52)),
                    Size = new Size(S(194), S(44)),
                    UiScale = _uiScale,
                    Font = new Font("Microsoft YaHei UI", 12f * _uiScale, FontStyle.Regular, GraphicsUnit.Pixel),
                    Tag = i,
                    TabIndex = i
                };
                button.Click += delegate(object sender, EventArgs e)
                {
                    PrefNavButton hit = sender as PrefNavButton;
                    if (hit != null) SelectGroup((int)hit.Tag);
                };
                _nav.Add(button);
                nav.Controls.Add(button);
            }

            _content = new Panel { Dock = DockStyle.Fill, AutoScroll = false, BackColor = ArtTheme.Current.Background,
                Padding = new Padding(S(26), S(18), S(26), S(26)), TabIndex = 1 };
            nav.TabIndex = 0;
            header.TabStop = false;

            Controls.Add(_content);
            Controls.Add(nav);
            Controls.Add(header);

            _pages.Add(BuildCalibrationPage());
            _pages.Add(BuildWellbeingPage());
            _pages.Add(BuildAppearancePage());
            _pages.Add(BuildDataPage());
            _pages.Add(BuildDangerPage());
            foreach (Panel page in _pages)
            {
                page.Visible = false;
                page.TabIndex = _content.Controls.Count;
                page.Dock = DockStyle.Fill;
                _content.Controls.Add(page);
            }
        }

        private void SelectGroup(int index)
        {
            if (index < 0 || index >= _pages.Count) return;
            for (int i = 0; i < _nav.Count; i++)
            {
                _nav[i].Selected = i == index;
                _nav[i].Invalidate();
            }
            for (int i = 0; i < _pages.Count; i++) _pages[i].Visible = i == index;
            _pages[index].BringToFront();
            if (index == 3) RefreshStorage();
        }

        // ---------------------------------------------------------------- 页面骨架

        private sealed class PageBuilder
        {
            private readonly PreferencesCenter _owner;
            private readonly Panel _page;
            public int Y;

            internal PageBuilder(PreferencesCenter owner, Panel page)
            {
                _owner = owner; _page = page; Y = 10;
            }

            private int S(int value) { return _owner.S(value); }

            private Label Text(string text, Font font, Color color, int height)
            {
                Label label = new Label
                {
                    Text = text,
                    Font = font,
                    ForeColor = color,
                    BackColor = Color.Transparent,
                    AutoSize = false,
                    Location = new Point(0, S(Y)),
                    Size = new Size(S(610), S(height))
                };
                if (color == ArtTheme.Current.Muted) label.Tag = "muted";
                _page.Controls.Add(label);
                Y += height;
                return label;
            }

            internal void Title(string text, string description)
            {
                Text(text, _owner._fSection, ArtTheme.Current.Text, 26);
                Y += 2;
                Text(description, _owner._fSmall, ArtTheme.Current.Muted, 30);
                Y += 14;
            }

            internal void Heading(string text)
            {
                Y += 4;
                Text(text, _owner._fBody, ArtTheme.Current.Text, 22);
                Y += 2;
            }

            internal Label Muted(string text, int height)
            {
                return Text(text, _owner._fSmall, ArtTheme.Current.Muted, height);
            }

            internal void ButtonRow(string title, string description, string buttonText, Action action, bool danger)
            {
                int top = Y;
                Text(title, _owner._fBody, ArtTheme.Current.Text, 22).Width = S(416);
                if (!string.IsNullOrEmpty(description))
                    Text(description, _owner._fSmall, ArtTheme.Current.Muted, 32).Width = S(416);
                PrefButton button = new PrefButton
                {
                    Text = buttonText,
                    Font = _owner._fSmall,
                    Location = new Point(S(430), S(top + 2)),
                    Size = new Size(S(180), S(30)),
                    Danger = danger,
                    UiScale = _owner._uiScale,
                    TabIndex = _page.Controls.Count
                };
                button.Click += delegate { if (action != null) action(); };
                _page.Controls.Add(button);
                Y += 12;
            }

            internal PrefSwitch Check(string text, bool value, Action<bool> changed)
            {
                PrefSwitch check = new PrefSwitch
                {
                    Text = text,
                    Font = _owner._fBody,
                    Checked = value,
                    AutoSize = false,
                    Location = new Point(0, S(Y + 2)),
                    Size = new Size(S(610), S(30)),
                    TabIndex = _page.Controls.Count,
                    ForeColor = ArtTheme.Current.Text,
                    BackColor = Color.Transparent,
                    Cursor = Cursors.Hand
                };
                check.CheckedChanged += delegate { if (changed != null) changed(check.Checked); };
                _page.Controls.Add(check);
                Y += 36;
                return check;
            }

            internal CustomThemeDialog.DarkSelect Combo(string label, string[] items, int selected, Action<int> changed)
            {
                Text(label, _owner._fBody, ArtTheme.Current.Text, 22);
                CustomThemeDialog.DarkSelect combo = new CustomThemeDialog.DarkSelect
                {
                    Font = _owner._fBody,
                    FollowAppTheme = true,
                    AccessibleName = label,
                    Location = new Point(0, S(Y)),
                    Size = new Size(S(300), S(30)),
                    UiScale = _owner._uiScale,
                    BackColor = ArtTheme.Current.Raised,
                    ForeColor = ArtTheme.Current.Text,
                    TabIndex = _page.Controls.Count
                };
                combo.Items.AddRange(items);
                combo.SelectedIndex = Math.Max(0, Math.Min(selected, items.Length - 1));
                combo.SelectedIndexChanged += delegate { if (changed != null) changed(combo.SelectedIndex); };
                _page.Controls.Add(combo);
                Y += 38;
                return combo;
            }

            internal PrefButton Action(string text, int x, int y, int width, Action action, bool primary)
            {
                PrefButton button = new PrefButton
                {
                    Text = text,
                    Font = _owner._fSmall,
                    Location = new Point(S(x), S(y)),
                    Size = new Size(S(width), S(32)),
                    Primary = primary,
                    UiScale = _owner._uiScale,
                    TabIndex = _page.Controls.Count
                };
                button.Click += delegate { if (action != null) action(); };
                _page.Controls.Add(button);
                return button;
            }

            internal void Raw(Control control, int x, int y, int width, int height)
            {
                control.Location = new Point(S(x), S(y));
                control.Size = new Size(S(width), S(height));
                control.TabIndex = _page.Controls.Count;
                _page.Controls.Add(control);
            }

            internal void Gap(int height) { Y += height; }
        }

        private Panel NewPage()
        {
            return new Panel { AutoScroll = true, AutoScrollMargin = new Size(0, S(28)),
                BackColor = ArtTheme.Current.Background };
        }

        // ---------------------------------------------------------------- 采集与校准

        private Panel BuildCalibrationPage()
        {
            Panel page = NewPage();
            PageBuilder b = new PageBuilder(this, page);
            b.Title("采集与校准", "决定键鼠输入如何被记录：距离换算、活跃判定与开机启动。");
            _calibrationSummary = b.Muted(CalibrationSummary(), 22);
            b.Gap(8);
            b.ButtonRow("鼠标 DPI / 距离校准", "设置真实 DPI 后，鼠标路程才会按米累计。", "打开校准…", delegate
            {
                if (_hooks.OpenDistance != null) _hooks.OpenDistance(this);
                _calibrationSummary.Text = CalibrationSummary();
            }, false);
            b.ButtonRow("空闲阈值 / 活跃时长", "超过阈值没有输入就视为空闲；影响有效使用时长与连续段。", "调整阈值…",
                delegate
                {
                    using (ActivitySettings dialog = new ActivitySettings()) dialog.ShowDialog(this);
                    _calibrationSummary.Text = CalibrationSummary();
                }, false);
            b.ButtonRow("今日连续使用段", "查看今天每一段连续使用、开始原因与时长。", "查看明细…",
                delegate
                {
                    using (SessionDetails dialog = new SessionDetails()) dialog.ShowDialog(this);
                }, false);
            b.Gap(4);
            b.Heading("启动与输入");
            b.Check("开机自动启动（任务计划程序）", AutoStart.IsEnabled(), delegate(bool value)
            {
                bool enable = value;
                if (enable == AutoStart.IsEnabled()) return;
                string error;
                bool ok = enable ? AutoStart.Enable(Application.ExecutablePath, out error) : AutoStart.Disable(out error);
                if (!ok)
                    ThemeMessage.Show(this, "没能" + (enable ? "打开" : "关闭") + "开机自启：\n" + error,
                        "开机自动启动", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            });
            b.Check("全局快捷键 Ctrl+Alt+K 打开详细统计面板", Store.GlobalHotkey, delegate(bool value)
            {
                Store.GlobalHotkey = value;
                if (_hooks.ApplyHotkey != null) _hooks.ApplyHotkey();
                Store.Save();
            });
            return page;
        }

        private static string CalibrationSummary()
        {
            string dpi = MouseDistance.ValidDpi(Store.MouseDpi)
                ? Store.MouseDpi.ToString("0", CultureInfo.InvariantCulture) + " DPI"
                : "DPI 未设置（鼠标路程仅显示原始像素）";
            return "当前：" + dpi + " · 空闲阈值 " + Store.IdleThresholdSeconds + " 秒";
        }

        // ---------------------------------------------------------------- 目标与提醒

        private Panel BuildWellbeingPage()
        {
            Panel page = NewPage();
            PageBuilder b = new PageBuilder(this, page);
            b.Title("目标与提醒", "久坐提醒、心流护航、每日目标与自动化通知。");
            _focusSummary = b.Muted("", 22);
            UpdateFocusSummary();
            b.Gap(8);
            b.ButtonRow("目标 / 提醒设置", "每日击键与活跃时长目标、休息提醒、自动化触发。", "打开设置…",
                delegate
                {
                    using (WellbeingSettingsDialog dialog = new WellbeingSettingsDialog()) dialog.ShowDialog(this);
                    UpdateFocusSummary();
                }, false);
            b.Gap(6);
            b.Heading("心流护航");
            b.Muted("休息提醒只在你持续专注后出现；延后与静音入口保留在右键菜单的「心流护航」里。", 40);
            b.Check("启用心流护航休息提醒", WellbeingSettings.FocusBreakEnabled, delegate(bool value)
            {
                WellbeingSettings.FocusBreakEnabled = value;
                Store.Save();
                UpdateFocusSummary();
            });
            return page;
        }

        private void UpdateFocusSummary()
        {
            if (_focusSummary == null) return;
            _focusSummary.Text = (WellbeingSettings.FocusBreakEnabled ? "心流护航已开启" : "心流护航已关闭")
                + " · 连续专注 " + WellbeingSettings.FocusBreakAfterMinutes + " 分钟后提醒 · 空闲 "
                + WellbeingSettings.FocusBreakIdleSeconds + " 秒视为中断";
        }

        // ---------------------------------------------------------------- 外观与动效

        private Panel BuildAppearancePage()
        {
            Panel page = NewPage();
            PageBuilder b = new PageBuilder(this, page);
            b.Title("外观与动效", "主题、动画强度与自定义皮肤。所有页面与小组件共用同一套主题色。");

            string[] themes = ThemeNames();
            int selected = Math.Max(0, Math.Min(Store.ThemeId, themes.Length - 1));
            b.Combo("主题", themes, selected, delegate(int index)
            {
                Store.ThemeId = index;
                CustomThemeStore.ClearActive();
                Store.Save();
                if (_hooks.ThemeChanged != null) _hooks.ThemeChanged();
                Style(this);
                ApplyShellColors();
                Invalidate(true);
            });

            string[] motion = { "关闭动效", "精简动效", "完整动效" };
            b.Combo("动效强度", motion, Math.Max(0, Math.Min(Store.MotionLevel, 2)), delegate(int index)
            {
                Store.MotionLevel = index;
                Motion.StopAll();
                Store.Save();
                if (_hooks.ThemeChanged != null) _hooks.ThemeChanged();
            });
            b.Check("跟随系统「减少动态效果」", Store.MotionFollowSystem, delegate(bool value)
            {
                Store.MotionFollowSystem = value;
                Motion.StopAll();
                Store.Save();
                if (_hooks.ThemeChanged != null) _hooks.ThemeChanged();
            });
            b.Gap(8);
            b.ButtonRow("自定义皮肤", "从图片生成一套属于你的主题色；可随时恢复内置主题。", "打开皮肤工坊…",
                delegate
                {
                    using (CustomThemeDialog dialog = new CustomThemeDialog())
                        if (dialog.ShowDialog(this) == DialogResult.OK)
                        {
                            Store.Save();
                            if (_hooks.ThemeChanged != null) _hooks.ThemeChanged();
                            Style(this);
                            ApplyShellColors();
                            Invalidate(true);
                        }
                }, false);
            return page;
        }

        private static string[] ThemeNames()
        {
#if CLEAN_EDITION
            return new[] { ArtTheme.All[0].Name };
#else
            string[] names = new string[ArtTheme.All.Length];
            for (int i = 0; i < names.Length; i++) names[i] = ArtTheme.All[i].Name;
            return names;
#endif
        }

        // ---------------------------------------------------------------- 数据与空间

        private Panel BuildDataPage()
        {
            Panel page = NewPage();
            PageBuilder b = new PageBuilder(this, page);
            b.Title("数据与空间", "统计数据目录按时间段拆分占用；保留策略只删除超期逐日明细。");

            _storageTotal = b.Muted("正在统计…", 22);
            _storageTotal.AutoEllipsis = true;
            b.Gap(6);
            _storageBar = new StorageSegmentBar
            {
                Height = S(30),
                UiScale = _uiScale,
                BackColor = ArtTheme.Current.Background
            };
            b.Raw(_storageBar, 0, b.Y, 610, 30);
            b.Gap(32);

            for (int i = 0; i < 5; i++)
            {
                Panel dot = new Panel { Size = new Size(8, 8), BackColor = ArtTheme.Current.Accent };
                Label label = new Label
                {
                    AutoSize = false,
                    Location = new Point(0, 0),
                    Size = new Size(600, 20),
                    Font = _fSmall,
                    ForeColor = ArtTheme.Current.Text,
                    BackColor = Color.Transparent
                };
                b.Raw(dot, 2, b.Y + 6, 8, 8);
                b.Raw(label, 18, b.Y, 590, 20);
                _segmentDots.Add(dot);
                _segmentLabels.Add(label);
                b.Gap(22);
            }
            _backupNote = b.Muted("", 20);
            _backupNote.AutoEllipsis = true;
            b.Gap(6);

            b.Heading("保留策略");
            List<int> policyValues = new List<int>(RetentionService.PolicyDays);
            List<string> policyNames = new List<string>(RetentionService.PolicyNames);
            int policyIndex = 0;
            for (int i = 0; i < policyValues.Count; i++)
                if (policyValues[i] == Store.KeepDays) { policyIndex = i; break; }
            if (Store.KeepDays > 0 && !policyValues.Contains(Store.KeepDays))
            {
                policyValues.Add(Store.KeepDays);
                policyNames.Add("保留 " + Store.KeepDays + " 天（当前）");
                policyIndex = policyValues.Count - 1;
            }
            _retentionValues = policyValues.ToArray();
            _pendingKeepDays = Store.KeepDays;
            _retention = b.Combo("逐日明细保留", policyNames.ToArray(), policyIndex, delegate(int index)
            {
                _pendingKeepDays = _retentionValues[Math.Max(0, Math.Min(index, _retentionValues.Length - 1))];
                UpdateRetentionPreview();
            });

            _policyState = b.Muted("", 20);
            _previewLabel = b.Muted("", 32);
            b.Gap(4);
            Panel actions = new Panel { Height = 38, BackColor = ArtTheme.Current.Background };
            _actionsPanel = actions;
            b.Raw(actions, 0, b.Y, 610, 38);
            _cleanup = b.Action("立即应用并清理（自动备份）", 0, 0, 216, RunCleanup, true);
            _cleanup.TabIndex = 0;
            actions.Controls.Add(_cleanup);
            PrefButton manager = b.Action("打开数据管理…", 226, 0, 150, delegate
            {
                using (DataSettingsDialog dialog = new DataSettingsDialog()) dialog.ShowDialog(this);
                RefreshStorage();
            }, false);
            manager.TabIndex = 1;
            actions.Controls.Add(manager);
            PrefButton refresh = b.Action("重新扫描", 386, 0, 100, RefreshStorage, false);
            refresh.TabIndex = 2;
            actions.Controls.Add(refresh);
            b.Gap(36);

            _autoPrune = b.Check("启动时自动维护（先折叠归档，再清理超期月文件）", Store.AutoPrune, delegate(bool value)
            {
                Store.AutoPrune = value;
                Store.Save();
            });

            Label guarantee = new Label
            {
                Text = "数据安全铁律：清理只删除超期逐日明细。删除前会自动创建备份，并把明细折叠进月归档；"
                    + "历史总累计、汉字成就墙图鉴、荣誉勋章馆 24 枚勋章进度与四阶获得日期永久保留。"
                    + "放宽保留策略不会自动恢复已清理的明细，需要时请从 backup/cleanup-* 安全备份恢复；"
                    + "若某档位在更早的月归档中就已缺少逐日证据，会保留进度并标注「日期缺失」，绝不编造日期。",
                Font = _fSmall,
                ForeColor = ArtTheme.Current.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(610, 84),
                Tag = "muted"
            };
            b.Raw(guarantee, 0, b.Y, 610, 84);
            b.Gap(88);

            UpdateRetentionPreview();
            return page;
        }

        private void RefreshStorage()
        {
            if (_storageBar == null) return;
            Cursor previous = Cursor;
            Cursor = Cursors.WaitCursor;
            try { _storage = StorageBreakdown.Measure(); }
            finally { Cursor = previous; }
            _storageBar.Breakdown = _storage;
            _storageBar.Invalidate();
            _storageTotal.Text = "统计明细与底座合计 " + StorageUsage.FormatSizePrecise(_storage.TotalBytes)
                + " · 数据目录 " + Store.DataDirectory;
            Color[] colors = StorageColors();
            for (int i = 0; i < 5; i++)
            {
                StorageSegment segment = _storage.Segments[i];
                _segmentDots[i].BackColor = colors[i];
                string days = i < StorageBreakdown.DetailSegments && segment.Days > 0 ? " · " + segment.Days + " 天" : "";
                _segmentLabels[i].Text = segment.Name + "  "
                    + StorageUsage.FormatSizePrecise(segment.Bytes) + "  · "
                    + StorageBreakdown.PercentText(segment.Bytes, Math.Max(1, _storage.TotalBytes)) + days;
            }
            string backup = "另有安全备份 " + StorageUsage.FormatSizePrecise(_storage.BackupBytes)
                + "、日报归档 " + StorageUsage.FormatSizePrecise(_storage.ReportBytes) + "，不计入上方合计与占比图。";
            if (_storage.CharacterExists)
                backup += " Rime 日志 " + StorageUsage.FormatSizePrecise(_storage.CharacterBytes) + "（外部只读）。";
            _backupNote.Text = backup;
            UpdateRetentionPreview();
        }

        private void UpdateRetentionPreview()
        {
            if (_previewLabel == null) return;
            RetentionPreview preview = RetentionService.Preview(_pendingKeepDays);
            bool permanent = _pendingKeepDays <= 0;
            _cleanup.Enabled = true;
            _cleanup.Text = permanent ? "应用永久保留（不删除明细）" : "立即应用并清理（自动备份）";
            _cleanup.Primary = !permanent;
            _cleanup.Invalidate();
            if (_autoPrune != null)
            {
                _autoPrune.Enabled = !permanent && Store.KeepDays == _pendingKeepDays;
                if (permanent && _autoPrune.Checked)
                {
                    _autoPrune.Checked = false;
                    Store.AutoPrune = false;
                    Store.Save();
                }
            }
            if (permanent)
            {
                _policyState.Text = (Store.KeepDays == 0 ? "当前策略：" : "待应用：")
                    + "永久保留（默认）· 不自动删除任何逐日明细";
                _previewLabel.Text = Store.KeepDays == 0
                    ? "当前不会自动清理明细；需要时可切换到 1 年 / 180 / 90 / 30 天策略。"
                    : "点击「应用永久保留」后，将停止自动清理并按当前策略保留已有明细。";
            }
            else
            {
                bool applied = _pendingKeepDays == Store.KeepDays;
                _policyState.Text = (applied ? "当前策略：" : "待应用：") + RetentionService.PolicyName(_pendingKeepDays)
                    + " · 保留 " + _pendingKeepDays + " 天逐日明细（" + preview.OldestRetained.ToString("yyyy-MM-dd") + " 起）";
                if (preview.DaysToRemove <= 0)
                {
                    bool staleMonthly = RetentionService.HasExpiredMonthlyDetail(preview.OldestRetained);
                    _previewLabel.Text = staleMonthly
                        ? "日记录没有超期；将同步清理历史版本遗留的过期月文件（清理前自动备份）。"
                        : (applied ? "当前没有超期明细；之后到期的明细会在清理时折叠并备份。"
                                   : "当前没有超期明细；应用后不会删除任何数据。");
                }
                else
                    _previewLabel.Text = "预计释放 " + StorageUsage.FormatSizePrecise(preview.ReleasableBytes)
                        + " · 清理 " + preview.DaysToRemove + " 天明细 · 涉及 " + preview.MonthsAffected + " 个月归档\n"
                        + "清理前自动备份；总累计、汉字图鉴与勋章四阶日期不受影响。";
            }
        }

        private void RunCleanup()
        {
            int days = _pendingKeepDays;
            if (days <= 0)
            {
                RetentionResult permanent = RetentionService.Run(0, true, false);
                _policyState.Text = "当前策略：永久保留（默认）· 不自动删除任何逐日明细";
                RefreshStorage();
                ThemeMessage.Show(this, permanent.Status + "。\n历史总累计、汉字图鉴与勋章进度保持原样。",
                    "保留策略", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            RetentionPreview preview = RetentionService.Preview(days);
            if (preview.DaysToRemove <= 0)
            {
                Cursor previous = Cursor;
                Cursor = Cursors.WaitCursor;
                RetentionResult synced;
                try { synced = RetentionService.Run(days, true); }
                finally { Cursor = previous; }
                RefreshStorage();
                string backup = string.IsNullOrEmpty(synced.BackupPath) ? "" : "\n备份：" + synced.BackupPath;
                ThemeMessage.Show(this, synced.Status + "。\n保留策略已更新为：" + RetentionService.PolicyName(days) + backup,
                    "清理过期明细", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            DialogResult confirm = ThemeMessage.Show(this,
                "将清理 " + preview.DaysToRemove + " 天超期明细，涉及 " + preview.MonthsAffected + " 个月，预计释放 "
                    + StorageUsage.FormatSizePrecise(preview.ReleasableBytes) + "。\n\n"
                    + "清理前会自动备份 stats.txt、全部月文件与勋章台账；\n"
                    + "超期明细会先折叠进月归档。历史总累计、汉字成就墙、24 枚勋章进度与四阶日期永久保留。",
                "清理过期明细", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            Cursor previousCursor = Cursor;
            Cursor = Cursors.WaitCursor;
            RetentionResult result;
            try { result = RetentionService.Run(days, true); }
            finally { Cursor = previousCursor; }
            RefreshStorage();
            string extra = string.IsNullOrEmpty(result.BackupPath) ? "" : "\n备份：" + result.BackupPath;
            ThemeMessage.Show(this, result.Status + "，约 " + StorageUsage.FormatSizePrecise(result.ReleasedBytes) + "。" + extra,
                "清理完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private static Color[] StorageColors()
        {
            ArtTheme theme = ArtTheme.Current;
            return new[]
            {
                theme.Accent,
                theme.Cyan,
                theme.Green,
                theme.Orange,
                ArtTheme.Mix(theme.Purple, theme.Muted, .35)
            };
        }

        // ---------------------------------------------------------------- 重置与危险操作

        private Panel BuildDangerPage()
        {
            Panel page = NewPage();
            PageBuilder b = new PageBuilder(this, page);
            b.Title("重置与危险操作", "这些操作不可撤销；数据管理里仍可先用备份或导出做保护。");
            b.Heading("统计重置");
            b.Muted("外设电量历史独立保存，不在统计重置范围内，可在「按键排行 → 外设电量」查看。", 34);
            b.ButtonRow("重置今日统计", "只清空今天正在累计的键鼠计数，历史记录不变。", "重置今日…",
                delegate { if (_hooks.ResetToday != null) _hooks.ResetToday(this); }, true);
            b.ButtonRow("重置全部统计", "清空今日、全部历史日记录与历史月明细文件；建议先导出备份。", "重置全部…",
                delegate { if (_hooks.ResetAll != null) _hooks.ResetAll(this); }, true);
            b.Gap(10);
            b.Heading("数据管理");
            b.Muted("备份、导出、导入合并与逐日校验都在独立的数据管理面板里。", 34);
            b.ButtonRow("数据管理（备份 / 导入 / 校验）", "所有操作只在本机数据目录内进行，不联网。", "打开数据管理…",
                delegate
                {
                    using (DataSettingsDialog dialog = new DataSettingsDialog()) dialog.ShowDialog(this);
                }, false);
            return page;
        }

        // ---------------------------------------------------------------- 自绘控件

        /// <summary>沿用主界面 PaintChip 的底板、语义色和美术主题按钮图元。</summary>
        private static class PrefPaint
        {
            internal static void Chip(Graphics g, RectangleF rect, float radius, bool selected, bool hover, bool pressed, bool enabled, bool danger)
            {
                ArtTheme theme = ArtTheme.Current;
                if (enabled && !danger && GujianArt.Active) GujianArt.Button(g, rect, selected, hover || pressed);
                else if (enabled && !danger && OriArt.Active) OriArt.Button(g, rect, selected, hover || pressed);
                else if (enabled && !danger && EuroTruckArt.Active) EuroTruckArt.Button(g, rect, selected, hover || pressed);
                else if (enabled && !danger && WuxiaArt.Active) WuxiaArt.Button(g, rect, selected, hover || pressed);
                else
                {
                    Color accent = danger ? InsightSemanticColors.Current.StatusDanger : theme.Accent;
                    Color fill = !enabled ? theme.Card : selected ? accent : hover ? theme.Raised : theme.Card;
                    if (enabled && pressed) fill = ArtTheme.Mix(fill, selected ? theme.Text : accent, .24);
                    using (GraphicsPath path = UiPrimitives.RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, radius))
                    {
                        using (SolidBrush brush = new SolidBrush(fill)) g.FillPath(brush, path);
                        using (Pen edge = new Pen(enabled && (selected || danger || pressed) ? accent : theme.Line))
                            g.DrawPath(edge, path);
                    }
                }
                if (enabled && pressed && !danger && ThemeArt.Active)
                    using (GraphicsPath path = UiPrimitives.RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, radius))
                    using (SolidBrush shade = new SolidBrush(Color.FromArgb(25, theme.Text))) g.FillPath(shade, path);
            }

            internal static void FocusRing(Graphics g, RectangleF rect, float radius)
            {
                // 控件会裁掉自身边界外的像素,所以偏好侧画在内缩矩形上;线宽与颜色走全站唯一实现。
                UiPrimitives.FocusRing(g, rect, radius, InsightSemanticColors.Current.InteractionFocus);
            }
        }

        /// <summary>只替换 Button 的绘制;Click、Tab、Space、辅助功能仍使用 WinForms 的实现。</summary>
        private class PrefButton : Button
        {
            internal bool Primary;
            internal bool Danger;
            internal float UiScale = 1f;
            protected bool Hovered;
            protected bool Pressed;

            internal PrefButton()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                FlatStyle = FlatStyle.Flat;
                UseVisualStyleBackColor = false;
                Cursor = Cursors.Hand;
                TabStop = true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                ArtTheme theme = ArtTheme.Current;
                Graphics g = e.Graphics;
                g.Clear(theme.Background);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                PrefPaint.Chip(g, new RectangleF(.5f, .5f, Width - 1f, Height - 1f), 8f * UiScale,
                    Primary, Hovered, Pressed, Enabled, Danger);
                Color ink = !Enabled ? theme.Muted : Danger ? InsightSemanticColors.Current.StatusDanger
                    : Primary ? Dashboard.ChipSelectedInk() : theme.Text;
                using (SolidBrush brush = new SolidBrush(ink))
                using (StringFormat format = new StringFormat { Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter,
                    FormatFlags = StringFormatFlags.NoWrap })
                    g.DrawString(Text, Font, brush,
                        new RectangleF(6 * UiScale, 0, Width - 12 * UiScale, Height), format);
                if (Focused && Enabled)
                    PrefPaint.FocusRing(g, new RectangleF(3 * UiScale, 3 * UiScale, Width - 7 * UiScale, Height - 7 * UiScale),
                        UiPrimitives.Metrics.ChipRadius * UiScale);
            }

            protected override bool ProcessDialogKey(Keys keyData)
            {
                if (Enabled && keyData == Keys.Enter) { PerformClick(); return true; }
                return base.ProcessDialogKey(keyData);
            }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Hovered = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hovered = false; Pressed = false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button == MouseButtons.Left) Pressed = true;
                Invalidate();
            }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Pressed = false; Invalidate(); }
            protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); Pressed = false; Invalidate(); }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Space) { Pressed = true; Invalidate(); }
            }
            protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); Pressed = false; Invalidate(); }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Pressed = false; Invalidate(); }
            protected override void OnEnabledChanged(EventArgs e)
            {
                base.OnEnabledChanged(e);
                Pressed = false;
                Cursor = Enabled ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        /// <summary>保留 CheckBox 的 CheckedChanged 时序与键盘/辅助功能语义,绘制为圆角开关。</summary>
        private sealed class PrefSwitch : CheckBox
        {
            private bool _hover, _pressed;

            internal PrefSwitch()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                AutoSize = false;
                FlatStyle = FlatStyle.Flat;
                UseVisualStyleBackColor = false;
                Cursor = Cursors.Hand;
                TabStop = true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                ArtTheme theme = ArtTheme.Current;
                g.Clear(theme.Background);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float scale = Height / 30f;
                if (_hover && Enabled)
                    using (GraphicsPath row = UiPrimitives.RoundedRect(0, 0, Width - 1, Height - 1, 8 * scale))
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(_pressed ? 34 : 18, theme.Accent))) g.FillPath(fill, row);
                float x = 2 * scale, y = 4 * scale, width = 40 * scale, height = 22 * scale;
                Color track = Enabled && Checked ? theme.Accent : theme.Raised;
                if (_pressed && Enabled) track = ArtTheme.Mix(track, theme.Text, .16);
                using (GraphicsPath path = UiPrimitives.RoundedRect(x, y, width, height, height / 2))
                {
                    using (SolidBrush fill = new SolidBrush(track)) g.FillPath(fill, path);
                    using (Pen edge = new Pen(Checked && Enabled ? theme.Accent : theme.Line)) g.DrawPath(edge, path);
                }
                float thumb = 16 * scale;
                float thumbX = x + (Checked ? width - thumb - 3 * scale : 3 * scale);
                Color thumbColor = !Enabled ? theme.Muted : Checked ? Dashboard.BestInkOn(track) : theme.Text;
                using (SolidBrush fill = new SolidBrush(thumbColor)) g.FillEllipse(fill, thumbX, y + 3 * scale, thumb, thumb);
                using (SolidBrush ink = new SolidBrush(Enabled ? theme.Text : theme.Muted))
                using (StringFormat format = new StringFormat { LineAlignment = StringAlignment.Center,
                    Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    g.DrawString(Text, Font, ink, new RectangleF(52 * scale, 0, Math.Max(1, Width - 56 * scale), Height), format);
                if (Focused && Enabled)
                    PrefPaint.FocusRing(g, new RectangleF(.5f, .5f, Width - 1f, Height - 1f),
                        UiPrimitives.Metrics.ChipRadius * scale);
            }

            protected override bool ProcessDialogKey(Keys keyData)
            {
                if (Enabled && keyData == Keys.Enter) { OnClick(EventArgs.Empty); return true; }
                return base.ProcessDialogKey(keyData);
            }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _pressed = false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button == MouseButtons.Left) _pressed = true;
                Invalidate();
            }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
            protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); _pressed = false; Invalidate(); }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Space) { _pressed = true; Invalidate(); }
            }
            protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); _pressed = false; Invalidate(); }
            protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); _pressed = false; Invalidate(); }
            protected override void OnEnabledChanged(EventArgs e)
            {
                base.OnEnabledChanged(e);
                _pressed = false;
                Cursor = Enabled ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        /// <summary>左侧分组导航：选中项有主题色左条与浅色底板。</summary>
        private sealed class PrefNavButton : PrefButton
        {
            internal bool Selected;
            internal string Glyph = "";

            internal PrefNavButton()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                Cursor = Cursors.Hand;
                TabStop = true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                ArtTheme theme = ArtTheme.Current;
                Graphics g = e.Graphics;
                g.Clear(theme.Sidebar);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle bounds = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath path = UiPrimitives.RoundedRect(bounds.X, bounds.Y, bounds.Width, bounds.Height, 9f * UiScale))
                {
                    Color fill = Selected ? ArtTheme.Mix(theme.Sidebar, theme.Accent, .20)
                        : Hovered || Pressed ? ArtTheme.Mix(theme.Sidebar, theme.Text, Pressed ? .12 : .06)
                        : theme.Sidebar;
                    using (SolidBrush brush = new SolidBrush(fill)) g.FillPath(brush, path);
                }
                if (Selected)
                {
                    using (SolidBrush accent = new SolidBrush(theme.Accent))
                        g.FillRectangle(accent, 0, 10 * UiScale, 3 * UiScale, Height - 20 * UiScale);
                }
                using (SolidBrush brush = new SolidBrush(Selected ? theme.Text : theme.Muted))
                    g.DrawString(Glyph, Font, brush, new PointF(14 * UiScale, 12 * UiScale));
                using (SolidBrush brush = new SolidBrush(Selected ? theme.Text : theme.Muted))
                    g.DrawString(Text, Font, brush, new PointF(38 * UiScale, 12 * UiScale));
                if (Focused)
                    PrefPaint.FocusRing(g, new RectangleF(4 * UiScale, 4 * UiScale, Width - 9 * UiScale, Height - 9 * UiScale),
                        UiPrimitives.Metrics.ChipRadius * UiScale);
            }
        }

        /// <summary>五段横向占比条：按真实字节数分配宽度，0 值段不占位。</summary>
        private sealed class StorageSegmentBar : Control
        {
            internal StorageBreakdown Breakdown;
            internal float UiScale = 1f;

            internal StorageSegmentBar()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                ArtTheme theme = ArtTheme.Current;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle bounds = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath path = UiPrimitives.RoundedRect(bounds.X, bounds.Y, bounds.Width, bounds.Height, 8f * UiScale))
                using (SolidBrush track = new SolidBrush(theme.Raised)) g.FillPath(track, path);

                if (Breakdown == null || Breakdown.TotalBytes <= 0) return;
                Color[] colors = StorageColors();
                float inset = 2f * UiScale;
                float usable = Math.Max(1, Width - inset * 2);
                float x = inset;
                g.SetClip(new RectangleF(inset, inset, usable, Height - inset * 2));
                for (int i = 0; i < Breakdown.Segments.Length; i++)
                {
                    long bytes = Breakdown.Segments[i].Bytes;
                    if (bytes <= 0) continue;
                    float width = (float)(bytes / (double)Breakdown.TotalBytes * usable);
                    if (width < 0.5f) width = 0.5f;
                    using (SolidBrush fill = new SolidBrush(colors[i]))
                        g.FillRectangle(fill, x, inset, width, Height - inset * 2);
                    x += width;
                }
                g.ResetClip();
            }

        }
    }
}
