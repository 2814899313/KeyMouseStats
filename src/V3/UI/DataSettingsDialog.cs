// ============================================================================
//  键鼠统计 - 数据管理对话框  DataSettingsDialog.cs
//  备份轮转、导出、导入 / 多机合并、逐日数据校验的统一入口。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace KeyMouseStats
{
    /// <summary>
    /// 客户区布局计算与窗体解耦，便于覆盖不同 DPI / 工作区高度而不创建真实窗体。
    /// </summary>
    internal static class DataSettingsDialogLayout
    {
        internal static readonly Size DesignClientSize = new Size(620, 1116);
        internal const int WorkingAreaMargin = 8;

        internal static Size ContentSize(float dpiScale)
        {
            // 最右侧列表到 x=600，余下空间留给垂直滚动条，避免无谓的横向滚动。
            return new Size(Scale(600, dpiScale), Scale(DesignClientSize.Height, dpiScale));
        }

        internal static Size PreferredClientSize(float dpiScale, int verticalScrollBarWidth)
        {
            Size content = ContentSize(dpiScale);
            int bar = Math.Max(0, verticalScrollBarWidth);
            return new Size(Math.Max(Scale(DesignClientSize.Width, dpiScale),
                content.Width + bar + Scale(4, dpiScale)), content.Height);
        }

        internal static Rectangle ScaleBounds(Rectangle bounds, float dpiScale)
        {
            return UiPrimitives.Metrics.ScaleBounds(bounds, dpiScale);
        }

        private static int Scale(int value, float dpiScale)
        {
            return UiPrimitives.Metrics.Scale(value, dpiScale);
        }

        internal static Size FitClientSize(Size desired, Size workArea, Size nonClient, int margin)
        {
            int width = Math.Max(1, desired.Width);
            int height = Math.Max(1, desired.Height);
            int safeMargin = Math.Max(0, margin);
            if (workArea.Width > 0)
            {
                int availableWidth = Math.Max(1, workArea.Width - Math.Max(0, nonClient.Width) - safeMargin);
                width = Math.Min(width, availableWidth);
            }
            if (workArea.Height > 0)
            {
                int availableHeight = Math.Max(1, workArea.Height - Math.Max(0, nonClient.Height) - safeMargin);
                height = Math.Min(height, availableHeight);
            }
            return new Size(width, height);
        }

        internal static Point CenterInWorkingArea(Size windowSize, Rectangle workArea, Rectangle ownerBounds)
        {
            Rectangle center = ownerBounds.IsEmpty ? workArea : ownerBounds;
            int x = center.Left + (center.Width - windowSize.Width) / 2;
            int y = center.Top + (center.Height - windowSize.Height) / 2;
            return new Point(Math.Max(workArea.Left, Math.Min(x, workArea.Right - windowSize.Width)),
                Math.Max(workArea.Top, Math.Min(y, workArea.Bottom - windowSize.Height)));
        }
    }

    internal sealed class DataSettingsDialog : ThemedDialog
    {
        private readonly NumericUpDown _keep = new NumericUpDown { Minimum = 1, Maximum = 60, Value = 7 };
        private readonly Label _backupStatus = new Label();
        private readonly Label _importFile = new Label();
        private readonly Label _importPreview = new Label();
        private readonly RadioButton _keepLarger = new RadioButton { Text = "保留击键更多的一份（不会重复计数，同时使用时可能低估）" };
        private readonly RadioButton _add = new RadioButton { Text = "两份相加（分开使用时正确，同时使用时可能重复计数）" };
        private readonly Button _apply = new Button { Text = "应用到本机", Enabled = false };
        private readonly ListView _issues = new ListView { View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.FixedSingle };
        private readonly Label _validationStatus = new Label();
        private readonly NumericUpDown _retentionDays = new NumericUpDown { Minimum = 30, Maximum = 3650, Increment = 30 };
        private readonly CheckBox _retentionForever = new CheckBox { Text = "永久保留" };
        /// <summary>1.8.0:已归档月份一览。超期日折进月度归档后,按住时长就在这里看。</summary>
        private readonly ListView _archives = new ListView { View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.FixedSingle };
        private readonly float _uiScale;
        private ImportPreview _preview;

        public DataSettingsDialog()
        {
            SuspendLayout();
            _uiScale = DetectScale();
            Text = "数据管理"; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            Font = UiPrimitives.Metrics.TextFont(9f, _uiScale, FontStyle.Regular); ClientSize = DataSettingsDialogLayout.DesignClientSize;
            // 在控件建成后统一缩放坐标，避免旧版 WinForms 对 Label 重复自动缩放。
            AutoScaleMode = AutoScaleMode.None;
            _keep.Value = Math.Max(1, Math.Min(60, Store.BackupKeep));

            Label backupTitle = Header("备份");
            Label keepLabel = new Label { Text = "保留份数", TextAlign = ContentAlignment.MiddleLeft };
            Button backupNow = new Button { Text = "立即备份" };
            Button openFolder = new Button { Text = "打开数据目录" };
            backupTitle.SetBounds(20, 16, 200, 22);
            keepLabel.SetBounds(20, 46, 70, 26); _keep.SetBounds(94, 46, 64, 26);
            backupNow.SetBounds(174, 45, 96, 28); openFolder.SetBounds(280, 45, 116, 28);
            _backupStatus.SetBounds(20, 80, 576, 20);

            Label exportTitle = Header("导出");
            Button export = new Button { Text = "导出数据…" };
            exportTitle.SetBounds(20, 112, 200, 22);
            export.SetBounds(20, 140, 116, 30);

            Label importTitle = Header("导入 / 多机合并");
            Button choose = new Button { Text = "选择文件…" };
            importTitle.SetBounds(20, 184, 300, 22);
            choose.SetBounds(20, 212, 116, 30);
            _importFile.SetBounds(148, 218, 448, 20);
            _importPreview.SetBounds(20, 248, 576, 40);
            _keepLarger.SetBounds(20, 292, 576, 22); _add.SetBounds(20, 316, 576, 22);
            _apply.SetBounds(20, 346, 116, 30);
            _keepLarger.Checked = true;

            Label validateTitle = Header("数据校验");
            Button validate = new Button { Text = "检查数据" };
            validateTitle.SetBounds(20, 390, 200, 22);
            validate.SetBounds(20, 418, 116, 30);
            _validationStatus.SetBounds(148, 424, 448, 20);
            _issues.Columns.Add("级别", 60); _issues.Columns.Add("日期", 90); _issues.Columns.Add("说明", 420);
            _issues.SetBounds(20, 456, 580, 128);

            Label retentionTitle = Header("数据保留");
            Label retentionLabel = new Label { Text = "保留", TextAlign = ContentAlignment.MiddleLeft };
            Label retentionTail = new Label { Text = "天（仅按天裁剪；默认永久保留）", TextAlign = ContentAlignment.MiddleLeft };
            retentionTitle.SetBounds(20, 594, 200, 22);
            retentionLabel.SetBounds(20, 622, 34, 26);
            _retentionDays.SetBounds(56, 622, 74, 26);
            retentionTail.SetBounds(136, 622, 290, 26);
            _retentionForever.SetBounds(432, 622, 130, 26);
            _retentionDays.Value = Store.KeepDays <= 0 ? 365 : Math.Max(_retentionDays.Minimum, Math.Min(_retentionDays.Maximum, Store.KeepDays));
            _retentionForever.Checked = Store.KeepDays <= 0;
            _retentionDays.Enabled = !_retentionForever.Checked;
            _retentionForever.CheckedChanged += delegate
            {
                _retentionDays.Enabled = !_retentionForever.Checked;
                Store.KeepDays = _retentionForever.Checked ? 0 : (int)_retentionDays.Value;
                Store.Save();
            };
            _retentionDays.ValueChanged += delegate
            {
                if (_retentionForever.Checked) return;
                Store.KeepDays = (int)_retentionDays.Value;
                Store.Save();
            };

            Controls.AddRange(new Control[]{ backupTitle, keepLabel, _keep, backupNow, openFolder, _backupStatus,
                exportTitle, export, importTitle, choose, _importFile, _importPreview, _keepLarger, _add, _apply,
                validateTitle, validate, _validationStatus, _issues,
                retentionTitle, retentionLabel, _retentionDays, retentionTail, _retentionForever });

            // 1.8.0:已归档月份。保留期之外的日会折进这里,按住时长不再凭空消失。
            Label archiveTitle = Header("已归档月份");
            _archives.Columns.Add("月份", 96);
            _archives.Columns.Add("天数", 56);
            _archives.Columns.Add("击键", 96);
            _archives.Columns.Add("累计按住", 108);
            _archives.Columns.Add("有键按下", 108);
            _archives.Columns.Add("丢弃", 70);
            archiveTitle.SetBounds(20, 664, 300, 22);
            _archives.SetBounds(20, 692, 580, 122);
            Controls.Add(archiveTitle);
            Controls.Add(_archives);

            // Milestone 3 / 4.2:健康守护(全屏免打扰 + 本地触发器)
            Label guardTitle = Header("健康守护");
            guardTitle.SetBounds(20, 828, 300, 22);
            CheckBox dnd = new CheckBox();
            dnd.Text = "全屏 / 游戏 / 演示时自动免打扰";
            dnd.Checked = WellbeingSettings.FullscreenDnd;
            dnd.SetBounds(24, 858, 420, 24);
            dnd.CheckedChanged += delegate { WellbeingSettings.FullscreenDnd = dnd.Checked; Store.Save(); };
            Label scriptLabel = new Label();
            scriptLabel.Text = "久坐提醒时执行的本地脚本(.bat / .ps1 / .exe,可留空)";
            scriptLabel.SetBounds(24, 892, 560, 20);
            TextBox scriptBox = new TextBox();
            scriptBox.Text = WellbeingSettings.ScriptPath ?? "";
            scriptBox.SetBounds(20, 914, 420, 24);
            Button browse = new Button();
            browse.Text = "浏览…";
            browse.SetBounds(450, 912, 80, 26);
            browse.Click += delegate
            {
                using (OpenFileDialog dialog = new OpenFileDialog())
                {
                    dialog.Filter = "可执行脚本 (*.bat;*.cmd;*.ps1;*.exe)|*.bat;*.cmd;*.ps1;*.exe|所有文件 (*.*)|*.*";
                    if (dialog.ShowDialog(this) == DialogResult.OK) scriptBox.Text = dialog.FileName;
                }
            };
            Label hookLabel = new Label();
            hookLabel.Text = "Webhook URL(HTTP POST,可留空)";
            hookLabel.SetBounds(24, 948, 560, 20);
            TextBox hookBox = new TextBox();
            hookBox.Text = WellbeingSettings.WebhookUrl ?? "";
            hookBox.SetBounds(20, 970, 560, 24);

            EventHandler saveTrigger = delegate
            {
                WellbeingSettings.ScriptPath = scriptBox.Text.Trim();
                WellbeingSettings.WebhookUrl = hookBox.Text.Trim();
                Store.Save();
            };
            scriptBox.Leave += saveTrigger;
            hookBox.Leave += saveTrigger;

            // Milestone 3 / 4.3b:跨设备 .kms 增量包
            Label kmsTitle = Header("跨设备 .kms 增量包");
            kmsTitle.SetBounds(20, 1008, 300, 22);
            Button exportKms = new Button();
            exportKms.Text = "导出 .kms 增量包";
            exportKms.SetBounds(20, 1038, 170, 30);
            exportKms.Click += delegate { KmsUi.Export(this); };
            Button mergeKms = new Button();
            mergeKms.Text = "合并 .kms 数据包";
            mergeKms.SetBounds(200, 1038, 170, 30);
            mergeKms.Click += delegate { KmsUi.Merge(this); };
            Controls.Add(kmsTitle);
            Controls.Add(exportKms);
            Controls.Add(mergeKms);

            Controls.Add(guardTitle);
            Controls.Add(dnd);
            Controls.Add(scriptLabel);
            Controls.Add(scriptBox);
            Controls.Add(browse);
            Controls.Add(hookLabel);
            Controls.Add(hookBox);

            _keep.ValueChanged += delegate { Store.BackupKeep = (int)_keep.Value; Store.Save(); RefreshBackupStatus(); };
            backupNow.Click += delegate { Backup(); };
            openFolder.Click += delegate { try { Process.Start("explorer.exe", Store.DataDirectory); } catch { } };
            export.Click += delegate { Export(); };
            choose.Click += delegate { ChooseImport(); };
            _apply.Click += delegate { ApplyImport(); };
            validate.Click += delegate { RunValidation(); };

            RefreshBackupStatus();
            RefreshArchives();
            UpdateImportSummary();
            ScaleContent();
            ResumeLayout(true);
        }

        private static float DetectScale()
        {
            return UiPrimitives.Metrics.DpiScale();
        }

        private void ScaleContent()
        {
            foreach (Control control in Controls)
            {
                control.Bounds = DataSettingsDialogLayout.ScaleBounds(control.Bounds, _uiScale);
                ListView list = control as ListView;
                if (list != null)
                    foreach (ColumnHeader column in list.Columns)
                        column.Width = (int)Math.Round(column.Width * _uiScale);
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // 句柄创建后才能得到准确的非客户区尺寸；此时再按实际所在屏幕夹紧窗口。
            FitToWorkingArea();
        }

        private void FitToWorkingArea()
        {
            // 先移除滚动条，避免把其宽高误计为窗口边框。
            AutoScroll = false;
            try
            {
                Screen screen = Screen.FromControl(Owner == null ? this : Owner);
                Rectangle work = screen == null ? SystemInformation.WorkingArea : screen.WorkingArea;
                Size nonClient = new Size(Math.Max(0, Width - ClientSize.Width),
                    Math.Max(0, Height - ClientSize.Height));
                ClientSize = DataSettingsDialogLayout.FitClientSize(
                    DataSettingsDialogLayout.PreferredClientSize(_uiScale, SystemInformation.VerticalScrollBarWidth),
                    work.Size, nonClient, DataSettingsDialogLayout.WorkingAreaMargin);
                StartPosition = FormStartPosition.Manual;
                Location = DataSettingsDialogLayout.CenterInWorkingArea(Size, work,
                    Owner == null ? Rectangle.Empty : Owner.Bounds);
            }
            catch
            {
                // 屏幕信息不可用时保留当前尺寸；滚动内容仍然可访问。
            }

            // 短工作区只缩小可视区域，保留完整的缩放内容并用滚动条访问底部功能。
            AutoScrollMinSize = DataSettingsDialogLayout.ContentSize(_uiScale);
            AutoScroll = true;
        }

        /// <summary>1.8.0:列出已归档月份(新的在前),含按住时长与墙钟占用。</summary>
        private void RefreshArchives()
        {
            _archives.Items.Clear();
            List<MonthArchive> list = new List<MonthArchive>(Store.Archives.Values);
            list.Sort(delegate(MonthArchive a, MonthArchive b) { return string.CompareOrdinal(b.Key, a.Key); });
            foreach (MonthArchive archive in list)
            {
                ListViewItem item = new ListViewItem(archive.Label);
                item.SubItems.Add(archive.Days.ToString(CultureInfo.InvariantCulture));
                item.SubItems.Add(archive.Keys.ToString("N0", CultureInfo.InvariantCulture));
                item.SubItems.Add(archive.HoldCount > 0 || archive.HoldTotalMs > 0 ? HoldReportData.Duration(archive.HoldTotalMs) : "--");
                item.SubItems.Add(archive.HoldActiveSeconds > 0 ? HoldReportData.Duration(archive.HoldActiveSeconds * 1000) : "--");
                item.SubItems.Add(archive.HoldDiscarded.ToString("N0", CultureInfo.InvariantCulture));
                _archives.Items.Add(item);
            }
            if (list.Count == 0)
            {
                ListViewItem empty = new ListViewItem("暂无归档");
                empty.SubItems.Add("—");
                empty.SubItems.Add("超出保留期的日会先折进月度归档,");
                empty.SubItems.Add("再从这里查看");
                empty.SubItems.Add("不会直接删除");
                empty.SubItems.Add("—");
                _archives.Items.Add(empty);
            }
        }

        private Label Header(string text)
        {
            Label label = new Label { Text = text, Font = UiPrimitives.Metrics.TextFont(10f, _uiScale, FontStyle.Bold) };
            return label;
        }

        private void RefreshBackupStatus()
        {
            List<string> backups = DataManagement.ListBackups();
            _backupStatus.Text = backups.Count == 0 ? "还没有备份。" :
                "共 " + backups.Count + " 份，最新：" + Path.GetFileName(backups[0]);
        }

        private void Backup()
        {
            try
            {
                string path = DataManagement.BackupNow();
                DataManagement.RotateBackups((int)_keep.Value);
                RefreshBackupStatus();
                ThemeMessage.Show(this, "已备份：\n" + path, "备份完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception error) { ThemeMessage.Show(this, error.Message, "备份失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void Export()
        {
            try
            {
                using (SaveFileDialog dialog = new SaveFileDialog
                {
                    Title = "导出统计数据",
                    Filter = "键鼠统计导出 (*.txt)|*.txt",
                    FileName = "键鼠统计_" + DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".txt",
                    DefaultExt = "txt", AddExtension = true
                })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    DataManagement.Export(dialog.FileName);
                    ThemeMessage.Show(this, "已导出：\n" + dialog.FileName, "导出完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception error) { ThemeMessage.Show(this, error.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void ChooseImport()
        {
            using (OpenFileDialog dialog = new OpenFileDialog { Title = "选择导出的数据文件", Filter = "键鼠统计导出 (*.txt)|*.txt|所有文件 (*.*)|*.*" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                _preview = DataManagement.Inspect(dialog.FileName);
                UpdateImportSummary();
            }
        }

        private void UpdateImportSummary()
        {
            if (_preview == null)
            {
                _importFile.Text = "尚未选择文件";
                _importPreview.Text = "导出文件带校验和；校验不通过时不会写入任何数据。";
                _apply.Enabled = false;
                return;
            }
            _importFile.Text = _preview.FileName;
            if (!_preview.Valid)
            {
                _importPreview.Text = "无法导入：" + _preview.Error;
                _apply.Enabled = false;
                return;
            }
            _importPreview.Text = _preview.Days + " 天 · " + _preview.First.ToString("yyyy.MM.dd") + "—" + _preview.Last.ToString("yyyy.MM.dd")
                + " · 与现有记录冲突 " + _preview.Conflicts + " 天 · 导入击键 " + Analysis.FmtCount(_preview.ImportedKeys)
                + (Store.MouseDpi > 0 ? "" : "");
            _apply.Enabled = true;
        }

        private void ApplyImport()
        {
            if (_preview == null || !_preview.Valid) return;
            MergeStrategy strategy = _add.Checked ? MergeStrategy.Add : MergeStrategy.KeepLarger;
            try
            {
                ImportResult result = DataManagement.Apply(_preview, strategy, false);
                RefreshBackupStatus();
                ThemeMessage.Show(this, result.Summary() + "\n\n累计总数在合并后为近似值。", "导入完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _preview = null;
                UpdateImportSummary();
            }
            catch (Exception error) { ThemeMessage.Show(this, error.Message, "导入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void RunValidation()
        {
            List<ValidationIssue> issues = DataManagement.Validate();
            _issues.BeginUpdate();
            _issues.Items.Clear();
            int errors = 0, warnings = 0;
            foreach (ValidationIssue issue in issues)
            {
                if (issue.Severity == ValidationIssue.Level.Error) errors++;
                else if (issue.Severity == ValidationIssue.Level.Warning) warnings++;
                ListViewItem row = new ListViewItem(new string[] { issue.LevelText, issue.Date.ToString("yyyy-MM-dd"), issue.Message });
                row.ToolTipText = issue.Message;
                _issues.Items.Add(row);
            }
            _issues.EndUpdate();
            _validationStatus.Text = issues.Count == 0 ? "没有发现问题。"
                : errors + " 个错误 · " + warnings + " 个警告 · 共 " + issues.Count + " 条";
        }
    }
}
