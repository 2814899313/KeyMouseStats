using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>
/// 「时间洞察」里原「使用洞察」的两个子视图:单日时间轴(区间 / 强度轨道、分页明细、段长分档)
/// 与活跃日历(滚动 13 / 26 / 53 周)。同时验收:Insights(5) 别名归一到 Hours(2)、
/// 数字键 6 直达活跃日历、日历格下钻到单日时间轴。数据为 40 天合成作息,不碰用户数据。
/// </summary>
internal static class InsightsRender
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int _checks;

    private static void SetField(object target, string name, object value)
    {
        target.GetType().GetField(name, Private).SetValue(target, value);
    }

    private static object GetField(object target, string name)
    {
        return target.GetType().GetField(name, Private).GetValue(target);
    }

    private static object Call(object target, string name, params object[] args)
    {
        return target.GetType().GetMethod(name, Private).Invoke(target, args);
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _checks++;
    }

    private static void Main()
    {
        try { Run(); }
        catch (Exception error)
        {
            string path = Path.Combine(Path.GetTempPath(), "insights-render-error.txt");
            try { File.WriteAllText(path, error.ToString()); } catch { }
            Console.WriteLine("Insights render failed, see " + path);
            Console.WriteLine(error.GetBaseException().Message);
            Environment.ExitCode = 1;
        }
    }

    private static ActiveSession Period(DateTime day, int startHour, int startMinute, int endHour, int endMinute)
    {
        ActiveSession session = new ActiveSession();
        session.Start = day.AddHours(startHour).AddMinutes(startMinute);
        session.End = day.AddHours(endHour).AddMinutes(endMinute);
        session.Seconds = (session.End - session.Start).TotalSeconds;
        return session;
    }

    private static void Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "InsightsRender-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Store.DataDirectory = dir;
        RimeTextStats.PathOverride = Path.Combine(dir, "missing.csv");   // 数字键 7 切到字符页时不读真实 Rime 日志
        try
        {
            Store.History.Clear();
            Store.Total = new Counters();
            Random random = new Random(5);
            for (int back = 39; back >= 0; back--)
            {
                DateTime date = DateTime.Today.AddDays(-back);
                DayRecord day = new DayRecord();
                day.Date = date;
                int[] hours = { 9, 10, 11, 13, 14, 15, 16, 20, 21 };
                foreach (int h in hours)
                {
                    day.ActiveHours[h] = (40 + random.Next(0, 21)) * 60;
                    day.HourKeys[h] = 300 + random.Next(0, 200);
                    day.HourClicks[h] = 60 + random.Next(0, 40);
                }
                double active = 0;
                foreach (double seconds in day.ActiveHours) active += seconds;
                day.ActiveSeconds = active;
                day.IdleSeconds = (back == 0 ? 9000 : 7200) + random.Next(0, 900);
                day.Keys = (long)(active / 2);
                day.Sessions.Add(Period(date, 9, 0, 12, 10));
                day.Sessions.Add(Period(date, 13, 30, 18, 0));
                day.Sessions.Add(Period(date, 20, 0, 22, 15));
                if (back == 0) day.Sessions.Add(Period(date, 22, 30, 22, 50));
                day.IdlePeriods.Add(Period(date, 12, 15, 13, 25));
                day.IdlePeriods.Add(Period(date, 18, 10, 19, 55));
                day.IdlePeriods.Add(Period(date, 22, 20, 23, 40));
                Store.History[day.Date] = day;
                Store.Total.Keys += day.Keys;
            }
            Store.RollDay(DateTime.Today);

            // 活跃日历三档统一由 StatsTimeRangeResolver 的滚动周窗口解析。
            Check(Dashboard.CalendarSpans.Length == 3, "活跃日历三档跨度");
            int[] weeks = { 13, 26, 53 };
            for (int i = 0; i < 3; i++)
            {
                StatsDateRange span = StatsTimeRangeResolver.Resolve(Dashboard.CalendarSpans[i], DateTime.Today);
                Check(span.DayCount == weeks[i] * 7 && span.IncludesToday, "滚动 " + weeks[i] + " 周含今天且整周数");
            }

            using (Dashboard form = new Dashboard())
            {
                typeof(Dashboard).GetMethod("OnLoad", Private).Invoke(form, new object[] { EventArgs.Empty });
                SetField(form, "_s", 1f);
                form.ClientSize = new Size(1072, 724);
                Type tabType = typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic);

                // ---- 历史别名:Insights(5) 进入时一律归一到 Hours(2) ----
                Call(form, "NavigateTo", Enum.ToObject(tabType, 5), -1);
                Check(Convert.ToInt32(GetField(form, "_tab")) == 2, "Insights 别名归一到时间洞察");
                SetField(form, "_tab", Enum.ToObject(tabType, 5));
                Render(form, "insights-alias", 1f);
                Check(Convert.ToInt32(GetField(form, "_tab")) == 2, "直接写入别名后绘制仍按时间洞察");

                // ---- 数字键 6 → 时间洞察 · 活跃日历;3 → 时间洞察(保留当前子视图) ----
                SetField(form, "_tab", Enum.ToObject(tabType, 0));
                Call(form, "OnKeyDown", new KeyEventArgs(Keys.D6));
                Check(Convert.ToInt32(GetField(form, "_tab")) == 2 && (int)GetField(form, "_hourView") == Dashboard.RhythmViewCalendar, "数字键 6 直达活跃日历");
                Call(form, "OnKeyDown", new KeyEventArgs(Keys.D1));
                Call(form, "OnKeyDown", new KeyEventArgs(Keys.D3));
                Check(Convert.ToInt32(GetField(form, "_tab")) == 2 && (int)GetField(form, "_hourView") == Dashboard.RhythmViewCalendar, "数字键 3 回到时间洞察并保留子视图");
                Call(form, "OnKeyDown", new KeyEventArgs(Keys.D7));
                Check(Convert.ToInt32(GetField(form, "_tab")) == 6, "数字键 7 仍是字符内容");
                Call(form, "OnKeyDown", new KeyEventArgs(Keys.D8));
                Check(Convert.ToInt32(GetField(form, "_tab")) == 7, "数字键 8 仍是日报");
                Call(form, "OnKeyDown", new KeyEventArgs(Keys.D9));
                Check(Convert.ToInt32(GetField(form, "_tab")) == 8, "数字键 9 仍是点击热区");
                Call(form, "OnKeyDown", new KeyEventArgs(Keys.D6));
                SetField(form, "_insightDay", DateTime.Today);

                // ---- 活跃日历:三档跨度胶囊 ----
                string[] spanNames = { "3m", "half", "year" };
                for (int i = 0; i < 3; i++)
                {
                    Call(form, "ApplyChip", Dashboard.RhythmCalendarSpanChipBase + i);
                    Check((int)GetField(form, "_calendarSpan") == i, "日历跨度胶囊 " + i);
                    Render(form, "insights-calendar-" + spanNames[i], 1f);
                    DateTime first = (DateTime)GetField(form, "_insightCalendarFirst");
                    DateTime last = (DateTime)GetField(form, "_insightCalendarLast");
                    Check(last == DateTime.Today && (last - first).TotalDays + 1 == weeks[i] * 7, "日历几何覆盖 " + weeks[i] + " 周");
                    Check(((string)Call(form, "RhythmFooterHint")).Contains("近" + weeks[i] + "周"), "页脚说明当前跨度");
                }
                Call(form, "ApplyChip", Dashboard.RhythmCalendarMetricChipBase + 1);
                Check((int)GetField(form, "_calendarMetric") == 1, "日历指标切到击键");
                Render(form, "insights-calendar-keys", 1f);
                Call(form, "ApplyChip", Dashboard.RhythmCalendarMetricChipBase);
                Call(form, "ApplyChip", Dashboard.RhythmCalendarSpanChipBase);
                Render(form, "insights-calendar-3m", 1f);
                Render(form, "insights-calendar-150", 1.5f);
                SetField(form, "_s", 1f);
                Render(form, "insights-calendar-3m", 1f);

                // ---- 日历格下钻:点 3 天前那一格 → 单日时间轴且日期定位 ----
                DateTime target = DateTime.Today.AddDays(-3);
                DateTime monday = (DateTime)GetField(form, "_insightCalendarMonday");
                float x = (float)GetField(form, "_insightCalendarX"), y = (float)GetField(form, "_insightCalendarY");
                float pitch = (float)GetField(form, "_insightCalendarCell") + (float)GetField(form, "_insightCalendarGap");
                int offset = (int)(target - monday).TotalDays;
                Call(form, "OnMouseClick", new MouseEventArgs(MouseButtons.Left, 1,
                    (int)(x + offset / 7 * pitch + 176 + 3), (int)(y + offset % 7 * pitch + 64 + 3), 0));
                Check((int)GetField(form, "_hourView") == Dashboard.RhythmViewTimeline, "日历下钻切到单日时间轴");
                Check((DateTime)GetField(form, "_insightDay") == target, "日历下钻定位到被点的日期");

                // ---- 单日时间轴:区间轨道 / 三种强度轨道 / 明细翻页 ----
                SetField(form, "_insightDay", DateTime.Today);
                Call(form, "ApplyChip", Dashboard.RhythmTrackModeChipBase);
                Render(form, "insights-timeline", 1f);
                Render(form, "insights-timeline-150", 1.5f);
                SetField(form, "_s", 1f);
                List<RectangleF> bars = (List<RectangleF>)GetField(form, "_segmentBars");
                string[] trackNames = { "keys", "clicks", "length" };
                for (int mode = 1; mode <= 3; mode++)
                {
                    Call(form, "ApplyChip", Dashboard.RhythmTrackModeChipBase + mode);
                    Check((int)GetField(form, "_trackMode") == mode, "轨道模式胶囊 " + mode);
                    Render(form, "insights-timeline-" + trackNames[mode - 1], 1f);
                    Check(bars.Count == 4, "强度轨道按段登记命中区(模式 " + mode + ")");
                }
                SetField(form, "_hover", 1);
                Render(form, "insights-timeline-hover", 1f);
                Check(((string)GetField(form, "_hoverDetail")).StartsWith("连续段"), "强度柱悬停写入明细");
                SetField(form, "_hover", -1);
                Call(form, "ApplyChip", Dashboard.RhythmTrackModeChipBase);
                Render(form, "insights-timeline-nopage", 1f);
                RhythmTimelineLayout timelineLayout = (RhythmTimelineLayout)GetField(form, "_insightLayout");
                Check(timelineLayout.MaxScroll == 0f, "单日时间轴不滚动");
                Check(!timelineLayout.ShowSessions && timelineLayout.SessionRows == 0, "活跃段明细分页已移除");
                Check(!timelineLayout.ShowSessions, "1072×724 明细卡降级为一行摘要");
                Call(form, "ApplyChip", Dashboard.RhythmDayChipBase);
                Check((DateTime)GetField(form, "_insightDay") == DateTime.Today.AddDays(-1), "前一天");
                Render(form, "insights-timeline-yesterday", 1f);
                Call(form, "ApplyChip", Dashboard.RhythmDayChipBase + 1);
                Check((DateTime)GetField(form, "_insightDay") == DateTime.Today, "回今天");

                // ---- 段长分档:1072×724 基准与 2560×1440@150% 下标签与次数零碰撞 ----
                VerifySegmentBins(form, new Size(1600, 954), 1f, "insights-bins-1600");
                VerifySegmentBins(form, new Size(2560, 1440), 1.5f, "insights-bins-2560-150");
                form.ClientSize = new Size(1072, 724);
                SetField(form, "_s", 1f);

                // ---- 作息矩阵 · 按具体日期:点一行下钻到那一天 ----
                Call(form, "ApplyChip", Dashboard.RhythmViewChipBase + Dashboard.RhythmViewMatrix);
                Call(form, "ApplyChip", Dashboard.RhythmMatrixModeChipBase + 1);
                Render(form, "insights-week", 1f);
                RectangleF card = (RectangleF)Call(form, "HourChartRect");
                float top = card.Y + 70f, bottom = card.Bottom - 30f, row = (bottom - top) / 7f;
                Call(form, "OnMouseClick", new MouseEventArgs(MouseButtons.Left, 1,
                    (int)(card.X + 140 + 176), (int)(top + row * 5.5f + 64), 0));
                Check((int)GetField(form, "_hourView") == Dashboard.RhythmViewTimeline
                    && (DateTime)GetField(form, "_insightDay") == DateTime.Today.AddDays(-1), "按日期矩阵第 6 行下钻到昨天");
                Call(form, "ApplyChip", Dashboard.RhythmMatrixModeChipBase);

                typeof(Dashboard).GetMethod("OnFormClosed", Private).Invoke(form, new object[] { new FormClosedEventArgs(CloseReason.None) });
            }
            Console.WriteLine("Insights render: " + _checks + " checks, previews/insights-*.png written");
        }
        finally
        {
            RimeTextStats.PathOverride = null;
            try { foreach (string file in Directory.GetFiles(dir)) File.Delete(file); Directory.Delete(dir); } catch { }
        }
    }

    /// <summary>
    /// 段长分档四格:上行标签、中行次数、底部进度条三行竖向排布,行与行之间留白且互不相交;
    /// 文字与进度条都在格子内边距里;标签不被截断(完整或紧凑文案能放下),两种典型尺寸下都用完整文案。
    /// </summary>
    private static void VerifySegmentBins(Dashboard form, Size client, float scale, string name)
    {
        form.ClientSize = client;
        Size actual = form.ClientSize;
        SetField(form, "_hourView", Dashboard.RhythmViewTimeline);
        SetField(form, "_trackMode", 0);
        SetField(form, "_insightDay", DateTime.Today);
        Render(form, name, actual, scale);
        List<RectangleF> cells = (List<RectangleF>)GetField(form, "_segmentBinCellRects");
        List<RectangleF> labels = (List<RectangleF>)GetField(form, "_segmentBinLabelRects");
        List<RectangleF> values = (List<RectangleF>)GetField(form, "_segmentBinValueRects");
        List<RectangleF> barsRects = (List<RectangleF>)GetField(form, "_segmentBinBarRects");
        List<string> texts = (List<string>)GetField(form, "_segmentBinLabels");
        if (cells.Count == 0)
        {
            // 完整档右侧现在是纵向段长条；水平四格仍要单独验证标签/次数/进度条不碰撞。
            using (Bitmap probe = new Bitmap(640, 320))
            using (Graphics probeGraphics = Graphics.FromImage(probe))
                Call(form, "PaintSegmentBins", probeGraphics, 40f, 60f, 560f, new[] { 4, 3, 2, 1 }, 10);
        }
        string tag = actual.Width + "x" + actual.Height + "@" + scale;
        Check(cells.Count == 4 && labels.Count == 4 && values.Count == 4 && barsRects.Count == 4 && texts.Count == 4, "段长分档四格都登记了文字边界: " + tag);
        using (Bitmap probe = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(probe))
        using (Font axis = new Font("Segoe UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel))
        using (Font bold = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (StringFormat measure = new StringFormat(StringFormat.GenericTypographic))
        {
            measure.FormatFlags |= StringFormatFlags.NoWrap;
            for (int i = 0; i < 4; i++)
            {
                RectangleF cell = cells[i], label = labels[i], value = values[i], bar = barsRects[i];
                Check(label.Bottom + 2f <= value.Top + 0.01f && value.Bottom + 2f <= bar.Top + 0.01f,
                    "分档 " + i + " 标签 / 次数 / 进度条竖向互不相交且留白: " + tag);
                Check(label.Top >= cell.Top + 5f && bar.Bottom <= cell.Bottom - 4f, "分档 " + i + " 上下留出内边距: " + tag);
                Check(label.Left >= cell.Left + 6f && label.Right <= cell.Right - 6f && value.Right <= cell.Right - 6f,
                    "分档 " + i + " 文字留在格子左右内边距里: " + tag);
                bool full = texts[i] == ReportDesign.SegmentBinNames[i];
                Check(full || texts[i] == Dashboard.SegmentBinCompactNames[i], "分档 " + i + " 只用完整或紧凑两种文案: " + tag);
                float needed = g.MeasureString(texts[i], axis, PointF.Empty, measure).Width;
                Check(label.Width + 0.5f >= needed, "分档 " + i + " 标签「" + texts[i] + "」没有被截断: " + tag);
                Check(label.Height >= axis.GetHeight(g), "分档 " + i + " 标签行高容得下一整行文字(否则 GDI+ 会整行不画): " + tag);
                SizeF count = g.MeasureString("99 次", bold, PointF.Empty, measure);
                Check(value.Width >= count.Width && value.Height >= bold.GetHeight(g), "分档 " + i + " 两位数次数也放得下: " + tag);
                Check(full, "典型尺寸下分档 " + i + " 使用完整文案: " + tag);
            }
        }
    }

    private static void Render(Dashboard form, string name, float scale)
    {
        Render(form, name, new Size((int)(1072 * scale), (int)(724 * scale)), scale);
    }

    private static void Render(Dashboard form, string name, Size size, float scale)
    {
        SetField(form, "_s", scale);
        using (Bitmap bitmap = new Bitmap(size.Width, size.Height))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            typeof(Dashboard).GetMethod("OnPaint", Private).Invoke(form,
                new object[] { new PaintEventArgs(graphics, new Rectangle(Point.Empty, bitmap.Size)) });
            bitmap.Save(Path.Combine(OutputDirectory(), name + ".png"), ImageFormat.Png);
        }
    }

    private static string OutputDirectory()
    {
        string output = Environment.GetEnvironmentVariable("CLICKHEAT_PREVIEW_DIR");
        if (string.IsNullOrEmpty(output)) output = "previews";
        Directory.CreateDirectory(output);
        return output;
    }
}
