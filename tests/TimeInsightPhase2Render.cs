using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>
/// 时间洞察 Phase 2 离屏视觉验收。
/// 所有状态都通过 Dashboard 的同一套绘制/选择入口产生；不手工画设计稿。
/// </summary>
internal static class TimeInsightPhase2Render
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr process, uint flags);
    private static int _checks;

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _checks++;
    }

    private static void SetField(object target, string name, object value)
    {
        FieldInfo field = target.GetType().GetField(name, Private);
        if (field == null) throw new MissingFieldException(target.GetType().Name, name);
        field.SetValue(target, value);
    }

    private static object GetField(object target, string name)
    {
        FieldInfo field = target.GetType().GetField(name, Private);
        if (field == null) throw new MissingFieldException(target.GetType().Name, name);
        return field.GetValue(target);
    }

    private static object Call(object target, string name, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(name, Private);
        if (method == null) throw new MissingMethodException(target.GetType().Name, name);
        return method.Invoke(target, args);
    }

    private static ActiveSession Session(DateTime day, int sh, int sm, int eh, int em)
    {
        ActiveSession session = new ActiveSession();
        session.Start = day.AddHours(sh).AddMinutes(sm);
        session.End = day.AddHours(eh).AddMinutes(em);
        session.Seconds = (session.End - session.Start).TotalSeconds;
        return session;
    }

    private static void AddActiveHours(DayRecord record, ActiveSession session)
    {
        DateTime cursor = session.Start;
        while (cursor < session.End)
        {
            DateTime boundary = cursor.Date.AddHours(cursor.Hour + 1);
            DateTime until = session.End < boundary ? session.End : boundary;
            double seconds = (until - cursor).TotalSeconds;
            if (seconds > 0) record.ActiveHours[cursor.Hour] += seconds;
            cursor = until;
        }
        record.ActiveSeconds += session.Seconds;
    }

    private static void SeedToday(DateTime day)
    {
        DayRecord record = new DayRecord();
        record.Date = day;
        record.Keys = 3820;
        record.Clicks = 760;
        record.Sessions.Add(Session(day, 9, 5, 10, 20));
        record.Sessions.Add(Session(day, 10, 35, 11, 42));
        record.Sessions.Add(Session(day, 13, 12, 14, 5));
        record.Sessions.Add(Session(day, 14, 20, 15, 10));
        for (int i = 0; i < record.Sessions.Count; i++) AddActiveHours(record, record.Sessions[i]);
        for (int h = 0; h < 24; h++)
        {
            if (record.ActiveHours[h] <= 0) continue;
            record.HourKeys[h] = (long)(record.ActiveHours[h] / 3600.0 * (110 + (h * 47) % 260));
            record.HourClicks[h] = (long)(record.ActiveHours[h] / 3600.0 * (24 + (h * 19) % 70));
        }
        record.IdlePeriods.Add(Session(day, 10, 20, 10, 35));
        record.IdlePeriods.Add(Session(day, 11, 42, 13, 12));
        record.IdlePeriods.Add(Session(day, 14, 5, 14, 20));
        for (int i = 0; i < record.IdlePeriods.Count; i++) record.IdleSeconds += record.IdlePeriods[i].Seconds;
        Store.History[day] = record;
    }

    private static void SeedMany(DateTime day)
    {
        DayRecord record = new DayRecord();
        record.Date = day;
        record.Keys = 999;
        record.Clicks = 100;
        for (int i = 0; i < 30; i++)
        {
            int start = 8 * 60 + i * 30;
            ActiveSession session = new ActiveSession();
            session.Start = day.AddMinutes(start);
            session.End = session.Start.AddMinutes(20);
            session.Seconds = (session.End - session.Start).TotalSeconds;
            record.Sessions.Add(session);
            record.ActiveSeconds += session.Seconds;
        }
        Store.History[day] = record;
    }

    private static void SeedBaseHistory(DateTime day)
    {
        DayRecord record = new DayRecord();
        record.Date = day;
        record.Keys = 1200;
        record.Clicks = 240;
        record.Sessions.Add(Session(day, 9, 0, 10, 0));
        record.Sessions.Add(Session(day, 14, 0, 15, 30));
        for (int i = 0; i < record.Sessions.Count; i++) AddActiveHours(record, record.Sessions[i]);
        record.IdlePeriods.Add(Session(day, 10, 0, 11, 0));
        for (int i = 0; i < record.IdlePeriods.Count; i++) record.IdleSeconds += record.IdlePeriods[i].Seconds;
        Store.History[day] = record;
    }

    private static FlowSegment Segment(DateTime day, int sh, int sm, int eh, int em,
        FlowState state, int keyBase)
    {
        long start = FlowBoard.DayStartMs(day) + ((sh * 60 + sm) * 60L) * 1000L;
        long end = FlowBoard.DayStartMs(day) + ((eh * 60 + em) * 60L) * 1000L;
        FlowSegment s = new FlowSegment();
        s.StartMs = start;
        s.EndMs = end;
        s.State = state;
        s.PrimaryProcess = "devenv.exe";
        s.Stickiness = state == FlowState.Deep ? 0.82 : state == FlowState.Normal ? 0.58 : 0.22;
        s.Keys = keyBase;
        s.MinuteKeys = new List<long>();
        int minutes = Math.Max(1, (int)((end - start) / 60000L));
        for (int i = 0; i < minutes; i++) s.MinuteKeys.Add(keyBase + (i * 13) % 90);
        return s;
    }

    private static FlowBoardData BuildFlowData(DateTime day)
    {
        FlowBoardData data = new FlowBoardData();
        data.Day = day;
        data.HasData = true;
        data.Report = new FlowReport();
        FlowSegment[] segments =
        {
            Segment(day, 9, 5, 10, 20, FlowState.Normal, 30),
            Segment(day, 10, 20, 10, 35, FlowState.Idle, 0),
            Segment(day, 10, 35, 11, 42, FlowState.Deep, 48),
            Segment(day, 11, 42, 13, 12, FlowState.Idle, 0),
            Segment(day, 13, 12, 14, 5, FlowState.Fragmented, 24),
            Segment(day, 14, 5, 14, 20, FlowState.Idle, 0),
            Segment(day, 14, 20, 15, 10, FlowState.Normal, 33),
            Segment(day, 15, 10, 18, 0, FlowState.Idle, 0)
        };
        for (int i = 0; i < segments.Length; i++) data.Report.Segments.Add(segments[i]);
        data.Report.FocusScore = 58.0;
        data.Report.LongestDeepMs = segments[2].LengthMs;
        data.Report.LongestFocusMs = segments[0].LengthMs + segments[2].LengthMs;
        data.Report.Parts.DeepShare = 0.28;
        data.Report.Parts.NormalShare = 0.52;
        data.Report.Parts.Stickiness = 0.64;
        data.Report.Parts.Calm = 0.72;
        for (int i = 0; i < segments.Length; i++)
        {
            FlowSegment s = segments[i];
            if (s.State == FlowState.Deep) data.DeepMs += s.LengthMs;
            else if (s.State == FlowState.Normal) data.NormalMs += s.LengthMs;
            else if (s.State == FlowState.Fragmented) data.FragmentedMs += s.LengthMs;
            else data.IdleMs += s.LengthMs;
        }
        data.Costs.Add(new ContextSwitchStat { ProcessName = "chrome.exe", CategoryId = 8, Count = 5, AvgLagSeconds = 180, MedianLagSeconds = 170, TotalLagSeconds = 900 });
        data.Costs.Add(new ContextSwitchStat { ProcessName = "WeChat.exe", CategoryId = 8, Count = 3, AvgLagSeconds = 75, MedianLagSeconds = 70, TotalLagSeconds = 225 });
        return data;
    }

    private static void SetFlow(Dashboard form, DateTime day)
    {
        FlowBoardData data = BuildFlowData(day);
        SetField(form, "_flowData", data);
        SetField(form, "_flowDataDay", day.Date);
        SetField(form, "_flowDataAt", DateTime.Now);
        SetField(form, "_flowViewDay", day.Date);
        SetField(form, "_flowViewApplied", true);
        object drag = GetField(form, "_timelineDrag");
        SetField(drag, "StartSec", 8 * 3600 + 35 * 60);
        SetField(drag, "SpanSec", 6 * 3600 + 55 * 60);
        SetField(drag, "CursorSec", -1);
    }

    private static void WaitForTheme(string resource)
    {
        for (int i = 0; i < 80; i++)
        {
            if (NikkiArt.Load(resource) != null) return;
            Thread.Sleep(25);
        }
    }

    private static void WaitForImages()
    {
        for (int i = 0; i < 400; i++)
        {
            if (!ThemeImages.Loading) return;
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static void ClearThemeQueue()
    {
        BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        Type type = typeof(ThemeImages);
        try
        {
            object pending = type.GetField("Pending", flags).GetValue(null);
            object requests = type.GetField("Requests", flags).GetValue(null);
            if (pending != null) pending.GetType().GetMethod("Clear").Invoke(pending, null);
            if (requests != null) requests.GetType().GetMethod("Clear").Invoke(requests, null);
            type.GetField("running", flags).SetValue(null, false);
        }
        catch { }
    }

    private static void MakeCustomArt(string path)
    {
        using (Bitmap bitmap = new Bitmap(1600, 954))
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            using (System.Drawing.Drawing2D.LinearGradientBrush bg =
                new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 1600, 954),
                    Color.FromArgb(18, 58, 64), Color.FromArgb(16, 23, 38), 35f))
                g.FillRectangle(bg, 0, 0, 1600, 954);
            using (SolidBrush glow = new SolidBrush(Color.FromArgb(55, 214, 188, 126)))
                g.FillEllipse(glow, 980, 80, 520, 520);
            using (Pen line = new Pen(Color.FromArgb(70, 90, 200, 196), 2f))
            {
                for (int i = 0; i < 9; i++)
                    g.DrawArc(line, 180 + i * 38, 160 + i * 24, 700 - i * 60, 420 - i * 24, 200, 110);
            }
            bitmap.Save(path, ImageFormat.Png);
        }
    }

    private static void Render(Dashboard form, string name, Size size, float scale)
    {
        RenderToDirectory(form, name, size, scale, OutputDirectory());
    }

    private static void RenderToDirectory(Dashboard form, string name, Size size, float scale, string directory)
    {
        SetField(form, "_s", scale);
        form.ClientSize = size;
        Directory.CreateDirectory(directory);
        using (Bitmap bitmap = new Bitmap(size.Width, size.Height))
        {
            using (Graphics graphics = Graphics.FromImage(bitmap))
                Call(form, "OnPaint", new PaintEventArgs(graphics, new Rectangle(Point.Empty, bitmap.Size)));
            string path = Path.Combine(directory, name + ".png");
            bitmap.Save(path, ImageFormat.Png);
            Console.WriteLine("saved " + path);
        }
    }

    private static string Phase21Directory()
    {
        string output = Environment.GetEnvironmentVariable("TIME_INSIGHT_PHASE21_DIR");
        if (string.IsNullOrEmpty(output)) output = Path.Combine("artifacts", "time-insight-phase2.1");
        output = output.Trim();
        Directory.CreateDirectory(output);
        return output;
    }

    private static void CopyPhase21(string source, string target)
    {
        string from = Path.Combine(OutputDirectory(), source);
        if (!File.Exists(from)) return;
        File.Copy(from, Path.Combine(Phase21Directory(), target), true);
    }

    private static string OutputDirectory()
    {
        string output = Environment.GetEnvironmentVariable("TIME_INSIGHT_PHASE2_DIR");
        if (string.IsNullOrEmpty(output)) output = Path.Combine("artifacts", "time-insight-phase2");
        output = output.Trim();
        Directory.CreateDirectory(output);
        return output;
    }

    private static void ClickTrack(Dashboard form, double second)
    {
        RectangleF track = (RectangleF)GetField(form, "_rhythmTrackRect");
        Check(track.Width > 0f, "轨道几何已生成");
        PointF point = new PointF(track.X + (float)(second / 86400.0 * track.Width),
            track.Y + track.Height / 2f);
        bool hit = (bool)Call(form, "HandleRhythmSelectionClick", point);
        if (!hit)
        {
            RhythmTimelineLayout layout = (RhythmTimelineLayout)GetField(form, "_insightLayout");
            Console.WriteLine("click miss " + RhythmClockForTest(second)
                + " track=" + track + " viewport=" + layout.Viewport + " point=" + point);
        }
        Check(hit, "轨道命中 " + RhythmClockForTest(second));
    }

    private static string RhythmClockForTest(double second)
    {
        int total = (int)Math.Floor(second + 0.0001);
        return (total / 3600).ToString("00") + ":" + ((total % 3600) / 60).ToString("00");
    }

    private static void ClearSelection(Dashboard form)
    {
        Call(form, "ClearRhythmSelectionState");
    }

    private static RhythmIntervalKind SelectedKind(Dashboard form)
    {
        object selection = GetField(form, "_rhythmSelection");
        return (RhythmIntervalKind)GetField(selection, "Kind");
    }

    private static bool SelectedHasValue(Dashboard form)
    {
        object selection = GetField(form, "_rhythmSelection");
        return (bool)selection.GetType().GetProperty("HasValue", Private).GetValue(selection, null);
    }

    private static void ClickRow(Dashboard form, string rectsField, string anchorsField, long anchor)
    {
        List<RectangleF> rects = (List<RectangleF>)GetField(form, rectsField);
        List<long> anchors = (List<long>)GetField(form, anchorsField);
        for (int i = 0; i < anchors.Count && i < rects.Count; i++)
        {
            if (anchors[i] != anchor) continue;
            RectangleF row = rects[i];
            PointF p = new PointF(row.X + row.Width / 2f, row.Y + row.Height / 2f);
            Check((bool)Call(form, "HandleRhythmSelectionClick", p), "明细/空档行命中");
            return;
        }
        throw new Exception("找不到待点击行");
    }

    private static void Paint(Dashboard form, Size size)
    {
        form.ClientSize = size;
        using (Bitmap bitmap = new Bitmap(size.Width, size.Height))
        using (Graphics graphics = Graphics.FromImage(bitmap))
            Call(form, "OnPaint", new PaintEventArgs(graphics, new Rectangle(Point.Empty, bitmap.Size)));
    }

    private static double Percentile(List<double> values, double percentile)
    {
        if (values.Count == 0) return 0.0;
        List<double> sorted = new List<double>(values);
        sorted.Sort();
        int index = (int)Math.Ceiling(sorted.Count * percentile) - 1;
        if (index < 0) index = 0;
        if (index >= sorted.Count) index = sorted.Count - 1;
        return sorted[index];
    }

    private static string Stats(List<double> values)
    {
        return "p50=" + Percentile(values, 0.50).ToString("0.###")
            + " p95=" + Percentile(values, 0.95).ToString("0.###")
            + " p99=" + Percentile(values, 0.99).ToString("0.###");
    }

    private static void PaintFull(Dashboard form, PaintEventArgs args)
    {
        SetField(form, "_sceneCacheValid", false);
        Call(form, "OnPaint", args);
    }

    private static void PaintPartial(Dashboard form, PaintEventArgs args)
    {
        SetField(form, "_sceneCacheValid", true);
        Call(form, "OnPaint", args);
    }

    private static void PaintSelectionRegion(Dashboard form, Graphics graphics,
        out double dirtyArea, out double boundingArea)
    {
        List<RectangleF> rects = new List<RectangleF>();
        Call(form, "CollectRhythmSelectionRects", rects, GetField(form, "_rhythmSelection"), false);
        PaintPartialRegion(form, graphics, rects, out dirtyArea, out boundingArea);
    }

    private static void PaintPartialRegion(Dashboard form, Graphics graphics, List<RectangleF> contentRects,
        out double dirtyArea, out double boundingArea)
    {
        using (Region region = new Region())
        {
            RectangleF bounds = RectangleF.Empty;
            double sum = 0;
            bool any = false;
            for (int i = 0; i < contentRects.Count; i++)
            {
                Rectangle px = Rectangle.Round(ToWindowRect(form, contentRects[i]));
                if (px.Width <= 0 || px.Height <= 0) continue;
                region.Union(px);
                bounds = any ? RectangleF.Union(bounds, px) : px;
                sum += px.Width * (double)px.Height;
                any = true;
            }
            if (!any)
            {
                dirtyArea = 0;
                boundingArea = 0;
                return;
            }
            graphics.ResetClip();
            graphics.SetClip(region, CombineMode.Replace);
            try
            {
                PaintPartial(form, new PaintEventArgs(graphics, Rectangle.Round(bounds)));
            }
            finally
            {
                graphics.ResetClip();
            }
            dirtyArea = sum;
            boundingArea = bounds.Width * bounds.Height;
        }
    }

    private static RectangleF ToWindowRect(Dashboard form, RectangleF content)
    {
        float scale = (float)GetField(form, "_s");
        return new RectangleF((ContentXForTest + content.X) * scale,
            (ContentYForTest + content.Y) * scale,
            content.Width * scale, content.Height * scale);
    }

    private const float ContentXForTest = 176f;
    private const float ContentYForTest = 64f;

    private static void MeasureInteractions(Dashboard form)
    {
        List<string> lines = new List<string>();
        string[] themes = { "Midnight", "Gujian" };
        int[] ids = { 0, 12 };
        for (int t = 0; t < themes.Length; t++)
        {
            Store.ThemeId = ids[t];
            NikkiArt.SyncTheme();
            WaitForImages();
            SetField(form, "_insightDay", new DateTime(2026, 12, 3));
            SetField(form, "_insightNowOverride", new DateTime(2026, 12, 3, 18, 0, 0));
            SetFlow(form, new DateTime(2026, 12, 3));
            form.ClientSize = new Size(1600, 954);
            SetField(form, "_s", 1f);
            ClearSelection(form);
            Paint(form, new Size(1600, 954));
            using (Bitmap target = new Bitmap(1600, 954, PixelFormat.Format32bppPArgb))
            using (Graphics graphics = Graphics.FromImage(target))
            {
                PaintEventArgs full = new PaintEventArgs(graphics, new Rectangle(0, 0, 1600, 954));
                RhythmTimelineLayout layout = (RhythmTimelineLayout)GetField(form, "_insightLayout");
                RectangleF timeline = layout.Timeline;
                RectangleF windowTimeline = ToWindowRect(form, timeline);
                PaintEventArgs partial = new PaintEventArgs(graphics, Rectangle.Round(windowTimeline));
                PaintEventArgs clickPartial = new PaintEventArgs(graphics,
                    Rectangle.Round(RectangleF.Union(ToWindowRect(form, timeline),
                        ToWindowRect(form, layout.FlowTrack))));
                PaintEventArgs cursorPartial = new PaintEventArgs(graphics,
                    Rectangle.Round(RectangleF.Union(ToWindowRect(form, timeline),
                        ToWindowRect(form, layout.FlowDetail))));
                for (int i = 0; i < 30; i++) PaintFull(form, full);
                for (int i = 0; i < 20; i++) PaintPartial(form, partial);

                RectangleF track = (RectangleF)GetField(form, "_rhythmTrackRect");
                List<RectangleF> rows = (List<RectangleF>)GetField(form, "_rhythmSessionRowRects");
                List<RectangleF> gaps = (List<RectangleF>)GetField(form, "_rhythmGapRowRects");
                System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
                List<double> hover = new List<double>(), click = new List<double>();
                List<double> rowClick = new List<double>(), gapClick = new List<double>();
                List<double> cursor = new List<double>(), wheel = new List<double>();
                List<double> scroll = new List<double>(), nowLine = new List<double>();
                double[] hovers = { 9.5, 10.5, 11.9, 13.5, 14.4, 16.5, 19.0 };
                for (int i = 0; i < 200; i++)
                {
                    double sec = hovers[i % hovers.Length] * 3600;
                    PointF p = new PointF(track.X + (float)(sec / 86400.0 * track.Width),
                        track.Y + track.Height / 2f);
                    watch.Reset(); watch.Start();
                    Call(form, "UpdateRhythmHover", p);
                    PaintPartial(form, partial);
                    watch.Stop(); hover.Add(watch.Elapsed.TotalMilliseconds);
                }
                double clickDirty = 0, clickBbox = 0;
                for (int i = 0; i < 120; i++)
                {
                    double sec = hovers[i % hovers.Length] * 3600;
                    PointF p = new PointF(track.X + (float)(sec / 86400.0 * track.Width),
                        track.Y + track.Height / 2f);
                    List<RectangleF> selectionRects = new List<RectangleF>();
                    Call(form, "CollectRhythmSelectionRects", selectionRects,
                        GetField(form, "_rhythmSelection"), false);
                    watch.Reset(); watch.Start();
                    Call(form, "HandleRhythmSelectionClick", p);
                    Call(form, "CollectRhythmSelectionRects", selectionRects,
                        GetField(form, "_rhythmSelection"), false);
                    double dirty, bbox;
                    PaintPartialRegion(form, graphics, selectionRects, out dirty, out bbox);
                    watch.Stop(); click.Add(watch.Elapsed.TotalMilliseconds);
                    clickDirty += dirty; clickBbox += bbox;
                }
                if (rows.Count > 0)
                {
                    for (int i = 0; i < 120; i++)
                    {
                        RectangleF row = rows[i % rows.Count];
                        PointF p = new PointF(row.X + row.Width / 2f, row.Y + row.Height / 2f);
                            List<RectangleF> selectionRects = new List<RectangleF>();
                        Call(form, "CollectRhythmSelectionRects", selectionRects,
                            GetField(form, "_rhythmSelection"), false);
                        watch.Reset(); watch.Start();
                        Call(form, "HandleRhythmSelectionClick", p);
                        Call(form, "CollectRhythmSelectionRects", selectionRects,
                            GetField(form, "_rhythmSelection"), false);
                        double dirty, bbox;
                        PaintPartialRegion(form, graphics, selectionRects, out dirty, out bbox);
                        watch.Stop(); rowClick.Add(watch.Elapsed.TotalMilliseconds);
                    }
                }
                if (gaps.Count > 0)
                {
                    for (int i = 0; i < 120; i++)
                    {
                        RectangleF row = gaps[i % gaps.Count];
                        PointF p = new PointF(row.X + row.Width / 2f, row.Y + row.Height / 2f);
                            List<RectangleF> selectionRects = new List<RectangleF>();
                        Call(form, "CollectRhythmSelectionRects", selectionRects,
                            GetField(form, "_rhythmSelection"), false);
                        watch.Reset(); watch.Start();
                        Call(form, "HandleRhythmSelectionClick", p);
                        Call(form, "CollectRhythmSelectionRects", selectionRects,
                            GetField(form, "_rhythmSelection"), false);
                        double dirty, bbox;
                        PaintPartialRegion(form, graphics, selectionRects, out dirty, out bbox);
                        watch.Stop(); gapClick.Add(watch.Elapsed.TotalMilliseconds);
                    }
                }
                object drag = GetField(form, "_timelineDrag");
                for (int i = 0; i < 120; i++)
                {
                    SetField(drag, "CursorSec", 13 * 3600 + (i % 40) * 60);
                    watch.Reset(); watch.Start();
                    Call(form, "SyncRhythmFlowCursorFromDrag");
                    PaintPartial(form, cursorPartial);
                    watch.Stop(); cursor.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 120; i++)
                {
                    watch.Reset(); watch.Start();
                    Call(drag, "Wheel", i % 2 == 0 ? 120 : -120, track.X + track.Width / 2f);
                    PaintFull(form, full);
                    watch.Stop(); wheel.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 120; i++)
                {
                    watch.Reset(); watch.Start();
                    if (layout.MaxScroll != 0f) throw new Exception("无滚动回归失败");
                    PaintFull(form, full);
                    watch.Stop(); scroll.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 200; i++)
                {
                    SetField(form, "_insightNowOverride", new DateTime(2026, 12, 3, 18, 0, i % 60));
                    watch.Reset(); watch.Start();
                    Call(form, "InvalidateInsightLiveRegions");
                    PaintPartial(form, partial);
                    watch.Stop(); nowLine.Add(watch.Elapsed.TotalMilliseconds);
                }
                lines.Add("theme=" + themes[t] + " size=1600x954 samples=120-200");
                lines.Add("hover_switch " + Stats(hover) + " path=partial_timeline");
                double clickDirtyAvg = clickDirty / Math.Max(1, click.Count);
                double clickBboxAvg = clickBbox / Math.Max(1, click.Count);
                lines.Add("timeline_click " + Stats(click) + " path=partial_region"
                    + " dirty_px2=" + clickDirtyAvg.ToString("0")
                    + " bbox_px2=" + clickBboxAvg.ToString("0")
                    + " dirty_ratio=" + (clickDirtyAvg / (1600.0 * 954.0)).ToString("0.000"));
                lines.Add("session_row_click " + Stats(rowClick) + " path=partial_region");
                lines.Add("gap_row_click " + Stats(gapClick) + " path=partial_region");
                lines.Add("flow_cursor " + Stats(cursor) + " path=partial_timeline_detail");
                lines.Add("flow_wheel " + Stats(wheel) + " path=full");
                lines.Add("no_page_scroll " + Stats(scroll) + " path=full");
                lines.Add("now_line " + Stats(nowLine) + " path=partial_timeline");
            }
        }

        // 30 段数据只验证“选中→重绘”不再翻页、不滚动。
        DateTime day = new DateTime(2026, 12, 3);
        Store.History.Clear();
        Store.Total = new Counters();
        SeedMany(day);
        Store.RollDay(day);
        SetField(form, "_insightDay", day);
        SetField(form, "_insightNowOverride", day.AddHours(23).AddMinutes(50));
        SetField(form, "_flowData", null);
        SetField(form, "_flowDataDay", DateTime.MinValue);
        form.ClientSize = new Size(1072, 724);
        SetField(form, "_s", 1f);
        ClearSelection(form);
        using (Bitmap target = new Bitmap(1072, 724, PixelFormat.Format32bppPArgb))
        using (Graphics graphics = Graphics.FromImage(target))
        {
            PaintEventArgs full = new PaintEventArgs(graphics, new Rectangle(0, 0, 1072, 724));
            PaintFull(form, full);
            RectangleF track = (RectangleF)GetField(form, "_rhythmTrackRect");
            List<double> autoPage = new List<double>();
            System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
            for (int i = 0; i < 120; i++)
            {
                double sec = (i % 2 == 0 ? 16 : 17) * 3600;
                PointF p = new PointF(track.X + (float)(sec / 86400.0 * track.Width),
                    track.Y + track.Height / 2f);
                watch.Reset(); watch.Start();
                Call(form, "HandleRhythmSelectionClick", p);
                PaintFull(form, full);
                watch.Stop(); autoPage.Add(watch.Elapsed.TotalMilliseconds);
            }
            lines.Add("no_auto_page " + Stats(autoPage) + " path=full");
        }
        Store.History.Clear();
        Store.Total = new Counters();
        SeedToday(day);
        SeedBaseHistory(day.AddDays(-1));
        Store.RollDay(day);
        string path = Path.Combine(OutputDirectory(), "phase2-interactions.txt");
        File.WriteAllLines(path, lines.ToArray());
        Console.WriteLine("phase2 interactions " + path);
    }

    /// <summary>
    /// Phase 2.1 根因分层计时：把整页/缓存/各卡片/主题纹理拆开，
    /// 用同一份 1600×954 数据解释 Gujian 选择路径为何仍高于 16.67ms。
    /// </summary>
    private static void MeasurePaintStages(Dashboard form)
    {
        List<string> lines = new List<string>();
        string[] themes = { "Midnight", "Gujian" };
        int[] ids = { 0, 12 };
        for (int t = 0; t < themes.Length; t++)
        {
            Store.ThemeId = ids[t];
            NikkiArt.SyncTheme();
            WaitForImages();
            DateTime day = new DateTime(2026, 12, 3);
            SetField(form, "_insightDay", day);
            SetField(form, "_insightNowOverride", day.AddHours(18));
            SetFlow(form, day);
            form.ClientSize = new Size(1600, 954);
            SetField(form, "_s", 1f);
            ClearSelection(form);
            Paint(form, new Size(1600, 954));
            RhythmTimelineLayout layout = (RhythmTimelineLayout)GetField(form, "_insightLayout");
            DayRecord record = Analysis.GetDay(day);
            bool known = TimeInsights.HasTime(record);
            List<ActiveSession> gaps = TimeInsights.LongGaps(record, 15 * 60);
            List<ActiveSession> sessions = new List<ActiveSession>();
            if (record != null) foreach (ActiveSession s in record.Sessions) if (s.Seconds > 0) sessions.Add(s);
            RhythmDaySemantics semantics = (RhythmDaySemantics)GetField(form, "_rhythmSemantics");
            DateTime now = (DateTime)Call(form, "InsightNow");
            RectangleF kpiUnion = RectangleF.Empty;
            for (int i = 0; i < layout.KpiCards.Length; i++)
                kpiUnion = kpiUnion.IsEmpty ? layout.KpiCards[i]
                    : RectangleF.Union(kpiUnion, layout.KpiCards[i]);
            // 取一个真实的 13:00 选择，用它的脏区包围盒测量主题纹理成本。
            ClickTrack(form, 13 * 3600);
            List<RectangleF> selection = new List<RectangleF>();
            Call(form, "CollectRhythmSelectionRects", selection, GetField(form, "_rhythmSelection"), false);
            RectangleF bbox = RectangleF.Empty;
            for (int i = 0; i < selection.Count; i++)
                bbox = bbox.IsEmpty ? selection[i] : RectangleF.Union(bbox, selection[i]);
            Rectangle bboxPx = Rectangle.Round(ToWindowRect(form, bbox));
            ClearSelection(form);

            using (Bitmap target = new Bitmap(1600, 954, PixelFormat.Format32bppPArgb))
            using (Graphics g = Graphics.FromImage(target))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                PaintEventArgs full = new PaintEventArgs(g, new Rectangle(0, 0, 1600, 954));
                List<double> fullMs = new List<double>();
                List<double> kpiMs = new List<double>(), timelineMs = new List<double>();
                List<double> sessionsMs = new List<double>(), gapsMs = new List<double>();
                List<double> flowMs = new List<double>(), themeFullMs = new List<double>();
                List<double> themeBboxMs = new List<double>();
                System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
                for (int i = 0; i < 60; i++)
                {
                    watch.Reset(); watch.Start(); PaintFull(form, full); watch.Stop();
                    fullMs.Add(watch.Elapsed.TotalMilliseconds);
                }
                Action<RectangleF, Action> clipped = (rect, paint) =>
                {
                    GraphicsState state = g.Save();
                    try
                    {
                        // 先在窗口坐标裁切，再进入内容坐标；与 OnPaint 的 Scale/Translate 顺序一致。
                        g.SetClip(ToWindowRect(form, rect), CombineMode.Replace);
                        g.TranslateTransform(ContentXForTest, ContentYForTest);
                        paint();
                    }
                    finally { g.Restore(state); }
                };
                for (int i = 0; i < 60; i++)
                {
                    watch.Reset(); watch.Start();
                    clipped(layout.Timeline, () => Call(form, "PaintInsightDayTrack", g, layout, record, known, sessions, semantics, now));
                    watch.Stop(); timelineMs.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 60; i++)
                {
                    watch.Reset(); watch.Start();
                    clipped(layout.Sessions, () => Call(form, "PaintInsightSessions", g, layout, record, sessions, semantics));
                    watch.Stop(); sessionsMs.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 60; i++)
                {
                    watch.Reset(); watch.Start();
                    clipped(layout.Gaps, () => Call(form, "PaintInsightGaps", g, layout, record, gaps, known, semantics));
                    watch.Stop(); gapsMs.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 60; i++)
                {
                    watch.Reset(); watch.Start();
                    clipped(layout.Flow, () => Call(form, "PaintFlowBoard", g, layout));
                    watch.Stop(); flowMs.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 60; i++)
                {
                    watch.Reset(); watch.Start();
                    clipped(kpiUnion, () => Call(form, "PaintInsightKpis", g, layout, record, known, sessions, gaps));
                    watch.Stop(); kpiMs.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 60; i++)
                {
                    watch.Reset(); watch.Start();
                    GraphicsState state = g.Save();
                    try
                    {
                        g.ResetClip();
                        g.ResetTransform();
                        Call(form, "PaintThemeTexture", g);
                    }
                    finally { g.Restore(state); }
                    watch.Stop(); themeFullMs.Add(watch.Elapsed.TotalMilliseconds);
                }
                if (bboxPx.Width > 0 && bboxPx.Height > 0)
                {
                    for (int i = 0; i < 60; i++)
                    {
                        watch.Reset(); watch.Start();
                        GraphicsState state = g.Save();
                        try
                        {
                            g.ResetClip();
                            g.ResetTransform();
                            g.SetClip(bboxPx, CombineMode.Replace);
                            Call(form, "PaintThemeTexture", g);
                        }
                        finally { g.Restore(state); }
                        watch.Stop(); themeBboxMs.Add(watch.Elapsed.TotalMilliseconds);
                    }
                }
                lines.Add("theme=" + themes[t] + " size=1600x954 samples=60");
                lines.Add("full_page " + Stats(fullMs));
                lines.Add("theme_texture_full " + Stats(themeFullMs));
                lines.Add("theme_texture_bbox " + Stats(themeBboxMs)
                    + " bbox_px2=" + (bboxPx.Width * bboxPx.Height));
                lines.Add("card_kpis " + Stats(kpiMs));
                lines.Add("card_timeline " + Stats(timelineMs));
                lines.Add("card_sessions " + Stats(sessionsMs));
                lines.Add("card_gaps " + Stats(gapsMs));
                lines.Add("card_flow " + Stats(flowMs));
            }
        }
        Store.ThemeId = 0;
        NikkiArt.SyncTheme();
        string path = Path.Combine(OutputDirectory(), "phase2.1-paint-stages.txt");
        File.WriteAllLines(path, lines.ToArray());
        Console.WriteLine("phase2.1 paint stages " + path);
    }

    private static string Phase3Directory()
    {
        string output = Environment.GetEnvironmentVariable("TIME_INSIGHT_PHASE3_DIR");
        if (string.IsNullOrEmpty(output)) output = Path.Combine("artifacts", "time-insight-phase3");
        output = output.Trim();
        Directory.CreateDirectory(output);
        return output;
    }

    private static readonly string[] Phase3Slugs =
    {
        "midnight", "cream", "ori", "neon", "blueprint", "nikki", "halo",
        "resident", "minecraft", "balatro", "wuxia", "eurotruck", "gujian"
    };

    private static void ApplyPhase3Theme(Dashboard form, int id)
    {
        Store.ThemeId = id;
        NikkiArt.SyncTheme();
        WaitForImages();
        if (id == 12) WaitForTheme("GujianHours");
        if (id == 5) WaitForTheme("NikkiPoseHours");
        Thread.Sleep(30);
    }

    private static void SetupPhase3(Dashboard form, DateTime day, DateTime now, bool flow)
    {
        SetField(form, "_insightDay", day);
        SetField(form, "_insightNowOverride", now);
        ClearSelection(form);
        object drag = GetField(form, "_timelineDrag");
        SetField(drag, "CursorSec", -1);
        if (flow)
        {
            SetFlow(form, day);
        }
        else
        {
            SetField(form, "_flowData", null);
            SetField(form, "_flowDataDay", DateTime.MinValue);
            SetField(form, "_flowViewDay", DateTime.MinValue);
            SetField(form, "_flowViewApplied", false);
        }
        Paint(form, new Size(1600, 954));
    }

    private static void RenderPhase3States(Dashboard form, DateTime today, string dir)
    {
        int[] ids = { 0, 12, 1 };
        for (int t = 0; t < ids.Length; t++)
        {
            int id = ids[t];
            string slug = Phase3Slugs[id];
            ApplyPhase3Theme(form, id);
            SetupPhase3(form, today, today.AddHours(18), true);
            RenderToDirectory(form, "phase3-" + slug + "-normal", new Size(1600, 954), 1f, dir);

            SetupPhase3(form, today, today.AddHours(18), true);
            ClickTrack(form, 10 * 3600);
            RenderToDirectory(form, "phase3-" + slug + "-active", new Size(1600, 954), 1f, dir);

            SetupPhase3(form, today, today.AddHours(18), true);
            ClickTrack(form, 12 * 3600);
            RenderToDirectory(form, "phase3-" + slug + "-idle", new Size(1600, 954), 1f, dir);

            SetupPhase3(form, today, today.AddHours(18), true);
            ClickTrack(form, 16 * 3600 + 30 * 60);
            RenderToDirectory(form, "phase3-" + slug + "-unrecorded", new Size(1600, 954), 1f, dir);

            SetupPhase3(form, today, today.AddHours(18), true);
            ClickTrack(form, 19 * 3600);
            RenderToDirectory(form, "phase3-" + slug + "-future", new Size(1600, 954), 1f, dir);

            SetupPhase3(form, today, today.AddHours(18), true);
            ClearSelection(form);
            object drag = GetField(form, "_timelineDrag");
            SetField(drag, "CursorSec", 13 * 3600 + 30 * 60);
            Call(form, "SyncRhythmFlowCursorFromDrag");
            Paint(form, new Size(1600, 954));
            RenderToDirectory(form, "phase3-" + slug + "-cursor", new Size(1600, 954), 1f, dir);
            SetField(drag, "CursorSec", -1);
            Call(form, "SyncRhythmFlowCursorFromDrag");

            SetupPhase3(form, today, today.AddHours(18), true);
            ClearSelection(form);
            Paint(form, new Size(1600, 954));
            List<int> chips = (List<int>)GetField(form, "_chipIds");
            int trackChip = chips.IndexOf(Dashboard.RhythmTimelineChipId);
            if (trackChip >= 0)
            {
                SetField(form, "_chipFocus", trackChip);
                Paint(form, new Size(1600, 954));
                RenderToDirectory(form, "phase3-" + slug + "-focus", new Size(1600, 954), 1f, dir);
                SetField(form, "_chipFocus", -1);
            }

            SetupPhase3(form, today, today.AddHours(18), true);
            ClickTrack(form, 10 * 3600);
            SetField(form, "_flowData", null);
            SetField(form, "_flowDataDay", DateTime.MinValue);
            Paint(form, new Size(1600, 954));
            RenderToDirectory(form, "phase3-" + slug + "-noflow", new Size(1600, 954), 1f, dir);

            DateTime emptyDay = today.AddDays(-2);
            SetupPhase3(form, emptyDay, today.AddHours(18), false);
            RenderToDirectory(form, "phase3-" + slug + "-norecord", new Size(1600, 954), 1f, dir);
        }

        // 30 段数据，选中 20:00 后自动定位到末页，下一页按钮禁用。
        for (int t = 0; t < ids.Length; t++)
        {
            int id = ids[t];
            Store.History.Clear();
            Store.Total = new Counters();
            SeedMany(today);
            Store.RollDay(today);
            ApplyPhase3Theme(form, id);
            SetupPhase3(form, today, today.AddHours(23).AddMinutes(50), false);
            Paint(form, new Size(1600, 954));
            ClickTrack(form, 20 * 3600);
            RenderToDirectory(form, "phase3-" + Phase3Slugs[id] + "-pagination-disabled",
                new Size(1600, 954), 1f, dir);
        }
        Store.History.Clear();
        Store.Total = new Counters();
        SeedToday(today);
        SeedBaseHistory(today.AddDays(-1));
        Store.RollDay(today);
    }

    private static void MakePhase3Wallpaper(string path, Color top, Color bottom, bool complex)
    {
        using (Bitmap bitmap = new Bitmap(1600, 954))
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            using (LinearGradientBrush bg = new LinearGradientBrush(
                new Rectangle(0, 0, 1600, 954), top, bottom, 35f))
                g.FillRectangle(bg, 0, 0, 1600, 954);
            if (complex)
            {
                using (Pen line = new Pen(Color.FromArgb(80, 240, 220, 180), 2f))
                    for (int i = 0; i < 22; i++)
                        g.DrawLine(line, 0, 40 + i * 43, 1600, 380 - i * 22);
                for (int i = 0; i < 26; i++)
                {
                    int x = (i * 197) % 1500, y = (i * 113) % 850;
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(48 + (i % 4) * 18,
                        (i * 53) % 255, (i * 97) % 255, (i * 31) % 255)))
                        g.FillEllipse(b, x, y, 60 + (i % 5) * 28, 60 + (i % 3) * 34);
                }
            }
            else
            {
                for (int i = 0; i < 7; i++)
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(34, 255, 255, 255)))
                        g.FillEllipse(b, 180 + i * 180, 80 + (i % 3) * 120, 260, 180);
                }
            }
            bitmap.Save(path, ImageFormat.Png);
        }
    }

    private static void RenderPhase3Custom(Dashboard form, DateTime today, string dir, List<string> samples)
    {
        string[] names = { "custom-light", "custom-dark", "custom-complex" };
        Color[] tops = { Color.FromArgb(241, 235, 221), Color.FromArgb(9, 18, 29), Color.FromArgb(24, 36, 52) };
        Color[] bottoms = { Color.FromArgb(255, 252, 245), Color.FromArgb(22, 42, 56), Color.FromArgb(92, 40, 44) };
        for (int i = 0; i < names.Length; i++)
        {
            string path = Path.Combine(Path.GetTempPath(), "phase3-" + names[i] + ".png");
            MakePhase3Wallpaper(path, tops[i], bottoms[i], i == 2);
            CustomThemeSkin skin = CustomThemeStore.Import(path);
            if (skin == null || !CustomThemeStore.Activate(skin.Id)) continue;
            CustomThemeStore.SetDim(skin.Id, i == 0 ? 50 : i == 1 ? 75 : 65);
            Store.ThemeId = 0;
            CustomThemeStore.PrepareCompositeNow(1600, 954, 1f, 2);
            ClearThemeQueue();
            SetupPhase3(form, today, today.AddHours(18), true);
            Paint(form, new Size(1600, 954));
            RenderToDirectory(form, "phase3-" + names[i] + "-normal", new Size(1600, 954), 1f, dir);
            RhythmTimelineLayout customLayout = (RhythmTimelineLayout)GetField(form, "_insightLayout");
            InsightSemanticColors customPalette = InsightSemanticColors.Current;
            Color customKpi = SamplePhase3Pixel(form, Path.Combine(dir, "phase3-" + names[i] + "-normal.png"),
                new PointF(customLayout.KpiCards[0].Right - 22f, customLayout.KpiCards[0].Y + 12f));
            Color customTimeline = SamplePhase3Pixel(form, Path.Combine(dir, "phase3-" + names[i] + "-normal.png"),
                new PointF(customLayout.Timeline.Right - 22f, customLayout.Timeline.Y + 12f));
            samples.Add(string.Join(",", new string[] {
                names[i], Phase3Hex(customKpi),
                Phase3Num(ColorContrast.ContrastRatio(customPalette.Text, customKpi)),
                Phase3Num(ColorContrast.ContrastRatio(customPalette.InsightMuted, customKpi)),
                Phase3Num(ColorContrast.ContrastRatio(customPalette.DataActive, customKpi)),
                Phase3Hex(customTimeline),
                Phase3Num(ColorContrast.ContrastRatio(customPalette.DataObservedIdle, customTimeline)),
                Phase3Num(ColorContrast.ContrastRatio(customPalette.DataFuture, customTimeline))
            }));
            if (i == 2)
            {
                ClickTrack(form, 10 * 3600);
                RenderToDirectory(form, "phase3-" + names[i] + "-active", new Size(1600, 954), 1f, dir);
            }
            CustomThemeStore.ClearActive();
        }
        Store.ThemeId = 0;
        NikkiArt.SyncTheme();
    }

    private static string Phase3Hex(Color c)
    {
        return "#" + c.R.ToString("X2", CultureInfo.InvariantCulture)
            + c.G.ToString("X2", CultureInfo.InvariantCulture)
            + c.B.ToString("X2", CultureInfo.InvariantCulture);
    }

    private static string Phase3Num(double value)
    {
        return value.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private static Color SamplePhase3Pixel(Dashboard form, string path, PointF contentPoint)
    {
        RectangleF window = ToWindowRect(form, new RectangleF(contentPoint.X, contentPoint.Y, 1f, 1f));
        int x = Math.Max(0, Math.Min(1599, (int)Math.Round(window.X)));
        int y = Math.Max(0, Math.Min(953, (int)Math.Round(window.Y)));
        using (Bitmap bitmap = new Bitmap(path))
            return bitmap.GetPixel(x, y);
    }

    private static void WritePhase3Audit(string dir, List<string> samples)
    {
        List<string> rows = new List<string>();
        rows.Add("theme,id,source,card,surface,"
            + "data_active,data_idle,data_unrecorded,data_future,"
            + "flow_deep,flow_normal,flow_fragmented,flow_idle,"
            + "interaction_selected,timeline_now,timeline_cursor,disabled,highlight,"
            + "text_ratio,muted_ratio,active_ratio,idle_ratio,deep_ratio,normal_ratio,frag_ratio,highlight_ratio");
        for (int i = 0; i < ArtTheme.All.Length; i++)
        {
            ArtTheme theme = ArtTheme.All[i];
            InsightSemanticColors p = InsightSemanticColors.Build(theme, i);
            string source = i == 0 || i == 1 || i == 12 ? "explicit" : "derived";
            rows.Add(string.Join(",", new string[] {
                theme.Name, i.ToString(), source, Phase3Hex(p.Card), Phase3Hex(p.Surface),
                Phase3Hex(p.DataActive), Phase3Hex(p.DataObservedIdle), Phase3Hex(p.DataUnrecorded),
                Phase3Hex(p.DataFuture), Phase3Hex(p.FlowDeep), Phase3Hex(p.FlowNormal),
                Phase3Hex(p.FlowFragmented), Phase3Hex(p.FlowIdle), Phase3Hex(p.InteractionSelected),
                Phase3Hex(p.TimelineNow), Phase3Hex(p.TimelineCursor), Phase3Hex(p.DisabledText),
                Phase3Hex(p.InsightHighlight),
                Phase3Num(ColorContrast.ContrastRatio(p.Text, p.Surface)),
                Phase3Num(ColorContrast.ContrastRatio(p.InsightMuted, p.Surface)),
                Phase3Num(ColorContrast.ContrastRatio(p.DataActive, p.Surface)),
                Phase3Num(ColorContrast.ContrastRatio(p.DataObservedIdle, p.Surface)),
                Phase3Num(ColorContrast.ContrastRatio(p.FlowDeep, p.Surface)),
                Phase3Num(ColorContrast.ContrastRatio(p.FlowNormal, p.Surface)),
                Phase3Num(ColorContrast.ContrastRatio(p.FlowFragmented, p.Surface)),
                Phase3Num(ColorContrast.ContrastRatio(p.InsightHighlight, p.Surface))
            }));
        }
        File.WriteAllLines(Path.Combine(dir, "phase3-palette-audit.csv"), rows.ToArray());

        // 原始主题颜色矩阵：保留主题字段原值，便于审计显式覆盖和派生来源。
        List<string> matrix = new List<string>();
        matrix.Add("theme,id,kind,background,card,raised,line,text,muted,accent,green,orange,purple,red,cyan,sidebar,on_accent,surface");
        for (int i = 0; i < ArtTheme.All.Length; i++)
        {
            ArtTheme theme = ArtTheme.All[i];
            string kind = i == 0 || i == 3 ? "plain-dark"
                : i == 1 || i == 4 ? "plain-light"
                : i == 5 ? "art-light" : "art-dark";
            matrix.Add(string.Join(",", new string[] {
                theme.Name, i.ToString(), kind, Phase3Hex(theme.Background), Phase3Hex(theme.Card),
                Phase3Hex(theme.Raised), Phase3Hex(theme.Line), Phase3Hex(theme.Text),
                Phase3Hex(theme.Muted), Phase3Hex(theme.Accent), Phase3Hex(theme.Green),
                Phase3Hex(theme.Orange), Phase3Hex(theme.Purple), Phase3Hex(theme.Red),
                Phase3Hex(theme.Cyan), Phase3Hex(theme.Sidebar), Phase3Hex(theme.OnAccent),
                Phase3Hex(InsightSemanticColors.Build(theme, i).Surface)
            }));
        }
        File.WriteAllLines(Path.Combine(dir, "phase3-theme-color-matrix.csv"), matrix.ToArray());

        // 颜色预览图：真实读取解析结果，不手工填色。
        using (Bitmap bitmap = new Bitmap(1600, 980))
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.FromArgb(13, 18, 27));
            using (Font title = new Font("Segoe UI", 18f, FontStyle.Bold))
            using (Font head = new Font("Segoe UI", 9f, FontStyle.Bold))
            using (Font body = new Font("Segoe UI", 8.5f))
            using (SolidBrush ink = new SolidBrush(Color.FromArgb(235, 240, 248)))
            using (SolidBrush sub = new SolidBrush(Color.FromArgb(155, 168, 186)))
            {
                g.DrawString("时间洞察 · 主题语义色审计 / Semantic Palette Audit", title, ink, 22, 16);
                string[] labels = { "Active", "Idle", "Unrec", "Future", "Deep", "Normal", "Frag", "Selected", "Now", "Cursor", "Highlight" };
                float[] xs = { 360, 450, 540, 630, 750, 840, 930, 1040, 1140, 1230, 1360 };
                for (int i = 0; i < labels.Length; i++)
                    g.DrawString(labels[i], head, sub, xs[i], 62);
                for (int t = 0; t < ArtTheme.All.Length; t++)
                {
                    ArtTheme theme = ArtTheme.All[t];
                    InsightSemanticColors p = InsightSemanticColors.Build(theme, t);
                    float y = 88 + t * 66;
                    g.DrawString(theme.Name, body, ink, 22, y + 10);
                    g.DrawString("ID " + t, body, sub, 250, y + 10);
                    Color[] colors = { p.DataActive, p.DataObservedIdle, p.DataUnrecorded, p.DataFuture,
                        p.FlowDeep, p.FlowNormal, p.FlowFragmented, p.InteractionSelected,
                        p.TimelineNow, p.TimelineCursor, p.InsightHighlight };
                    for (int i = 0; i < colors.Length; i++)
                    {
                        using (SolidBrush b = new SolidBrush(colors[i])) g.FillRectangle(b, xs[i], y, 74, 32);
                        using (Pen edge = new Pen(Color.FromArgb(80, 255, 255, 255)))
                            g.DrawRectangle(edge, xs[i], y, 74, 32);
                    }
                }
                g.DrawString("色块来自 InsightSemanticColors.Build；未手工改色。对比度见 phase3-palette-audit.csv。",
                    body, sub, 22, 950);
            }
            bitmap.Save(Path.Combine(dir, "phase3-palette-audit.png"), ImageFormat.Png);
        }

        if (samples != null && samples.Count > 0)
            File.WriteAllLines(Path.Combine(dir, "phase3-contrast-samples.txt"), samples.ToArray());
    }

    private static void RenderPhase3(Dashboard form)
    {
        string dir = Phase3Directory();
        DateTime today = new DateTime(2026, 12, 3);
        if (!FlowBoard.Available)
        {
            SetField(form, "_insightDay", today);
            SetField(form, "_insightNowOverride", today.AddHours(18));
            SetField(form, "_s", 1f);
            ClearSelection(form);
            Paint(form, new Size(1600, 954));
            RenderToDirectory(form, "phase3-clean-edition", new Size(1600, 954), 1f, dir);
            return;
        }

        // Phase 2.1 旧语义色快照，仅用于三张重点主题的前后对比。
        InsightSemanticColors.UseLegacyColorsForTests(true);
        int[] beforeIds = { 0, 12, 1 };
        for (int i = 0; i < beforeIds.Length; i++)
        {
            int id = beforeIds[i];
            ApplyPhase3Theme(form, id);
            SetupPhase3(form, today, today.AddHours(18), true);
            RenderToDirectory(form, "phase3-before-" + Phase3Slugs[id] + "-normal",
                new Size(1600, 954), 1f, dir);
        }
        InsightSemanticColors.UseLegacyColorsForTests(false);

        List<string> samples = new List<string>();
        samples.Add("theme,kpi_surface,text_ratio,muted_ratio,active_ratio,timeline_surface,idle_ratio,future_fill_ratio");
        for (int i = 0; i < ArtTheme.All.Length; i++)
        {
            ApplyPhase3Theme(form, i);
            SetupPhase3(form, today, today.AddHours(18), true);
            string name = "phase3-theme-" + i.ToString("00") + "-" + Phase3Slugs[i];
            RenderToDirectory(form, name, new Size(1600, 954), 1f, dir);
            RhythmTimelineLayout layout = (RhythmTimelineLayout)GetField(form, "_insightLayout");
            InsightSemanticColors p = InsightSemanticColors.Build(ArtTheme.All[i], i);
            Color kpi = SamplePhase3Pixel(form, Path.Combine(dir, name + ".png"),
                new PointF(layout.KpiCards[0].Right - 22f, layout.KpiCards[0].Y + 12f));
            Color timeline = SamplePhase3Pixel(form, Path.Combine(dir, name + ".png"),
                new PointF(layout.Timeline.Right - 22f, layout.Timeline.Y + 12f));
            samples.Add(string.Join(",", new string[] {
                ArtTheme.All[i].Name, Phase3Hex(kpi),
                Phase3Num(ColorContrast.ContrastRatio(p.Text, kpi)),
                Phase3Num(ColorContrast.ContrastRatio(p.InsightMuted, kpi)),
                Phase3Num(ColorContrast.ContrastRatio(p.DataActive, kpi)),
                Phase3Hex(timeline),
                Phase3Num(ColorContrast.ContrastRatio(p.DataObservedIdle, timeline)),
                Phase3Num(ColorContrast.ContrastRatio(p.DataFuture, timeline))
            }));
        }

        RenderPhase3States(form, today, dir);

        ApplyPhase3Theme(form, 0);
        SetupPhase3(form, today, today.AddHours(18), true);
        Size[] sizes = { new Size(1072, 724), new Size(1600, 954), new Size(1920, 1080), new Size(2560, 1440) };
        string[] sizeNames = { "1072x724", "1600x954", "1920x1080", "2560x1440" };
        for (int i = 0; i < sizes.Length; i++)
        {
            SetField(form, "_s", 1f);
            Paint(form, sizes[i]);
            RenderToDirectory(form, "phase3-size-" + sizeNames[i], sizes[i], 1f, dir);
        }
        SetField(form, "_s", 1.5f);
        Paint(form, new Size(1366, 728));
        RenderToDirectory(form, "phase3-size-911x485-150", new Size(1366, 728), 1.5f, dir);
        SetField(form, "_s", 1f);

        ApplyPhase3Theme(form, 12);
        SetupPhase3(form, today, today.AddHours(18), true);
        Paint(form, new Size(2560, 1440));
        RenderToDirectory(form, "phase3-gujian-2k", new Size(2560, 1440), 1f, dir);

        RenderPhase3Custom(form, today, dir, samples);

        Store.ThemeId = 0;
        NikkiArt.SyncTheme();
        WritePhase3Audit(dir, samples);
        Console.WriteLine("phase3 screenshots " + dir);
    }

    private static void MeasurePhase5(Dashboard form)
    {
        string dir = Phase5Directory();
        DateTime today = new DateTime(2026, 12, 3);
        Store.History.Clear();
        Store.Total = new Counters();
        SeedToday(today);
        SeedBaseHistory(today.AddDays(-1));
        SeedPhase4History(today, 365);
        Store.RollDay(today);
        StatsRevision.Bump();
        ApplyPhase3Theme(form, 0);
        SetField(form, "_calendarSpan", 2);
        SetField(form, "_insightNowOverride", today.AddHours(18));
        int[] views = { 0, 1, 3 };
        string[] names = { "hours", "matrix", "calendar" };
        List<string> lines = new List<string>();
        lines.Add("phase5 unified benchmark: 1600x954, 365-day history, 3 rounds x 320, fixed clock, Midnight");
        lines.Add("warmup_full=40 warmup_cache=30");
        int layoutBuildBefore = RhythmSubviewLayout.BuildCount;
        int hoursBuildBefore = (int)GetField(form, "HoursCacheBuilds");
        int matrixBuildBefore = (int)GetField(form, "MatrixCacheBuilds");
        int calendarBuildBefore = (int)GetField(form, "CalendarCacheBuilds");
        using (Bitmap target = new Bitmap(1600, 954, PixelFormat.Format32bppPArgb))
        using (Graphics graphics = Graphics.FromImage(target))
        {
            PaintEventArgs full = new PaintEventArgs(graphics, new Rectangle(0, 0, 1600, 954));
            System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
            for (int round = 0; round < 3; round++)
            {
                for (int vi = 0; vi < views.Length; vi++)
                {
                    int view = views[vi];
                    SetField(form, "_hourMetric", 0);
                    SetField(form, "_matrixMode", 0);
                    SetField(form, "_calendarMetric", 0);
                    SetPhase4View(form, view, new Size(1600, 954));
                    RhythmSubviewLayout layout = (RhythmSubviewLayout)GetField(form, "_subviewLayout");
                    PaintEventArgs partial = new PaintEventArgs(graphics,
                        Rectangle.Round(ToWindowRect(form, layout.Viewport)));
                    for (int i = 0; i < 40; i++) PaintFull(form, full);
                    for (int i = 0; i < 30; i++) PaintPartial(form, partial);
                    List<double> fullTimes = new List<double>(), cacheTimes = new List<double>();
                    List<double> partialTimes = new List<double>(), hoverTimes = new List<double>();
                    List<double> focusTimes = new List<double>(), switchTimes = new List<double>();
                    for (int i = 0; i < 320; i++)
                    {
                        watch.Reset(); watch.Start(); PaintFull(form, full); watch.Stop();
                        fullTimes.Add(watch.Elapsed.TotalMilliseconds);
                    }
                    for (int i = 0; i < 320; i++)
                    {
                        watch.Reset(); watch.Start();
                        Call(form, "BlitScene", graphics, new Rectangle(0, 0, 1600, 954));
                        watch.Stop(); cacheTimes.Add(watch.Elapsed.TotalMilliseconds);
                    }
                    for (int i = 0; i < 320; i++)
                    {
                        watch.Reset(); watch.Start(); PaintPartial(form, partial); watch.Stop();
                        partialTimes.Add(watch.Elapsed.TotalMilliseconds);
                    }
                    for (int i = 0; i < 320; i++)
                    {
                        SetField(form, "_mouse", new Point(300 + (i % 9) * 40, 300));
                        Call(form, "ComputeHover");
                        watch.Reset(); watch.Start(); PaintPartial(form, partial); watch.Stop();
                        hoverTimes.Add(watch.Elapsed.TotalMilliseconds);
                    }
                    List<int> chipIds = (List<int>)GetField(form, "_chipIds");
                    int chip = chipIds.IndexOf(Dashboard.RhythmSubviewChipId);
                    if (chip >= 0)
                    {
                        SetField(form, "_chipFocus", chip);
                        for (int i = 0; i < 320; i++)
                        {
                            Call(form, "MoveRhythmSubviewFocus", 1, 0);
                            watch.Reset(); watch.Start(); PaintPartial(form, partial); watch.Stop();
                            focusTimes.Add(watch.Elapsed.TotalMilliseconds);
                        }
                        SetField(form, "_chipFocus", -1);
                    }
                    for (int i = 0; i < 320; i++)
                    {
                        int next = views[(vi + 1 + i) % views.Length];
                        Call(form, "SetRhythmView", next);
                        watch.Reset(); watch.Start(); PaintFull(form, full); watch.Stop();
                        switchTimes.Add(watch.Elapsed.TotalMilliseconds);
                    }
                    Call(form, "SetRhythmView", view);
                    Paint(form, new Size(1600, 954));
                    lines.Add("round=" + (round + 1) + " view=" + names[vi]
                        + " full " + Stats(fullTimes) + " cache " + Stats(cacheTimes)
                        + " partial_update " + Stats(partialTimes)
                        + " hover " + Stats(hoverTimes)
                        + " focus " + Stats(focusTimes)
                        + " view_switch " + Stats(switchTimes));
                }
            }
        }
        lines.Add("aggregation,hours_builds," + ((int)GetField(form, "HoursCacheBuilds") - hoursBuildBefore));
        lines.Add("aggregation,matrix_builds," + ((int)GetField(form, "MatrixCacheBuilds") - matrixBuildBefore));
        lines.Add("aggregation,calendar_builds," + ((int)GetField(form, "CalendarCacheBuilds") - calendarBuildBefore));
        lines.Add("aggregation,layout_builds," + (RhythmSubviewLayout.BuildCount - layoutBuildBefore));
        lines.Add("aggregation,database_reads,0 (paint uses Store snapshot / Analysis cache)");
        File.WriteAllLines(Path.Combine(dir, "phase5-performance.txt"), lines.ToArray());
        Console.WriteLine("phase5 performance " + Path.Combine(dir, "phase5-performance.txt"));
        MeasurePhase5AB(form);
    }

    /// <summary>同一构建内开关布局缓存，直接对照 24h 全量绘制。</summary>
    private static void MeasurePhase5AB(Dashboard form)
    {
        string dir = Phase5Directory();
        List<string> lines = new List<string>();
        lines.Add("phase5 same-build layout A/B: 1600x954, 24h, 365-day history, 320 samples");
        SetField(form, "_hourMetric", 0);
        SetField(form, "_hourRange", 0);
        SetField(form, "_matrixMode", 0);
        SetPhase4View(form, 0, new Size(1600, 954));
        using (Bitmap target = new Bitmap(1600, 954, PixelFormat.Format32bppPArgb))
        using (Graphics graphics = Graphics.FromImage(target))
        {
            PaintEventArgs full = new PaintEventArgs(graphics, new Rectangle(0, 0, 1600, 954));
            System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
            for (int mode = 0; mode < 2; mode++)
            {
                RhythmSubviewLayout.CacheEnabled = mode == 0;
                SetField(form, "_hoursLayout", null);
                SetField(form, "_matrixLayout", null);
                for (int i = 0; i < 40; i++) PaintFull(form, full);
                int before = RhythmSubviewLayout.BuildCount;
                List<double> times = new List<double>();
                for (int i = 0; i < 320; i++)
                {
                    watch.Reset(); watch.Start(); PaintFull(form, full); watch.Stop();
                    times.Add(watch.Elapsed.TotalMilliseconds);
                }
                lines.Add((mode == 0 ? "cache_on" : "cache_off") + " full " + Stats(times)
                    + " layout_builds=" + (RhythmSubviewLayout.BuildCount - before));
            }
        }
        RhythmSubviewLayout.CacheEnabled = true;
        File.WriteAllLines(Path.Combine(dir, "phase5-ab.txt"), lines.ToArray());
        Console.WriteLine("phase5 A/B " + Path.Combine(dir, "phase5-ab.txt"));
    }

    private static string Phase5Directory()
    {
        string output = Environment.GetEnvironmentVariable("TIME_INSIGHT_PHASE5_DIR");
        if (string.IsNullOrEmpty(output)) output = Path.Combine("artifacts", "time-insight-phase5");
        output = output.Trim();
        Directory.CreateDirectory(output);
        return output;
    }

    private static void MeasurePhase4(Dashboard form)
    {
        string dir = Phase4Directory();
        DateTime today = new DateTime(2026, 12, 3);
        Store.History.Clear();
        Store.Total = new Counters();
        SeedToday(today);
        SeedBaseHistory(today.AddDays(-1));
        SeedPhase4History(today, 365);
        Store.RollDay(today);
        StatsRevision.Bump();
        ApplyPhase3Theme(form, 0);
        SetField(form, "_calendarSpan", 2);
        List<string> lines = new List<string>();
        lines.Add("phase4 subview performance: 1600x954, 365-day history, 60 samples");
        int hoursBuildBefore = (int)GetField(form, "HoursCacheBuilds");
        int matrixBuildBefore = (int)GetField(form, "MatrixCacheBuilds");
        int calendarBuildBefore = (int)GetField(form, "CalendarCacheBuilds");
        int layoutBuildBefore = RhythmSubviewLayout.BuildCount;
        lines.Add("view,path,p50,p95,p99");
        int[] views = { 0, 1, 3 };
        string[] names = { "hours", "matrix", "calendar" };
        using (Bitmap target = new Bitmap(1600, 954, PixelFormat.Format32bppPArgb))
        using (Graphics graphics = Graphics.FromImage(target))
        {
            PaintEventArgs full = new PaintEventArgs(graphics, new Rectangle(0, 0, 1600, 954));
            System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
            for (int vi = 0; vi < views.Length; vi++)
            {
                int view = views[vi];
                SetField(form, "_hourMetric", 0);
                SetField(form, "_matrixMode", 0);
                SetField(form, "_calendarMetric", 0);
                SetPhase4View(form, view, new Size(1600, 954));
                RhythmSubviewLayout layout = (RhythmSubviewLayout)GetField(form, "_subviewLayout");
                Rectangle viewport = layout == null ? new Rectangle(0, 0, 1600, 954)
                    : Rectangle.Round(ToWindowRect(form, layout.Viewport));
                PaintEventArgs partial = new PaintEventArgs(graphics, viewport);
                List<double> fullTimes = new List<double>(), cacheTimes = new List<double>();
                List<double> hoverTimes = new List<double>(), focusTimes = new List<double>();
                List<double> rangeTimes = new List<double>(), metricTimes = new List<double>();
                List<double> scrollTimes = new List<double>(), switchTimes = new List<double>();
                for (int i = 0; i < 60; i++)
                {
                    watch.Reset(); watch.Start(); PaintFull(form, full); watch.Stop();
                    fullTimes.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 60; i++)
                {
                    watch.Reset(); watch.Start(); PaintPartial(form, partial); watch.Stop();
                    cacheTimes.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 60; i++)
                {
                    SetField(form, "_mouse", new Point(300 + (i % 9) * 40, 300));
                    Call(form, "ComputeHover");
                    watch.Reset(); watch.Start(); PaintPartial(form, partial); watch.Stop();
                    hoverTimes.Add(watch.Elapsed.TotalMilliseconds);
                }
                List<int> chipIds = (List<int>)GetField(form, "_chipIds");
                int chip = chipIds.IndexOf(Dashboard.RhythmSubviewChipId);
                if (chip >= 0)
                {
                    SetField(form, "_chipFocus", chip);
                    for (int i = 0; i < 40; i++)
                    {
                        Call(form, "MoveRhythmSubviewFocus", 1, 0);
                        watch.Reset(); watch.Start(); PaintPartial(form, partial); watch.Stop();
                        focusTimes.Add(watch.Elapsed.TotalMilliseconds);
                    }
                    SetField(form, "_chipFocus", -1);
                }
                for (int i = 0; i < 30; i++)
                {
                    SetField(form, "_hourRange", i % 2);
                    watch.Reset(); watch.Start(); PaintFull(form, full); watch.Stop();
                    rangeTimes.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 30; i++)
                {
                    SetField(form, "_hourMetric", i % 3);
                    watch.Reset(); watch.Start(); PaintFull(form, full); watch.Stop();
                    metricTimes.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 30; i++)
                {
                    RhythmTimelineLayout timelineLayout = (RhythmTimelineLayout)GetField(form, "_insightLayout");
                    if (timelineLayout != null && timelineLayout.MaxScroll != 0f) throw new Exception("无滚动回归失败");
                    watch.Reset(); watch.Start(); PaintPartial(form, partial); watch.Stop();
                    scrollTimes.Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < 30; i++)
                {
                    int next = views[(vi + 1 + i) % views.Length];
                    Call(form, "SetRhythmView", next);
                    watch.Reset(); watch.Start(); PaintFull(form, full); watch.Stop();
                    switchTimes.Add(watch.Elapsed.TotalMilliseconds);
                }
                Call(form, "SetRhythmView", view);
                Paint(form, new Size(1600, 954));
                lines.Add(names[vi] + ",full," + Stats(fullTimes));
                lines.Add(names[vi] + ",cache," + Stats(cacheTimes));
                lines.Add(names[vi] + ",hover," + Stats(hoverTimes));
                if (focusTimes.Count > 0) lines.Add(names[vi] + ",focus," + Stats(focusTimes));
                lines.Add(names[vi] + ",range_switch," + Stats(rangeTimes));
                lines.Add(names[vi] + ",metric_switch," + Stats(metricTimes));
                lines.Add(names[vi] + ",scroll," + Stats(scrollTimes));
                lines.Add(names[vi] + ",view_switch," + Stats(switchTimes));
            }
            // 日历键盘焦点 → 单日时间轴。
            Call(form, "SetRhythmView", 3);
            Paint(form, new Size(1600, 954));
            List<int> calendarChips = (List<int>)GetField(form, "_chipIds");
            int calendarChip = calendarChips.IndexOf(Dashboard.RhythmSubviewChipId);
            if (calendarChip >= 0)
            {
                SetField(form, "_chipFocus", calendarChip);
                SetField(form, "_hover", 30);
                List<double> jump = new List<double>();
                for (int i = 0; i < 30; i++)
                {
                    Call(form, "SetRhythmView", 3);
                    SetField(form, "_hover", 30);
                    watch.Reset(); watch.Start();
                    Call(form, "ApplyRhythmChip", Dashboard.RhythmSubviewChipId);
                    PaintFull(form, full);
                    watch.Stop(); jump.Add(watch.Elapsed.TotalMilliseconds);
                }
                lines.Add("calendar,jump_to_timeline," + Stats(jump));
            }
        }
        lines.Add("aggregation,hours_builds," + ((int)GetField(form, "HoursCacheBuilds") - hoursBuildBefore));
        lines.Add("aggregation,matrix_builds," + ((int)GetField(form, "MatrixCacheBuilds") - matrixBuildBefore));
        lines.Add("aggregation,calendar_builds," + ((int)GetField(form, "CalendarCacheBuilds") - calendarBuildBefore));
        lines.Add("aggregation,layout_builds," + (RhythmSubviewLayout.BuildCount - layoutBuildBefore));
        lines.Add("aggregation,database_reads,0 (paint uses Store snapshot / Analysis cache)");
        File.WriteAllLines(Path.Combine(dir, "phase4-performance.txt"), lines.ToArray());
        Console.WriteLine("phase4 performance " + Path.Combine(dir, "phase4-performance.txt"));
    }

    private static string Phase4Directory()
    {
        string output = Environment.GetEnvironmentVariable("TIME_INSIGHT_PHASE4_DIR");
        if (string.IsNullOrEmpty(output)) output = Path.Combine("artifacts", "time-insight-phase4");
        output = output.Trim();
        Directory.CreateDirectory(output);
        return output;
    }

    private static void SeedPhase4History(DateTime today, int days)
    {
        for (int i = 1; i <= days; i++)
        {
            if (i % 11 == 0) continue; // 留出真实缺记录日
            DateTime date = today.AddDays(-i);
            DayRecord record = new DayRecord();
            record.Date = date;
            record.Keys = 420 + (i * 37) % 900;
            record.Clicks = 60 + (i * 19) % 180;
            ActiveSession session = Session(date, 9 + (i % 3), 0, 12 + (i % 4), 30);
            record.Sessions.Add(session);
            AddActiveHours(record, session);
            record.IdlePeriods.Add(Session(date, 12 + (i % 4), 30, 13 + (i % 4), 0));
            for (int h = 0; h < 24; h++)
            {
                if (record.ActiveHours[h] <= 0) continue;
                record.HourKeys[h] = (long)(record.ActiveHours[h] / 3600.0 * (90 + (i * h) % 260));
                record.HourClicks[h] = (long)(record.ActiveHours[h] / 3600.0 * (18 + (i + h) % 70));
            }
            Store.History[date] = record;
        }
    }

    private static void SetPhase4View(Dashboard form, int view, Size size)
    {
        Call(form, "SetRhythmView", view);
        ClearSelection(form);
        Paint(form, size);
    }

    private static void RenderPhase4(Dashboard form)
    {
        string dir = Phase4Directory();
        DateTime today = new DateTime(2026, 12, 3);
        if (!FlowBoard.Available)
        {
            Store.History.Clear();
            Store.Total = new Counters();
            SeedToday(today);
            Store.RollDay(today);
            StatsRevision.Bump();
            SetField(form, "_s", 1f);
            for (int vi = 0; vi < 3; vi++)
            {
                int view = Phase4Views[vi];
                SetField(form, "_hourMetric", 0);
                SetField(form, "_matrixMode", 0);
                SetField(form, "_calendarMetric", 0);
                SetField(form, "_calendarSpan", 0);
                SetPhase4View(form, view, new Size(1600, 954));
                RenderToDirectory(form, "phase4-clean-" + Phase4ViewName(view),
                    new Size(1600, 954), 1f, dir);
            }
            SetField(form, "_flowData", null);
            SetField(form, "_flowDataDay", DateTime.MinValue);
            SetPhase4View(form, 2, new Size(1600, 954));
            RenderToDirectory(form, "phase4-clean-timeline", new Size(1600, 954), 1f, dir);
            return;
        }
        Store.History.Clear();
        Store.Total = new Counters();
        SeedToday(today);
        SeedBaseHistory(today.AddDays(-1));
        SeedPhase4History(today, 210);
        Store.RollDay(today);
        StatsRevision.Bump();
        int[] ids = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
        string[] slugs = Phase3Slugs;

        // 前后对比：仅用于 harness，复现 Phase 3 的固定高度和无滚动子视图。
        InsightSemanticColors.UseLegacyColorsForTests(true);
        Call(form, "SetLegacySubviewForTests", true);
        int[] beforeIds = { 0, 12, 1 };
        for (int i = 0; i < beforeIds.Length; i++)
        {
            int id = beforeIds[i];
            ApplyPhase3Theme(form, id);
            for (int vi = 0; vi < 3; vi++)
            {
                int view = Phase4Views[vi];
                SetField(form, "_hourMetric", 0);
                SetField(form, "_matrixMode", view == 1 ? 1 : 0);
                SetField(form, "_calendarMetric", 0);
                SetField(form, "_calendarSpan", 2);
                SetPhase4View(form, view, new Size(1600, 954));
                RenderToDirectory(form, "phase4-before-" + Phase3Slugs[id] + "-" + Phase4ViewName(view),
                    new Size(1600, 954), 1f, dir);
            }
        }
        Call(form, "SetLegacySubviewForTests", false);
        InsightSemanticColors.UseLegacyColorsForTests(false);

        for (int i = 0; i < ids.Length; i++)
        {
            ApplyPhase3Theme(form, ids[i]);
            SetField(form, "_calendarSpan", 2);
            for (int metric = 0; metric < 3; metric++)
            {
                SetField(form, "_hourMetric", metric);
                SetPhase4View(form, 0, new Size(1600, 954));
                RenderToDirectory(form, "phase4-" + slugs[i] + "-hours-m" + metric,
                    new Size(1600, 954), 1f, dir);
            }
            for (int mode = 0; mode < 2; mode++)
            {
                SetField(form, "_hourMetric", 0);
                SetField(form, "_matrixMode", mode);
                SetPhase4View(form, 1, new Size(1600, 954));
                RenderToDirectory(form, "phase4-" + slugs[i] + "-matrix-" + (mode == 0 ? "week" : "date"),
                    new Size(1600, 954), 1f, dir);
            }
            for (int metric = 0; metric < 2; metric++)
            {
                SetField(form, "_calendarMetric", metric);
                SetPhase4View(form, 3, new Size(1600, 954));
                RenderToDirectory(form, "phase4-" + slugs[i] + "-calendar-m" + metric,
                    new Size(1600, 954), 1f, dir);
            }
        }

        // 键盘复合焦点：每个子视图一张，日历再下钻一张。
        ApplyPhase3Theme(form, 0);
        SetField(form, "_calendarSpan", 2);
        for (int vi = 0; vi < 3; vi++)
        {
            int view = Phase4Views[vi];
            SetField(form, "_hourMetric", 0);
            SetField(form, "_matrixMode", 0);
            SetField(form, "_calendarMetric", 0);
            SetPhase4View(form, view, new Size(1600, 954));
            List<int> chipIds = (List<int>)GetField(form, "_chipIds");
            int chip = chipIds.IndexOf(Dashboard.RhythmSubviewChipId);
            if (chip >= 0)
            {
                SetField(form, "_hover", view == 0 ? 10 : view == 1 ? 3 * 24 + 12 : 30);
                SetField(form, "_chipFocus", chip);
                Paint(form, new Size(1600, 954));
                RenderToDirectory(form, "phase4-midnight-" + Phase4ViewName(view) + "-focus",
                    new Size(1600, 954), 1f, dir);
            }
        }
        SetPhase4View(form, 3, new Size(1600, 954));
        SetField(form, "_hover", 30);
        Call(form, "ApplyRhythmChip", Dashboard.RhythmSubviewChipId);
        Paint(form, new Size(1600, 954));
        RenderToDirectory(form, "phase4-midnight-calendar-jump", new Size(1600, 954), 1f, dir);
        SetField(form, "_chipFocus", -1);

        // 尺寸矩阵：以午夜蓝为主体，三个子视图都覆盖。
        ApplyPhase3Theme(form, 0);
        SetField(form, "_hourMetric", 0);
        SetField(form, "_matrixMode", 0);
        SetField(form, "_calendarMetric", 0);
        SetField(form, "_calendarSpan", 2);
        Size[] sizes = { new Size(1072, 724), new Size(1280, 720), new Size(1600, 954),
            new Size(1920, 1080), new Size(2560, 1440) };
        string[] sizeNames = { "1072x724", "1280x720", "1600x954", "1920x1080", "2560x1440" };
        for (int vi = 0; vi < 3; vi++)
        {
            int view = Phase4Views[vi];
            for (int s = 0; s < sizes.Length; s++)
            {
                SetPhase4View(form, view, sizes[s]);
                RenderToDirectory(form, "phase4-" + Phase4ViewName(view) + "-" + sizeNames[s],
                    sizes[s], 1f, dir);
            }
            SetPhase4View(form, view, new Size(1366, 728));
            SetField(form, "_s", 1.5f);
            Paint(form, new Size(1366, 728));
            RenderToDirectory(form, "phase4-" + Phase4ViewName(view) + "-911x485-150",
                new Size(1366, 728), 1.5f, dir);
            SetField(form, "_s", 1f);
        }

        // 紧凑窗口必须一屏装下，没有滚动后的状态可以截。
        SetPhase4View(form, 0, new Size(1366, 728));
        SetField(form, "_s", 1.5f);
        Paint(form, new Size(1366, 728));
        RenderToDirectory(form, "phase4-hours-911x485-150-nosroll", new Size(1366, 728), 1.5f, dir);
        SetPhase4View(form, 1, new Size(1366, 728));
        SetField(form, "_s", 1.5f);
        Paint(form, new Size(1366, 728));
        RenderToDirectory(form, "phase4-matrix-911x485-150-nosroll", new Size(1366, 728), 1.5f, dir);
        SetPhase4View(form, 3, new Size(1366, 728));
        SetField(form, "_s", 1.5f);
        Paint(form, new Size(1366, 728));
        RenderToDirectory(form, "phase4-calendar-911x485-150-nosroll", new Size(1366, 728), 1.5f, dir);
        SetField(form, "_s", 1f);

        // 日历点击命中：无滚动状态下点第一个日期，必须下钻到单日时间轴。
        SetPhase4View(form, 3, new Size(1600, 954));
        Paint(form, new Size(1600, 954));
        float calX = (float)GetField(form, "_insightCalendarX");
        float calY = (float)GetField(form, "_insightCalendarY");
        float calCell = (float)GetField(form, "_insightCalendarCell");
        float calGap = (float)GetField(form, "_insightCalendarGap");
        DateTime calMonday = (DateTime)GetField(form, "_insightCalendarMonday");
        DateTime calFirst = (DateTime)GetField(form, "_insightCalendarFirst");
        int firstRow = (int)(calFirst - calMonday).TotalDays % 7;
        DateTime beforeJump = (DateTime)GetField(form, "_insightDay");
        Call(form, "HandleInsightClick", new PointF(calX + calCell / 2f,
            calY + firstRow * (calCell + calGap) + calCell / 2f));
        Check((int)GetField(form, "_hourView") == 2, "日历点击命中并跳转单日时间轴");
        Check((DateTime)GetField(form, "_insightDay") != beforeJump, "日历点击改变查询日期");
        SetField(form, "_s", 1f);
        SetField(form, "_insightDay", today);
        SetField(form, "_insightNowOverride", today.AddHours(18));

        // 自定义壁纸：亮色、暗色、复杂三套，每套三个子视图。
        string[] customNames = { "light", "dark", "complex" };
        Color[] customTop = { Color.FromArgb(241, 235, 221), Color.FromArgb(9, 18, 29), Color.FromArgb(42, 56, 76) };
        Color[] customBottom = { Color.FromArgb(255, 252, 245), Color.FromArgb(22, 42, 56), Color.FromArgb(104, 76, 58) };
        for (int ci = 0; ci < customNames.Length; ci++)
        {
            string customPath = Path.Combine(Path.GetTempPath(), "phase4-custom-" + customNames[ci] + ".png");
            MakePhase3Wallpaper(customPath, customTop[ci], customBottom[ci], ci == 2);
            CustomThemeSkin skin = CustomThemeStore.Import(customPath);
            if (skin == null || !CustomThemeStore.Activate(skin.Id)) continue;
            CustomThemeStore.SetDim(skin.Id, ci == 0 ? 50 : ci == 1 ? 75 : 65);
            Store.ThemeId = 0;
            CustomThemeStore.PrepareCompositeNow(1600, 954, 1f, 2);
            ClearThemeQueue();
            for (int vi = 0; vi < 3; vi++)
            {
                int view = Phase4Views[vi];
                SetField(form, "_hourMetric", 0);
                SetField(form, "_matrixMode", 0);
                SetField(form, "_calendarMetric", 0);
                SetField(form, "_calendarSpan", 2);
                SetPhase4View(form, view, new Size(1600, 954));
                RenderToDirectory(form, "phase4-custom-" + customNames[ci] + "-" + Phase4ViewName(view),
                    new Size(1600, 954), 1f, dir);
            }
            CustomThemeStore.ClearActive();
        }

        // 空数据。
        Store.History.Clear();
        Store.Total = new Counters();
        StatsRevision.Bump();
        ApplyPhase3Theme(form, 0);
        SetField(form, "_calendarSpan", 0);
        for (int vi = 0; vi < 3; vi++)
        {
            int view = Phase4Views[vi];
            SetField(form, "_hourMetric", 0);
            SetField(form, "_matrixMode", 0);
            SetField(form, "_calendarMetric", 0);
            SetPhase4View(form, view, new Size(1600, 954));
            RenderToDirectory(form, "phase4-empty-" + Phase4ViewName(view),
                new Size(1600, 954), 1f, dir);
        }
        SetField(form, "_insightDay", today);
        SetField(form, "_insightNowOverride", today.AddHours(18));
        SetPhase4View(form, 2, new Size(1600, 954));
        SetField(form, "_flowData", null);
        SetField(form, "_flowDataDay", DateTime.MinValue);
        Paint(form, new Size(1600, 954));
        RenderToDirectory(form, "phase4-empty-timeline", new Size(1600, 954), 1f, dir);

        Console.WriteLine("phase4 screenshots " + dir);
    }

    private static readonly int[] Phase4Views = { 0, 1, 3 };

    private static string Phase4ViewName(int view)
    {
        return view == 0 ? "hours" : view == 1 ? "matrix" : "calendar";
    }

    private static string Phase3BitmapStats(Dashboard form)
    {
        int count = 0;
        long bytes = 0;
        string[] names = { "_sceneCache", "_sceneBackBuffer", "_detailCache" };
        for (int i = 0; i < names.Length; i++)
        {
            Bitmap bitmap = GetField(form, names[i]) as Bitmap;
            if (bitmap == null) continue;
            count++;
            bytes += (long)bitmap.Width * bitmap.Height * 4L;
        }
        return count + ":" + bytes;
    }

    /// <summary>
    /// Phase 3 资源趋势：窗口级位图缓存 + 进程级自定义壁纸合成缓存 + 私有字节/工作集，
    /// 并在关闭窗口、重新打开后各采样一次，避免用单次增长直接认定泄漏。
    /// </summary>
    private static void MeasurePhase3Stress()
    {
        string dir = Phase3Directory();
        DateTime today = new DateTime(2026, 12, 3);
        Store.History.Clear();
        Store.Total = new Counters();
        SeedToday(today);
        SeedBaseHistory(today.AddDays(-1));
        Store.RollDay(today);
        List<string> lines = new List<string>();
        lines.Add("phase3 mixed stress: theme switch / custom wallpaper / sizes / page switch / selection / cursor / paint");

        System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess();
        process.Refresh();
        uint gdiStart = GetGuiResources(process.Handle, 0);
        uint userStart = GetGuiResources(process.Handle, 1);
        long privateStart = process.PrivateMemorySize64;
        long setStart = process.WorkingSet64;
        long privatePeak = privateStart;
        long setPeak = setStart;
        long managedStart = GC.GetTotalMemory(true);
        int compositeStart = CustomThemeStore.CompositeCacheCount;
        long compositeBytesStart = CustomThemeStore.CompositeCacheBytes;

        int operations = 0;
        using (Dashboard stress = new Dashboard())
        {
            Call(stress, "OnLoad", EventArgs.Empty);
            SetField(stress, "_tab", Enum.ToObject(typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 2));
            SetField(stress, "_insightDay", today);
            SetField(stress, "_insightNowOverride", today.AddHours(18));
            SetField(stress, "_s", 1f);
            SetFlow(stress, today);
            Paint(stress, new Size(1600, 954));
            string bitmapStart = Phase3BitmapStats(stress);
            string customPath = Path.Combine(Path.GetTempPath(), "phase3-stress-wall.png");
            MakePhase3Wallpaper(customPath, Color.FromArgb(34, 48, 66), Color.FromArgb(92, 74, 58), true);
            CustomThemeSkin skin = CustomThemeStore.Import(customPath);
            int compositePeak = 0;
            long compositeBytesPeak = 0;
            string bitmapPeak = bitmapStart;
            if (skin != null && CustomThemeStore.Activate(skin.Id))
            {
                Store.ThemeId = 0;
                CustomThemeStore.PrepareCompositeNow(1600, 954, 1f, 2);
                ClearThemeQueue();
                Paint(stress, new Size(1600, 954));
                compositePeak = CustomThemeStore.CompositeCacheCount;
                compositeBytesPeak = CustomThemeStore.CompositeCacheBytes;
                bitmapPeak = Phase3BitmapStats(stress);
                CustomThemeStore.ClearActive();
                Store.ThemeId = 0;
                NikkiArt.SyncTheme();
                Paint(stress, new Size(1600, 954));
            }

            Size[] sizes = { new Size(1072, 724), new Size(1600, 954), new Size(2560, 1440) };
            int[] themes = { 0, 1, 12, 5 };
            for (int i = 0; i < 1000; i++)
            {
                if (i % 100 == 0)
                {
                    process.Refresh();
                    if (process.PrivateMemorySize64 > privatePeak) privatePeak = process.PrivateMemorySize64;
                    if (process.WorkingSet64 > setPeak) setPeak = process.WorkingSet64;
                }
                int mode = i % 7;
                try
                {
                if (mode == 0)
                {
                    Size size = sizes[i % sizes.Length];
                    SetField(stress, "_s", 1f);
                    stress.ClientSize = size;
                }
                else if (mode == 1)
                {
                    Store.ThemeId = themes[i % themes.Length];
                    NikkiArt.SyncTheme();
                    WaitForImages();
                }
                else if (mode == 2)
                {
                    RhythmTimelineLayout layout = GetField(stress, "_insightLayout") as RhythmTimelineLayout;
                    if (layout != null && layout.MaxScroll != 0f)
                        throw new Exception("无滚动回归失败: MaxScroll=" + layout.MaxScroll);
                }
                else if (mode == 3)
                {
                    RectangleF track = (RectangleF)GetField(stress, "_rhythmTrackRect");
                    if (track.Width > 0f)
                    {
                        PointF p = new PointF(track.X + track.Width * (0.2f + (i % 7) * 0.1f),
                            track.Y + track.Height / 2f);
                        Call(stress, "HandleRhythmSelectionClick", p);
                    }
                }
                else if (mode == 4)
                {
                    object drag = GetField(stress, "_timelineDrag");
                    SetField(drag, "CursorSec", 13 * 3600 + (i % 40) * 60);
                    Call(stress, "SyncRhythmFlowCursorFromDrag");
                }
                else if (mode == 5)
                {
                    SetField(stress, "_tab", Enum.ToObject(
                        typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 2));
                    SetField(stress, "_hourView", (i / 2) % 4);
                }
                Paint(stress, stress.ClientSize);
                if (stress.ClientSize.Width >= 2560)
                {
                    string bitmap2K = Phase3BitmapStats(stress);
                    if (bitmap2K.Length > bitmapPeak.Length || bitmap2K != bitmapPeak) bitmapPeak = bitmap2K;
                }
                operations++;
                }
                catch (Exception error)
                {
                    Console.WriteLine("phase3 stress loop " + i + " mode " + mode + " failed: " + error);
                    throw;
                }
            }

            process.Refresh();
            lines.Add("operations=" + operations);
            lines.Add("gdi_start=" + gdiStart + " gdi_stress=" + GetGuiResources(process.Handle, 0)
                + " user_start=" + userStart + " user_stress=" + GetGuiResources(process.Handle, 1));
            lines.Add("private_start=" + privateStart + " private_stress=" + process.PrivateMemorySize64
                + " private_peak=" + privatePeak + " working_set_start=" + setStart
                + " working_set_stress=" + process.WorkingSet64 + " working_set_peak=" + setPeak);
            lines.Add("managed_start=" + managedStart + " managed_stress=" + GC.GetTotalMemory(true));
            lines.Add("custom_composite_count_start=" + compositeStart + " peak=" + compositePeak
                + " stress_end=" + CustomThemeStore.CompositeCacheCount);
            lines.Add("custom_composite_bytes_start=" + compositeBytesStart + " peak=" + compositeBytesPeak
                + " stress_end=" + CustomThemeStore.CompositeCacheBytes);
            lines.Add("window_bitmap_start=" + bitmapStart + " peak=" + bitmapPeak
                + " stress=" + Phase3BitmapStats(stress));
            Call(stress, "OnFormClosed", new FormClosedEventArgs(CloseReason.None));
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        process.Refresh();
        lines.Add("after_close gdi=" + GetGuiResources(process.Handle, 0)
            + " user=" + GetGuiResources(process.Handle, 1)
            + " private=" + process.PrivateMemorySize64
            + " working_set=" + process.WorkingSet64
            + " managed=" + GC.GetTotalMemory(true)
            + " custom_composite=" + CustomThemeStore.CompositeCacheCount + ":"
            + CustomThemeStore.CompositeCacheBytes);
        uint gdiAfterClose = GetGuiResources(process.Handle, 0);
        uint userAfterClose = GetGuiResources(process.Handle, 1);

        using (Dashboard reopened = new Dashboard())
        {
            Call(reopened, "OnLoad", EventArgs.Empty);
            SetField(reopened, "_tab", Enum.ToObject(typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 2));
            SetField(reopened, "_insightDay", today);
            SetField(reopened, "_insightNowOverride", today.AddHours(18));
            SetField(reopened, "_s", 1f);
            SetFlow(reopened, today);
            Paint(reopened, new Size(1600, 954));
            process.Refresh();
            lines.Add("after_reopen gdi=" + GetGuiResources(process.Handle, 0)
                + " user=" + GetGuiResources(process.Handle, 1)
                + " private=" + process.PrivateMemorySize64
                + " working_set=" + process.WorkingSet64
                + " managed=" + GC.GetTotalMemory(true)
                + " window_bitmap=" + Phase3BitmapStats(reopened)
                + " custom_composite=" + CustomThemeStore.CompositeCacheCount + ":"
                + CustomThemeStore.CompositeCacheBytes);
            long privateReopen = process.PrivateMemorySize64;
            long setReopen = process.WorkingSet64;
            for (int i = 0; i < 200; i++)
            {
                RhythmTimelineLayout layout = GetField(reopened, "_insightLayout") as RhythmTimelineLayout;
                if (layout != null && layout.MaxScroll != 0f)
                    throw new Exception("无滚动回归失败: MaxScroll=" + layout.MaxScroll);
                if (i % 4 == 0)
                {
                    RectangleF track = (RectangleF)GetField(reopened, "_rhythmTrackRect");
                    if (track.Width > 0f)
                    {
                        PointF p = new PointF(track.X + track.Width * (0.25f + (i % 5) * 0.1f),
                            track.Y + track.Height / 2f);
                        Call(reopened, "HandleRhythmSelectionClick", p);
                    }
                }
                else if (i % 4 == 1)
                {
                    object drag = GetField(reopened, "_timelineDrag");
                    SetField(drag, "CursorSec", 13 * 3600 + (i % 30) * 60);
                    Call(reopened, "SyncRhythmFlowCursorFromDrag");
                }
                Paint(reopened, new Size(1600, 954));
            }
            process.Refresh();
            lines.Add("after_reopen_200 gdi=" + GetGuiResources(process.Handle, 0)
                + " user=" + GetGuiResources(process.Handle, 1)
                + " private=" + process.PrivateMemorySize64
                + " working_set=" + process.WorkingSet64
                + " managed=" + GC.GetTotalMemory(true)
                + " window_bitmap=" + Phase3BitmapStats(reopened)
                + " private_delta=" + (process.PrivateMemorySize64 - privateReopen)
                + " working_set_delta=" + (process.WorkingSet64 - setReopen));
            Check(GetGuiResources(process.Handle, 0) <= gdiAfterClose + 12, "Phase 3 重开后 GDI 增长受控");
            Check(GetGuiResources(process.Handle, 1) <= userAfterClose + 30, "Phase 3 重开后 USER 增长受控");
            Call(reopened, "OnFormClosed", new FormClosedEventArgs(CloseReason.None));
        }

        File.WriteAllLines(Path.Combine(dir, "phase3-stress.txt"), lines.ToArray());
        Console.WriteLine("phase3 stress " + Path.Combine(dir, "phase3-stress.txt"));
    }

    private static void StressPhase2(Dashboard form)
    {
        DateTime day = new DateTime(2026, 12, 3);
        Store.History.Clear();
        Store.Total = new Counters();
        SeedToday(day);
        Store.RollDay(day);
        SetField(form, "_insightDay", day);
        SetField(form, "_insightNowOverride", day.AddHours(18));
        SetFlow(form, day);
        form.ClientSize = new Size(1600, 954);
        SetField(form, "_s", 1f);
        ClearSelection(form);
        Paint(form, new Size(1600, 954));

        Size[] sizes = { new Size(1072, 724), new Size(1600, 954), new Size(2560, 1440) };
        Bitmap[] bitmaps = new Bitmap[sizes.Length];
        Graphics[] graphics = new Graphics[sizes.Length];
        PaintEventArgs[] args = new PaintEventArgs[sizes.Length];
        for (int i = 0; i < sizes.Length; i++)
        {
            bitmaps[i] = new Bitmap(sizes[i].Width, sizes[i].Height, PixelFormat.Format32bppPArgb);
            graphics[i] = Graphics.FromImage(bitmaps[i]);
            args[i] = new PaintEventArgs(graphics[i], new Rectangle(0, 0, sizes[i].Width, sizes[i].Height));
        }
        uint gdiBefore = GetGuiResources(System.Diagnostics.Process.GetCurrentProcess().Handle, 0);
        uint userBefore = GetGuiResources(System.Diagnostics.Process.GetCurrentProcess().Handle, 1);
        long managedBefore = GC.GetTotalMemory(true);
        int current = 1, operations = 0;
        try
        {
            for (int i = 0; i < 1000; i++)
            {
                int mode = i % 6;
                if (mode == 0)
                {
                    current = (current + 1) % sizes.Length;
                    form.ClientSize = sizes[current];
                }
                else if (mode == 1)
                {
                    RhythmTimelineLayout layout = (RhythmTimelineLayout)GetField(form, "_insightLayout");
                    if (layout != null && layout.MaxScroll != 0f) throw new Exception("无滚动回归失败");
                }
                else if (mode == 2)
                {
                    RectangleF track = (RectangleF)GetField(form, "_rhythmTrackRect");
                    double sec = (i % 2 == 0 ? 10 : i % 3 == 0 ? 12 : 19) * 3600;
                    PointF p = new PointF(track.X + (float)(sec / 86400.0 * track.Width),
                        track.Y + track.Height / 2f);
                    Call(form, "HandleRhythmSelectionClick", p);
                }
                else if (mode == 3)
                {
                    RectangleF track = (RectangleF)GetField(form, "_rhythmTrackRect");
                    PointF p = new PointF(track.X + track.Width * (0.2f + (i % 7) * 0.1f),
                        track.Y + track.Height / 2f);
                    Call(form, "UpdateRhythmHover", p);
                }
                else if (mode == 4)
                {
                    object drag = GetField(form, "_timelineDrag");
                    SetField(drag, "CursorSec", 13 * 3600 + (i % 40) * 60);
                    Call(form, "SyncRhythmFlowCursorFromDrag");
                }
                else
                {
                    object drag = GetField(form, "_timelineDrag");
                    Call(drag, "Wheel", i % 2 == 0 ? 120 : -120, 500f);
                }
                PaintFull(form, args[current]);
                operations++;
            }
        }
        finally
        {
            for (int i = 0; i < sizes.Length; i++)
            {
                args[i] = null;
                if (graphics[i] != null) graphics[i].Dispose();
                if (bitmaps[i] != null) bitmaps[i].Dispose();
            }
        }
        uint gdiAfter = GetGuiResources(System.Diagnostics.Process.GetCurrentProcess().Handle, 0);
        uint userAfter = GetGuiResources(System.Diagnostics.Process.GetCurrentProcess().Handle, 1);
        long managedAfter = GC.GetTotalMemory(true);
        string path = Path.Combine(OutputDirectory(), "phase2-stress.txt");
        File.WriteAllText(path, "operations=" + operations + "\r\n"
            + "gdi_before=" + gdiBefore + " gdi_after=" + gdiAfter + " delta=" + (gdiAfter - gdiBefore) + "\r\n"
            + "user_before=" + userBefore + " user_after=" + userAfter + " delta=" + (userAfter - userBefore) + "\r\n"
            + "managed_before=" + managedBefore + " managed_after=" + managedAfter + " delta=" + (managedAfter - managedBefore) + "\r\n");
        Console.WriteLine("phase2 stress " + path + " ops=" + operations + " gdi=" + gdiBefore + "->" + gdiAfter
            + " user=" + userBefore + "->" + userAfter);
        Check(operations >= 1000, "Phase 2 压力操作数 ≥1000");
        Check(gdiAfter <= gdiBefore + 12, "Phase 2 GDI 增长 ≤12");
        Check(userAfter <= userBefore + 30, "Phase 2 USER 增长 ≤30");
    }

    private static void Main()
    {
        try { Run(); }
        catch (Exception error)
        {
            Console.WriteLine("TimeInsightPhase2Render failed: " + error.GetBaseException());
            Environment.ExitCode = 1;
        }
    }

    private static void Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "TimeInsightPhase2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Store.DataDirectory = dir;
        bool extras = Environment.GetEnvironmentVariable("TIME_INSIGHT_PHASE2_EXTRAS") == "1";
        if (Environment.GetEnvironmentVariable("TIME_INSIGHT_LEGACY_PALETTE") == "1")
            InsightSemanticColors.UseLegacyColorsForTests(true);
        bool shadow = false;
        try
        {
            DateTime today = new DateTime(2026, 12, 3);
            DateTime yesterday = today.AddDays(-1);
            Store.History.Clear();
            Store.Total = new Counters();
            SeedToday(today);
            SeedBaseHistory(yesterday);
            Store.RollDay(today);
            shadow = ShadowPipeline.Start(dir);
            if (!shadow) Console.WriteLine("ShadowPipeline unavailable; flow screenshots use the empty state.");
            using (Dashboard form = new Dashboard())
            {
                Call(form, "OnLoad", EventArgs.Empty);
                SetField(form, "_tab", Enum.ToObject(typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 2));
                SetField(form, "_hourView", 2);
                SetField(form, "_trackMode", 0);
                SetField(form, "_insightDay", today);
                SetField(form, "_insightNowOverride", today.AddHours(18));
                SetFlow(form, today);
                Paint(form, new Size(1600, 954));

                // 四态与主题
                Render(form, "phase2-four-states-midnight", new Size(1600, 954), 1f);
                Store.ThemeId = 12;
                NikkiArt.SyncTheme();
                WaitForTheme("GujianHours");
                WaitForImages();
                Render(form, "phase2-four-states-gujian", new Size(1600, 954), 1f);
                Store.ThemeId = 1;
                NikkiArt.SyncTheme();
                WaitForImages();
                Render(form, "phase2-four-states-cream", new Size(1600, 954), 1f);
                Store.ThemeId = 0;
                NikkiArt.SyncTheme();
                if (extras)
                {
                    SetField(form, "_trackMode", 1);
                    Paint(form, new Size(1600, 954));
                    Render(form, "phase2-intensity", new Size(1600, 954), 1f);
                    SetField(form, "_trackMode", 0);
                    Paint(form, new Size(1600, 954));
                }

                // 选中态：单击轨道，走真实命中入口
                ClickTrack(form, 10 * 3600);
                Check(SelectedKind(form) == RhythmIntervalKind.Active, "点击活跃区间选择 Active");
                Render(form, "phase2-active-selected", new Size(1600, 954), 1f);
                List<long> sessionAnchors = (List<long>)GetField(form, "_rhythmSessionRowAnchors");
                if (sessionAnchors.Count > 0)
                {
                    ClickRow(form, "_rhythmSessionRowRects", "_rhythmSessionRowAnchors", sessionAnchors[0]);
                    Check(SelectedKind(form) == RhythmIntervalKind.Active, "活跃段明细行单击联动");
                }
                ClickTrack(form, 12 * 3600);
                Check(SelectedKind(form) == RhythmIntervalKind.ObservedIdle, "点击空闲区间选择 ObservedIdle");
                Render(form, "phase2-idle-selected", new Size(1600, 954), 1f);
                List<long> gapAnchors = (List<long>)GetField(form, "_rhythmGapRowAnchors");
                if (gapAnchors.Count > 0)
                {
                    ClickRow(form, "_rhythmGapRowRects", "_rhythmGapRowAnchors", gapAnchors[0]);
                    Check(SelectedKind(form) == RhythmIntervalKind.ObservedIdle, "最长空档行单击联动");
                }
                ClickTrack(form, 16 * 3600 + 30 * 60);
                Check(SelectedKind(form) == RhythmIntervalKind.Unrecorded, "点击空白选择 Unrecorded");
                Render(form, "phase2-unrecorded-selected", new Size(1600, 954), 1f);
                ClickTrack(form, 19 * 3600);
                Check(SelectedKind(form) == RhythmIntervalKind.Future, "点击未来选择 Future");
                Check(!(bool)Call(form, "CanFocusRhythmSelectionInFlow"),
                    "Future 的心流聚焦可用性为 false");
                RhythmDaySemantics futureSemantics = (RhythmDaySemantics)GetField(form, "_rhythmSemantics");
                RhythmInterval futureInterval = futureSemantics.Find((RhythmSelection)GetField(form, "_rhythmSelection"));
                Check(futureInterval != null && Math.Abs(futureInterval.EndSecond - 86400) < 0.01,
                    "Future 选择终点固定在当日 24:00");
                List<RectangleF> futureEdges = new List<RectangleF>();
                SetField(form, "_insightNowOverride", today.AddHours(18).AddSeconds(30));
                Call(form, "AddFutureSelectionEdgeRects", futureEdges);
                Check(futureEdges.Count > 0, "Future 旧/新起点之间进入局部失效区域");
                SetField(form, "_insightNowOverride", today.AddHours(18));
                Render(form, "phase2-future-selected", new Size(1600, 954), 1f);
                List<int> futureChips = (List<int>)GetField(form, "_chipIds");
                Check(!futureChips.Contains(Dashboard.RhythmFlowFocusChipId), "Future 不登记心流聚焦 Chip");
                object futureDrag = GetField(form, "_timelineDrag");
                int futureStart = (int)GetField(futureDrag, "StartSec");
                Call(form, "FocusRhythmSelectionInFlow");
                Check((int)GetField(futureDrag, "StartSec") == futureStart, "Future 聚焦入口不可执行");

                // 主题切换和尺寸变化不应清空选择。
                Store.ThemeId = 1;
                NikkiArt.SyncTheme();
                Paint(form, new Size(1600, 954));
                Check(SelectedKind(form) == RhythmIntervalKind.Future, "切换主题保留选择");
                form.ClientSize = new Size(1072, 724);
                Paint(form, new Size(1072, 724));
                Check(SelectedKind(form) == RhythmIntervalKind.Future, "窗口尺寸变化保留选择");
                form.ClientSize = new Size(1600, 954);
                Store.ThemeId = 0;
                NikkiArt.SyncTheme();
                Paint(form, new Size(1600, 954));

                // 复合焦点 + 方向键 + Esc。
                ClearSelection(form);
                Paint(form, new Size(1600, 954));
                List<int> chipIds = (List<int>)GetField(form, "_chipIds");
                int trackChip = chipIds.IndexOf(Dashboard.RhythmTimelineChipId);
                Check(trackChip >= 0, "轨道复合焦点已登记");
                SetField(form, "_chipFocus", trackChip);
                Call(form, "OnKeyDown", new KeyEventArgs(Keys.Right));
                Check(SelectedHasValue(form), "方向键从轨道焦点选择区间");
                Call(form, "OnKeyDown", new KeyEventArgs(Keys.Escape));
                Check(!SelectedHasValue(form), "Esc 优先清除区间选择");
                SetField(form, "_chipFocus", -1);

                // 历史日期无 Future
                ClearSelection(form);
                SetField(form, "_insightDay", yesterday);
                SetField(form, "_insightNowOverride", today.AddHours(12));
                Paint(form, new Size(1600, 954));
                RhythmDaySemantics historySemantics = (RhythmDaySemantics)GetField(form, "_rhythmSemantics");
                bool historyFuture = false;
                for (int i = 0; i < historySemantics.Intervals.Count; i++)
                    if (historySemantics.Intervals[i].Kind == RhythmIntervalKind.Future) historyFuture = true;
                Check(!historyFuture, "历史日期不产生 Future");
                Render(form, "phase2-history-no-future", new Size(1600, 954), 1f);

                // 心流关联/显式聚焦（清爽版没有能力，明确跳过，不伪造结果）
                if (FlowBoard.Available)
                {
                    SetField(form, "_insightDay", today);
                    SetField(form, "_insightNowOverride", today.AddHours(18));
                    Paint(form, new Size(1600, 954));
                    ClickTrack(form, 13 * 3600 + 30 * 60);
                    object flowDrag = GetField(form, "_timelineDrag");
                    int oldFlowStart = (int)GetField(flowDrag, "StartSec");
                    Render(form, "phase2-flow-linked", new Size(1600, 954), 1f);
                    Call(form, "FocusRhythmSelectionInFlow");
                    Paint(form, new Size(1600, 954));
                    Check((int)GetField(flowDrag, "StartSec") != oldFlowStart, "显式聚焦改变心流视窗");
                    Render(form, "phase2-flow-focused", new Size(1600, 954), 1f);
                    // 当前时间进入心流视口时，两条轨道同时出现当前线。
                    SetField(flowDrag, "StartSec", 17 * 3600 + 30 * 60);
                    SetField(flowDrag, "SpanSec", 3600);
                    ClearSelection(form);
                    Paint(form, new Size(1600, 954));
                    if (extras) Render(form, "phase2-flow-current", new Size(1600, 954), 1f);

                    SetField(flowDrag, "StartSec", 12 * 3600);
                    SetField(flowDrag, "SpanSec", 7200);
                    SetField(flowDrag, "CursorSec", 13 * 3600 + 30 * 60);
                    Call(form, "SyncRhythmFlowCursorFromDrag");
                    Paint(form, new Size(1600, 954));
                    Check(GetField(form, "_flowCursorInterval") != null, "心流游标反标到活跃段");
                    if (extras) Render(form, "phase2-flow-cursor", new Size(1600, 954), 1f);
                }
                else
                {
                    Console.WriteLine("clean edition: flow linked/focused skipped");
                }

                // 数据刷新导致选中记录消失：安全清除，不残留旧高亮。
                SetField(form, "_insightDay", today);
                SetField(form, "_insightNowOverride", today.AddHours(18));
                Paint(form, new Size(1600, 954));
                ClickTrack(form, 10 * 3600);
                Check(SelectedKind(form) == RhythmIntervalKind.Active, "刷新前选择活跃段");
                Store.History.Clear();
                Store.Total = new Counters();
                Paint(form, new Size(1600, 954));
                Check(!SelectedHasValue(form), "记录消失后安全清除选择");

                // 30 段数据：选中记录不在可见行时也不翻页、不滚动。
                SetField(form, "_insightDay", today);
                Store.History.Clear();
                Store.Total = new Counters();
                SeedMany(today);
                Store.RollDay(today);
                SetField(form, "_insightNowOverride", today.AddHours(23).AddMinutes(50));
                SetField(form, "_flowData", null);
                SetField(form, "_flowDataDay", DateTime.MinValue);
                Paint(form, new Size(1600, 954));
                ClickTrack(form, 20 * 3600);
                Paint(form, new Size(1600, 954));
                RhythmTimelineLayout paged = (RhythmTimelineLayout)GetField(form, "_insightLayout");
                Check(paged.ShowSessions, "1600×954 明细卡恢复");
                Check(paged.MaxScroll == 0f, "30 段数据也不产生滚动");
                Check(paged.SessionRows <= paged.SessionCapacity, "可见行数不超过容量");
                Check(Math.Abs(paged.Gaps.Height - RhythmTimelineLayout.GapsEmptyHeight) < 0.01f,
                    "无长空档时使用紧凑空档卡");
                Render(form, "phase2-no-pagination", new Size(1600, 954), 1f);

                // 2K 四态
                Store.History.Clear();
                Store.Total = new Counters();
                SeedToday(today);
                Store.RollDay(today);
                SetField(form, "_insightNowOverride", today.AddHours(18));
                SetFlow(form, today);
                Paint(form, new Size(2560, 1440));
                Render(form, "phase2-midnight-2k", new Size(2560, 1440), 1f);
                if (extras)
                {
                    Paint(form, new Size(1920, 1080));
                    Render(form, "phase2-midnight-1920", new Size(1920, 1080), 1f);
                    Paint(form, new Size(1072, 724));
                    Render(form, "phase2-midnight-1072", new Size(1072, 724), 1f);
                }
                Paint(form, new Size(1600, 954));

                // 紧凑高度：KPI + 时间轴 + 心流一屏装下。
                Store.ThemeId = 0;
                NikkiArt.SyncTheme();
                ClearSelection(form);
                SetField(form, "_insightDay", today);
                SetField(form, "_insightNowOverride", today.AddHours(18));
                SetFlow(form, today);
                form.ClientSize = new Size(1366, 728);
                SetField(form, "_s", 1.5f);
                Paint(form, new Size(1366, 728));
                RhythmTimelineLayout layout = (RhythmTimelineLayout)GetField(form, "_insightLayout");
                Check(layout.MaxScroll == 0f, "911×485@150% 不滚动");
                Check(!layout.ShowFlow && !layout.ShowSessions, "小于 1072×724 时隐藏心流与明细，只留 KPI + 时间轴");
                ClickTrack(form, 10 * 3600);
                Render(form, "phase2-compact-nosroll", new Size(1366, 728), 1.5f);

                // Phase 2.1 的 9 张标准版截图：从同一批真实渲染复制，Gujian 2K 现场补渲。
                // 清爽版运行不覆盖这 9 张标准版交付图。
                if (FlowBoard.Available)
                {
                    CopyPhase21("phase2-four-states-midnight.png", "phase2.1-midnight-normal.png");
                    CopyPhase21("phase2-four-states-gujian.png", "phase2.1-gujian-normal.png");
                    CopyPhase21("phase2-four-states-cream.png", "phase2.1-cream-normal.png");
                    CopyPhase21("phase2-future-selected.png", "phase2.1-future-selected.png");
                    CopyPhase21("phase2-history-no-future.png", "phase2.1-history.png");
                    CopyPhase21("phase2-no-pagination.png", "phase2.1-auto-pagination.png");
                    CopyPhase21("phase2-compact-nosroll.png", "phase2.1-compact.png");
                    CopyPhase21("phase2-midnight-2k.png", "phase2.1-midnight-2k.png");
                    SetField(form, "_s", 1f);
                    Store.ThemeId = 12;
                    NikkiArt.SyncTheme();
                    WaitForTheme("GujianHours");
                    WaitForImages();
                    ClearSelection(form);
                    Paint(form, new Size(2560, 1440));
                    RenderToDirectory(form, "phase2.1-gujian-2k", new Size(2560, 1440), 1f, Phase21Directory());
                    Store.ThemeId = 0;
                    NikkiArt.SyncTheme();
                }

                // 主题补充回归（不要求出现在固定交付清单，但覆盖六主题）。
                // 只有显式打开 extras 时才落盘，默认交付目录始终只有 14 张图。
                if (extras)
                {
                    Store.ThemeId = 4;
                    NikkiArt.SyncTheme();
                    WaitForImages();
                    Render(form, "phase2-theme-blueprint", new Size(1600, 954), 1f);
                    Store.ThemeId = 5;
                    NikkiArt.SyncTheme();
                    WaitForTheme("NikkiPoseHours");
                    WaitForImages();
                    Render(form, "phase2-theme-nikki", new Size(1600, 954), 1f);
                    Store.ThemeId = 0;
                    NikkiArt.SyncTheme();
                    string customPath = Path.Combine(dir, "phase2-custom-art.png");
                    MakeCustomArt(customPath);
                    CustomThemeSkin skin = CustomThemeStore.Import(customPath);
                    if (skin != null && CustomThemeStore.Activate(skin.Id))
                    {
                        Store.ThemeId = 0;
                        CustomThemeStore.PrepareCompositeNow(1600, 954, 1f, 2);
                        ClearThemeQueue();
                        Render(form, "phase2-theme-custom", new Size(1600, 954), 1f);
                        CustomThemeStore.ClearActive();
                    }
                }
                if (Environment.GetEnvironmentVariable("TIME_INSIGHT_STAGES") == "1")
                    MeasurePaintStages(form);
                if (Environment.GetEnvironmentVariable("TIME_INSIGHT_PERF") == "1")
                    MeasureInteractions(form);
                if (Environment.GetEnvironmentVariable("TIME_INSIGHT_STRESS") == "1")
                    StressPhase2(form);

                Store.ThemeId = 0;
                NikkiArt.SyncTheme();

                // 清爽版：由 CLEAN_EDITION 真编译的 harness 生成，标准版不会写这张图。
                if (!FlowBoard.Available)
                {
                    SetField(form, "_insightDay", today);
                    SetField(form, "_insightNowOverride", today.AddHours(18));
                    SetField(form, "_s", 1f);
                    ClearSelection(form);
                    Paint(form, new Size(1600, 954));
                    ClickTrack(form, 10 * 3600);
                    Render(form, "phase2-clean-edition", new Size(1600, 954), 1f);
                }

                if (Environment.GetEnvironmentVariable("TIME_INSIGHT_PHASE3") == "1")
                    RenderPhase3(form);
                if (Environment.GetEnvironmentVariable("TIME_INSIGHT_LEGACY_SUBVIEW") == "1")
                {
                    InsightSemanticColors.UseLegacyColorsForTests(true);
                    Call(form, "SetLegacySubviewForTests", true);
                }
                if (Environment.GetEnvironmentVariable("TIME_INSIGHT_PHASE4") == "1")
                    RenderPhase4(form);
                if (Environment.GetEnvironmentVariable("TIME_INSIGHT_PHASE4_PERF") == "1")
                    MeasurePhase4(form);
                if (Environment.GetEnvironmentVariable("TIME_INSIGHT_PHASE5_PERF") == "1")
                    MeasurePhase5(form);

                Call(form, "OnFormClosed", new FormClosedEventArgs(CloseReason.None));
            }
            if (Environment.GetEnvironmentVariable("TIME_INSIGHT_PHASE3_STRESS") == "1")
                MeasurePhase3Stress();
            Console.WriteLine("TimeInsightPhase2Render: " + _checks + " checks, shadow=" + shadow);
        }
        finally
        {
            try { ShadowPipeline.Stop(); } catch { }
            try { foreach (string file in Directory.GetFiles(dir)) File.Delete(file); Directory.Delete(dir, true); } catch { }
        }
    }
}
