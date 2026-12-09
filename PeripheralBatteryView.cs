using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace KeyMouseStats
{
    internal sealed class BatteryPageLayout
    {
        internal RectangleF Picker, Refresh, Card, Kpis, Plot, DeviceStrip;
        internal bool Compact, TwoRows;
        internal static BatteryPageLayout Compute(float left, float width, float top, float bottom)
        {
            BatteryPageLayout l = new BatteryPageLayout();
            l.TwoRows = width < 680;
            l.Compact = bottom - top < 390;
            l.Picker = new RectangleF(left, top, Math.Max(100, width - (l.TwoRows ? 100 : 360)), 30);
            l.Refresh = new RectangleF(left + width - 86, top, 86, 30);
            float cardTop = top + (l.TwoRows ? 78 : 44);
            float strip = !l.Compact ? 54 : 0;
            l.Card = new RectangleF(left, cardTop, width, Math.Max(0, bottom - cardTop - strip));
            l.DeviceStrip = strip > 0 ? new RectangleF(left, l.Card.Bottom + 12, width, strip - 12) : RectangleF.Empty;
            l.Kpis = l.Compact ? RectangleF.Empty : new RectangleF(left + 24, cardTop + 76, Math.Max(40, width - 48), 78);
            float plotTop = cardTop + (l.Compact ? 142 : 204);
            l.Plot = new RectangleF(left + 52, plotTop, Math.Max(20, width - 78), Math.Max(1, l.Card.Bottom - plotTop - 48));
            return l;
        }
    }

    internal sealed partial class Dashboard
    {
        internal const int BatteryPickerChip = 760, BatteryRefreshChip = 761, BatteryBindChip = 762, BatteryScaleChip = 763;
        internal const int BatteryAxisBase = 765, BatteryRangeBase = 770, BatteryDeviceBase = 780;
        private List<BatteryDevice> _batteryDevices = new List<BatteryDevice>();
        private string _batterySelected = "";
        private int _batteryAxis, _batteryRange = 1;
        private bool _batteryFullScale;
        private long _batterySeen = -1;
        private readonly List<PointF> _batteryPoints = new List<PointF>();
        private readonly List<BatterySample> _batteryPointSamples = new List<BatterySample>();
        private RectangleF _batteryPlot, _batteryCard;

        private void RefreshBatterySnapshot()
        {
            _batteryDevices = PeripheralBattery.Snapshot();
            _batterySeen = PeripheralBattery.Revision;
            if (!_batteryDevices.Exists(delegate(BatteryDevice d) { return d.Id == _batterySelected; }))
            {
                BatteryDevice preferred = _batteryDevices.Find(delegate(BatteryDevice d) { return d.Last != null; });
                if (preferred == null && _batteryDevices.Count > 0) preferred = _batteryDevices[0];
                _batterySelected = preferred == null ? "" : preferred.Id;
            }
            NormalizeBatteryAxis();
        }
        private BatteryDevice SelectedBattery()
        { return _batteryDevices.Find(delegate(BatteryDevice d) { return d.Id == _batterySelected; }); }
        private void SelectBattery(string id)
        { _batterySelected = id; NormalizeBatteryAxis(); _batteryPoints.Clear(); Invalidate(); }
        private void NormalizeBatteryAxis()
        { if (!BatteryAnalysis.SupportsAxis(SelectedBattery(), _batteryAxis)) _batteryAxis = BatteryAnalysis.TimeAxis; }
        private bool ApplyBatteryChip(int id)
        {
            if (id == BatteryPickerChip) { ShowBatteryMenu(false); return true; }
            if (id == BatteryBindChip) { ShowBatteryMenu(true); return true; }
            if (id == BatteryScaleChip) { _batteryFullScale = !_batteryFullScale; Invalidate(); return true; }
            if (id == BatteryRefreshChip)
            {
                PeripheralBattery.Refresh(); SetStatus(Store.PersistenceArmed ? "正在读取外设电量…" : "预览模式不访问外设"); Invalidate(); return true;
            }
            if (id >= BatteryAxisBase && id < BatteryAxisBase + 4)
            {
                int axis = id - BatteryAxisBase;
                if (BatteryAnalysis.SupportsAxis(SelectedBattery(), axis)) { _batteryAxis = axis; Invalidate(); }
                return true;
            }
            if (id >= BatteryRangeBase && id < BatteryRangeBase + 4) { _batteryRange = id - BatteryRangeBase; Invalidate(); return true; }
            if (id >= BatteryDeviceBase && id < BatteryDeviceBase + 10)
            { int i = id - BatteryDeviceBase; if (i < _batteryDevices.Count) SelectBattery(_batteryDevices[i].Id); return true; }
            return false;
        }
        private void ShowBatteryMenu(bool binding)
        {
            ContextMenuStrip menu = PreparePopup(ref _healthDeviceMenu); menu.Items.Clear();
            if (!binding)
            {
                foreach (BatteryDevice d in _batteryDevices)
                {
                    string id = d.Id;
                    ToolStripMenuItem item = new ToolStripMenuItem(d.DisplayName + "   " + (d.Last == null ? d.Status : d.Last.Level + "%"));
                    item.Checked = d.Id == _batterySelected; item.Click += delegate { SelectBattery(id); }; menu.Items.Add(item);
                }
                if (_batteryDevices.Count == 0) menu.Items.Add(new ToolStripMenuItem("尚未发现可读取电量的外设") { Enabled = false });
            }
            else
            {
                BatteryDevice d = SelectedBattery(); if (d == null) return;
                menu.Items.Add(new ToolStripMenuItem(d.DisplayName) { Enabled = false });
                menu.Items.Add(new ToolStripSeparator());
                bool keyboard = d.Kind == "keyboard";
                ToolStripMenuItem profiles = new ToolStripMenuItem(keyboard ? "关联键盘击键" : "关联鼠标点击与距离");
                ToolStripMenuItem none = new ToolStripMenuItem("不关联");
                none.Click += delegate { PeripheralBattery.Bind(d.Id, "-", keyboard); RefreshBatterySnapshot(); Invalidate(); };
                profiles.DropDownItems.Add(none);
                if (keyboard) foreach (KeyboardProfile p in PeripheralWear.SnapshotKeyboards(false))
                {
                    if (p.Legacy || p.Pending || p.BuiltIn) continue;
                    string id = p.Id; ToolStripMenuItem item = new ToolStripMenuItem(p.DisplayName); item.Checked = id == d.KeyBinding;
                    item.Click += delegate { PeripheralBattery.Bind(d.Id, id, true); RefreshBatterySnapshot(); Invalidate(); }; profiles.DropDownItems.Add(item);
                }
                else foreach (MouseProfile p in PeripheralMouseWear.SnapshotMice(false))
                {
                    if (p.Legacy || p.Pending || p.BuiltIn) continue;
                    string id = p.Id; ToolStripMenuItem item = new ToolStripMenuItem(p.DisplayName); item.Checked = id == d.MouseBinding;
                    item.Click += delegate { PeripheralBattery.Bind(d.Id, id, false); RefreshBatterySnapshot(); Invalidate(); }; profiles.DropDownItems.Add(item);
                }
                menu.Items.Add(profiles);
                ToolStripMenuItem copy = new ToolStripMenuItem("复制设备信息");
                copy.Click += delegate { try { Clipboard.SetText(d.DisplayName + "\r\nVID/PID " + d.Vendor.ToString("X4") + ":" + d.Product.ToString("X4") + "\r\n" + d.Source + "\r\n" + d.Instance); SetStatus("设备信息已复制"); } catch (Exception) { SetStatus("无法写入剪贴板"); } };
                menu.Items.Add(copy);
            }
            menu.Show(this, PointToClient(Cursor.Position));
        }
        private List<BatterySample> BatteryRows(BatteryDevice d)
        {
            // 使用量轴显示当前充放电周期,包含休眠与重连前的样本；时间范围只作用于时间轴。
            long cutoff = _batteryAxis == 0
                ? BatteryAnalysis.NowMs - new long[] { 86400000, 7L * 86400000, 30L * 86400000, 90L * 86400000 }[_batteryRange]
                : long.MinValue;
            List<BatterySample> rows = d.History.FindAll(delegate(BatterySample p) { return p.UtcMs >= cutoff; });
            if (d.Last != null && d.Last.UtcMs >= cutoff && (rows.Count == 0 || d.Last.UtcMs > rows[rows.Count - 1].UtcMs)) rows.Add(d.Last);
            return rows;
        }
        // A forecast describes the battery right now, so it must not shrink with the range chips.
        private static List<BatterySample> BatteryAllRows(BatteryDevice d)
        {
            List<BatterySample> rows = new List<BatterySample>(d.History);
            if (d.Last != null && (rows.Count == 0 || d.Last.UtcMs > rows[rows.Count - 1].UtcMs)) rows.Add(d.Last);
            return rows;
        }
        private static string BatterySpanText(double hours)
        {
            if (hours <= 0 || double.IsNaN(hours) || double.IsInfinity(hours)) return "0 分钟";
            if (hours < 1) return Math.Max(1, (int)Math.Round(hours * 60)) + " 分钟";
            if (hours < 48) return (int)hours + " 小时";
            int days = (int)(hours / 24);
            int rest = (int)(hours % 24);
            return days + " 天" + (rest > 0 ? " " + rest + " 小时" : "");
        }
        private static string BatteryAgoText(long utcMs)
        {
            double hours = (BatteryAnalysis.NowMs - utcMs) / 3600000.0;
            if (hours < 1) return "1 小时内";
            if (hours < 24) return (int)hours + " 小时前";
            return (int)(hours / 24) + " 天前";
        }
        private void BatteryText(Graphics g, string text, Font font, Color color, RectangleF r, StringAlignment align)
        {
            if (r.Width < 1 || r.Height < 1) return;
            using (StringFormat f = new StringFormat { Alignment = align, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (SolidBrush b = new SolidBrush(color)) g.DrawString(text, font, b, r, f);
        }
        private void BatteryChip(Graphics g, RectangleF r, string text, int id, bool selected)
        { BatteryChip(g, r, text, id, selected, true); }
        private void BatteryChip(Graphics g, RectangleF r, string text, int id, bool selected, bool enabled)
        {
            // 走全站的胶囊画法:悬停、按下、禁用与选中色都在 PaintChipFont 里,外设页不再各画一套。
            PaintToggleChipFont(g, r, text, selected, id, _fChip, enabled);
        }
        private void PaintBatteryPage(Graphics g)
        {
            BatteryPageLayout l = BatteryPageLayout.Compute(Cx, Cw, 104, PageBottom - 4);
            _batteryCard = l.Card; _batteryPlot = l.Plot; _batteryPoints.Clear(); _batteryPointSamples.Clear();
            BatteryDevice d = SelectedBattery();
            NormalizeBatteryAxis();
            BatteryChip(g, l.Picker, d == null ? "选择外设 ▾" : d.DisplayName + "  ▾", BatteryPickerChip, false);
            BatteryChip(g, l.Refresh, PeripheralBattery.Busy ? "读取中…" : "刷新电量", BatteryRefreshChip, false);
            float rx = l.TwoRows ? Cx : l.Refresh.X - 232;
            float ry = l.TwoRows ? 144 : 104;
            string[] ranges = { "24 小时", "7 天", "30 天", "90 天" };
            bool rangeApplies = _batteryAxis == 0;
            for (int i = 0; i < ranges.Length; i++) BatteryChip(g, new RectangleF(rx + i * 57, ry, 52, 30), ranges[i], BatteryRangeBase + i, rangeApplies && _batteryRange == i, rangeApplies);
            PaintCard(g, l.Card.X, l.Card.Y, l.Card.Width, l.Card.Height, null);
            if (l.Card.Height < 196)
            { BatteryText(g, "增大窗口后可查看电量曲线", _fBody, Csub, l.Card, StringAlignment.Center); return; }
            if (d == null)
            {
                BatteryText(g, "等待发现无线外设", _fDevice, Ctext, new RectangleF(l.Card.X + 24, l.Card.Y + 40, l.Card.Width - 48, 32), StringAlignment.Center);
                BatteryText(g, Store.PersistenceArmed ? "保持接收器连接，移动鼠标或按下键盘后刷新。" : "暂无电量记录 · 运行新版后开始自动采集", _fBody, Csub,
                    new RectangleF(l.Card.X + 24, l.Card.Y + 84, l.Card.Width - 48, 26), StringAlignment.Center);
                BatteryText(g, PeripheralBattery.Diagnosis, _fSmall, Csub, new RectangleF(l.Card.X + 24, l.Card.Bottom - 48, l.Card.Width - 48, 22), StringAlignment.Center);
                return;
            }
            float x = l.Card.X + 24, y = l.Card.Y + 16;
            List<BatterySample> rows = BatteryRows(d);
            List<BatterySample> plotted = BatteryPlottedRows(rows, _batteryAxis);
            string cycle = d.Last != null && d.Last.Charging == 1 ? "本次充电" : "本次放电";
            int metric = _batteryAxis == BatteryAnalysis.TimeAxis
                ? d.Kind == "keyboard" ? BatteryAnalysis.KeyAxis : BatteryAnalysis.ClickAxis : _batteryAxis;
            string usageLabel = metric == BatteryAnalysis.DistanceAxis ? "移动 " : metric == BatteryAnalysis.KeyAxis ? "击键 " : "点击 ";
            double total = d.Last == null ? -1 : BatteryAnalysis.UsageValue(d.Last, metric);
            string usageTotal = "累计" + usageLabel + (total < 0 ? "未记录" : BatteryUsageText(total, metric));
            if (_batteryAxis == BatteryAnalysis.TimeAxis && d.Kind == "mouse") usageTotal += " · 移动 " + BatteryDistanceText(d.Last);
            string status = d.Last != null && d.Online && d.Last.Charging == 1 ? "充电中" : d.Status;
            string age = d.Last == null ? "尚无有效读数" : BatteryAnalysis.Epoch.AddMilliseconds(d.Last.UtcMs).ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
            string head = (d.Kind == "keyboard" ? "键盘电量" : d.Kind == "mouse" ? "鼠标电量" : "外设电量") + " · " + status + " · " + age + " · " + usageTotal;
            BatteryText(g, head, _fSmall, Csub, new RectangleF(x, y, Math.Max(60, l.Card.Width - 204), 20), StringAlignment.Near);
            BatteryText(g, d.DisplayName, _fDevice, Ctext, new RectangleF(x, y + 20, Math.Max(60, l.Card.Width - 204), 30), StringAlignment.Near);
            InsightSemanticColors semantic = InsightSemanticColors.Current;
            Color levelColor = d.Last == null || !d.Online ? Csub : d.Last.Level <= 10 ? semantic.StatusDanger : d.Last.Level <= 25 ? semantic.StatusWarning : semantic.StatusSuccess;
            BatteryText(g, d.Last == null ? "—" : d.Last.Level + "%", _fHero, levelColor, new RectangleF(l.Card.Right - 166, y, 138, 52), StringAlignment.Far);
            if (!l.Compact) PaintBatteryKpis(g, l.Kpis, d, plotted, metric, cycle, ranges);
            float controlY = l.Card.Y + (l.Compact ? 104 : 166);
            string[] axes = { "按时间", "按点击", "按击键", "按距离" };
            int slot = 0;
            for (int i = 0; i < axes.Length; i++) if (BatteryAnalysis.SupportsAxis(d, i))
            { BatteryChip(g, new RectangleF(x + slot * 76, controlY, 68, 30), axes[i], BatteryAxisBase + i, _batteryAxis == i); slot++; }
            BatteryChip(g, new RectangleF(x + slot * 76, controlY, 76, 30), "满量程", BatteryScaleChip, _batteryFullScale);
            float legendLeft = x + (slot + 1) * 76 + 18;
            BatteryLegend(g, new RectangleF(legendLeft, controlY, l.Card.Right - 138 - legendLeft, 30));
            BatteryChip(g, new RectangleF(l.Card.Right - 126, controlY, 102, 30), "关联使用计数", BatteryBindChip, false);
            if (l.Plot.Height >= 26) PaintBatteryPlot(g, l.Plot, plotted, d);
            string origin = d.History.Count == 0 ? "历史从启用后记录"
                : "历史始于 " + BatteryAnalysis.Epoch.AddMilliseconds(d.History[0].UtcMs).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    + "（保留 " + BatteryAnalysis.RetentionDays + " 天）";
            BatteryText(g, d.Source + " · " + (_batteryAxis == 0 ? origin + "，未运行时不补造数据"
                : _batteryAxis == BatteryAnalysis.DistanceAxis ? "距离按偏好设置的统一 DPI 换算，多只鼠标共用同一 DPI；DPI 变更处不计入耗电估计"
                : "耗电还受待机与灯光影响，使用量仅反映关联"),
                _fHealthPill, Csub, new RectangleF(x, l.Card.Bottom - 23, l.Card.Width - 48, 17), StringAlignment.Near);
            if (!l.DeviceStrip.IsEmpty)
            {
                float sx = l.DeviceStrip.X;
                for (int i = 0; i < _batteryDevices.Count && i < 10; i++)
                {
                    BatteryDevice other = _batteryDevices[i]; float w = Math.Min(194, Math.Max(120, g.MeasureString(other.DisplayName, _fChip).Width + 58));
                    if (sx + w > l.DeviceStrip.Right) break;
                    BatteryChip(g, new RectangleF(sx, l.DeviceStrip.Y, w, 30), other.DisplayName + "  " + (other.Last == null ? "—" : other.Last.Level + "%"), BatteryDeviceBase + i, other.Id == _batterySelected);
                    sx += w + 8;
                }
            }
        }
        private static string BatteryUsageText(double value, int axis)
        { return axis == BatteryAnalysis.DistanceAxis ? Analysis.FmtMeters(value) : Analysis.FmtCount((long)value) + " 次"; }
        private static string BatteryDistanceText(BatterySample p)
        { return p == null || p.DistanceMeters < 0 ? "未记录" : Analysis.FmtMeters(p.DistanceMeters); }
        private static List<BatterySample> BatteryPlottedRows(List<BatterySample> rows, int axis)
        {
            return axis == 0 ? rows : BatteryAnalysis.UsageRows(rows, axis);
        }
        // 四张卡片里最要紧的是「预计剩余」,其余三张各自交代口径。所有估计都跟着当前充放电周期走,
        // 并且和它所依据的观测时长同屏出现,不会被当成测量值。
        private void PaintBatteryKpis(Graphics g, RectangleF area, BatteryDevice d, List<BatterySample> plotted,
            int metric, string cycle, string[] ranges)
        {
            if (area.Width < 300 || area.Height < 40) return;
            List<BatterySample> all = BatteryAllRows(d);
            List<BatterySample> segment = BatteryAnalysis.CurrentCycle(all);
            double hours, drop;
            int steps;
            BatteryAnalysis.Discharge(segment, out hours, out drop, out steps);
            bool charging = d.Last != null && d.Last.Charging == 1;
            double? rate = charging ? null : BatteryAnalysis.ForecastRate(hours, drop, steps);
            string gate = "≥" + BatteryAnalysis.MinDrainSteps + " 次下降 · ≥" + BatterySpanText(BatteryAnalysis.MinForecastHours);
            float gap = 10;
            float w = (area.Width - gap * 4) / 5;
            if (w < 96) return;
            for (int i = 0; i < 5; i++)
            {
                RectangleF r = new RectangleF(area.X + i * (w + gap), area.Y, w, area.Height);
                string label, value, caption;
                bool strong = false;
                if (i == 0)
                {
                    label = "预计剩余";
                    strong = rate.HasValue && d.Last != null;
                    value = strong ? BatterySpanText(d.Last.Level / rate.Value) : charging ? "充电中" : "样本不足";
                    caption = strong ? "满电约 " + BatterySpanText(100 / rate.Value) : charging ? "拔电后给出估计" : gate;
                }
                else if (i == 1)
                {
                    label = "放电速度 %/h";
                    strong = rate.HasValue;
                    value = rate.HasValue ? rate.Value.ToString("0.00", CultureInfo.InvariantCulture) : "—";
                    caption = rate.HasValue ? cycle + "周期" : charging ? "充电中不计算" : gate;
                }
                else if (i == 2)
                {
                    long charged = BatteryAnalysis.LastChargeEndMs(all);
                    label = "上次充电";
                    strong = !charging && charged >= 0;
                    value = charging ? "正在充电" : charged < 0 ? "未记录" : BatteryAgoText(charged);
                    caption = !charging && charged >= 0
                        ? BatteryAnalysis.Epoch.AddMilliseconds(charged).ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
                        : charging ? "充电中" : "保留期内无充电结束";
                }
                else if (i == 3)
                {
                    label = "观测时长";
                    value = BatterySpanText(hours);
                    caption = steps + " 次下降" + (plotted.Count > 0 ? " · " + plotted.Count + " 点" : "");
                }
                else
                {
                    double? per = BatteryAnalysis.DrainPerUnit(plotted, metric);
                    label = metric == BatteryAnalysis.DistanceAxis ? "每百米耗电" : metric == BatteryAnalysis.KeyAxis ? "每千次击键耗电" : "每千次点击耗电";
                    strong = per.HasValue;
                    value = per.HasValue ? per.Value.ToString("0.00", CultureInfo.InvariantCulture) : "—";
                    caption = per.HasValue ? "个百分点 · " + (_batteryAxis == BatteryAnalysis.TimeAxis ? "近 " + ranges[_batteryRange] : cycle)
                        : "需 ≥" + BatteryAnalysis.MinDrainSteps + " 次下降";
                }
                BatteryKpi(g, r, label, value, caption, strong);
            }
        }
        private void BatteryKpi(Graphics g, RectangleF r, string label, string value, string caption, bool strong)
        {
            if (r.Width < 60 || r.Height < 40) return;
            using (GraphicsPath p = RoundedRect(r.X, r.Y, r.Width, r.Height, 8))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(70, Ccard2))) g.FillPath(b, p);
                using (Pen pen = new Pen(Color.FromArgb(110, Cline))) g.DrawPath(pen, p);
            }
            BatteryText(g, label, _fSmall, Csub, new RectangleF(r.X + 12, r.Y + 7, r.Width - 24, 16), StringAlignment.Near);
            // 卡片被拉宽时把数字放大,否则 2K 屏上每张卡里只有一小撮字。
            BatteryText(g, value, r.Width >= 190 ? _fInsightMetricCompact : _fDevice, strong ? Ctext : Csub,
                new RectangleF(r.X + 12, r.Y + 23, r.Width - 24, 30), StringAlignment.Near);
            BatteryText(g, caption, _fSmall, Csub, new RectangleF(r.X + 12, r.Y + 54, r.Width - 24, 16), StringAlignment.Near);
        }
        // 图例画的是线型,不是文字说明:实线蓝=放电,实线绿=充电或回升,虚线=采样空档的估计。
        private void BatteryLegend(Graphics g, RectangleF r)
        {
            string[] names = { "放电", "充电或回升", "空档估计" };
            float total = 0;
            for (int i = 0; i < names.Length; i++) total += 21 + g.MeasureString(names[i], _fSmall).Width + 14;
            if (r.Width < total || r.Height < 20) return;
            Color rising = InsightSemanticColors.Current.DataActive;
            float cx = r.X;
            for (int i = 0; i < names.Length; i++)
            {
                using (Pen pen = new Pen(i == 1 ? rising : Cblue, 2))
                {
                    if (i == 2) pen.DashStyle = DashStyle.Dash;
                    g.DrawLine(pen, cx, r.Y + r.Height / 2, cx + 16, r.Y + r.Height / 2);
                }
                cx += 21;
                float tw = g.MeasureString(names[i], _fSmall).Width;
                BatteryText(g, names[i], _fSmall, Csub, new RectangleF(cx, r.Y, tw + 4, r.Height), StringAlignment.Near);
                cx += tw + 14;
            }
        }
        // 自适应纵轴把曲线放回画面中央,读的是变化幅度;满量程按钮随时切回 0–100% 看绝对位置。
        // 台阶从粗到细试,画布越高就取得越细,免得网格线稀到读不出刻度。
        private void BatteryLevelRange(List<BatterySample> rows, float plotHeight, out int lo, out int hi, out int step)
        {
            lo = 0; hi = 100; step = 25;
            if (_batteryFullScale || rows.Count == 0) return;
            int min = 100, max = 0;
            foreach (BatterySample p in rows) { if (p.Level < min) min = p.Level; if (p.Level > max) max = p.Level; }
            int[] steps = { 25, 10, 5, 2, 1 };
            int room = Math.Min(12, Math.Max(3, (int)(plotHeight / 32)));
            for (int i = 0; i < steps.Length; i++)
            {
                int s = steps[i];
                int a = min / s * s;
                int b = (max + s - 1) / s * s;
                if (b - a < 2 * s) { a = Math.Max(0, a - s); b = Math.Min(100, b + s); }
                if (b - a < 2 * s) b = Math.Min(100, a + 2 * s);
                if (b <= a) continue;
                if (i > 0 && (b - a) / s > room) break;
                lo = a; hi = b; step = s;
            }
        }
        private void PaintBatteryPlot(Graphics g, RectangleF plot, List<BatterySample> rows, BatteryDevice d)
        {
            int lo, hi, step;
            BatteryLevelRange(rows, plot.Height, out lo, out hi, out step);
            for (int v = lo; v <= hi; v += step)
            {
                float y = plot.Bottom - plot.Height * (v - lo) / (float)(hi - lo);
                using (Pen p = new Pen(Color.FromArgb(25, Ctext))) g.DrawLine(p, plot.X, y, plot.Right, y);
                BatteryText(g, v + "%", _fAxis, Csub, new RectangleF(plot.X - 44, y - 8, 36, 16), StringAlignment.Far);
            }
            if (rows.Count == 0)
            {
                string empty = _batteryAxis == BatteryAnalysis.TimeAxis ? "尚无有效电量采样，读取后将在这里显示。"
                    : _batteryAxis == BatteryAnalysis.DistanceAxis ? MouseDistance.ValidDpi(Store.MouseDpi)
                        ? "本鼠标暂无距离记录，关联鼠标并移动后等待采样。" : "请先在偏好设置中设置鼠标 DPI，再记录本鼠标移动距离。"
                    : "尚无关联计数，请先选择「关联使用计数」。";
                BatteryText(g, empty, _fBody, Csub, plot, StringAlignment.Center); return;
            }
            double min = _batteryAxis == 0 ? rows[0].UtcMs : BatteryAnalysis.UsageValue(rows[0], _batteryAxis);
            double max = _batteryAxis == 0 ? rows[rows.Count - 1].UtcMs : BatteryAnalysis.UsageValue(rows[rows.Count - 1], _batteryAxis);
            double span = Math.Max(0.000000001, max - min);
            // 曲线是数据系列而不是状态,所以取数据绿(DataActive,保证图形 3:1)而不是 StatusSuccess;
            // 这里的绿表示「充电或回升」,蓝表示放电。
            Color rising = InsightSemanticColors.Current.DataActive;
            // Join measured endpoints linearly. Dashed intervals indicate missing observations,
            // without storing interpolated values or using them in drain calculations.
            BatterySample previous = null; PointF old = PointF.Empty;
            for (int i = 0; i < rows.Count; i++)
            {
                BatterySample p = rows[i];
                double value = _batteryAxis == 0 ? p.UtcMs : BatteryAnalysis.UsageValue(p, _batteryAxis);
                PointF pt = new PointF(plot.X + (float)((value - min) / span) * plot.Width,
                    plot.Bottom - (float)(p.Level - lo) / (hi - lo) * plot.Height);
                bool continuous = previous != null && BatteryAnalysis.Continuous(previous, p, _batteryAxis);
                if (previous != null)
                {
                    using (Pen line = new Pen(p.Charging == 1 || p.Level > previous.Level ? rising : Cblue, 2))
                    { if (!continuous) line.DashStyle = DashStyle.Dash; g.DrawLine(line, old, pt); }
                }
                if (i == 0 || i == rows.Count - 1 || !continuous || previous.Level != p.Level)
                    using (SolidBrush b = new SolidBrush(p.Charging == 1 ? rising : Cblue)) g.FillEllipse(b, pt.X - 2.5f, pt.Y - 2.5f, 5, 5);
                _batteryPoints.Add(pt); _batteryPointSamples.Add(p); old = pt; previous = p;
            }
            string first = _batteryAxis == 0 ? BatteryAnalysis.Epoch.AddMilliseconds(min).ToLocalTime().ToString("MM-dd HH:mm") : BatteryUsageText(0, _batteryAxis);
            string last = _batteryAxis == 0 ? BatteryAnalysis.Epoch.AddMilliseconds(max).ToLocalTime().ToString("MM-dd HH:mm") : BatteryUsageText(max - min, _batteryAxis);
            BatteryText(g, first, _fSmall, Csub, new RectangleF(plot.X, plot.Bottom + 8, plot.Width / 2, 18), StringAlignment.Near);
            BatteryText(g, last, _fSmall, Csub, new RectangleF(plot.X + plot.Width / 2, plot.Bottom + 8, plot.Width / 2, 18), StringAlignment.Far);
            int hover = BatteryHoverAt(ContentMouse());
            if (hover >= 0)
            {
                BatterySample p = _batteryPointSamples[hover]; PointF pt = _batteryPoints[hover];
                using (Pen pen = new Pen(Color.FromArgb(95, Cblue))) g.DrawLine(pen, pt.X, plot.Y, pt.X, plot.Bottom);
                string tip = BatteryAnalysis.Epoch.AddMilliseconds(p.UtcMs).ToLocalTime().ToString("MM-dd HH:mm") + "   " + p.Level + "%"
                    + (d.Kind == "keyboard" ? "   累计击键 " + (p.Keys < 0 ? "未关联" : Analysis.FmtCount(p.Keys))
                        : "   累计点击 " + (p.Clicks < 0 ? "未关联" : Analysis.FmtCount(p.Clicks)) + " · 累计移动 " + BatteryDistanceText(p));
                RectangleF box = new RectangleF(plot.X + 6, plot.Y + 5, plot.Width - 12, 26);
                using (SolidBrush b = new SolidBrush(Ccard2)) g.FillRectangle(b, box);
                BatteryText(g, tip, _fSmall, Ctext, box, StringAlignment.Center);
            }
        }
        private int BatteryHoverAt(PointF point)
        {
            if (_keySubview != 1 || _tab != TabId.Keys || !_batteryPlot.Contains(point) || _batteryPoints.Count == 0) return -1;
            int lo = 0, hi = _batteryPoints.Count - 1;
            while (lo < hi) { int mid = (lo + hi) / 2; if (_batteryPoints[mid].X < point.X) lo = mid + 1; else hi = mid; }
            if (lo > 0 && Math.Abs(_batteryPoints[lo - 1].X - point.X) < Math.Abs(_batteryPoints[lo].X - point.X)) lo--;
            return lo;
        }
        private void ExportBatteryCsv()
        {
            BatteryDevice d = SelectedBattery(); if (d == null) { SetStatus("尚无可导出的电量记录"); return; }
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "外设电量_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
                File.WriteAllText(path, BatteryAnalysis.Csv(d, BatteryRows(d)), new UTF8Encoding(true));
                ThemeMessage.Show(this, "已导出：\n" + path, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { ThemeMessage.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }
}
