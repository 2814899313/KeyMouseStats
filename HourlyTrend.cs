using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace KeyMouseStats
{
    /// <summary>
    /// 小时趋势的纵轴。活跃时长是「每个小时里活跃了多少分钟」,物理上限就是 60:
    /// 不能再按「最大值 × 1.15」放大到 70,也不必给顶端留余量。刻度固定 0/15/30/45/60。
    /// 其他指标继续走 AxisScale 的整值步长。
    /// </summary>
    internal static class HourlyAxis
    {
        public const double MaxActiveMinutes = 60;

        public static void Compute(int metric, double axisMax, out double top, out double step)
        {
            if (metric == 2)
            {
                top = MaxActiveMinutes;
                step = MaxActiveMinutes / 4;
                return;
            }
            // metric 3/4 都是「每分钟」的速率,允许小数步长;其余是次数,用整数步长。
            AxisScale.Nice(axisMax, 4, metric < 3, out top, out step);
        }

        public static string Label(int metric, double value)
        {
            if (metric == 2) return value.ToString("0", CultureInfo.InvariantCulture);
            if (metric >= 3) return value.ToString("0.##", CultureInfo.InvariantCulture);
            return AxisScale.Label(value);
        }

        /// <summary>指标单位。击键/点击速率统一按分钟,不再一个按秒、一个按分。</summary>
        public static string Unit(int metric)
        {
            if (metric == 2) return " 分钟";
            if (metric >= 3) return " 次/分";
            return " 次";
        }

        /// <summary>绘制时把活跃分钟数夹到 60,避免历史异常值把折线画到封顶线上方。</summary>
        public static double Clamp(int metric, double value, double top)
        {
            return metric == 2 ? Math.Min(value, top) : value;
        }
    }

    internal sealed partial class Dashboard
    {
        private bool _trendHourly;
        private int _hourlyTrendMetric;
        private DateTime _hourlyTrendDay = DateTime.Today;
        private DateTime _hourlyTodaySeen = DateTime.Today;
        private int _hourlyCompareMode = 1; // 0=关闭 1=昨天 2=上周同日 3=近N天 4=本周
        private int _hourlyCompareDays = 3;
        private bool _hourlyMenuOpen;
        private readonly List<RectangleF> _hourlyMenuRects = new List<RectangleF>();
        /// <summary>小时趋势能回看的最早一天,与「本地记录 365 天」一致。</summary>
        internal const int HourlyTrendHistoryDays = 364;

        /// <summary>这一天是否可翻。抽出来给按钮判禁用:边界处灰化且不登记命中区。</summary>
        internal bool CanStepHourlyTrend(int delta)
        {
            DateTime next = _hourlyTrendDay.AddDays(delta);
            return next >= DateTime.Today.AddDays(-HourlyTrendHistoryDays) && next <= DateTime.Today;
        }

        private void ApplyHourlyTrendChip(int id)
        {
            if (id == 300 || id == 301) { _trendHourly = id == 301; _hourlyMenuOpen = false; _hover = -1; }
            if (id >= 310 && id <= 314) _hourlyTrendMetric = id - 310;
            if (id == 320) _hourlyTrendDay = _hourlyTrendDay.AddDays(-1);
            if (id == 321) _hourlyTrendDay = _hourlyTrendDay.AddDays(1);
            if (id == 322) _hourlyTrendDay = DateTime.Today;
            if (id == 326) { _hourlyMenuOpen = !_hourlyMenuOpen; Invalidate(); }
            if (id == 327) { _hourlyCompareMode = 0; _hourlyMenuOpen = false; Invalidate(); }
            if (id == 328) { _hourlyCompareMode = 1; _hourlyMenuOpen = false; Invalidate(); }
            if (id == 329) { _hourlyCompareMode = 2; _hourlyMenuOpen = false; Invalidate(); }
            if (id == 330) { _hourlyCompareMode = 3; _hourlyMenuOpen = false; Invalidate(); }
            if (id == 331) { _hourlyCompareMode = 4; _hourlyMenuOpen = false; Invalidate(); }
            if (id == 332) { _hourlyCompareDays = Math.Max(2, _hourlyCompareDays - 1); _hourlyCompareMode = 3; Invalidate(); }
            if (id == 333) { _hourlyCompareDays = Math.Min(14, _hourlyCompareDays + 1); _hourlyCompareMode = 3; Invalidate(); }
            if (id == 323)
            {
                using (Form dialog = new ThemedDialog { Text = "选择小时趋势日期", ClientSize = new Size(304, 102),
                    FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
                    MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.Dpi })
                using (DateTimePicker date = new DateTimePicker { Location = new Point(18, 16), Width = 268,
                    MinDate = DateTime.Today.AddDays(-364), MaxDate = DateTime.Today, Value = _hourlyTrendDay })
                using (Button ok = new Button { Text = "查看", Location = new Point(206, 60), DialogResult = DialogResult.OK })
                {
                    dialog.Controls.Add(date); dialog.Controls.Add(ok); dialog.AcceptButton = ok;
                    if (dialog.ShowDialog(this) == DialogResult.OK) _hourlyTrendDay = date.Value.Date;
                }
            }
            if (_hourlyTrendDay < DateTime.Today.AddDays(-HourlyTrendHistoryDays)) _hourlyTrendDay = DateTime.Today.AddDays(-HourlyTrendHistoryDays);
            if (_hourlyTrendDay > DateTime.Today) _hourlyTrendDay = DateTime.Today;
        }

        private void ShowHourlyComparisonDialog()
        {
            using (Form dialog = new ThemedDialog { Text = "小时趋势多曲线", ClientSize = new Size(360, 164),
                FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.Dpi })
            using (ComboBox mode = new ComboBox { Location = new Point(18, 18), Width = 324, DropDownStyle = ComboBoxStyle.DropDownList })
            using (Label daysLabel = new Label { Text = "近", AutoSize = true, Location = new Point(18, 66) })
            using (NumericUpDown days = new NumericUpDown { Location = new Point(48, 61), Width = 76, Minimum = 2, Maximum = 14, Value = Math.Max(2, Math.Min(14, _hourlyCompareDays)) })
            using (Label suffix = new Label { Text = "天（每天一条曲线，包含所选日）", AutoSize = true, Location = new Point(134, 66) })
            using (Button cancel = new Button { Text = "取消", Location = new Point(186, 116), Size = new Size(74, 30), DialogResult = DialogResult.Cancel })
            using (Button ok = new Button { Text = "应用", Location = new Point(268, 116), Size = new Size(74, 30), DialogResult = DialogResult.OK })
            {
                mode.Items.AddRange(new object[] { "不对比", "昨天", "上周同日", "近 N 天 · 多曲线", "本周 7 天 · 多曲线" });
                mode.SelectedIndex = Math.Max(0, Math.Min(4, _hourlyCompareMode));
                Action update = delegate { bool enabled = mode.SelectedIndex == 3; days.Enabled = enabled; daysLabel.Enabled = enabled; suffix.Enabled = enabled; };
                mode.SelectedIndexChanged += delegate { update(); }; update();
                dialog.Controls.Add(mode); dialog.Controls.Add(daysLabel); dialog.Controls.Add(days); dialog.Controls.Add(suffix);
                dialog.Controls.Add(cancel); dialog.Controls.Add(ok); dialog.AcceptButton = ok; dialog.CancelButton = cancel;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                _hourlyCompareMode = mode.SelectedIndex;
                if (_hourlyCompareMode == 3) _hourlyCompareDays = (int)days.Value;
            }
        }
        internal static double[] HourlyValues(DayRecord day, DateTime date, int metric, DateTime now)
        {
            double[] values = new double[24];
            bool available = day != null && (metric < 2 || TimeInsights.HasTime(day));
            for (int h = 0; h < 24; h++)
                values[h] = !available || date.Date > now.Date || date.Date == now.Date && h > now.Hour ? double.NaN
                    : metric == 0 ? day.HourKeys[h] : metric == 1 ? day.HourClicks[h] : metric == 2 ? day.ActiveHours[h] / 60
                    : PersonalStats.Ratio((metric == 3 ? day.HourKeys[h] : day.HourClicks[h]) * 60.0, day.ActiveHours[h]);
            return values;
        }

        internal static DateTime HourlyComparisonDate(DateTime selected, int compareDays)
        { return selected.Date.AddDays(-Math.Max(1, compareDays)); }

        internal static DateTime[] HourlyComparisonDates(DateTime selected, int mode, int days)
        {
            List<DateTime> result = new List<DateTime>();
            if (mode == 1) result.Add(selected.Date.AddDays(-1));
            else if (mode == 2) result.Add(selected.Date.AddDays(-7));
            else if (mode == 3)
                for (int d = 1; d < Math.Max(2, Math.Min(14, days)); d++) result.Add(selected.Date.AddDays(-d));
            else if (mode == 4)
            {
                int offset = ((int)selected.DayOfWeek + 6) % 7;
                DateTime monday = selected.Date.AddDays(-offset);
                for (int d = 0; d < 7; d++) if (monday.AddDays(d) != selected.Date) result.Add(monday.AddDays(d));
            }
            return result.ToArray();
        }

        private sealed class HourlyLine
        {
            internal DateTime Day;
            internal string Label;
            internal double[] Values;
            internal Color Color;
            internal bool Selected;
        }

        private static Color HourlyLineColor(int index)
        {
            Color[] palette = { Color.FromArgb(239, 115, 103), Color.FromArgb(91, 192, 222), Color.FromArgb(246, 188, 92),
                Color.FromArgb(132, 204, 166), Color.FromArgb(185, 143, 214), Color.FromArgb(105, 178, 194),
                Color.FromArgb(218, 139, 184), Color.FromArgb(167, 185, 105), Color.FromArgb(226, 151, 86),
                Color.FromArgb(118, 156, 220), Color.FromArgb(204, 121, 121), Color.FromArgb(123, 194, 156),
                Color.FromArgb(197, 163, 98), Color.FromArgb(151, 137, 207) };
            return palette[Math.Abs(index) % palette.Length];
        }

        private List<HourlyLine> BuildHourlyLines(DateTime now, Color selectedColor)
        {
            List<HourlyLine> lines = new List<HourlyLine>();
            lines.Add(new HourlyLine { Day = _hourlyTrendDay, Label = _hourlyTrendDay.ToString("MM-dd ddd"),
                Values = HourlyValues(Analysis.GetDay(_hourlyTrendDay), _hourlyTrendDay, _hourlyTrendMetric, now),
                Color = selectedColor, Selected = true });
            DateTime[] dates = HourlyComparisonDates(_hourlyTrendDay, _hourlyCompareMode, _hourlyCompareDays);
            for (int i = 0; i < dates.Length; i++)
                lines.Add(new HourlyLine { Day = dates[i], Label = dates[i].ToString("MM-dd ddd"),
                    Values = HourlyValues(Analysis.GetDay(dates[i]), dates[i], _hourlyTrendMetric, now),
                    Color = HourlyLineColor(i), Selected = false });
            return lines;
        }

        private static double[] HourlyBaseline(List<HourlyLine> lines)
        {
            double[] baseline = new double[24];
            for (int h = 0; h < 24; h++)
            {
                double sum = 0; int count = 0;
                for (int i = 1; i < lines.Count; i++) if (!double.IsNaN(lines[i].Values[h])) { sum += lines[i].Values[h]; count++; }
                baseline[h] = count == 0 ? double.NaN : sum / count;
            }
            return baseline;
        }
        private string HourlyValue(double value)
        {
            if (double.IsNaN(value)) return "无记录";
            if (_hourlyTrendMetric == 2) return value.ToString("0.#") + HourlyAxis.Unit(2);
            if (_hourlyTrendMetric >= 3) return value.ToString("0.##") + HourlyAxis.Unit(_hourlyTrendMetric);
            return (value == Math.Floor(value) ? Analysis.FmtCount((long)value) : value.ToString("0.#")) + HourlyAxis.Unit(_hourlyTrendMetric);
        }

        private void PaintHourlyTrend(Graphics g)
        {
            // 跨午夜时只有“正在看今天”才跟随滚动,手动选的历史日不动。
            DateTime today = DateTime.Today;
            if (today != _hourlyTodaySeen && _hourlyTrendDay == _hourlyTodaySeen) _hourlyTrendDay = today;
            _hourlyTodaySeen = today;
            TrendFilterLayout filters = CalculateTrendFilterLayout(Cx, Cw, true);
            string[] names = { "击键", "点击", "活跃时长", "击键/分", "点击/分" };
            for (int i = 0; i < names.Length; i++)
            {
                RectangleF metric = filters.Metrics[i];
                AppChip(g, 310 + i, metric.X, metric.Y, metric.Width, names[i], _hourlyTrendMetric == i);
            }
            string compareButton = _hourlyCompareMode == 0 ? "曲线：仅所选日 ▾" : _hourlyCompareMode == 1 ? "曲线：昨天 ▾" :
                _hourlyCompareMode == 2 ? "曲线：上周同日 ▾" : _hourlyCompareMode == 4 ? "曲线：本周 7 天 ▾" : "曲线：近" + _hourlyCompareDays + "天 ▾";
            AppChip(g, 326, filters.Compare.X, filters.Compare.Y, filters.Compare.Width, compareButton, _hourlyCompareMode > 0);
            PaintStepChip(g, filters.Today, "回今天", _hourlyTrendDay != DateTime.Today, 322);
            // 主卡高度随 ElasticH 生长;下面的绘图区底边、说明行与四张摘要卡全部以 cardBottom
            // 为锚,不再各自写死 451 / 482 / 540 —— 2K 上折线不会只占卡片顶部三分之一。
            float cardBottom = 150f + 344f + ElasticH;
            PaintCardBase(g, Cx, filters.ChartTop, Cw, Math.Max(160f, cardBottom - filters.ChartTop));
            AppChip(g, 323, Cx + 16f, filters.ChartTop + 10f, 170f, _hourlyTrendDay.ToString("yyyy-MM-dd ddd"), false);
            // 前一天 / 后一天:与全站步进器同一套几何,右对齐到 Cx+Cw,到边界时灰化且不登记命中区。
            // 旧版宽度 76/76 且右边缘停在 838(不是 856),也没有禁用态 —— 点了会静默被 clamp 回来。
            float dayStepW = 80, dayStepGap = 8;
            float dayStepLeft = Cx + Cw - (dayStepW * 2 + dayStepGap);
            bool wrapDate = dayStepLeft < Cx + 194f;
            float dayStepY = filters.ChartTop + (wrapDate ? 48f : 10f);
            PaintStepChip(g, new RectangleF(dayStepLeft, dayStepY, dayStepW, StepChipHeight), "前一天", CanStepHourlyTrend(-1), 320);
            PaintStepChip(g, new RectangleF(dayStepLeft + dayStepW + dayStepGap, dayStepY, dayStepW, StepChipHeight), "后一天", CanStepHourlyTrend(1), 321);
            float titleWidth = dayStepLeft - (Cx + 208f) - 8f;
            if (titleWidth > 0f)
            AppText(g, "每小时" + names[_hourlyTrendMetric] + (_hourlyTrendMetric >= 3 ? " · 按活跃分钟归一化" : _hourlyTrendMetric == 2 ? " · 单位：分钟（纵轴 0–60）" : " · 单位：次"),
                _fH2, Ctext, new RectangleF(Cx + 208f, filters.ChartTop + 10f, titleWidth, 30f), false);

            DateTime now = DateTime.Now;
            Color selectedColor = _hourlyTrendMetric == 2 ? Cpurple : _hourlyTrendMetric == 1 ? Cgreen : Cblue;
            List<HourlyLine> lines = BuildHourlyLines(now, selectedColor);
            double[] values = lines[0].Values;
            double[] baseline = HourlyBaseline(lines);
            double selectedMax = 0, axisMax = 0, sum = 0, completeSum = 0;
            int count = 0, completeCount = 0, peak = -1;
            for (int i = 0; i < lines.Count; i++) for (int h = 0; h < 24; h++)
                if (!double.IsNaN(lines[i].Values[h]) && lines[i].Values[h] > axisMax) axisMax = lines[i].Values[h];
            for (int h = 0; h < 24; h++)
            {
                if (double.IsNaN(values[h])) continue;
                count++; sum += values[h];
                if (_hourlyTrendDay < now.Date || h < now.Hour) { completeSum += values[h]; completeCount++; }
                if (values[h] > selectedMax) { selectedMax = values[h]; peak = h; }
            }
            double ceiling, axisStep;
            HourlyAxis.Compute(_hourlyTrendMetric, axisMax, out ceiling, out axisStep);
            // 绘图区纵向铺满主卡:基准仍是 222..451,2K 上底边跟着卡片一起长到 cardBottom-44,
            // 再夹回基准线以上,折线不再挤在 1060 高的卡片顶部三分之一。
            float plotBottom = cardBottom - 43f;
            float left = Cx + 56, right = Cx + Cw - 28, top = filters.ChartTop + (wrapDate ? 110f : 72f);
            float bottom = Math.Max(top + 40f, plotBottom);
            Func<int, float> px = delegate(int h) { return left + (right - left) * h / 23; };
            Func<double, float> py = delegate(double v) { return bottom - (float)(HourlyAxis.Clamp(_hourlyTrendMetric, v, ceiling) / ceiling) * (bottom - top); };
            _hourlyTrendHoverLeft = left;
            _hourlyTrendHoverRight = right;
            _hourlyTrendHoverRect = new RectangleF(left - 8, top, right - left + 16, bottom - top + 24);
            for (int i = 0; i <= 4; i++)
            {
                float y = bottom - (bottom - top) * i / 4;
                using (Pen p = new Pen(i == 4 && _hourlyTrendMetric == 2 ? Color.FromArgb(60, Ctext) : Cline))
                    g.DrawLine(p, left, y, right, y);
                AppText(g, HourlyAxis.Label(_hourlyTrendMetric, axisStep * i), _fAxis, Csub,
                    new RectangleF(Cx + 4, y - 10, 46, 20), true);
            }
            for (int h = 0; h < 24; h++) if (h % 3 == 0 || h == 23)
                AppText(g, h.ToString("00") + ":00", _fAxis, Csub, new RectangleF(px(h) - 17, bottom + 6, 45, 20), false);

            if (lines.Count == 2)
                for (int h = 1; h < 24; h++)
                    if (!double.IsNaN(values[h - 1]) && !double.IsNaN(values[h]) && !double.IsNaN(baseline[h - 1]) && !double.IsNaN(baseline[h]))
                    {
                        PointF[] band = { new PointF(px(h - 1), py(values[h - 1])), new PointF(px(h), py(values[h])),
                            new PointF(px(h), py(baseline[h])), new PointF(px(h - 1), py(baseline[h - 1])) };
                        Color bandColor = values[h - 1] + values[h] >= baseline[h - 1] + baseline[h]
                            ? Color.FromArgb(24, 238, 102, 92) : Color.FromArgb(24, 73, 154, 232);
                        using (SolidBrush fill = new SolidBrush(bandColor)) g.FillPolygon(fill, band);
                    }

            for (int i = lines.Count - 1; i >= 1; i--)
            {
                HourlyLine lineData = lines[i];
                using (Pen linePen = new Pen(Color.FromArgb(205, lineData.Color), 1.55f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
                using (SolidBrush dot = new SolidBrush(lineData.Color))
                    for (int h = 0; h < 24; h++)
                    {
                        if (double.IsNaN(lineData.Values[h])) continue;
                        if (h > 0 && !double.IsNaN(lineData.Values[h - 1])) g.DrawLine(linePen, px(h - 1), py(lineData.Values[h - 1]), px(h), py(lineData.Values[h]));
                        g.FillEllipse(dot, px(h) - 1.8f, py(lineData.Values[h]) - 1.8f, 3.6f, 3.6f);
                    }
            }
            if (_hourlyTrendDay == now.Date && now.Hour < 23)
            {
                float futureX = px(now.Hour) + (px(now.Hour + 1) - px(now.Hour)) / 2;
                using (SolidBrush future = new SolidBrush(Color.FromArgb(36, Cbg))) g.FillRectangle(future, futureX, top, right - futureX, bottom - top);
            }
            using (Pen linePen = new Pen(selectedColor, 2.6f))
            using (SolidBrush dot = new SolidBrush(selectedColor))
            using (Pen livePen = new Pen(selectedColor, 1.6f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot })
                for (int h = 0; h < 24; h++)
                {
                    if (double.IsNaN(values[h])) continue;
                    if (h > 0 && !double.IsNaN(values[h - 1])) g.DrawLine(linePen, px(h - 1), py(values[h - 1]), px(h), py(values[h]));
                    if (_hourlyTrendDay == now.Date && h == now.Hour)
                    {
                        // 当前小时只走了一部分:空心虚线环表示“进行中”,不再用加大实心点,避免曲线末端像断崖。
                        float cx = px(h), cy = py(values[h]);
                        g.DrawEllipse(livePen, cx - 4.5f, cy - 4.5f, 9f, 9f);
                        float labelY = cy - 20 >= top ? cy - 20 : cy + 8;
                        labelY = Math.Max(top, Math.Min(bottom - 16, labelY));
                        AppText(g, "进行中", _fSmall, Csub,
                            new RectangleF(Math.Max(left, Math.Min(right - 56, cx + 7)), labelY, 56, 16), false);
                        continue;
                    }
                    g.FillEllipse(dot, px(h) - 2.7f, py(values[h]) - 2.7f, 5.4f, 5.4f);
                }
            if (ThemeArt.Active && peak >= 0) ThemeArt.Sticker(g, 2, new RectangleF(Math.Max(left, Math.Min(right - 30, px(peak) - 15)), Math.Max(top - 10, py(selectedMax) - 32), 30, 30));

            float legendX = Cx + Math.Max(16f, Cw - 332f), legendY = top - 26f;
            using (Pen legendMain = new Pen(selectedColor, 2.6f)) g.DrawLine(legendMain, legendX, legendY + 9f, legendX + 22f, legendY + 9f);
            AppText(g, "所选日", _fSmall, Ctext, new RectangleF(legendX + 28f, legendY, 52, 20), false);
            if (lines.Count > 1)
            {
                using (Pen legendOthers = new Pen(lines[1].Color, 1.7f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash }) g.DrawLine(legendOthers, legendX + 88f, legendY + 9f, legendX + 110f, legendY + 9f);
                AppText(g, "另 " + (lines.Count - 1) + " 日 · 悬停看明细", _fSmall, Csub, new RectangleF(legendX + 116f, legendY, 150, 20), false);
            }

            string detail = count == 0 ? "所选日期没有此指标的小时记录。" : lines.Count == 1
                ? "当前小时未走完，以空心环标注「进行中」；阴影区域尚未来到。" : "每个日期一条曲线；所选日加粗，摘要以其余日期的同期均值为基准。";
            PointF mouse = MouseContent();
            if (new RectangleF(left - 8, top, right - left + 16, bottom - top + 24).Contains(mouse))
            {
                int h = Math.Max(0, Math.Min(23, (int)Math.Round((mouse.X - left) / (right - left) * 23)));
                using (Pen p = new Pen(Csub) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot }) g.DrawLine(p, px(h), top, px(h), bottom);
                detail = h.ToString("00") + ":00—" + (h + 1).ToString("00") + ":00 · " + lines.Count + " 条曲线";
                int shown = Math.Min(7, lines.Count);
                float boxW = 176, boxH = 28 + shown * 18;
                float boxX = mouse.X < (left + right) / 2 ? right - boxW - 10 : left + 10;
                float boxY = top + 10;
                PaintCardBase(g, boxX, boxY, boxW, boxH);
                AppText(g, h.ToString("00") + ":00 小时明细", _fSmall, Ctext, new RectangleF(boxX + 10, boxY + 6, boxW - 20, 18), false);
                for (int i = 0; i < shown; i++)
                {
                    using (SolidBrush b = new SolidBrush(lines[i].Color)) g.FillEllipse(b, boxX + 10, boxY + 31 + i * 18, 7, 7);
                    AppText(g, lines[i].Label, _fAxis, Csub, new RectangleF(boxX + 23, boxY + 25 + i * 18, 82, 18), false);
                    AppText(g, HourlyValue(lines[i].Values[h]), _fAxis, i == 0 ? Ctext : Csub, new RectangleF(boxX + 102, boxY + 25 + i * 18, 66, 18), true);
                }
            }
            // 说明行贴到卡片底边内侧:基准 cardBottom-26 = 468(旧版 482 已经溢出到卡外)。
            AppText(g, detail, _fSmall, Csub, new RectangleF(Cx + 18, cardBottom - 26f, Cw - 36, 22), false);

            double baselineSum = 0; int baselineCount = 0;
            for (int h = 0; h < 24; h++) if (!double.IsNaN(values[h]) && !double.IsNaN(baseline[h])) { baselineSum += baseline[h]; baselineCount++; }
            if (_hourlyTrendMetric >= 3)
            {
                sum = count == 0 ? double.NaN : sum / count;
                if (baselineCount > 0) baselineSum /= baselineCount;
            }
            double delta = lines.Count <= 1 || baselineCount == 0 ? double.NaN : sum - baselineSum;
            string deltaText = double.IsNaN(delta) ? "--" : (delta >= 0 ? "+" : "") + HourlyValue(delta);
            string percentText = double.IsNaN(delta) || baselineSum == 0 ? "--" : (delta >= 0 ? "+" : "") + (delta / baselineSum * 100).ToString("0.#") + "%";
            string baselineLabel = lines.Count == 2 ? lines[1].Label : "其余 " + (lines.Count - 1) + " 日同期均值";
            string[] labels = { _hourlyTrendMetric >= 3 ? "所选日小时均值" : "所选日合计", lines.Count == 1 ? "已过小时均值" : baselineLabel,
                lines.Count == 1 ? "最高小时量" : "相差数量", lines.Count == 1 ? "最忙时段" : "相差比例" };
            string[] numbers = { count == 0 ? "--" : HourlyValue(sum), lines.Count == 1 ? (completeCount == 0 ? "--" : HourlyValue(completeSum / completeCount)) : (baselineCount == 0 ? "--" : HourlyValue(baselineSum)),
                lines.Count == 1 ? (count == 0 ? "--" : HourlyValue(selectedMax)) : deltaText,
                lines.Count == 1 ? (peak < 0 ? "--" : peak.ToString("00") + ":00—" + (peak + 1).ToString("00") + ":00") : percentText };
            // 四张摘要卡等宽铺满整行:基准 Cw=832 时 tileW=196、summaryY=540、x=24+i*212,
            // 与旧版最左那张逐像素一致;标签画在卡内 +10(旧版 530 在卡顶 540 之上,就是那处叠字),
            // 数字在 +34,长串抬到 +30 并换小一号字,标签与数字之间始终留出净空。
            float tileW = (Cw - 3 * 16) / 4f;
            // 收口到 PageBottom:2K 下 cardBottom+46 会把小卡推到页脚分割线以下(穿模),
            // 基准窗口下则上移 28px,四张卡整体坐进内容区。
            float summaryY = Math.Min(cardBottom + 46f, PageBottom - 78f);
            for (int i = 0; i < 4; i++)
            {
                float x = Cx + i * (tileW + 16f);
                PaintCardBase(g, x, summaryY, tileW, 78);
                bool longValue = g.MeasureString(numbers[i], _fNum2).Width > tileW - 32f;
                AppText(g, labels[i], _fSmall, Csub, new RectangleF(x + 14, summaryY + 10f, tileW - 28f, 18), false);
                AppText(g, numbers[i], longValue ? _fH2 : _fNum2, Ctext,
                    new RectangleF(x + 14, summaryY + (longValue ? 30f : 34f), tileW - 28f, 28), false);
            }
            PaintHourlyMenu(g);
        }

        private void PaintHourlyMenu(Graphics g)
        {
            if (!_hourlyMenuOpen) return;
            RectangleF anchor = CalculateTrendFilterLayout(Cx, Cw, true).Compare;
            float w = anchor.Width, x = Math.Min(Cx + Cw - w, Math.Max(Cx, anchor.Left)), y = anchor.Bottom + 4f, rowH = 34, pad = 8;
            string[] labels = { "不对比", "昨天", "上周同日", "近 " + _hourlyCompareDays + " 天 · 多曲线", "本周 7 天 · 多曲线" };
            int[] ids = { 327, 328, 329, 330, 331 };
            int selected = _hourlyCompareMode;
            float h = pad * 2 + rowH * labels.Length;
            using (GraphicsPath shadow = RoundedRect(x + 3, y + 4, w, h, 12))
            using (SolidBrush shade = new SolidBrush(Color.FromArgb(70, Color.Black))) g.FillPath(shade, shadow);
            using (GraphicsPath panel = RoundedRect(x, y, w, h, 12))
            {
                using (SolidBrush fill = new SolidBrush(Ccard2)) g.FillPath(fill, panel);
                using (Pen edge = new Pen(Color.FromArgb(45, Ctext))) g.DrawPath(edge, panel);
            }
            _hourlyMenuRects.Clear();
            for (int i = 0; i < labels.Length; i++)
            {
                float ry = y + pad + i * rowH;
                RectangleF row = new RectangleF(x + 6, ry, w - 12, rowH - 2);
                bool hover = Hit(row, MouseContent());
                if (hover || selected == i)
                {
                    using (GraphicsPath path = RoundedRect(row.X, row.Y, row.Width, row.Height, 7))
                    using (SolidBrush fill = new SolidBrush(selected == i ? Color.FromArgb(30, Cblue) : Color.FromArgb(24, Ctext))) g.FillPath(fill, path);
                }
                if (selected == i) AppText(g, "✓", _fSmall, Cblue, new RectangleF(x + 12, ry + 7, 16, 18), false);
                AppText(g, labels[i], _fBody, selected == i ? Ctext : Csub, new RectangleF(x + 32, ry + 7, w - 44, 20), false);
                if (i == 3)
                {
                    // 先登记加减按钮，保证点击不会被整行命中抢走。
                    RectangleF minus = new RectangleF(x + w - 58, ry + 6, 20, 22);
                    RectangleF plus = new RectangleF(x + w - 24, ry + 6, 18, 22);
                    _chips.Add(minus); _chipIds.Add(332);
                    _chips.Add(plus); _chipIds.Add(333);
                    AppText(g, "−", _fBody, Csub, minus, false);
                    AppText(g, "+", _fBody, Csub, plus, false);
                }
                _hourlyMenuRects.Add(row);
                _chips.Add(row); _chipIds.Add(ids[i]);
            }
        }
        private void ExportHourlyTrend()
        {
            try
            {
                DateTime now = DateTime.Now;
                Color selectedColor = _hourlyTrendMetric == 2 ? Cpurple : _hourlyTrendMetric == 1 ? Cgreen : Cblue;
                List<HourlyLine> lines = BuildHourlyLines(now, selectedColor);
                string name = _hourlyTrendMetric == 3 ? "每活跃分钟击键" : _hourlyTrendMetric == 4 ? "每活跃分钟点击" :
                    _hourlyTrendMetric == 2 ? "活跃分钟" : _hourlyTrendMetric == 1 ? "点击次数" : "击键次数";
                StringBuilder csv = new StringBuilder("小时");
                for (int i = 0; i < lines.Count; i++) csv.Append(',').Append(lines[i].Day.ToString("yyyy-MM-dd")).Append(name);
                csv.AppendLine();
                for (int h = 0; h < 24; h++)
                {
                    csv.Append(h.ToString("00")).Append(":00");
                    for (int i = 0; i < lines.Count; i++) csv.Append(',').Append(double.IsNaN(lines[i].Values[h]) ? "" : lines[i].Values[h].ToString("0.###", CultureInfo.InvariantCulture));
                    csv.AppendLine();
                }
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "小时多曲线_" + _hourlyTrendDay.ToString("yyyyMMdd") + "_" + DateTime.Now.ToString("HHmmss_fff") + ".csv");
                File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));
                ThemeMessage.Show(this, "已导出：" + Environment.NewLine + path, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { ThemeMessage.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }
}
