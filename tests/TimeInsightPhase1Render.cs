using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>
/// 时间洞察 2.0 / 第一阶段离屏验收。
/// 只负责合成数据、离屏绘制、截图与耗时采样；不修改任何统计逻辑。
/// 输出目录由 TIME_INSIGHT_PREVIEW_DIR 指定，默认 artifacts/time-insight-phase1。
/// 文件名前缀由 TIME_INSIGHT_PHASE 指定（before / after）。
/// </summary>
internal static class TimeInsightPhase1Render
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr process, uint flags);
    private static int _checks;
    private static string _phase = "after";
    private static uint _gdiFormStart;
    private static uint _userFormStart;
    private static bool _stressRan;
    private static string _stressPath = "";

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

    private static void Main()
    {
        try
        {
            Run();
        }
        catch (Exception error)
        {
            Console.WriteLine("TimeInsightPhase1Render failed: " + error.GetBaseException());
            Environment.ExitCode = 1;
        }
    }

    private static ActiveSession Session(DateTime day, int sh, int sm, int eh, int em)
    {
        ActiveSession s = new ActiveSession();
        s.Start = day.AddHours(sh).AddMinutes(sm);
        s.End = day.AddHours(eh).AddMinutes(em);
        s.Seconds = (s.End - s.Start).TotalSeconds;
        return s;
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

    private static void SeedDay(DateTime day, bool today)
    {
        DayRecord record = new DayRecord();
        record.Date = day;
        record.Keys = 3820;
        record.Clicks = 760;
        record.Sessions.Add(Session(day, 9, 5, 11, 42));
        record.Sessions.Add(Session(day, 13, 12, 16, 38));
        record.Sessions.Add(Session(day, 19, 20, 21, 55));
        record.Sessions.Add(Session(day, 22, 5, 22, 48));
        for (int i = 0; i < record.Sessions.Count; i++) AddActiveHours(record, record.Sessions[i]);
        record.IdlePeriods.Add(Session(day, 11, 42, 13, 12));
        record.IdlePeriods.Add(Session(day, 16, 38, 19, 20));
        record.IdlePeriods.Add(Session(day, 21, 55, 22, 5));
        record.IdlePeriods.Add(Session(day, 22, 48, 23, 40));
        for (int i = 0; i < record.IdlePeriods.Count; i++) record.IdleSeconds += record.IdlePeriods[i].Seconds;
        Store.History[day] = record;
    }

    private static void Seed()
    {
        Store.History.Clear();
        Store.Total = new Counters();
        SeedDay(DateTime.Today, true);
        SeedDay(DateTime.Today.AddDays(-1), false);
        Store.RollDay(DateTime.Today);
    }

    private static FlowSegment Segment(DateTime day, int sh, int sm, int eh, int em, FlowState state, int keyBase)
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

    private static FlowBoardData BuildFlowData()
    {
        FlowBoardData data = new FlowBoardData();
        data.Day = DateTime.Today;
        data.HasData = true;
        data.Report = new FlowReport();
        FlowSegment early = Segment(data.Day, 9, 5, 9, 30, FlowState.Normal, 24);
        FlowSegment deep = Segment(data.Day, 9, 30, 10, 55, FlowState.Deep, 48);
        FlowSegment normal1 = Segment(data.Day, 10, 55, 11, 42, FlowState.Normal, 30);
        FlowSegment idle1 = Segment(data.Day, 11, 42, 13, 12, FlowState.Idle, 0);
        FlowSegment frag = Segment(data.Day, 13, 12, 13, 40, FlowState.Fragmented, 31);
        FlowSegment normal2 = Segment(data.Day, 13, 40, 16, 38, FlowState.Normal, 26);
        FlowSegment idle2 = Segment(data.Day, 16, 38, 19, 20, FlowState.Idle, 0);
        FlowSegment deep2 = Segment(data.Day, 19, 20, 20, 45, FlowState.Deep, 44);
        FlowSegment normal3 = Segment(data.Day, 20, 45, 21, 55, FlowState.Normal, 28);
        FlowSegment idle3 = Segment(data.Day, 21, 55, 22, 5, FlowState.Idle, 0);
        FlowSegment normal4 = Segment(data.Day, 22, 5, 22, 48, FlowState.Normal, 22);
        FlowSegment idle4 = Segment(data.Day, 22, 48, 23, 40, FlowState.Idle, 0);
        FlowSegment[] segments = { early, deep, normal1, idle1, frag, normal2, idle2, deep2, normal3, idle3, normal4, idle4 };
        for (int i = 0; i < segments.Length; i++) data.Report.Segments.Add(segments[i]);
        data.Report.FocusScore = 41.0;
        data.Report.LongestDeepMs = deep.LengthMs > deep2.LengthMs ? deep.LengthMs : deep2.LengthMs;
        data.Report.LongestFocusMs = normal2.LengthMs;
        data.Report.Parts.DeepShare = 0.30;
        data.Report.Parts.NormalShare = 0.65;
        data.Report.Parts.Stickiness = 0.66;
        data.Report.Parts.Calm = 0.80;
        for (int i = 0; i < segments.Length; i++)
        {
            FlowSegment s = segments[i];
            if (s.State == FlowState.Deep) data.DeepMs += s.LengthMs;
            else if (s.State == FlowState.Normal) data.NormalMs += s.LengthMs;
            else if (s.State == FlowState.Fragmented) data.FragmentedMs += s.LengthMs;
            else data.IdleMs += s.LengthMs;
        }
        data.Costs.Add(new ContextSwitchStat { ProcessName = "chrome.exe", CategoryId = 8, Count = 7, AvgLagSeconds = 212, MedianLagSeconds = 190, TotalLagSeconds = 1484 });
        data.Costs.Add(new ContextSwitchStat { ProcessName = "WeChat.exe", CategoryId = 8, Count = 4, AvgLagSeconds = 96, MedianLagSeconds = 88, TotalLagSeconds = 384 });
        return data;
    }

    private static void SetFlow(Dashboard form)
    {
        FlowBoardData data = BuildFlowData();
        SetField(form, "_flowData", data);
        SetField(form, "_flowDataDay", DateTime.Today);
        SetField(form, "_flowDataAt", DateTime.Now);
        SetField(form, "_flowViewDay", DateTime.Today);
        SetField(form, "_flowViewApplied", true);
        object drag = GetField(form, "_timelineDrag");
        SetField(drag, "StartSec", 8 * 3600 + 35 * 60);
        SetField(drag, "SpanSec", 14 * 3600 + 43 * 60);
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
            using (LinearGradientBrush bg = new LinearGradientBrush(new Rectangle(0, 0, 1600, 954),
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

    private static void RenderFlowClean(Dashboard form)
    {
        // 清爽版必须由 CLEAN_EDITION 真编译产出；标准版这里只做视觉预演，不当作验收截图。
        if (!FlowBoard.Available)
        {
            Console.WriteLine("clean edition: simulated capsule skipped; true clean screenshot is clean-midnight-1600x954.png");
            return;
        }
        using (Bitmap bitmap = new Bitmap(1600, 954))
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.Clear(ArtTheme.Current.Background);
            Call(form, "PaintCardBase", g, 24f, 630f, 1552f, 96f);
            Call(form, "DrawFlowCapsule", g, 40f, 670f, 1520f, FlowBoard.CleanHint);
            string path = Path.Combine(OutputDirectory(), _phase + "-flow-clean-simulated.png");
            bitmap.Save(path, ImageFormat.Png);
            Console.WriteLine("saved " + path + " (simulated capsule; not clean-build acceptance evidence)");
        }
    }

    private static void Render(Dashboard form, string name, Size size, float scale)
    {
        SetField(form, "_s", scale);
        form.ClientSize = size;
        using (Bitmap bitmap = new Bitmap(size.Width, size.Height))
        {
            using (Graphics graphics = Graphics.FromImage(bitmap))
                Call(form, "OnPaint", new PaintEventArgs(graphics, new Rectangle(Point.Empty, bitmap.Size)));
            string path = Path.Combine(OutputDirectory(), _phase + "-" + name + ".png");
            Console.WriteLine("saving " + Path.GetFullPath(path));
            using (MemoryStream stream = new MemoryStream())
            {
                bitmap.Save(stream, ImageFormat.Png);
                File.WriteAllBytes(path, stream.ToArray());
            }
            Console.WriteLine("saved " + path);
        }
    }

    private static void RenderAt(Dashboard form, string name, int width, int height, float scale)
    {
        Render(form, name, new Size(width, height), scale);
    }

    private static string OutputDirectory()
    {
        string output = Environment.GetEnvironmentVariable("TIME_INSIGHT_PREVIEW_DIR");
        if (string.IsNullOrEmpty(output)) output = Path.Combine("artifacts", "time-insight-phase1");
        output = output.Trim();
        Directory.CreateDirectory(output);
        return output;
    }

    private static void Run()
    {
        if (Environment.GetEnvironmentVariable("TIME_INSIGHT_LEGACY_PALETTE") == "1")
            InsightSemanticColors.UseLegacyColorsForTests(true);
        string phase = Environment.GetEnvironmentVariable("TIME_INSIGHT_PHASE");
        if (!string.IsNullOrEmpty(phase)) _phase = phase.Trim();
        string dir = Path.Combine(Path.GetTempPath(), "TimeInsightPhase1-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Store.DataDirectory = dir;
        bool shadow = false;
        bool reliable = Environment.GetEnvironmentVariable("TIME_INSIGHT_PERF") == "1";
        bool stress = Environment.GetEnvironmentVariable("TIME_INSIGHT_STRESS") == "1";
        _gdiFormStart = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
        _userFormStart = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
        try
        {
            Seed();
            shadow = ShadowPipeline.Start(dir);
            if (!shadow) Console.WriteLine("ShadowPipeline unavailable; flow data screenshots will use the fallback card path.");
            Check(shadow || !FlowBoard.Available, "能力探测与阴影写库一致");
            using (Dashboard form = new Dashboard())
            {
                Call(form, "OnLoad", EventArgs.Empty);
                SetField(form, "_tab", Enum.ToObject(typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 2));
                SetField(form, "_hourView", 2);
                SetField(form, "_trackMode", 0);
                SetField(form, "_insightDay", DateTime.Today);
                SetFlow(form);
                RenderAt(form, "midnight-1600x954", 1600, 954, 1f);
                RenderAt(form, "midnight-1072x724", 1072, 724, 1f);
                RenderAt(form, "midnight-1920x1080", 1920, 1080, 1f);
                RenderAt(form, "midnight-2560x1440", 2560, 1440, 1f);
                RenderAt(form, "midnight-1366x768-150", 2049, 1152, 1.5f);
                RenderAt(form, "midnight-911x485-150", 1366, 728, 1.5f);
                Measure(form, "perf-baseline");

                Store.ThemeId = 12;
                NikkiArt.SyncTheme();
                WaitForTheme("GujianHours");
                RenderAt(form, "gujian-1600x954", 1600, 954, 1f);

                int[] themeIds = { 1, 4, 5 };
                string[] themeNames = { "cream", "blueprint", "nikki" };
                for (int i = 0; i < themeIds.Length; i++)
                {
                    Store.ThemeId = themeIds[i];
                    CustomThemeStore.ClearActive();
                    NikkiArt.SyncTheme();
                    if (themeIds[i] == 5) WaitForTheme("NikkiPoseHours");
                    RenderAt(form, themeNames[i] + "-1600x954", 1600, 954, 1f);
                }

                string customPath = Path.Combine(dir, "custom-art.png");
                MakeCustomArt(customPath);
                CustomThemeSkin skin = CustomThemeStore.Import(customPath);
                if (skin != null && CustomThemeStore.Activate(skin.Id))
                {
                    Store.ThemeId = 0;
                    CustomThemeStore.PrepareCompositeNow(1600, 954, 1f, 2);
                    ClearThemeQueue();
                    RenderAt(form, "custom-1600x954", 1600, 954, 1f);
                    CustomThemeStore.ClearActive();
                }

                Store.ThemeId = 0;
                NikkiArt.SyncTheme();
                SetField(form, "_flowData", null);
                SetField(form, "_flowDataDay", DateTime.MinValue);
                RenderAt(form, "flow-empty-1600x954", 1600, 954, 1f);
                RenderFlowClean(form);

                SetField(form, "_s", 1f);
                Store.ThemeId = 0;
                NikkiArt.SyncTheme();
                SetFlow(form);
                RenderAt(form, "midnight-1072x724-reopen", 1072, 724, 1f);

                if (_phase == "after")
                {
                    RhythmTimelineLayout layout = (RhythmTimelineLayout)GetField(form, "_insightLayout");
                    Check(layout != null, "时间洞察布局对象已生成");
                    Check(layout.Flow.Height > 0f && layout.Flow.Width > 0f, "心流卡不再整卡消失");
                    Check(layout.FlowTrack.Height >= RhythmTimelineLayout.FlowTrackMinHeight, "心流轨道有最小高度");
                    Check(layout.FlowTrack.Bottom <= layout.Flow.Bottom, "心流轨道位于卡片内");
                    Check(layout.FlowDetail.Bottom <= layout.Flow.Bottom, "心流详情位于卡片内");
                    Check(layout.MaxScroll == 0f, "1072×724 不再需要纵向滚动");
                    Check(!layout.ShowSessions && !layout.ShowGaps && layout.ShowFlow,
                        "1072×724 隐藏明细/空档但保留心流");
                    Check(layout.DetailsSummaryOnly, "1072×724 明细降级为一行摘要");
                    RenderAt(form, "midnight-1072x724-nosroll", 1072, 724, 1f);
                    RenderAt(form, "midnight-911x485-150-again", 1366, 728, 1.5f);
                    RhythmToolbarLayout toolbar = (RhythmToolbarLayout)GetField(form, "_rhythmToolbar");
                    Check(toolbar != null && toolbar.Rows == 1, "紧凑高度工具栏保持单行");
                    Check(layout.SessionRows <= layout.SessionCapacity, "明细可见行数不超过容量");
                }

                VerifyAdaptiveMatrix(form);
                Measure(form, "perf");
                if (reliable) MeasureReliable(form);
                if (stress) Stress(form);
                Call(form, "OnFormClosed", new FormClosedEventArgs(CloseReason.None));
                // 让窗体句柄也释放后再记录关闭态；using 的再次 Dispose 是幂等的。
                form.Dispose();
                AppendStressClose();
            }
            Console.WriteLine("TimeInsightPhase1Render: " + _checks + " checks, phase=" + _phase + ", shadow=" + shadow);
        }
        finally
        {
            try { ShadowPipeline.Stop(); } catch { }
            try { foreach (string file in Directory.GetFiles(dir)) File.Delete(file); Directory.Delete(dir, true); } catch { }
        }
    }

    /// <summary>
    /// 7 档逻辑客户区 × 4 个子视图：全部断言无滚动、无越界、无重叠、无负尺寸。
    /// 911×485 / 683×364 通过 1366×728 物理窗口在 150% / 200% 下模拟。
    /// </summary>
    private static void VerifyAdaptiveMatrix(Dashboard form)
    {
        string[] names = { "2560x1440", "1920x1080", "1600x954", "1366x768", "1072x724", "911x485", "683x364" };
        int[] widths = { 2560, 1920, 1600, 1366, 1072, 911, 683 };
        int[] heights = { 1440, 1080, 954, 768, 724, 485, 364 };
        float[] scales = { 1f, 1f, 1f, 1f, 1f, 1.5f, 2f };
        string[] views = { "hours", "matrix", "timeline", "calendar" };
        List<string> lines = new List<string>();
        Size oldMin = form.MinimumSize;
        Size oldClient = form.ClientSize;
        float oldScale = (float)GetField(form, "_s");
        form.MinimumSize = Size.Empty;
        try
        {
            for (int s = 0; s < names.Length; s++)
            {
                int physicalW = s >= 5 ? 1366 : widths[s];
                int physicalH = s >= 5 ? 728 : heights[s];
                form.ClientSize = new Size(physicalW, physicalH);
                SetField(form, "_s", scales[s]);
                Size actual = form.ClientSize;
                Check(Math.Abs(actual.Width / scales[s] - widths[s]) <= 2f
                    && Math.Abs(actual.Height / scales[s] - heights[s]) <= 2f,
                    names[s] + " 实际逻辑客户区匹配（" + (actual.Width / scales[s]) + "×" + (actual.Height / scales[s]) + "）");
                float cw = LayoutFrame.Cw(actual.Width, scales[s]);
                float pageBottom = LayoutFrame.ContentBottom(actual.Height, scales[s]);
                for (int v = 0; v < views.Length; v++)
                {
                    Call(form, "SetRhythmView", v);
                    Call(form, "ClearRhythmSelectionState");
                    SetField(form, "_hourView", v);
                    if (v == 3) SetField(form, "_calendarSpan", 2);
                    using (Bitmap bitmap = new Bitmap(actual.Width, actual.Height, PixelFormat.Format32bppPArgb))
                    using (Graphics graphics = Graphics.FromImage(bitmap))
                    {
                        Call(form, "OnPaint", new PaintEventArgs(graphics, new Rectangle(0, 0, actual.Width, actual.Height)));
                        bitmap.Save(Path.Combine(OutputDirectory(),
                            _phase + "-adaptive-" + views[v] + "-" + names[s] + ".png"), ImageFormat.Png);
                    }
                    RhythmSubviewLayout sub = (RhythmSubviewLayout)GetField(form, "_subviewLayout");
                    RhythmTimelineLayout timeline = (RhythmTimelineLayout)GetField(form, "_insightLayout");
                    string tag = views[v] + "@" + names[s];
                    if (v == 2)
                    {
                        Check(timeline != null, tag + " 布局存在");
                        Check(timeline.MaxScroll == 0f, tag + " MaxScroll = 0");
                        Check(timeline.ContentHeight <= timeline.Viewport.Height + 0.01f, tag + " 内容高度不越界");
                        CheckRect(timeline.Timeline, cw, pageBottom, tag + " 时间轴");
                        for (int i = 0; i < timeline.KpiCards.Length; i++)
                            CheckRect(timeline.KpiCards[i], cw, pageBottom, tag + " KPI " + i);
                        Check(timeline.KpiCards[0].Bottom <= timeline.Timeline.Top + 0.01f, tag + " KPI 不压时间轴");
                        if (timeline.ShowSessions)
                        {
                            CheckRect(timeline.Sessions, cw, pageBottom, tag + " 明细");
                            Check(timeline.Sessions.Top >= timeline.Timeline.Bottom - 0.01f, tag + " 明细在时间轴下方");
                        }
                        if (timeline.ShowGaps)
                        {
                            CheckRect(timeline.Gaps, cw, pageBottom, tag + " 空档");
                            if (timeline.ShowSessions) Check(!timeline.Sessions.IntersectsWith(timeline.Gaps), tag + " 明细/空档不重叠");
                        }
                        if (timeline.ShowFlow)
                        {
                            CheckRect(timeline.Flow, cw, pageBottom, tag + " 心流");
                            Check(timeline.Flow.Top >= timeline.Timeline.Bottom - 0.01f, tag + " 心流在时间轴下方");
                            if (timeline.ShowSessions) Check(timeline.Flow.Top >= timeline.Sessions.Bottom - 0.01f, tag + " 心流在明细下方");
                            if (timeline.FlowTrack.Width > 0f) CheckRect(timeline.FlowTrack, cw, pageBottom, tag + " 轨道");
                        }
                        lines.Add(tag + " mode=" + timeline.Mode + " scroll=0 sessions=" + timeline.ShowSessions
                            + " gaps=" + timeline.ShowGaps + " flow=" + timeline.ShowFlow);
                    }
                    else
                    {
                        Check(sub != null, tag + " 布局存在");
                        Check(sub.MaxScroll == 0f, tag + " MaxScroll = 0");
                        Check(sub.ContentHeight <= sub.Viewport.Height + 0.01f, tag + " 内容高度不越界");
                        CheckRect(sub.Card, cw, pageBottom, tag + " 主卡");
                        if (sub.ShowStats)
                        {
                            CheckRect(sub.Stats, cw, pageBottom, tag + " 统计卡");
                            Check(!sub.Card.IntersectsWith(sub.Stats), tag + " 主卡/统计卡不重叠");
                        }
                        if (v == 3)
                        {
                            Check(sub.CalendarCell > 0f, tag + " 日历格为正");
                            float gridRight = sub.CalendarGridX + sub.CalendarColumns * (sub.CalendarCell + sub.CalendarGap) - sub.CalendarGap;
                            Check(gridRight <= 24f + cw + 0.01f, tag + " 日历网格不横向越界");
                            Check(sub.CalendarGridY + 7f * (sub.CalendarCell + sub.CalendarGap) - sub.CalendarGap
                                <= sub.Card.Bottom + 0.01f, tag + " 日历网格不纵向越界");
                            if (sub.ShowCalendarSummary)
                            {
                                CheckRect(new RectangleF(24f, sub.CalendarSummaryY, cw, sub.CalendarSummaryHeight),
                                    cw, pageBottom, tag + " 日历摘要");
                            }
                        }
                        lines.Add(tag + " scroll=0 stats=" + sub.ShowStats + " cell=" + sub.CalendarCell
                            + " cols=" + sub.CalendarColumns + " limited=" + sub.CalendarLimited);
                    }
                }
            }
            File.WriteAllLines(Path.Combine(OutputDirectory(), _phase + "-adaptive-matrix.txt"), lines.ToArray());
        }
        finally
        {
            form.MinimumSize = oldMin;
            form.ClientSize = oldClient;
            SetField(form, "_s", oldScale);
            SetField(form, "_calendarSpan", -1);
            Call(form, "SetRhythmView", Dashboard.RhythmViewTimeline);
        }
    }

    private static void CheckRect(RectangleF rect, float cw, float pageBottom, string message)
    {
        Check(rect.Width >= 0f && rect.Height >= 0f, message + " 尺寸非负");
        Check(rect.Left >= 24f - 0.01f && rect.Right <= 24f + cw + 0.01f, message + " 横向在内容区");
        Check(rect.Top >= 0f && rect.Bottom <= pageBottom + 0.01f, message + " 纵向不越过 PageBottom");
    }

    private static void Measure(Dashboard form, string name)
    {
        SetField(form, "_s", 1f);
        form.ClientSize = new Size(1600, 954);
        uint gdiBefore = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
        List<double> times = new List<double>();
        for (int i = 0; i < 16; i++)
        {
            SetField(form, "_sceneCacheValid", false);
            using (Bitmap bitmap = new Bitmap(1600, 954, PixelFormat.Format32bppPArgb))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                Stopwatch watch = Stopwatch.StartNew();
                Call(form, "OnPaint", new PaintEventArgs(graphics, new Rectangle(0, 0, 1600, 954)));
                watch.Stop();
                if (i >= 4) times.Add(watch.Elapsed.TotalMilliseconds);
            }
        }
        times.Sort();
        double p50 = times[times.Count / 2];
        double p95 = times[Math.Min(times.Count - 1, (int)Math.Ceiling(times.Count * 0.95) - 1)];
        uint gdiAfter = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
        string path = Path.Combine(OutputDirectory(), _phase + "-" + name + ".txt");
        File.WriteAllText(path, "p50_ms=" + p50.ToString("0.###") + "\r\np95_ms=" + p95.ToString("0.###")
            + "\r\nsamples=" + times.Count + "\r\ngdi_before=" + gdiBefore + "\r\ngdi_after=" + gdiAfter + "\r\n");
        Console.WriteLine("perf " + path + " p50=" + p50.ToString("0.###") + " p95=" + p95.ToString("0.###")
            + " gdi=" + gdiBefore + "->" + gdiAfter);
    }

    // ------------------------------------------------------------ 可靠性能 / 资源生命周期
    //
    // 这套测量只服务验收：固定 300+ 样本、3 轮、40 次全量 + 30 次缓存预热，
    // 全量重绘与缓存呈现分开计时。正常 test.bat 不启用，避免拖慢日常回归。

    private static void PaintFull(Dashboard form, PaintEventArgs args)
    {
        SetField(form, "_sceneCacheValid", false);
        Call(form, "OnPaint", args);
    }

    private static void PaintCache(Dashboard form, PaintEventArgs args)
    {
        SetField(form, "_sceneCacheValid", true);
        SetField(form, "_inSizeMove", true);
        try { Call(form, "OnPaint", args); }
        finally { SetField(form, "_inSizeMove", false); }
    }

    private static double Percentile(List<double> sorted, double percentile)
    {
        if (sorted == null || sorted.Count == 0) return 0.0;
        int index = (int)Math.Ceiling(sorted.Count * percentile) - 1;
        if (index < 0) index = 0;
        if (index >= sorted.Count) index = sorted.Count - 1;
        return sorted[index];
    }

    private static string StatLine(List<double> values)
    {
        List<double> sorted = new List<double>(values);
        sorted.Sort();
        return "p50=" + Percentile(sorted, 0.50).ToString("0.###")
            + " p95=" + Percentile(sorted, 0.95).ToString("0.###")
            + " p99=" + Percentile(sorted, 0.99).ToString("0.###");
    }

    private static void MeasureReliable(Dashboard form)
    {
        List<string> lines = new List<string>();
        int[] themeIds = { 0, 12 };
        string[] themeNames = { "Midnight", "Gujian" };
        string[] waits = { null, "GujianHours" };
        Size[] sizes = { new Size(1072, 724), new Size(1600, 954), new Size(2560, 1440) };
        for (int t = 0; t < themeIds.Length; t++)
        {
            Store.ThemeId = themeIds[t];
            CustomThemeStore.ClearActive();
            NikkiArt.SyncTheme();
            if (waits[t] != null) WaitForTheme(waits[t]);
            for (int s = 0; s < sizes.Length; s++)
                lines.AddRange(MeasureScenario(form, themeNames[t], sizes[s]));
        }
        Store.ThemeId = 0;
        CustomThemeStore.ClearActive();
        NikkiArt.SyncTheme();
        string path = Path.Combine(OutputDirectory(), _phase + "-perf-reliable.txt");
        File.WriteAllLines(path, lines.ToArray());
        Console.WriteLine("perf-reliable " + path);
    }

    private static List<string> MeasureScenario(Dashboard form, string theme, Size size)
    {
        List<string> lines = new List<string>();
        SetField(form, "_s", 1f);
        form.ClientSize = size;
        SetFlow(form);

        uint gdiBefore = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
        uint userBefore = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
        long managedBefore = GC.GetTotalMemory(false);
        int rounds = 3, samples = 320;
        List<double>[] full = new List<double>[rounds];
        List<double>[] cache = new List<double>[rounds];
        for (int r = 0; r < rounds; r++)
        {
            full[r] = new List<double>();
            cache[r] = new List<double>();
        }

        using (Bitmap target = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
        using (Graphics graphics = Graphics.FromImage(target))
        {
            PaintEventArgs args = new PaintEventArgs(graphics,
                new Rectangle(0, 0, size.Width, size.Height));
            for (int i = 0; i < 40; i++) PaintFull(form, args);
            for (int i = 0; i < 30; i++) PaintCache(form, args);
            Check((bool)GetField(form, "_sceneCacheValid"), theme + " " + size.Width + " 预热后缓存有效");

            Stopwatch watch = new Stopwatch();
            for (int r = 0; r < rounds; r++)
            {
                for (int i = 0; i < samples; i++)
                {
                    SetField(form, "_sceneCacheValid", false);
                    watch.Reset();
                    watch.Start();
                    Call(form, "OnPaint", args);
                    watch.Stop();
                    full[r].Add(watch.Elapsed.TotalMilliseconds);
                }
                for (int i = 0; i < samples; i++)
                {
                    SetField(form, "_sceneCacheValid", true);
                    SetField(form, "_inSizeMove", true);
                    watch.Reset();
                    watch.Start();
                    Call(form, "OnPaint", args);
                    watch.Stop();
                    SetField(form, "_inSizeMove", false);
                    cache[r].Add(watch.Elapsed.TotalMilliseconds);
                }
            }
        }

        List<double> fullAll = new List<double>();
        List<double> cacheAll = new List<double>();
        for (int r = 0; r < rounds; r++)
        {
            fullAll.AddRange(full[r]);
            cacheAll.AddRange(cache[r]);
        }
        uint gdiAfter = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
        uint userAfter = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
        long managedAfter = GC.GetTotalMemory(false);

        lines.Add("theme=" + theme + " size=" + size.Width + "x" + size.Height
            + " rounds=" + rounds + " samples_per_round=" + samples
            + " warmup_full=40 warmup_cache=30");
        for (int r = 0; r < rounds; r++)
            lines.Add("round=" + (r + 1) + " full_" + StatLine(full[r]) + " cache_" + StatLine(cache[r]));
        lines.Add("aggregate full_" + StatLine(fullAll) + " cache_" + StatLine(cacheAll));
        lines.Add("gdi_before=" + gdiBefore + " gdi_after=" + gdiAfter
            + " user_before=" + userBefore + " user_after=" + userAfter
            + " managed_before=" + managedBefore + " managed_after=" + managedAfter);

        double fullP50 = Percentile(Sorted(fullAll), 0.50);
        double cacheP50 = Percentile(Sorted(cacheAll), 0.50);
        Check(fullP50 > cacheP50, theme + " " + size.Width + " 全量重绘应慢于缓存呈现（"
            + fullP50.ToString("0.###") + " vs " + cacheP50.ToString("0.###") + " ms）");
        return lines;
    }

    private static List<double> Sorted(List<double> values)
    {
        List<double> sorted = new List<double>(values);
        sorted.Sort();
        return sorted;
    }

    private static void Stress(Dashboard form)
    {
        Size[] sizes = { new Size(1072, 724), new Size(1600, 954), new Size(2560, 1440) };
        Bitmap[] targets = new Bitmap[sizes.Length];
        Graphics[] graphics = new Graphics[sizes.Length];
        PaintEventArgs[] fullArgs = new PaintEventArgs[sizes.Length];
        PaintEventArgs[] partialArgs = new PaintEventArgs[sizes.Length];
        for (int i = 0; i < sizes.Length; i++)
        {
            targets[i] = new Bitmap(sizes[i].Width, sizes[i].Height, PixelFormat.Format32bppPArgb);
            graphics[i] = Graphics.FromImage(targets[i]);
            fullArgs[i] = new PaintEventArgs(graphics[i],
                new Rectangle(0, 0, sizes[i].Width, sizes[i].Height));
            partialArgs[i] = new PaintEventArgs(graphics[i], new Rectangle(100, 100, 320, 200));
        }

        uint gdiBefore = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
        uint userBefore = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
        long managedBefore = GC.GetTotalMemory(true);
        int operations = 0, current = 1, resizes = 0, scrolls = 0, fulls = 0, caches = 0, partials = 0, themeSwitches = 0;
        try
        {
            SetField(form, "_s", 1f);
            form.ClientSize = sizes[current];
            PaintFull(form, fullArgs[current]);
            for (int i = 0; i < 1000; i++)
            {
                int mode = i % 5;
                if (mode == 0)
                {
                    current = (current + 1) % sizes.Length;
                    form.ClientSize = sizes[current];
                    resizes++;
                    PaintFull(form, fullArgs[current]);
                    fulls++;
                }
                else if (mode == 1)
                {
                    RhythmTimelineLayout layout = (RhythmTimelineLayout)GetField(form, "_insightLayout");
                    if (layout != null && layout.MaxScroll != 0f)
                        throw new Exception("无滚动回归失败: MaxScroll=" + layout.MaxScroll);
                    scrolls++;
                    PaintFull(form, fullArgs[current]);
                    fulls++;
                }
                else if (mode == 2)
                {
                    PaintFull(form, fullArgs[current]);
                    fulls++;
                }
                else if (mode == 3)
                {
                    PaintCache(form, fullArgs[current]);
                    caches++;
                }
                else
                {
                    PaintCache(form, fullArgs[current]);
                    caches++;
                    PaintPartial(form, partialArgs[current]);
                    partials++;
                }
                operations++;
                if (i > 0 && i % 200 == 0)
                {
                    Store.ThemeId = Store.ThemeId == 0 ? 1 : 0;
                    themeSwitches++;
                    CustomCardThemeSync();
                }
            }
            Store.ThemeId = 0;
            CustomCardThemeSync();
            current = 1;
            form.ClientSize = sizes[current];
            PaintFull(form, fullArgs[current]);
        }
        finally
        {
            for (int i = 0; i < sizes.Length; i++)
            {
                partialArgs[i] = null;
                fullArgs[i] = null;
                if (graphics[i] != null) graphics[i].Dispose();
                if (targets[i] != null) targets[i].Dispose();
            }
        }

        uint gdiAfter = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
        uint userAfter = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
        long managedAfter = GC.GetTotalMemory(true);
        _stressRan = true;
        _stressPath = Path.Combine(OutputDirectory(), _phase + "-stress.txt");
        List<string> lines = new List<string>();
        lines.Add("operations=" + operations + " resizes=" + resizes + " scrolls=" + scrolls
            + " theme_switches=" + themeSwitches
            + " full_repaints=" + fulls + " cache_presents=" + caches + " partial_paints=" + partials);
        lines.Add("gdi_before=" + gdiBefore + " gdi_after=" + gdiAfter
            + " delta=" + ((long)gdiAfter - gdiBefore));
        lines.Add("user_before=" + userBefore + " user_after=" + userAfter
            + " delta=" + ((long)userAfter - userBefore));
        lines.Add("managed_before=" + managedBefore + " managed_after=" + managedAfter
            + " delta=" + (managedAfter - managedBefore));
        lines.Add("gdi_form_start=" + _gdiFormStart + " user_form_start=" + _userFormStart);
        File.WriteAllLines(_stressPath, lines.ToArray());
        Console.WriteLine("stress " + _stressPath + " ops=" + operations
            + " gdi=" + gdiBefore + "->" + gdiAfter + " user=" + userBefore + "->" + userAfter);
        Check(operations >= 1000, "资源压力操作数 ≥ 1000");
        Check(gdiAfter <= gdiBefore + 12, "GDI 对象压力后增长 ≤ 12");
        Check(userAfter <= userBefore + 30, "USER 对象压力后增长 ≤ 30");
    }

    private static void PaintPartial(Dashboard form, PaintEventArgs args)
    {
        SetField(form, "_sceneCacheValid", true);
        Call(form, "OnPaint", args);
    }

    private static void CustomCardThemeSync()
    {
        // 主题切换只走现有同步入口；离屏压力测试不等待异步插画。
        NikkiArt.SyncTheme();
    }

    private static void AppendStressClose()
    {
        if (!_stressRan || string.IsNullOrEmpty(_stressPath)) return;
        uint gdi = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
        uint user = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
        File.AppendAllText(_stressPath, "after_close_gdi=" + gdi + " after_close_user=" + user
            + " gdi_from_form_start=" + ((long)gdi - _gdiFormStart)
            + " user_from_form_start=" + ((long)user - _userFormStart) + "\r\n");
    }
}
