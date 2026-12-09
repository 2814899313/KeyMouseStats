using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace KeyMouseStats
{
    internal sealed partial class Dashboard
    {
        private int _appDays = 1, _appPage;
        /// <summary>0 次数列表 / 1 APM 效率 / 2 时长占比 / 3 时段分布 / 4 切换频率。</summary>
        private int _appView;
        private bool _appsByWindow;
        private bool _onlyUnclassified;
        private int _appCategory = -1;
        private static readonly int[] AppCategoryOrder = { 0, 5, 1, 2, 3, 4, 6, 7, 8, 9 };
        private readonly List<RectangleF> _appCategoryRects = new List<RectangleF>();
        private readonly List<int> _appCategoryValues = new List<int>();
        private readonly Dictionary<string, Bitmap> _appIconCache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        private int _appPageCount = 1;
        private readonly List<RectangleF> _appEditRects = new List<RectangleF>();
        private readonly List<AppActivity.Row> _appEditRows = new List<AppActivity.Row>();
        /// <summary>1.8.0:应用对比——最多选两个应用做并排对比(逐应用小时维度还不存在,所以对比的是现有指标)。</summary>
        private readonly List<RectangleF> _appCompareRects = new List<RectangleF>();
        private readonly List<AppActivity.Row> _appCompareRows = new List<AppActivity.Row>();
        private readonly List<AppActivity.Row> _comparePicked = new List<AppActivity.Row>();
        private RectangleF _appCompareClearRect;
        private RectangleF _appPendingLinkRect;
        private AppActivity.Row _appDetail;
        private readonly List<RectangleF> _appRowRects = new List<RectangleF>();
        private readonly List<AppActivity.Row> _appRowRows = new List<AppActivity.Row>();

        private sealed class AppDetailSession
        {
            public DateTime Start, End;
            public double Seconds, AppSeconds;
        }

        private void ToggleCompare(AppActivity.Row row)
        {
            if (row == null) return;
            // 同一个应用再点一次就取消;已有两个时替换掉最早选的那个。
            for (int i = 0; i < _comparePicked.Count; i++)
                if (_comparePicked[i].Id == row.Id) { _comparePicked.RemoveAt(i); Invalidate(); return; }
            if (_comparePicked.Count >= 2) _comparePicked.RemoveAt(0);
            _comparePicked.Add(row);
            Motion.Start("appcompare", 180, Ease.OutCubic);
            Invalidate();
        }
        private bool IsCompared(AppActivity.Row row)
        {
            foreach (AppActivity.Row picked in _comparePicked) if (picked.Id == row.Id) return true;
            return false;
        }
        /// <summary>对比摘要:两行应用的四项现有指标 + 倍数。没有选满两个时返回 null。</summary>
        internal string CompareSummary()
        {
            if (_comparePicked.Count < 2) return null;
            AppActivity.Row a = _comparePicked[0], b = _comparePicked[1];
            StringBuilder text = new StringBuilder();
            text.Append(a.Name).Append(" ↔ ").Append(b.Name).Append("：");
            text.Append("击键 ").Append(Analysis.FmtCount(a.Keys)).Append(" / ").Append(Analysis.FmtCount(b.Keys)).Append(Ratio(a.Keys, b.Keys));
            text.Append(" · 点击 ").Append(Analysis.FmtCount(a.Clicks)).Append(" / ").Append(Analysis.FmtCount(b.Clicks));
            text.Append(" · 滚轮 ").Append(Analysis.FmtCount(a.Wheel)).Append(" / ").Append(Analysis.FmtCount(b.Wheel));
            // 活跃时长要两边都有观测才值得比;老数据 AppObservedSeconds 为 0,显示「0 秒 / 0 秒」只是噪音。
            if (a.ActiveSeconds > 0 || b.ActiveSeconds > 0)
                text.Append(" · 时长 ").Append(ActivityMonitor.FormatDuration(a.ActiveSeconds)).Append(" / ").Append(ActivityMonitor.FormatDuration(b.ActiveSeconds));
            if (a.Keys == 0 && b.Keys == 0) text.Append("（两者都没有击键记录）");
            // 应用页的 APM 只有两边都有前台时长观测时才有意义。
            if (a.ActiveSeconds >= AppFlow.MinApmSeconds && b.ActiveSeconds >= AppFlow.MinApmSeconds)
                text.Append(" · APM ").Append(AppFlow.ApmText(AppFlow.ApmOf(a))).Append(" / ").Append(AppFlow.ApmText(AppFlow.ApmOf(b)));
            return text.ToString();
        }
        private static string Ratio(long a, long b)
        {
            return b > 0 ? "（×" + (a / (double)b).ToString("0.##", CultureInfo.InvariantCulture) + "）" : "";
        }
        private void ApplyAppChip(int id)
        {
            if (id == 64) return;   // 报告页已退役;应用详情由行内抽屉承接
            if (id == 69) { _appDetail = null; return; }
            if (id == 65) { _appKeyGroups = !_appKeyGroups; _appPage = 0; return; }
            if (id == 66 || id == 67 || id == 68 || id == 80 || id == 81) { _appView = id == 80 ? 3 : id == 81 ? 4 : id - 66; _appPage = 0; _comparePicked.Clear(); _appDetail = null; return; }
            if (id == 40) _appPage = Math.Max(0, _appPage - 1);
            else if (id == 41) _appPage = Math.Min(_appPageCount - 1, _appPage + 1);
            else if (id == 50 || id == 51) { _appsByWindow = id == 51; if (id == 50) _onlyUnclassified = false; _appPage = 0; _appDetail = null; }
            else if (id == 63) { _onlyUnclassified = !_onlyUnclassified; if (_onlyUnclassified) { _appsByWindow = true; _appCategory = -1; } _appPage = 0; _comparePicked.Clear(); _appDetail = null; }
            else if (id >= 60 && id <= 62) { _appDays = id == 60 ? 1 : id == 61 ? 7 : 90; _appPage = 0; _comparePicked.Clear(); _appDetail = null; }
        }

        private bool HandleAppClick(PointF point)
        {
            if (_appPendingLinkRect.Width > 0 && _appPendingLinkRect.Contains(point))
            {
                _onlyUnclassified = true;
                _appsByWindow = true;
                _appCategory = -1;
                _appPage = 0;
                _appDetail = null;
                Invalidate();
                return true;
            }
            for (int i = 0; i < _appCategoryRects.Count; i++)
                if (_appCategoryRects[i].Contains(point))
                {
                    int category = i < _appCategoryValues.Count ? _appCategoryValues[i] : i;
                    _appCategory = _appCategory == category ? -1 : category;
                    if (_appCategory >= 0) _onlyUnclassified = false;
                    _appPage = 0;
                    _comparePicked.Clear();
                    _appDetail = null;
                    Invalidate();
                    return true;
                }
            for (int i = 0; i < _appCompareRects.Count; i++)
                if (_appCompareRects[i].Contains(point))
                {
                    ToggleCompare(i < _appCompareRows.Count ? _appCompareRows[i] : null);
                    return true;
                }
            if (_appCompareClearRect.Width > 0 && _appCompareClearRect.Contains(point))
            {
                _comparePicked.Clear();
                Motion.Start("appcompare", 180, Ease.OutCubic);
                Invalidate();
                return true;
            }
            for (int i = 0; i < _appEditRects.Count; i++)
                if (_appEditRects[i].Contains(point))
                {
                    ShowManualCategoryMenu(_appEditRows[i]);
                    return true;
                }
            for (int i = 0; i < _appRowRects.Count; i++)
                if (_appRowRects[i].Contains(point))
                {
                    _appDetail = i < _appRowRows.Count ? _appRowRows[i] : null;
                    Invalidate();
                    return true;
                }
            return false;
        }

        private void ShowManualCategoryMenu(AppActivity.Row row)
        {
            string key = row.Window == null ? AppActivity.AppRuleKey(row.ProcessPath ?? "") : AppActivity.WindowRuleKey(row.Window);
            int selected;
            if (!AppActivity.Rules.TryGetValue(key, out selected)) selected = -1;
            ContextMenuStrip menu = PreparePopup(ref _categoryMenu);

            menu.Items.Add(new ToolStripMenuItem(row.Window == null ? "应用默认用途（保留窗口规则）" : "此窗口的用途") { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());
            foreach (int category in AppCategoryOrder)
            {
                int choice = category;
                ToolStripMenuItem item = new ToolStripMenuItem(AppActivity.Categories[choice]) { Checked = selected == choice };
                item.Click += delegate { AppActivity.Rules[key] = choice; Store.Save(); Invalidate(); };
                menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem automatic = new ToolStripMenuItem("恢复自动判断（移除此规则）") { Checked = selected < 0 };
            automatic.Click += delegate { AppActivity.Rules.Remove(key); Store.Save(); Invalidate(); };
            menu.Items.Add(automatic);
            ToolStripMenuItem advanced = new ToolStripMenuItem("高级规则：标题关键词 / 适用范围…");
            advanced.Click += delegate
            {
                // Open after the popup has closed, so it does not cover the rule editor.
                BeginInvoke((Action)delegate
                {
                    if (IsDisposed) return;
                    using (AppCategoryDialog dialog = new AppCategoryDialog(row))
                        if (dialog.ShowDialog(this) == DialogResult.OK) { Store.Save(); Invalidate(); }
                });
            };
            menu.Items.Add(advanced);

            menu.Show(this, PointToClient(Cursor.Position));
        }

        private void AppChip(Graphics g, int id, float x, float y, float width, string text, bool selected)
        {
            AppChip(g, id, x, y, width, text, selected, true);
        }

        /// <summary>禁用态不登记命中区,鼠标与 Tab 都摸不到它。</summary>
        private void AppChip(Graphics g, int id, float x, float y, float width, string text, bool selected, bool enabled)
        {
            RectangleF rect = new RectangleF(x, y, width, 30);
            if (enabled) _chipLedger.Add(id, rect);
            PaintChipFont(g, rect, text, selected, null, _fChip, enabled);
        }

        private void AppText(Graphics g, string text, Font font, Color color, RectangleF rect, bool right)
        {
            using (SolidBrush brush = new SolidBrush(color))
            using (StringFormat format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap, Alignment = right ? StringAlignment.Far : StringAlignment.Near,
                LineAlignment = StringAlignment.Center })
                g.DrawString(text, font, brush, rect, format);
        }

        /// <summary>按当前应用页区间汇总每个应用的键位构成（键组计数）。</summary>
        private Dictionary<string, long[]> AppKeyGroupsForRange()
        {
            Dictionary<string, long[]> map = new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase);
            foreach (DayRecord day in AppRangeDays())
            {
                if (day == null || day.IsEmpty || day.Apps == null) continue;
                foreach (AppUsage app in day.Apps.Values)
                {
                    if (app == null || !app.HasKeyGroups) continue;
                    string path = app.ProcessPath ?? "";
                    long[] groups;
                    if (!map.TryGetValue(path, out groups)) { groups = new long[6]; map[path] = groups; }
                    for (int i = 0; i < 6 && i < app.KeyGroups.Length; i++) groups[i] += app.KeyGroups[i];
                }
            }
            return map;
        }

        /// <summary>应用页当前范围：0 = 全部,负数 = 自然周/月,1/7/30/90 = 滚动天数。</summary>
        private StatsTimeRange AppStatsRange()
        {
            if (_appDays == 0) return StatsTimeRange.AllAvailable;
            if (_appDays == -1) return StatsTimeRange.CalendarWeekToDate;
            if (_appDays == -2) return StatsTimeRange.CalendarMonthToDate;
            if (_appDays == 7) return StatsTimeRange.Rolling7Days;
            if (_appDays == 30) return StatsTimeRange.Rolling30Days;
            if (_appDays == 90) return StatsTimeRange.Rolling90Days;
            return StatsTimeRange.Today;
        }

        private List<DayRecord> AppRangeDays()
        {
            return StatsTimeRangeResolver.Days(AppStatsRange());
        }

        /// <summary>按最大余数分配到 0.1%,避免独立四舍五入后卡片合计不足或超过 100%。</summary>
        private static int[] AppCategoryPercentTenths(long[] categoryKeys, long totalKeys)
        {
            int[] shares = new int[categoryKeys.Length];
            if (totalKeys <= 0) return shares;
            decimal[] remainders = new decimal[categoryKeys.Length];
            int remaining = 1000;
            for (int i = 0; i < categoryKeys.Length; i++)
            {
                decimal exact = categoryKeys[i] * 1000m / totalKeys;
                shares[i] = (int)decimal.Floor(exact);
                remainders[i] = exact - shares[i];
                remaining -= shares[i];
            }
            while (remaining > 0)
            {
                int best = -1;
                for (int i = 0; i < categoryKeys.Length; i++)
                    if (categoryKeys[i] > 0 && (best < 0 || remainders[i] > remainders[best])) best = i;
                if (best < 0) break;
                shares[best]++;
                remainders[best] = -1;
                remaining--;
            }
            return shares;
        }

        private void PaintApps(Graphics g)
        {
            _appEditRects.Clear(); _appEditRows.Clear();
            _appCompareRects.Clear(); _appCompareRows.Clear();
            _appCategoryRects.Clear(); _appCategoryValues.Clear();
            _appRowRects.Clear(); _appRowRows.Clear();
            _appPendingLinkRect = RectangleF.Empty;
            // 第一级:统一时间范围(左) + 对象粒度(右) + 明确的跳转动作(独立描边样式)。
            PaintStatsRangeChips(g, Cx, 98, StatsTimeRangeResolver.PrimaryOrder,
                AppStatsRange(), AppRangeChipBase, 0f, false);
            AppChip(g, 50, Cx + Cw - 180, 98, 80, "按应用", !_appsByWindow);
            AppChip(g, 51, Cx + Cw - 90, 98, 90, "按窗口", _appsByWindow);

            long[] categoryKeys;
            Dictionary<string, long[]> keyGroups = _appKeyGroups ? AppKeyGroupsForRange() : null;
            List<AppActivity.Row> rows = AppActivity.Aggregate(AppRangeDays(), _appsByWindow, out categoryKeys);
            int pending = 0;
            foreach (AppActivity.Row row in rows) if (!row.Legacy && row.Category == 4) pending++;
            long totalKeys = 0;
            foreach (long value in categoryKeys) totalKeys += value;
            int[] percentTenths = AppCategoryPercentTenths(categoryKeys, totalKeys);
            Color[] colors = { Cblue, Cpurple, Corange, Cgreen, Csub, Ccyan, ArtTheme.Mix(Ccyan, Cgreen, 0.45f), ArtTheme.Mix(Cpurple, Ccyan, 0.45f), ArtTheme.Mix(Cblue, Cpurple, 0.5f), ArtTheme.Mix(Corange, Cred, 0.4f) };   // 10 类:与 AppActivity.Categories 一一对应
            List<int> visible = new List<int>();
            foreach (int i in AppCategoryOrder) if (categoryKeys[i] > 0) visible.Add(i);
            if (visible.Count == 0) foreach (int i in AppCategoryOrder) visible.Add(i);
            if (_appCategory >= 0 && !visible.Contains(_appCategory)) _appCategory = -1;
            if (_onlyUnclassified) rows.RemoveAll(delegate(AppActivity.Row row) { return row.Legacy || row.Category != 4; });
            else if (_appCategory >= 0) rows.RemoveAll(delegate(AppActivity.Row row) { return row.Legacy || row.Category != _appCategory; });
            bool compact = (Cw - (visible.Count - 1) * 12) / visible.Count < 130f;
            float gap = compact ? 6f : 12f;
            float width = (Cw - (visible.Count - 1) * gap) / visible.Count;
            for (int position = 0; position < visible.Count; position++)
            {
                int i = visible[position];
                float x = Cx + position * (width + gap);
                PaintCardBase(g, x, 143, width, 78);
                if (_appCategory == i)
                {
                    using (Pen pen = new Pen(Cblue, 1.6f))
                        using (GraphicsPath path = RoundedRect(x + 1, 144, width - 2, 76, 12))
                            g.DrawPath(pen, path);
                }
                _appCategoryRects.Add(new RectangleF(x, 143, width, 78));
                _appCategoryValues.Add(i);
                float pad = compact ? 8f : 12f;
                string name = AppActivity.Categories[i];
                bool pendingLink = i == 4 && pending > 0;
                if (compact && pendingLink) name += " ↗";
                RectangleF nameRect = new RectangleF(x + pad, 150, compact ? width - pad * 2 : width - 65, 20);
                AppText(g, name, compact ? _fSmall : _fBody, compact && pendingLink ? Cblue : _appCategory == i ? Ctext : Csub, nameRect, false);
                string count = Analysis.FmtCount(categoryKeys[i]);
                Font countFont = compact && g.MeasureString(count, _fNum2).Width > width - pad * 2 ? _fBody : _fNum2;
                AppText(g, count, countFont, colors[i], new RectangleF(x + pad, compact ? 168 : 173, width - pad * 2, compact ? 24 : 27), false);
                string percent = totalKeys > 0 ? (percentTenths[i] / 10m).ToString("0.#", CultureInfo.InvariantCulture) + "%" : "--";
                AppText(g, percent, _fAxis, Csub, compact ? new RectangleF(x + pad, 190, width - pad * 2, 17) : new RectangleF(x + width - 59, 151, 47, 18), true);
                using (SolidBrush brush = new SolidBrush(Color.FromArgb(30, colors[i])))
                    g.FillRectangle(brush, x + pad, 208, width - pad * 2, 3);
                if (categoryKeys[i] > 0 && totalKeys > 0)
                    using (SolidBrush brush = new SolidBrush(colors[i]))
                        g.FillRectangle(brush, x + pad, 208, (float)((width - pad * 2) * categoryKeys[i] / totalKeys), 3);
                if (pendingLink)
                {
                    _appPendingLinkRect = compact ? nameRect : new RectangleF(x + width - 82, 178, 70, 16);
                    if (!compact) AppText(g, "去分类 ↗", _fAxis, Cblue, _appPendingLinkRect, true);
                }
            }

            float cardTop, cardH, cardBottom;
            AppCardFrame(out cardTop, out cardH, out cardBottom);
            PaintCardBase(g, Cx, cardTop, Cw, cardH);
            if (_appDetail != null) { PaintAppDetail(g); return; }
            AppText(g, _appsByWindow ? "窗口标题 / 应用" : "应用 / 进程路径", _fH2, Ctext, new RectangleF(Cx + 18, 242, 260, 24), false);
            string[] views = { "次数", "APM", "占比", "时段", "切换" };
            int[] viewIds = { 66, 67, 68, 80, 81 };
            for (int i = 0; i < views.Length; i++)
                AppChip(g, viewIds[i], Cx + 286 + i * 70, 238, 64, views[i], _appView == i);
            if (_appView == 0)
                AppChip(g, 65, Cx + 286 + views.Length * 70, 238, 80, "键位构成", _appKeyGroups);
            AppChip(g, 63, Cx + Cw - 106, 238, 106, "待标注 " + pending, _onlyUnclassified, pending > 0);

            if (_appView == 1) { PaintAppsApm(g, rows); return; }
            if (_appView == 2) { PaintAppsShare(g, rows); return; }
            if (_appView == 3) { PaintAppsHours(g); return; }
            if (_appView == 4) { PaintAppsSwitches(g); return; }
            PaintAppsTable(g, rows, keyGroups);
        }

        /// <summary>带跳转箭头/描边的次级动作,与普通筛选胶囊区分开。</summary>
        private void AppActionChip(Graphics g, int id, float x, float y, float width, string text)
        {
            RectangleF rect = new RectangleF(x, y, width, 30);
            _chipLedger.Add(id, rect);
            bool hover = Hit(rect, MouseContent());
            using (GraphicsPath path = RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, 8))
            {
                using (SolidBrush fill = new SolidBrush(hover ? Color.FromArgb(30, Cblue) : Color.FromArgb(10, Cblue))) g.FillPath(fill, path);
                using (Pen pen = new Pen(Cblue, 1.2f)) g.DrawPath(pen, path);
            }
            using (SolidBrush b = new SolidBrush(Cblue))
            using (StringFormat format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(text, _fChip, b, rect, format);
        }

        /// <summary>原有列表:分类、击键、点击、滚轮 / 键位构成。</summary>
        private string AppDetailTitle(AppActivity.Row row)
        {
            if (row == null) return "";
            if (row.Window != null && !string.IsNullOrEmpty(row.Name)) return row.Name;
            return AppActivity.FriendlyName(row.ProcessPath);
        }

        private void PaintAppDetail(Graphics g)
        {
            AppActivity.Row row = _appDetail;
            float left = Cx + 18, right = Cx + Cw - 18, width = right - left;
            AppChip(g, 69, Cx + Cw - 136, 242, 120, "← 返回全部应用", false);
            Bitmap appIcon = row.Legacy ? null : AppIcon(row.ProcessPath);
            if (appIcon != null) g.DrawImage(appIcon, left, 243, 20, 20);
            else
            {
                using (GraphicsPath iconPath = RoundedRect(left, 243, 20, 20, 5))
                using (SolidBrush iconFill = new SolidBrush(Color.FromArgb(40, Cblue))) g.FillPath(iconFill, iconPath);
            }
            AppText(g, AppDetailTitle(row), _fH2, Ctext, new RectangleF(left + 28, 242, width - 178, 24), false);
            string kind = row.Category >= 0 && row.Category < AppActivity.Categories.Length ? AppActivity.Categories[row.Category] : "未分类";
            string process = string.IsNullOrEmpty(row.ProcessPath) ? "" : Path.GetFileNameWithoutExtension(row.ProcessPath);
            AppText(g, kind + (process.Length > 0 ? " · " + process : ""), _fSmall, Csub, new RectangleF(left + 28, 268, width - 178, 17), false);
            string active = row.ActiveSeconds > 0 ? ActivityMonitor.FormatDuration(row.ActiveSeconds) : "无时长观测";
            string kpis = "击键 " + Analysis.FmtCount(row.Keys) + "  ·  点击 " + Analysis.FmtCount(row.Clicks)
                + "  ·  滚轮 " + Analysis.FmtCount(row.Wheel) + "  ·  活跃 " + active;
            AppText(g, kpis, _fBody, Ctext, new RectangleF(left, 290, width, 20), false);

            // 应用 × 时段:只使用真实交叉观测,按有观测日平均到 24 小时。
            double[] hours = new double[24];
            int observedDays = 0;
            foreach (DayRecord day in AppRangeDays())
            {
                bool observed = false;
                for (int h = 0; h < 24; h++) if (day.Cross.ObservedHours[h] > 0) { observed = true; break; }
                if (!observed) continue;
                double[] values;
                if (row.ProcessPath == null || !day.Cross.AppHours.TryGetValue(row.ProcessPath, out values)) continue;
                observedDays++;
                for (int h = 0; h < 24; h++) hours[h] += values[h];
            }
            AppText(g, "应用 × 时段", _fSmall, Csub, new RectangleF(left, 320, 90, 18), false);
            AppText(g, "按有观测日平均到每小时", _fAxis, Csub,
                new RectangleF(left + g.MeasureString("应用 × 时段", _fSmall).Width + 10f, 320, 260, 18), false);
            double peak = 0;
            if (observedDays > 0) for (int h = 0; h < 24; h++) { hours[h] /= observedDays; peak = Math.Max(peak, hours[h]); }
            float cellW = width / 24f, cellY = 340, cellH = 30;
            float cardTop, cardH, cardBottom;
            AppCardFrame(out cardTop, out cardH, out cardBottom);
            // PaintCardBase 的底板从 Ccard2 渐变到 Ccard,按热条中心高度取色后合成 18/255 的文字色。
            Color cardSurface = ArtTheme.Mix(Ccard2, Ccard, (cellY + cellH / 2 - cardTop) / cardH);
            Color low = ArtTheme.Mix(cardSurface, Ctext, 18.0 / 255);
            for (int h = 0; h < 24; h++)
            {
                RectangleF cell = new RectangleF(left + h * cellW, cellY, Math.Max(1, cellW - 2), cellH);
                using (SolidBrush fill = new SolidBrush(peak > 0 && hours[h] > 0 ? ArtTheme.Mix(low, Cblue, (float)Math.Sqrt(hours[h] / peak)) : Color.FromArgb(14, Ctext)))
                    g.FillRectangle(fill, cell);
                using (Pen edge = new Pen(Color.FromArgb(22, Ctext))) g.DrawRectangle(edge, cell.X, cell.Y, cell.Width, cell.Height);
            }
            using (SolidBrush label = new SolidBrush(Csub))
                for (int h = 0; h <= 24; h += 6)
                    g.DrawString(h.ToString("00") + ":00", _fAxis, label, left + h * cellW - 4, cellY + cellH + 4);
            if (observedDays == 0)
                AppText(g, "无新版交叉观测（1.0.0 起记录）；不从旧汇总反推", _fAxis, Csub, new RectangleF(left, cellY + cellH + 22, width, 16), false);

            // 操作构成。
            long opTotal = row.Keys + row.Clicks + row.Wheel;
            AppText(g, "操作构成", _fSmall, Csub, new RectangleF(left, 406, width, 18), false);
            if (opTotal > 0)
            {
                float barX = left, barW = width, x = barX;
                long[] parts = { row.Keys, row.Clicks, row.Wheel };
                Color[] colors = { Cblue, Ccyan, Corange };
                for (int i = 0; i < 3; i++)
                {
                    float part = (float)(barW * parts[i] / (double)opTotal);
                    using (GraphicsPath path = RoundedRect(x, 426, Math.Max(2, part - 1), 8, 4))
                    using (SolidBrush fill = new SolidBrush(colors[i])) g.FillPath(fill, path);
                    x += part;
                }
                string[] names = { "击键", "点击", "滚轮" };
                float lx = left;
                for (int i = 0; i < 3; i++)
                {
                    double share = parts[i] * 100.0 / opTotal;
                    using (SolidBrush dot = new SolidBrush(colors[i])) g.FillEllipse(dot, lx, 442, 7, 7);
                    string legend = names[i] + " " + share.ToString("0.0", CultureInfo.InvariantCulture) + "% (" + Analysis.FmtCount(parts[i]) + ")";
                    AppText(g, legend, _fAxis, i == 0 ? Ctext : Csub, new RectangleF(lx + 12, 438, 240, 17), false);
                    lx += 258;
                }
            }
            else AppText(g, "无操作事件", _fAxis, Csub, new RectangleF(left, 426, width, 18), false);

            // 会话归因:最近 6 段。
            List<AppDetailSession> sessions = new List<AppDetailSession>();
            foreach (DayRecord day in AppRangeDays())
                foreach (ActiveSession session in day.Sessions)
                {
                    double seconds;
                    if (row.ProcessPath == null || !session.AppSeconds.TryGetValue(row.ProcessPath, out seconds) || seconds <= 0) continue;
                    sessions.Add(new AppDetailSession { Start = session.Start, End = session.End, Seconds = session.Seconds, AppSeconds = seconds });
                }
            sessions.Sort(delegate(AppDetailSession a, AppDetailSession b) { return b.Start.CompareTo(a.Start); });
            AppText(g, "最近专注会话占比", _fSmall, Csub, new RectangleF(left, 468, width, 18), false);
            if (sessions.Count == 0)
                AppText(g, "无新版会话归因样本（1.0.0 起记录）", _fAxis, Csub, new RectangleF(left, 490, width, 18), false);
            else
            {
                AppText(g, "应用时长", _fAxis, Csub, new RectangleF(left + 425, 481, 100, 14), true);
                AppText(g, "占段", _fAxis, Csub, new RectangleF(left + 530, 481, 45, 14), true);
                AppText(g, "全段", _fAxis, Csub, new RectangleF(left + 580, 481, width - 585, 14), true);
                int count = Math.Min(5, sessions.Count);
                for (int i = 0; i < count; i++)
                {
                    AppDetailSession session = sessions[i];
                    float y = 496 + i * 18;
                    string time = session.Start.ToString("MM-dd HH:mm") + "–" + session.End.ToString("HH:mm");
                    double share = session.Seconds > 0 ? Math.Max(0, Math.Min(1, session.AppSeconds / session.Seconds)) : 0;
                    float barX = left + 170, barW = 245;
                    using (SolidBrush track = new SolidBrush(Color.FromArgb(18, Ctext))) g.FillRectangle(track, barX, y + 5, barW, 3);
                    using (SolidBrush fill = new SolidBrush(Cblue)) g.FillRectangle(fill, barX, y + 5, (float)(barW * share), 3);
                    AppText(g, time, _fAxis, Csub, new RectangleF(left, y, 165, 14), false);
                    AppText(g, ActivityMonitor.FormatDuration(session.AppSeconds), _fAxis, Ctext, new RectangleF(left + 425, y, 100, 14), true);
                    AppText(g, (share * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%", _fAxis, Cblue, new RectangleF(left + 530, y, 45, 14), true);
                    AppText(g, "共 " + ActivityMonitor.FormatDuration(session.Seconds), _fAxis, Csub, new RectangleF(left + 580, y, width - 585, 14), true);
                }
            }
        }

        /// <summary>应用页主卡的纵向基准:卡顶 235 固定,卡高随 ElasticH 生长,卡底 = 586 + ElasticH。</summary>
        private void AppCardFrame(out float cardTop, out float cardH, out float cardBottom)
        {
            cardTop = 235f;
            cardH = 351f + ElasticH;
            cardBottom = cardTop + cardH;
        }

        private void PaintAppsTable(Graphics g, List<AppActivity.Row> rows, Dictionary<string, long[]> keyGroups)
        {
            Color[] colors = { Cblue, Cpurple, Corange, Cgreen, Csub, Ccyan, ArtTheme.Mix(Ccyan, Cgreen, 0.45f), ArtTheme.Mix(Cpurple, Ccyan, 0.45f), ArtTheme.Mix(Cblue, Cpurple, 0.5f), ArtTheme.Mix(Corange, Cred, 0.4f) };   // 10 类:与 AppActivity.Categories 一一对应   // 应用用途分类:保持原样
            Color[] keyColors = AppKeyBucketColors();                             // 键位 5 桶:第 4 桶改用主题主色
            int keyBuckets = KeySemantics.VisibleBuckets;
            string[] keyLabels = KeySemantics.LabelsGeneric;
            string[] headings = _appKeyGroups ? keyLabels : new[] { "分类", "击键", "点击", "滚轮" };
            float[] columnX = { 349, 446, 552, 648 };
            const float keyBarX = 430f, keyBarW = 318f;
            if (_appKeyGroups)
            {
                // 只画前 5 个有效桶:第 6 桶「未归位」在应用维度结构性恒为 0(采集侧只会写 0~4 号桶),
                // 画出来就是一条永远为零的死图例。历史残差只在行明细气泡里按需出现。
                AppText(g, "通用标签", _fSmall, Csub, new RectangleF(Cx + 18, 274, 70, 20), false);
                AppText(g, "游戏类应用悬停显示游戏语义", _fAxis, Csub,
                    new RectangleF(Cx + 18 + g.MeasureString("通用标签", _fSmall).Width + 10f, 274, 260, 20), false);
                float legendX = keyBarX;
                for (int i = 0; i < keyBuckets; i++)
                {
                    if (legendX + 12 > Cx + Cw - 8) break;   // 主题字体偏宽时宁可少画一项,也不压出面板
                    using (SolidBrush brush = new SolidBrush(keyColors[i]))
                        g.FillRectangle(brush, legendX, 278, 8, 8);
                    AppText(g, keyLabels[i], _fSmall, Csub, new RectangleF(legendX + 12, 274, 110, 20), false);
                    legendX += 12 + g.MeasureString(keyLabels[i], _fSmall).Width + 16;
                }
            }
            else
            {
                AppText(g, "对比", _fSmall, Csub, new RectangleF(Cx + 4, 274, 60, 22), false);
                AppText(g, "勾选两项并排查看", _fAxis, Csub,
                    new RectangleF(Cx + 4 + g.MeasureString("对比", _fSmall).Width + 10f, 274, 240, 22), false);
                for (int i = 0; i < headings.Length; i++)
                    AppText(g, headings[i], _fSmall, Csub, new RectangleF(columnX[i], 274, 80, 22), i > 0);
            }
            using (Pen pen = new Pen(Cline)) g.DrawLine(pen, Cx + 16, 296, Cx + Cw - 16, 296);

            // 行数不再写死 7 行:卡内可用高度决定排几行、行距多高。
            // 3.0:条目少(如 9~10 条)且有多余纵向空间时,行高在 [33,64] 区间内均匀放大,
            // 主标题与副标题(如 Microsoft Edge / msedge.exe)间距更舒展,列表自然铺满卡片;
            // 条目多时按 33 的下限多排几行,不会把行高压到 33 以下。
            float cardTop, cardH, cardBottom;
            AppCardFrame(out cardTop, out cardH, out cardBottom);
            const float headerH = 65f, footerH = 55f;          // 235→300 标题/图例;531→586 页脚
            float bodyH = cardH - headerH - footerH;           // 基准 231,2K 947
            int pageSize = Math.Min(rows.Count, Math.Max(1, (int)Math.Floor(bodyH / 33f)));
            if (pageSize < 1) pageSize = 1;
            float rowHeight = LayoutFrame.CalcRowHeight(cardH, headerH, footerH, 33f, 64f, pageSize);
            float rowShift = (rowHeight - 33f) * 0.5f;         // 行高仍为 33 时恒为 0,基准逐像素不变
            float bodyTop = cardTop + headerH;                 // 300
            float footTop = cardBottom - footerH;              // 基准 531
            _appPageCount = Math.Max(1, (rows.Count + pageSize - 1) / pageSize);
            _appPage = Math.Min(_appPage, _appPageCount - 1);
            if (rows.Count == 0)
            {
                float emptyShift = Math.Max(0f, (bodyH - 231f) * 0.5f);   // 空状态在长高的行区里下移,不再贴顶
                AppText(g, _onlyUnclassified ? "当前范围没有待标注窗口" : _appCategory >= 0 ? "该分类下没有应用" : "还没有应用记录", _fNum2, Ctext, new RectangleF(Cx + 100, bodyTop + 55f + emptyShift, Cw - 200, 40), false);
                AppText(g, _onlyUnclassified || _appCategory >= 0 ? "关闭表头的筛选标签可查看全部；无法追溯的旧数据不列入此处。" : "使用键盘或鼠标后，这里会显示输入发生在哪个应用。", _fBody, Csub,
                    new RectangleF(Cx + 100, bodyTop + 100f + emptyShift, Cw - 200, 30), false);
            }
            string reason = "点击“手动分类”直接选用途；高级规则支持标题关键词。APM 页可看各应用的输入效率。";
            PointF mouse = MouseContent();
            // 键位构成:记录悬停命中的行与分段,统一在行循环之后画浮动气泡(不再占用页脚)。
            AppActivity.Row keyHoverRow = null;
            long[] keyHoverGroups = null;
            long keyHoverTotal = 0;
            int keyHoverSeg = -1;
            RectangleF keyHoverBar = RectangleF.Empty;
            for (int i = 0; i < pageSize && _appPage * pageSize + i < rows.Count; i++)
            {
                AppActivity.Row row = rows[_appPage * pageSize + i];
                float y = bodyTop + i * rowHeight;
                _appRowRects.Add(new RectangleF(Cx + 4, y, Cw - 8, rowHeight));
                _appRowRows.Add(row);
                if (i % 2 == 0)
                    using (SolidBrush brush = new SolidBrush(Color.FromArgb(12, Ctext)))
                        g.FillRectangle(brush, Cx + 8, y, Cw - 16, rowHeight);
                RectangleF check = new RectangleF(Cx + 6, y + rowShift + 9, 14, 14);
                _appCompareRects.Add(check); _appCompareRows.Add(row);
                AppCheckbox(g, check, IsCompared(row));
                Bitmap icon = row.Legacy ? null : AppIcon(row.ProcessPath);
                if (icon != null) g.DrawImage(icon, Cx + 26, y + rowShift + 8, 16, 16);
                else
                {
                    Color fallback = row.Category < 0 ? Csub : colors[row.Category];
                    using (GraphicsPath path = RoundedRect(Cx + 26, y + rowShift + 8, 16, 16, 4))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(40, fallback))) g.FillPath(b, path);
                }
                AppText(g, row.Name, _fBody, Ctext, new RectangleF(Cx + 48, y + rowShift, 180, 20), false);
                string detailText = row.Legacy ? "" : Path.GetFileName(row.ProcessPath ?? "");
                AppText(g, detailText, _fSmall, Csub, new RectangleF(Cx + 48, y + rowShift + 17, 180, 15), false);
                if (new RectangleF(Cx + 48, y, 180, rowHeight).Contains(mouse))
                    reason = row.Legacy ? row.Reason : "完整路径：" + row.ProcessPath;
                if (check.Contains(mouse)) reason = "勾选两个应用即可并排对比（最多两个）";
                Color color = row.Category < 0 ? Csub : colors[row.Category];
                AppText(g, row.Category < 0 ? "混合分类" : AppActivity.Categories[row.Category], _fBody, color,
                    new RectangleF(349, y + rowShift, 90, 20), false);
                AppText(g, row.Source, _fAxis, Csub, new RectangleF(349, y + rowShift + 17, 90, 15), false);
                if (new RectangleF(349, y, 90, rowHeight).Contains(mouse)) reason = row.Reason;
                if (_appKeyGroups)
                {
                    // 按窗口视图下键位桶只按进程聚合,整列不画条,循环结束后统一给一次提示。
                    if (!_appsByWindow)
                    {
                        long[] groups = null;
                        long groupTotal = 0;
                        if (keyGroups != null) keyGroups.TryGetValue(row.ProcessPath ?? "", out groups);
                        if (groups != null)
                            for (int j = 0; j < keyBuckets && j < groups.Length; j++) groupTotal += groups[j];
                        if (groupTotal > 0)
                        {
                            RectangleF bar = new RectangleF(keyBarX, y + rowShift + 9, keyBarW, 13);
                            int hoverSeg = -1, lastSeg = -1;
                            if (bar.Contains(mouse))
                            {
                                // 先按累计宽度判定命中的桶;落在 1px 缝隙里就归给相邻的有效段。
                                float probe = bar.X;
                                for (int j = 0; j < keyBuckets; j++)
                                {
                                    float span = (float)(bar.Width * groups[j] / (double)groupTotal);
                                    if (span <= 0) continue;
                                    lastSeg = j;
                                    if (hoverSeg < 0 && mouse.X >= probe && mouse.X < probe + span) hoverSeg = j;
                                    probe += span;
                                }
                                if (hoverSeg < 0) hoverSeg = lastSeg;
                            }
                            using (SolidBrush track = new SolidBrush(Color.FromArgb(46, 0, 0, 0))) g.FillRectangle(track, bar);
                            float cursor = bar.X;
                            for (int j = 0; j < keyBuckets; j++)
                            {
                                float segment = (float)(bar.Width * groups[j] / (double)groupTotal);
                                if (segment <= 0) continue;
                                // 命中段向文字色混 28%:深色主题提亮、浅色主题压深,两个方向都在拉开对比。
                                Color fill = j == hoverSeg ? ArtTheme.Mix(keyColors[j], Ctext, 0.28) : keyColors[j];
                                using (SolidBrush brush = new SolidBrush(fill)) g.FillRectangle(brush, cursor, bar.Y, segment, bar.Height);
                                cursor += segment;
                            }
                            // 段与段之间 1px 深色缝隙:相邻色相接近时靠它把边界钉住。
                            cursor = bar.X;
                            for (int j = 0; j < keyBuckets - 1; j++)
                            {
                                float segment = (float)(bar.Width * groups[j] / (double)groupTotal);
                                if (segment <= 0) continue;
                                cursor += segment;
                                if (cursor <= bar.X + 0.5f || cursor >= bar.Right - 0.5f) continue;
                                using (SolidBrush seam = new SolidBrush(Color.FromArgb(190, 8, 10, 14)))
                                    g.FillRectangle(seam, (float)Math.Floor(cursor), bar.Y, 1f, bar.Height);
                            }
                            using (Pen pen = new Pen(Color.FromArgb(60, Ctext))) g.DrawRectangle(pen, bar.X, bar.Y, bar.Width, bar.Height);
                            if (hoverSeg >= 0)
                            {
                                keyHoverRow = row; keyHoverGroups = groups; keyHoverTotal = groupTotal;
                                keyHoverSeg = hoverSeg; keyHoverBar = bar;
                            }
                        }
                        else AppText(g, "该区间无此维度", _fSmall, Csub, new RectangleF(keyBarX, y + rowShift + 6, 220, 22), false);
                    }
                }
                else
                {
                    long[] values = { row.Keys, row.Clicks, row.Wheel };
                    for (int j = 0; j < 3; j++)
                        AppText(g, Analysis.FmtCount(values[j]), _fBody, Ctext, new RectangleF(columnX[j + 1], y + rowShift + 6, 80, 22), true);
                }
                if (!row.Legacy)
                {
                    RectangleF edit = new RectangleF(766, y + rowShift + 3, 70, 25);
                    _appEditRects.Add(edit); _appEditRows.Add(row);
                    PaintChip(g, edit, "手动分类", false, null);
                    if (IsCompared(row))
                    {
                        double pop = 1;
                        if (Motion.Running("appcompare")) pop = Ease.Apply(Ease.OutQuad, Motion.Progress("appcompare"));
                        using (SolidBrush mark = new SolidBrush(ArtTheme.Mix(Cblue, Ctext, (float)(0.25 + 0.35 * pop))))
                            g.FillRectangle(mark, Cx + 4, y, 3, rowHeight);
                    }
                }
            }
            // 按窗口视图:键位桶只按进程聚合,七行画同一根条是误导;整列只给一次浅灰提示。
            if (_appKeyGroups && _appsByWindow)
            {
                int shownRows = Math.Min(pageSize, rows.Count);
                using (SolidBrush hint = new SolidBrush(Csub))
                using (StringFormat centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString("按进程统计（请切至「按应用」查看）", _fSmall, hint,
                        new RectangleF(keyBarX, bodyTop, keyBarW, Math.Max(rowHeight, shownRows * rowHeight)), centered);
            }
            string summary = CompareSummary();
            _appCompareClearRect = RectangleF.Empty;
            // 页脚三行(对比摘要 / 悬停明细 / 总数分页)整体钉在卡底往上 55px,不随行数漂移。
            if (summary != null)
            {
                // 文本不换行,所以宽度要卡死在「清除对比」chip 左侧,不能让它压到 chip 上。
                AppText(g, summary, _fSmall, Ctext, new RectangleF(Cx + 18, footTop + 5, Cw - 274, 22), false);
                _appCompareClearRect = new RectangleF(Cx + Cw - 250, footTop + 1, 96, 27);
                PaintChip(g, _appCompareClearRect, "清除对比", false, null);
            }
            else AppText(g, reason, _fSmall, Csub, new RectangleF(Cx + 18, footTop + 7, Cw - 40, 18), false);
            bool paged = _appPageCount > 1;
            AppText(g, "共 " + rows.Count + " 项 · 按击键排序"
                + (paged ? " · " + (_appPage + 1) + " / " + _appPageCount + " 页" : "")
                + (_comparePicked.Count == 1 ? " · 再勾选一个应用即可对比" : ""),
                _fSmall, Csub, new RectangleF(Cx + 18, footTop + 27, 600, 24), false);
            // 只有一页时不画翻页控件:「1 / 1 页」配两颗点不动的按钮只是噪音。
            // 多页时走 PaintStepChip,到边界自动置灰且不登记命中区。
            if (paged)
            {
                PaintStepChip(g, new RectangleF(Cx + Cw - 186, footTop + 16, 80, 30), "上一页", _appPage > 0, 40);
                PaintStepChip(g, new RectangleF(Cx + Cw - 96, footTop + 16, 80, 30), "下一页", _appPage < _appPageCount - 1, 41);
            }
            // 气泡最后画:盖在行与页脚之上,不抢占页脚说明位,对比摘要占着页脚时也能看比例。
            if (keyHoverRow != null)
                PaintKeyBucketPopover(g, keyHoverRow, keyHoverGroups, keyHoverTotal, keyHoverSeg, keyHoverBar, mouse);
        }

        /// <summary>
        /// 键位 5 桶配色:第 4 桶(主字符/编辑,通常是最长段)固定用主题主色,替代原来的低对比灰;
        /// 其余四桶按紫/橙/绿/青/红顺序挑,跳过与已选颜色过近的候选——有些主题的主色本身就接近青或红,
        /// 写死一个数组会在那些主题下出现两段同色。
        /// </summary>
        private Color[] AppKeyBucketColors()
        {
            Color[] colors = new Color[KeySemantics.VisibleBuckets];
            colors[4] = Cblue;
            Color[] candidates = { Cpurple, Corange, Cgreen, Ccyan, Cred };
            int slot = 0;
            for (int i = 0; i < candidates.Length && slot < 4; i++)
            {
                Color candidate = candidates[i];
                bool clash = ColorGap(colors[4], candidate) < 45;
                for (int j = 0; j < slot && !clash; j++)
                    if (ColorGap(colors[j], candidate) < 45) clash = true;
                if (clash) continue;
                colors[slot++] = candidate;
            }
            while (slot < 4) colors[slot++] = Csub;   // 极端自定主题的兜底:颜色不理想,但条仍然画得出来
            return colors;
        }

        private static double ColorGap(Color a, Color b)
        {
            int dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
            return Math.Sqrt(dr * dr + dg * dg + db * db);
        }

        /// <summary>
        /// 键位构成的浮动气泡:第一行应用名,后面是全部有效桶的占比。
        /// 标签按应用用途分类切换(游戏用「技能栏/移动」,其余用「数字/主字符/编辑」),
        /// 第 6 桶只在真的存在历史残差时才补一行,不再把百分比塞进页脚。
        /// </summary>
        private void PaintKeyBucketPopover(Graphics g, AppActivity.Row row, long[] groups, long total, int hoverSeg, RectangleF bar, PointF mouse)
        {
            if (row == null || groups == null || total <= 0) return;
            string[] labels = KeySemantics.LabelsFor(row.Category);
            int visible = Math.Min(KeySemantics.VisibleBuckets, labels.Length);
            List<string> parts = new List<string>(visible + 1);
            for (int j = 0; j < visible && j < groups.Length; j++)
                parts.Add(labels[j] + " " + (groups[j] * 100.0 / total).ToString("0.#", CultureInfo.InvariantCulture) + "%");
            if (groups.Length > visible && groups[visible] > 0)
                parts.Add(labels[visible] + " " + (groups[visible] * 100.0 / total).ToString("0.#", CultureInfo.InvariantCulture) + "%");
            const float pad = 10f, titleHeight = 18f, lineHeight = 16f;
            List<string> lines = new List<string>(2);
            string whole = string.Join("  ·  ", parts.ToArray());
            if (g.MeasureString(whole, _fAxis).Width <= Cw - 40) lines.Add(whole);
            else
            {
                int first = (parts.Count + 1) / 2;
                lines.Add(string.Join("  ·  ", parts.GetRange(0, first).ToArray()));
                lines.Add(string.Join("  ·  ", parts.GetRange(first, parts.Count - first).ToArray()));
            }
            float width = g.MeasureString(row.Name ?? "", _fSmall).Width;
            foreach (string line in lines) width = Math.Max(width, g.MeasureString(line, _fAxis).Width);
            // +12 是测量余量:DrawString 的字形边界比 MeasureString 略宽,不留余量会被省略号截掉尾巴。
            width = Math.Max(120f, Math.Min(Cw - 16f, width + pad * 2 + 12f));
            float height = pad * 2 + titleHeight + lines.Count * lineHeight;
            float x = Math.Max(Cx + 6, Math.Min(Cx + Cw - width - 6, mouse.X - width / 2f));
            float y = bar.Y - height - 10;
            if (y < Cy + 6) y = bar.Bottom + 10;   // 上方放不下就翻到指针下方
            y = Math.Max(Cy + 6, Math.Min(Cy + Cb - height - 6, y));
            using (GraphicsPath path = RoundedRect(x, y, width, height, 10))
            {
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(238, 17, 20, 27))) g.FillPath(fill, path);
                using (Pen edge = new Pen(Color.FromArgb(64, 255, 255, 255))) g.DrawPath(edge, path);
            }
            if (hoverSeg >= 0 && hoverSeg < KeySemantics.VisibleBuckets)
            {
                using (GraphicsPath stripe = RoundedRect(x + 3, y + 8, 3, height - 16, 1.5f))
                using (SolidBrush fill = new SolidBrush(AppKeyBucketColors()[hoverSeg])) g.FillPath(fill, stripe);
            }
            // 文字一律走 AppText 的裁剪框:应用名再长也不会溢出卡片。
            AppText(g, row.Name ?? "", _fSmall, Color.FromArgb(246, 233, 238, 248),
                new RectangleF(x + pad + 4, y + pad - 3, width - pad * 2 - 4, titleHeight + 2), false);
            for (int i = 0; i < lines.Count; i++)
                AppText(g, lines[i], _fAxis, Color.FromArgb(240, 176, 188, 208),
                    new RectangleF(x + pad + 4, y + pad + titleHeight + i * lineHeight, width - pad * 2 - 4, lineHeight + 2), false);
        }

        /// <summary>
        /// APM 交叉分析:每个应用的前台活跃时长与(击键+点击),算出每分钟输入量。
        /// 只统计活跃 ≥60 秒的应用;时间太短的应用 APM 会离谱,放在页脚说明里。
        /// </summary>
        private void PaintAppsApm(Graphics g, List<AppActivity.Row> rows)
        {
            Color[] colors = { Cblue, Cpurple, Corange, Cgreen, Csub, Ccyan, ArtTheme.Mix(Ccyan, Cgreen, 0.45f), ArtTheme.Mix(Cpurple, Ccyan, 0.45f), ArtTheme.Mix(Cblue, Cpurple, 0.5f), ArtTheme.Mix(Corange, Cred, 0.4f) };   // 10 类:与 AppActivity.Categories 一一对应
            List<AppFlow.Item> items = AppFlow.Build(rows);
            AppFlow.Totals totals = AppFlow.Sum(items);
            int excluded;
            List<AppFlow.Item> ranked = AppFlow.RankByApm(items, AppFlow.MinApmSeconds, out excluded);
            string top = ranked.Count > 0 ? ranked[0].Name + " " + AppFlow.ApmText(ranked[0].Apm) : "--";
            AppText(g, "全局 APM " + AppFlow.ApmText(totals.Apm) + " · 最高 " + top
                + " · 只统计活跃 ≥" + AppFlow.MinApmSeconds.ToString("0", CultureInfo.InvariantCulture) + " 秒的应用",
                _fSmall, Csub, new RectangleF(Cx + 18, 274, Cw - 36, 20), false);

            AppText(g, "应用", _fSmall, Csub, new RectangleF(Cx + 34, 300, 180, 18), false);
            AppText(g, "活跃时长", _fSmall, Csub, new RectangleF(340, 300, 100, 18), true);
            AppText(g, "输入", _fSmall, Csub, new RectangleF(440, 300, 90, 18), true);
            AppText(g, "APM", _fSmall, Csub, new RectangleF(540, 300, 70, 18), true);
            AppText(g, "相对全局", _fSmall, Csub, new RectangleF(620, 300, 140, 18), false);
            using (Pen pen = new Pen(Cline)) g.DrawLine(pen, Cx + 16, 320, Cx + Cw - 16, 320);

            PointF mouse = MouseContent();
            string reason = "APM = 每分钟击键 + 点击。切到「时长占比」可以看时间都花在哪儿。";
            // 与「次数」列表同一套行区口径:表头 235→322 固定,页脚 548→586 钉在卡底,
            // 中间的行距 31 → 44、行数 7 → 21,不再写死 7 行后留半屏空壳。
            float cardTop, cardH, cardBottom;
            AppCardFrame(out cardTop, out cardH, out cardBottom);
            const float headerH = 87f, footerH = 38f;          // 235→322 表头;548→586 页脚
            float bodyH = cardH - headerH - footerH;           // 基准 226
            float rowPitch = LayoutFrame.Clamp(31f * bodyH / 226f, 31f, 44f);
            int rankRows = LayoutFrame.CalcVisibleRows(cardH, headerH, footerH, rowPitch, rowPitch, ranked.Count);
            if (rankRows < 1) rankRows = 1;
            float rowHeight = LayoutFrame.CalcRowHeight(cardH, headerH, footerH, rowPitch, rowPitch, rankRows);
            float rowShift = (rowHeight - 31f) * 0.5f;         // 行高仍为 31 时恒为 0
            float bodyTop = cardTop + headerH;                 // 322
            float footTop = cardBottom - footerH;              // 基准 548
            for (int i = 0; i < rankRows && i < ranked.Count; i++)
            {
                AppFlow.Item item = ranked[i];
                float y = bodyTop + i * rowHeight;
                if (i % 2 == 0)
                    using (SolidBrush brush = new SolidBrush(Color.FromArgb(12, Ctext)))
                        g.FillRectangle(brush, Cx + 8, y, Cw - 16, rowHeight);
                Color dot = item.Category >= 0 && item.Category < colors.Length ? colors[item.Category] : Csub;
                using (SolidBrush brush = new SolidBrush(dot)) g.FillEllipse(brush, Cx + 18, y + rowShift + 11, 6, 6);
                AppText(g, item.Name, _fBody, Ctext, new RectangleF(Cx + 32, y + rowShift, 240, 20), false);
                AppText(g, item.Detail, _fSmall, Csub, new RectangleF(Cx + 32, y + rowShift + 17, 240, 14), false);
                AppText(g, ActivityMonitor.FormatDuration(item.Seconds), _fBody, Csub, new RectangleF(340, y + rowShift + 5, 100, 22), true);
                AppText(g, Analysis.FmtCount((long)item.Inputs), _fBody, Ctext, new RectangleF(440, y + rowShift + 5, 90, 22), true);
                AppText(g, AppFlow.ApmText(item.Apm), _fBody, i < 3 ? Cblue : Ctext, new RectangleF(540, y + rowShift + 5, 70, 22), true);
                RectangleF bar = new RectangleF(620, y + rowShift + 12, 180, 8);
                using (SolidBrush track = new SolidBrush(Color.FromArgb(28, Ctext))) g.FillRectangle(track, bar);
                double fraction = totals.Apm > 0 ? item.Apm / (totals.Apm * 2) : 0;
                fraction = Math.Max(0, Math.Min(1, fraction));
                using (SolidBrush brush = new SolidBrush(i == 0 ? Cblue : Ccyan))
                    g.FillRectangle(brush, bar.X, bar.Y, Math.Max(2f, (float)(bar.Width * fraction)), bar.Height);
                if (new RectangleF(Cx + 8, y, Cw - 16, rowHeight).Contains(mouse))
                {
                    double share = totals.Inputs > 0 ? item.Inputs * 100.0 / totals.Inputs : 0;
                    reason = item.Name + "：击键 " + Analysis.FmtCount(item.Keys) + " · 点击 " + Analysis.FmtCount(item.Clicks)
                        + " · 活跃 " + ActivityMonitor.FormatDuration(item.Seconds) + " · APM " + AppFlow.ApmText(item.Apm)
                        + " · 占全部输入 " + share.ToString("0.0", CultureInfo.InvariantCulture) + "%";
                }
            }
            if (ranked.Count == 0)
            {
                float emptyShift = Math.Max(0f, (bodyH - 226f) * 0.5f);
                AppText(g, "当前范围没有足够的前台活跃时长", _fNum2, Ctext, new RectangleF(Cx + 60, bodyTop + 58f + emptyShift, Cw - 120, 40), false);
                AppText(g, "应用时长从带前台观测的版本开始累计；样本不足 60 秒的应用不参与 APM 排名。", _fBody, Csub,
                    new RectangleF(Cx + 60, bodyTop + 103f + emptyShift, Cw - 120, 30), false);
            }
            AppText(g, reason, _fSmall, Csub, new RectangleF(Cx + 18, footTop, Cw - 36, 18), false);
            AppText(g, "共 " + ranked.Count + " 个应用参与 · 另有 " + excluded + " 个活跃不足 "
                + AppFlow.MinApmSeconds.ToString("0", CultureInfo.InvariantCulture) + " 秒未参与 · 与「键位构成」共用当前筛选",
                _fSmall, Csub, new RectangleF(Cx + 18, footTop + 18, Cw - 36, 18), false);
        }

        private Color[] AppShareColors()
        {
            return new Color[] { Cblue, Cpurple, Corange, Cgreen, Ccyan, Cred, Csub };
        }

        /// <summary>最集中窗口的显示文本:14–17 时。</summary>
        private static string HourWindowText(int from)
        {
            return from.ToString("00", CultureInfo.InvariantCulture) + "–"
                + (from + 3).ToString("00", CultureInfo.InvariantCulture) + " 时";
        }

        /// <summary>
        /// 应用 × 时段:前 N 个应用 × 24 小时的前台停留矩阵。
        /// 每格按「该应用占该小时全部前台停留的比例」着色 —— 一列加起来是 100%,
        /// 所以一眼能看出「这个时段是谁的」。口径是停留秒数,不是击键。
        /// </summary>
        private void PaintAppsHours(Graphics g)
        {
            float cardTop, cardH, cardBottom;
            AppCardFrame(out cardTop, out cardH, out cardBottom);
            const float headerH = 113f, footerH = 38f;        // 235→348 表头;548→586 页脚
            float bodyH = cardH - headerH - footerH;          // 基准 200
            AppFlow.HourMatrix matrix = AppFlow.BuildHourMatrix(AppRangeDays(), 12);
            float left = Cx + 18, right = Cx + Cw - 18;
            float cellsX = left + 184, cellsRight = right - 250;
            float cellW = (cellsRight - cellsX) / 24f;
            float bodyTop = cardTop + headerH;                // 348
            float footTop = cardBottom - footerH;             // 基准 548
            PointF mouse = MouseContent();

            string summary = matrix.Days == 0 ? "当前范围没有前台时段观测"
                : "已记录前台活跃 " + ActivityMonitor.FormatDuration(matrix.TotalObserved)
                  + " · 覆盖 " + matrix.Days.ToString(CultureInfo.InvariantCulture) + " 天"
                  + " · 最集中 " + HourWindowText(matrix.FocusFrom) + "（占 "
                  + (matrix.FocusShare * 100).ToString("0", CultureInfo.InvariantCulture) + "%）"
                  + " · 每格 = 该应用占该小时前台停留的比例";
            AppText(g, summary, _fSmall, Csub, new RectangleF(left, 274, right - left, 20), false);

            using (SolidBrush label = new SolidBrush(Csub))
                for (int h = 0; h <= 24; h += 6)
                    g.DrawString(h.ToString("00") + ":00", _fAxis, label, cellsX + h * cellW - 4, 296);
            AppText(g, "时长", _fSmall, Csub, new RectangleF(cellsRight + 12, 296, 86, 18), true);
            AppText(g, "占比", _fSmall, Csub, new RectangleF(cellsRight + 106, 296, 56, 18), true);
            AppText(g, "最集中", _fSmall, Csub, new RectangleF(cellsRight + 170, 296, 80, 18), true);
            using (Pen pen = new Pen(Cline)) g.DrawLine(pen, Cx + 16, 318, Cx + Cw - 16, 318);

            // 全部前台活跃:绝对量热条,给下面按列归一的矩阵一个「这个时段本来有多忙」的底。
            Color cardSurface = ArtTheme.Mix(Ccard2, Ccard, (bodyTop + bodyH / 2f - cardTop) / cardH);
            Color low = ArtTheme.Mix(cardSurface, Ctext, 18.0 / 255);
            double peak = 0;
            for (int h = 0; h < 24; h++) peak = Math.Max(peak, matrix.Observed[h]);
            AppText(g, "全部前台活跃", _fSmall, Ctext, new RectangleF(left, 322, 176, 18), false);
            for (int h = 0; h < 24; h++)
            {
                RectangleF cell = new RectangleF(cellsX + h * cellW, 322, Math.Max(1, cellW - 2), 18);
                using (SolidBrush fill = new SolidBrush(peak > 0 && matrix.Observed[h] > 0
                    ? ArtTheme.Mix(low, Cblue, (float)Math.Sqrt(matrix.Observed[h] / peak))
                    : Color.FromArgb(14, Ctext)))
                    g.FillRectangle(fill, cell);
            }

            string reason = "每格 = 该应用在这个小时的前台停留 ÷ 该小时全部前台停留；颜色越深占比越高。口径是停留秒数，不是击键。";
            float rowPitch = LayoutFrame.Clamp(28f * bodyH / 200f, 28f, 40f);
            int visible = LayoutFrame.CalcVisibleRows(cardH, headerH, footerH, rowPitch, rowPitch, matrix.Rows.Count);
            if (visible < 1) visible = 1;
            float rowHeight = LayoutFrame.CalcRowHeight(cardH, headerH, footerH, rowPitch, rowPitch, visible);
            float rowShift = (rowHeight - 28f) * 0.5f;
            for (int i = 0; i < visible && i < matrix.Rows.Count; i++)
            {
                AppFlow.HourRow row = matrix.Rows[i];
                float y = bodyTop + i * rowHeight;
                RectangleF rowRect = new RectangleF(Cx + 8, y, Cw - 16, rowHeight);
                if (i % 2 == 0)
                    using (SolidBrush brush = new SolidBrush(Color.FromArgb(12, Ctext)))
                        g.FillRectangle(brush, rowRect);
                Bitmap icon = row.Other ? null : AppIcon(row.Path);
                if (icon != null) g.DrawImage(icon, left, y + rowShift + 4, 16, 16);
                else
                    using (SolidBrush dot = new SolidBrush(Color.FromArgb(40, Cblue)))
                        g.FillEllipse(dot, left, y + rowShift + 6, 12, 12);
                AppText(g, row.Name, _fBody, Ctext, new RectangleF(left + 24, y + rowShift + 2, 156, 20), false);

                float cellH = Math.Min(18f, rowHeight - 10f);
                float cellY = y + (rowHeight - cellH) / 2f;
                for (int h = 0; h < 24; h++)
                {
                    double share = matrix.Observed[h] > 0 ? row.Seconds[h] / matrix.Observed[h] : 0;
                    RectangleF cell = new RectangleF(cellsX + h * cellW, cellY, Math.Max(1, cellW - 2), cellH);
                    using (SolidBrush fill = new SolidBrush(share > 0
                        ? ArtTheme.Mix(low, Cblue, (float)Math.Sqrt(Math.Min(1, share)))
                        : Color.FromArgb(14, Ctext)))
                        g.FillRectangle(fill, cell);
                }

                double percent = matrix.TotalObserved > 0 ? row.Total * 100.0 / matrix.TotalObserved : 0;
                AppText(g, ActivityMonitor.FormatDuration(row.Total), _fBody, Csub,
                    new RectangleF(cellsRight + 12, y + rowShift + 4, 86, 22), true);
                AppText(g, percent.ToString("0.0", CultureInfo.InvariantCulture) + "%", _fBody, i == 0 ? Cblue : Ctext,
                    new RectangleF(cellsRight + 106, y + rowShift + 4, 56, 22), true);
                AppText(g, HourWindowText(row.FocusFrom), _fSmall, Csub,
                    new RectangleF(cellsRight + 170, y + rowShift + 6, 80, 20), true);

                if (rowRect.Contains(mouse))
                {
                    int hour = (int)((mouse.X - cellsX) / cellW);
                    if (mouse.X >= cellsX && mouse.X <= cellsRight && hour >= 0 && hour < 24)
                    {
                        if (row.Seconds[hour] <= 0)
                            reason = row.Name + " · " + hour.ToString("00") + ":00–" + (hour + 1).ToString("00") + ":00 · 这个小时没有前台停留";
                        else
                        {
                            double share = matrix.Observed[hour] > 0 ? row.Seconds[hour] * 100.0 / matrix.Observed[hour] : 0;
                            reason = row.Name + " · " + hour.ToString("00") + ":00–" + (hour + 1).ToString("00") + ":00 · 停留 "
                                + ActivityMonitor.FormatDuration(row.Seconds[hour]) + " · 占该小时 "
                                + share.ToString("0.0", CultureInfo.InvariantCulture) + "%";
                        }
                    }
                    else
                        reason = row.Name + "：全天 " + ActivityMonitor.FormatDuration(row.Total)
                            + " · 占 " + percent.ToString("0.0", CultureInfo.InvariantCulture) + "%"
                            + " · 最集中 " + HourWindowText(row.FocusFrom) + "（"
                            + (row.FocusShare * 100).ToString("0", CultureInfo.InvariantCulture) + "%）";
                }
            }

            if (matrix.Rows.Count == 0)
            {
                float emptyShift = Math.Max(0f, (bodyH - 200f) * 0.5f);
                AppText(g, "当前范围没有前台时段观测", _fNum2, Ctext,
                    new RectangleF(Cx + 60, bodyTop + 40f + emptyShift, Cw - 120, 40), false);
                AppText(g, "应用 × 时段从 1.0.0 起记录；旧数据只有次数与总时长，没有逐小时维度。", _fBody, Csub,
                    new RectangleF(Cx + 60, bodyTop + 85f + emptyShift, Cw - 120, 30), false);
            }

            AppText(g, reason, _fSmall, Csub, new RectangleF(left, footTop, right - left, 18), false);
            string coverage = "已识别 " + matrix.Apps.ToString(CultureInfo.InvariantCulture) + " 个应用"
                + " · 未归因 " + ActivityMonitor.FormatDuration(Math.Max(0, matrix.TotalObserved - matrix.Attributed))
                + (matrix.RestSeconds > 0 ? " · 矩阵外 " + ActivityMonitor.FormatDuration(matrix.RestSeconds) + " 未展开" : "")
                + " · 时段按进程记录，不随「按窗口 / 用途」筛选变化";
            AppText(g, coverage, _fSmall, Csub, new RectangleF(left, footTop + 18, right - left, 18), false);
        }

        /// <summary>
        /// 应用切换频率。DayRecord.AppSwitches 是裸的每日计数,采集侧不按应用归因,
        /// 所以这里只能给总量与频率,给不出「从 A 切到 B」的流转。
        /// </summary>
        private void PaintAppsSwitches(Graphics g)
        {
            float cardTop, cardH, cardBottom;
            AppCardFrame(out cardTop, out cardH, out cardBottom);
            List<DayRecord> days = AppRangeDays();
            float left = Cx + 18, right = Cx + Cw - 18;
            float width = right - left;
            float footTop = cardBottom - 38f;

            long totalSwitches = 0;
            double totalObserved = 0;
            int covered = 0;
            DayRecord peak = null;
            for (int i = 0; i < days.Count; i++)
            {
                DayRecord day = days[i];
                if (day == null || day.IsEmpty) continue;
                totalSwitches += day.AppSwitches;
                totalObserved += day.AppObservedSeconds;
                if (day.AppSwitches <= 0) continue;
                covered++;
                if (peak == null || day.AppSwitches > peak.AppSwitches) peak = day;
            }
            double observedHours = totalObserved / 3600.0;

            string summary = covered == 0 ? "当前范围没有应用切换记录"
                : "共 " + Analysis.FmtCount(totalSwitches) + " 次切换 · 前台观测 "
                  + ActivityMonitor.FormatDuration(totalObserved) + " · 覆盖 " + covered + " 天";
            AppText(g, summary, _fSmall, Csub, new RectangleF(left, 274, width, 20), false);

            string[] labels = { "切换总数", "每前台小时切换", "切换最多的一天", "覆盖天数" };
            string[] values = {
                Analysis.FmtCount(totalSwitches),
                observedHours > 0 ? (totalSwitches / observedHours).ToString("0.0", CultureInfo.InvariantCulture) : "--",
                peak == null ? "--" : peak.Date.ToString("MM-dd", CultureInfo.InvariantCulture) + " · " + Analysis.FmtCount(peak.AppSwitches),
                covered.ToString(CultureInfo.InvariantCulture) + " 天"
            };
            float tileGap = 12f;
            float tileW = (width - tileGap * 3) / 4f;
            for (int i = 0; i < 4; i++)
            {
                float x = left + i * (tileW + tileGap);
                PaintCardBase(g, x, 298, tileW, 52);
                AppText(g, labels[i], _fSmall, Csub, new RectangleF(x + 12, 304, tileW - 24, 16), false);
                AppText(g, values[i], _fNum2, i == 1 ? Cblue : Ctext, new RectangleF(x + 12, 320, tileW - 24, 24), false);
            }

            float plotLeft = left + 46, plotRight = right;
            float plotTop = 372, plotBottom = cardBottom - 62f;
            float plotW = plotRight - plotLeft, plotH = plotBottom - plotTop;
            long maxSwitches = 0;
            for (int i = 0; i < days.Count; i++)
            {
                DayRecord day = days[i];
                if (day != null && !day.IsEmpty && day.AppSwitches > maxSwitches) maxSwitches = day.AppSwitches;
            }
            if (maxSwitches <= 0 || plotH < 20f)
            {
                AppText(g, "当前范围没有可绘制的切换数据", _fBody, Csub,
                    new RectangleF(plotLeft, plotTop, plotW, Math.Max(20f, plotH)), false);
                AppText(g, "切换次数从 1.8.0 起记录；旧数据只有击键与点击，没有前台切换观测。", _fSmall, Csub,
                    new RectangleF(left, footTop, width, 18), false);
                return;
            }

            using (Pen grid = new Pen(Color.FromArgb(25, Ctext)))
                for (int i = 0; i <= 2; i++)
                {
                    float y = plotBottom - plotH * i / 2f;
                    g.DrawLine(grid, plotLeft, y, plotRight, y);
                    AppText(g, Analysis.FmtCount(maxSwitches * i / 2), _fAxis, Csub, new RectangleF(left, y - 8, 38, 16), true);
                }

            int count = days.Count;
            float slot = plotW / count;
            float barW = Math.Max(1f, Math.Min(26f, slot - 2f));
            PointF mouse = MouseContent();
            string reason = "每根柱 = 当天全部前台切换次数；切换率 = 切换次数 ÷ 当天前台观测小时。";
            for (int i = 0; i < count; i++)
            {
                DayRecord day = days[i];
                long value = day == null || day.IsEmpty ? 0 : day.AppSwitches;
                float barH = (float)(value / (double)maxSwitches) * plotH;
                float x = plotLeft + i * slot + (slot - barW) / 2f;
                RectangleF bar = new RectangleF(x, plotBottom - barH, barW, Math.Max(1f, barH));
                using (SolidBrush brush = new SolidBrush(value > 0 ? Cblue : Color.FromArgb(20, Ctext)))
                    g.FillRectangle(brush, bar);
                if (day == null || !bar.Contains(mouse)) continue;
                double hours = day.AppObservedSeconds / 3600.0;
                reason = day.Date.ToString("MM-dd", CultureInfo.InvariantCulture) + " · 切换 "
                    + Analysis.FmtCount(value) + " 次 · 前台观测 "
                    + ActivityMonitor.FormatDuration(day.AppObservedSeconds)
                    + (hours > 0 ? " · 每小时 " + (value / hours).ToString("0.0", CultureInfo.InvariantCulture) + " 次" : "");
            }

            if (count > 0 && days[0] != null)
                AppText(g, days[0].Date.ToString("MM-dd", CultureInfo.InvariantCulture), _fAxis, Csub,
                    new RectangleF(plotLeft, plotBottom + 6, 60, 16), false);
            if (count > 1 && days[count - 1] != null)
                AppText(g, days[count - 1].Date.ToString("MM-dd", CultureInfo.InvariantCulture), _fAxis, Csub,
                    new RectangleF(plotRight - 60, plotBottom + 6, 60, 16), true);
            AppText(g, reason, _fSmall, Csub, new RectangleF(left, footTop, width, 18), false);
            AppText(g, "切换次数是每日总量，采集侧不按应用归因，因此这里给不出应用之间的流转关系。", _fSmall, Csub,
                new RectangleF(left, footTop + 18, width, 18), false);
        }

        private void ExportAppsHours()
        {
            try
            {
                AppFlow.HourMatrix matrix = AppFlow.BuildHourMatrix(AppRangeDays(), 12);
                StringBuilder csv = new StringBuilder("应用,进程路径");
                for (int h = 0; h < 24; h++) csv.Append(',').Append(h.ToString("00")).Append("时秒");
                csv.AppendLine(",合计秒,最集中窗口,窗口占比");
                foreach (AppFlow.HourRow row in matrix.Rows)
                {
                    csv.Append(AppActivity.CsvCell(row.Name)).Append(',').Append(AppActivity.CsvCell(row.Path));
                    for (int h = 0; h < 24; h++) csv.Append(',').Append(row.Seconds[h].ToString("0.###", CultureInfo.InvariantCulture));
                    csv.Append(',').Append(row.Total.ToString("0.###", CultureInfo.InvariantCulture))
                        .Append(',').Append(AppActivity.CsvCell(HourWindowText(row.FocusFrom)))
                        .Append(',').Append((row.FocusShare * 100).ToString("0.#", CultureInfo.InvariantCulture)).AppendLine();
                }
                csv.Append("全部前台观测,");
                for (int h = 0; h < 24; h++) csv.Append(',').Append(matrix.Observed[h].ToString("0.###", CultureInfo.InvariantCulture));
                csv.Append(',').Append(matrix.TotalObserved.ToString("0.###", CultureInfo.InvariantCulture))
                    .Append(',').Append(AppActivity.CsvCell(HourWindowText(matrix.FocusFrom)))
                    .Append(',').Append((matrix.FocusShare * 100).ToString("0.#", CultureInfo.InvariantCulture)).AppendLine();
                csv.AppendLine();
                csv.AppendLine("# 口径,前台停留秒数(不是击键);每格占该小时全部前台停留的比例 = 该应用秒数 ÷ 全部前台观测秒数");
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "应用时段分布_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".csv");
                File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));
                ThemeMessage.Show(this, "已导出应用时段分布：\n" + path, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { ThemeMessage.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        /// <summary>使用时长占比:环图 + 右侧图例(图例同时给出时长、占比与 APM)。</summary>
        private void PaintAppsShare(Graphics g, List<AppActivity.Row> rows)
        {
            List<AppFlow.Item> items = AppFlow.Build(rows);
            double totalSeconds;
            int merged;
            List<AppFlow.Slice> slices = AppFlow.Slices(items, 6, out totalSeconds, out merged);
            Color[] colors = AppShareColors();
            PointF center = new PointF(Cx + 150, 424);

            PointF mouse = MouseContent();
            int hover = ShareHoverIndex(center, 92, 24, slices, mouse);
            int legendHover = -1;
            for (int i = 0; i < slices.Count; i++)
                if (new RectangleF(Cx + 300, 280 + i * 33 - 2, Cw - 316, 30).Contains(mouse)) legendHover = i;
            int active = hover >= 0 ? hover : legendHover;
            PaintAppShareDonut(g, center, 92, 24, slices, colors, active);
            string reason = "环图按前台活跃时长切分；右侧图例同时给出 APM，方便把「花时间多」和「输入密集」分开看。";
            if (slices.Count == 0)
            {
                AppText(g, "当前范围没有应用时长观测", _fNum2, Ctext, new RectangleF(Cx + 60, 370, 300, 40), false);
                AppText(g, "应用时长从带前台观测的版本开始累计；旧数据只有次数，没有时长。", _fBody, Csub,
                    new RectangleF(Cx + 60, 415, 320, 50), false);
            }
            else
            {
                string duration = ActivityMonitor.FormatDuration(active >= 0 ? slices[active].Seconds : totalSeconds);
                string caption = active >= 0 ? slices[active].Name : "活跃时长";
                using (SolidBrush ink = new SolidBrush(Ctext))
                using (SolidBrush sub = new SolidBrush(Csub))
                using (StringFormat centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                {
                    SizeF size = g.MeasureString(duration, _fNum2);
                    g.DrawString(duration, _fNum2, ink, center.X - size.Width / 2, center.Y - 26);
                    g.DrawString(caption, _fSmall, sub, new RectangleF(center.X - 72, center.Y + 2, 144, 18), centered);
                }
            }

            float rowY = 280;
            for (int i = 0; i < slices.Count; i++)
            {
                AppFlow.Slice slice = slices[i];
                if (i % 2 == 0)
                    using (SolidBrush brush = new SolidBrush(Color.FromArgb(12, Ctext)))
                        g.FillRectangle(brush, Cx + 300, rowY - 2, Cw - 316, 30);
                using (SolidBrush brush = new SolidBrush(colors[Math.Min(i, colors.Length - 1)]))
                    g.FillEllipse(brush, Cx + 310, rowY + 8, 8, 8);
                AppText(g, slice.Name, _fBody, i == active ? Cblue : Ctext, new RectangleF(Cx + 326, rowY, 160, 20), false);
                string sub = slice.Other ? "已合并" : slice.Category >= 0 && slice.Category < AppActivity.Categories.Length
                    ? AppActivity.Categories[slice.Category] : "未分类";
                AppText(g, sub, _fSmall, Csub, new RectangleF(Cx + 326, rowY + 16, 150, 14), false);
                AppText(g, ActivityMonitor.FormatDuration(slice.Seconds), _fBody, Csub, new RectangleF(Cx + 490, rowY + 3, 112, 22), true);
                AppText(g, (slice.Share * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%", _fBody, Ctext,
                    new RectangleF(Cx + 610, rowY + 3, 74, 22), true);
                AppText(g, "APM " + AppFlow.ApmText(slice.Apm), _fSmall, i == 0 ? Cblue : Csub,
                    new RectangleF(ContentRight - 120, rowY + 3, 120, 22), true);
                if (new RectangleF(Cx + 300, rowY - 2, Cw - 316, 30).Contains(mouse) || i == active)
                {
                    reason = slice.Name + " · 时长 " + ActivityMonitor.FormatDuration(slice.Seconds)
                        + " · 占 " + (slice.Share * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%"
                        + " · 输入 " + Analysis.FmtCount(slice.Inputs) + " · APM " + AppFlow.ApmText(slice.Apm);
                }
                rowY += 33;
            }
            AppText(g, reason, _fSmall, Csub, new RectangleF(Cx + 18, 542, Cw - 36, 18), false);
            AppText(g, "时长占比 = 该应用前台活跃 ÷ 全部应用前台活跃 · 后 " + merged + " 个应用合并为「其他」 · APM = 每分钟击键+点击",
                _fSmall, Csub, new RectangleF(Cx + 18, 562, Cw - 36, 20), false);
        }

        /// <summary>环形图:每个切片画一段弧;鼠标落在环上时对应切片加亮。</summary>
        private void PaintAppShareDonut(Graphics g, PointF center, float radius, float thickness, List<AppFlow.Slice> slices, Color[] colors, int hover)
        {
            RectangleF outer = new RectangleF(center.X - radius + thickness / 2, center.Y - radius + thickness / 2,
                (radius - thickness / 2) * 2, (radius - thickness / 2) * 2);
            using (Pen track = new Pen(Color.FromArgb(26, Ctext), thickness)) g.DrawArc(track, outer, 0, 360);
            if (slices.Count == 0) return;
            float start = -90;
            for (int i = 0; i < slices.Count; i++)
            {
                float sweep = (float)(slices[i].Share * 360);
                if (sweep <= 0) continue;
                Color color = colors[Math.Min(i, colors.Length - 1)];
                float width = i == hover ? thickness + 5 : thickness;
                // 相邻弧段多画一点点:后画的段盖住前一段的抗锯齿边缘,
                // 避免环上出现一圈细黑缝;之前是每段减 0.3° 反而主动留了缝。
                float overlap = slices.Count > 1 ? Math.Min(2f, sweep * 0.35f + 0.6f) : 0f;
                using (Pen pen = new Pen(i == hover ? ArtTheme.Mix(color, Ctext, 0.25) : color, width))
                    g.DrawArc(pen, outer, start, sweep + overlap);
                start += sweep;
            }
        }

        /// <summary>环图命中:只有落在圆环半径内且角度对应的那个切片算命中。</summary>
        private int ShareHoverIndex(PointF center, float radius, float thickness, List<AppFlow.Slice> slices, PointF point)
        {
            if (slices == null || slices.Count == 0) return -1;
            double dx = point.X - center.X, dy = point.Y - center.Y;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance < radius - thickness - 2 || distance > radius + 2) return -1;
            double angle = Math.Atan2(dy, dx) * 180.0 / Math.PI + 90;
            if (angle < 0) angle += 360;
            double cursor = 0;
            for (int i = 0; i < slices.Count; i++)
            {
                cursor += slices[i].Share * 360;
                if (angle <= cursor) return i;
            }
            return slices.Count - 1;
        }

        /// <summary>行首复选框:勾两个应用即可对比,不再每行放一个按钮占横向空间。</summary>
        private void AppCheckbox(Graphics g, RectangleF r, bool on)
        {
            using (GraphicsPath path = RoundedRect(r.X, r.Y, r.Width, r.Height, 3))
            {
                using (SolidBrush fill = new SolidBrush(on ? Cblue : Color.FromArgb(18, Ctext))) g.FillPath(fill, path);
                using (Pen pen = new Pen(on ? Cblue : Color.FromArgb(70, Ctext))) g.DrawPath(pen, path);
            }
            if (!on) return;
            using (Pen check = new Pen(ArtTheme.Current.OnAccent, 1.8f))
            {
                g.DrawLine(check, r.X + 3, r.Y + 7, r.X + 6, r.Y + 10);
                g.DrawLine(check, r.X + 6, r.Y + 10, r.X + 11, r.Y + 4);
            }
        }

        /// <summary>从 exe 提取 16×16 图标;取不到时返回 null,由调用方画分类色块兜底。</summary>
        private Bitmap AppIcon(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            Bitmap icon;
            if (_appIconCache.TryGetValue(path, out icon)) return icon;
            string resolved = ResolveProcessPath(path);
            try
            {
                using (Icon extracted = Icon.ExtractAssociatedIcon(resolved))
                    if (extracted != null) icon = extracted.ToBitmap();
            }
            catch { icon = null; }
            _appIconCache[path] = icon;
            return icon;
        }

        /// <summary>Rime 只写进程名时，借当前同名进程找回完整路径以提取图标；只在本机内存里用。</summary>
        private static string ResolveProcessPath(string path)
        {
            if (File.Exists(path)) return path;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) return path;
            string name = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrEmpty(name)) return path;
            try
            {
                Process[] processes = Process.GetProcessesByName(name);
                for (int i = 0; i < processes.Length; i++)
                    try
                    {
                        string file = processes[i].MainModule == null ? null : processes[i].MainModule.FileName;
                        if (!string.IsNullOrEmpty(file) && File.Exists(file)) return file;
                    }
                    catch { }
                    finally { processes[i].Dispose(); }
            }
            catch { }
            return path;
        }

        private void ExportAppsApm()
        {
            try
            {
                long[] ignored;
                List<AppFlow.Item> items = AppFlow.Build(AppActivity.Aggregate(AppRangeDays(), _appsByWindow, out ignored));
                AppFlow.Totals totals = AppFlow.Sum(items);
                int excluded;
                List<AppFlow.Item> ranked = AppFlow.RankByApm(items, AppFlow.MinApmSeconds, out excluded);
                StringBuilder csv = new StringBuilder("应用,进程路径,活跃秒,击键,点击,滚轮,每分钟输入(APM),占全部输入\r\n");
                foreach (AppFlow.Item item in ranked)
                {
                    double share = totals.Inputs > 0 ? item.Inputs * 100.0 / totals.Inputs : 0;
                    csv.Append(AppActivity.CsvCell(item.Name)).Append(',')
                       .Append(AppActivity.CsvCell(item.ProcessPath)).Append(',')
                       .Append(item.Seconds.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                       .Append(item.Keys).Append(',')
                       .Append(item.Clicks).Append(',')
                       .Append(item.Wheel).Append(',')
                       .Append(item.Apm.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
                       .Append(share.ToString("0.##", CultureInfo.InvariantCulture)).AppendLine();
                }
                csv.AppendLine();
                csv.AppendLine("# 全局 APM," + totals.Apm.ToString("0.##", CultureInfo.InvariantCulture)
                    + ",参与应用," + ranked.Count + ",活跃不足 " + AppFlow.MinApmSeconds.ToString("0", CultureInfo.InvariantCulture) + " 秒," + excluded);
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "应用APM_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".csv");
                File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));
                ThemeMessage.Show(this, "已导出 APM 交叉分析：\n" + path, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { ThemeMessage.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void ExportAppsShare()
        {
            try
            {
                long[] ignored;
                List<AppFlow.Item> items = AppFlow.Build(AppActivity.Aggregate(AppRangeDays(), _appsByWindow, out ignored));
                double totalSeconds;
                int merged;
                List<AppFlow.Slice> slices = AppFlow.Slices(items, 200, out totalSeconds, out merged);
                StringBuilder csv = new StringBuilder("应用,活跃秒,占全部时长,输入次数,每分钟输入(APM)\r\n");
                foreach (AppFlow.Slice slice in slices)
                {
                    csv.Append(AppActivity.CsvCell(slice.Name)).Append(',')
                       .Append(slice.Seconds.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                       .Append((slice.Share * 100).ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
                       .Append(slice.Inputs).Append(',')
                       .Append(slice.Apm.ToString("0.##", CultureInfo.InvariantCulture)).AppendLine();
                }
                csv.AppendLine();
                csv.AppendLine("# 全部应用前台活跃秒," + totalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "应用时长占比_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".csv");
                File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));
                ThemeMessage.Show(this, "已导出应用时长占比：\n" + path, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { ThemeMessage.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void ExportAppsSwitches()
        {
            try
            {
                StringBuilder csv = new StringBuilder("日期,切换次数,前台观测秒数,每前台小时切换");
                foreach (DayRecord day in AppRangeDays())
                {
                    if (day == null || day.IsEmpty) continue;
                    double hours = day.AppObservedSeconds / 3600.0;
                    csv.AppendLine();
                    csv.Append(day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                       .Append(',').Append(day.AppSwitches.ToString(CultureInfo.InvariantCulture))
                       .Append(',').Append(day.AppObservedSeconds.ToString("0.###", CultureInfo.InvariantCulture))
                       .Append(',').Append(hours > 0 ? (day.AppSwitches / hours).ToString("0.###", CultureInfo.InvariantCulture) : "");
                }
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "应用切换_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".csv");
                File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));
                ThemeMessage.Show(this, "已导出当前时间范围的每日切换次数：\n" + path, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { ThemeMessage.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void ExportApps()
        {
            try
            {
                if (_appView == 1) { ExportAppsApm(); return; }
                if (_appView == 2) { ExportAppsShare(); return; }
                if (_appView == 3) { ExportAppsHours(); return; }
                if (_appView == 4) { ExportAppsSwitches(); return; }
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "应用统计_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".csv");
                File.WriteAllText(path, AppActivity.Export(AppRangeDays()), new UTF8Encoding(true));
                ThemeMessage.Show(this, "已导出当前时间范围的窗口明细：\n" + path, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { ThemeMessage.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }

    internal sealed class AppCategoryDialog : ThemedDialog
    {
        public AppCategoryDialog(AppActivity.Row row)
        {
            Text = "用途规则 · 一次设置，自动沿用"; Font = new Font("Microsoft YaHei UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(610, 490);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            string path = row.ProcessPath ?? "";
            Controls.Add(new TextBox { Text = row.Name + "\r\n" + path + "\r\n当前依据：" + row.Source + " · " + row.Reason,
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Location = new Point(18, 18), Size = new Size(574, 78) });
            Controls.Add(new Label { Text = "规则范围", Location = new Point(18, 114), AutoSize = true });
            ComboBox scope = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(110, 110), Width = 482 };
            scope.Items.Add("整个应用的默认用途（保留更细的规则）");
            scope.Items.Add("此应用的标题包含关键词（标题变化后仍生效）");
            if (row.Window != null) scope.Items.Add("仅此精确窗口标题（优先级最高）");
            scope.SelectedIndex = row.Window == null ? 0 : 1; Controls.Add(scope);
            Controls.Add(new Label { Text = "标题关键词", Location = new Point(18, 158), AutoSize = true });
            ComboBox keyword = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Location = new Point(110, 154), Width = 482, MaxLength = 120 };
            string prefix = "title:" + path.ToLowerInvariant() + "\n";
            List<string> existingWords = new List<string>();
            foreach (string key in AppActivity.Rules.Keys) if (key.StartsWith(prefix, StringComparison.Ordinal)) existingWords.Add(key.Substring(prefix.Length));
            existingWords.Sort(StringComparer.Ordinal);
            foreach (string word in existingWords) keyword.Items.Add(word);
            Controls.Add(keyword);
            Controls.Add(new Label { Text = "例如：项目名、GitHub、论文、哔哩哔哩。下拉可编辑已有关键词。", Location = new Point(110, 186), Size = new Size(482, 23) });
            Controls.Add(new Label { Text = "归入用途", Location = new Point(18, 222), AutoSize = true });
            ComboBox category = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(110, 218), Width = 482 };
            category.Items.Add("不设此规则 / 删除此规则（恢复下一级判断）");
            foreach (string name in AppActivity.Categories) category.Items.Add(name);
            Controls.Add(category);
            Label preview = new Label { Location = new Point(18, 262), Size = new Size(574, 75) }; Controls.Add(preview);
            Controls.Add(new Label { Text = "优先级：精确窗口 > 标题关键词 > 应用默认 > 自动推测。\n多个关键词命中时采用最长的；同长按字典序确定。\n保存后重新汇总已有记录，也用于后续输入；不删除其他规则。",
                Location = new Point(18, 350), Size = new Size(574, 78) });
            Button save = new Button { Text = "保存规则", Location = new Point(366, 441), Size = new Size(108, 30) };
            Controls.Add(save);
            Button cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(486, 441), Size = new Size(106, 30) };
            Controls.Add(cancel); CancelButton = cancel; AcceptButton = save;
            Func<string> getKey = delegate
            {
                if (scope.SelectedIndex == 2) return AppActivity.WindowRuleKey(row.Window);
                if (scope.SelectedIndex == 1) return AppActivity.TitleRuleKey(path, keyword.Text);
                return AppActivity.AppRuleKey(path);
            };
            Action refresh = delegate
            {
                keyword.Enabled = scope.SelectedIndex == 1;
                bool valid = scope.SelectedIndex != 1 || keyword.Text.Trim().Length > 0;
                save.Enabled = valid;
                int current;
                category.SelectedIndex = AppActivity.Rules.TryGetValue(getKey(), out current) ? current + 1 : 0;
                if (!valid) { preview.Text = "输入一个稳定关键词，同一应用中包含它的标题都能匹配。\n精确窗口或更长关键词规则仍优先。"; return; }
                HashSet<string> titles = new HashSet<string>(StringComparer.Ordinal);
                long keys = 0; List<string> examples = new List<string>();
                foreach (DayRecord day in Store.SnapshotHistory()) foreach (AppUsage app in day.Apps.Values)
                {
                    if (!string.Equals(app.ProcessPath, path, StringComparison.OrdinalIgnoreCase)) continue;
                    if (scope.SelectedIndex == 1 && app.Title.IndexOf(keyword.Text.Trim(), StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (scope.SelectedIndex == 2 && app.Title != row.Window.Title) continue;
                    keys += app.Keys;
                    if (titles.Add(app.Title) && examples.Count < 2) examples.Add(app.Title);
                }
                preview.Text = "范围预览：已有 " + titles.Count + " 个标题，" + Analysis.FmtCount(keys) + " 次击键（更高优先级规则除外）。\n" + string.Join("\n", examples.ToArray());
            };
            scope.SelectedIndexChanged += delegate { refresh(); };
            keyword.TextChanged += delegate { refresh(); };
            refresh();
            save.Click += delegate
            {
                if (scope.SelectedIndex == 1 && keyword.Text.Trim().Length == 0) return;
                string key = getKey();
                if (category.SelectedIndex <= 0) AppActivity.Rules.Remove(key);
                else AppActivity.Rules[key] = category.SelectedIndex - 1;
                DialogResult = DialogResult.OK; Close();
            };
        }
    }
}
