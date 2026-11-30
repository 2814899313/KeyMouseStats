// ============================================================================
//  tests/PerfBaselineBench.cs  ·  v3 性能基线补充测量
//
//  输出量化指标(信息性,不参与 pass/fail):
//   1. 钩子热路径等价成本的 P50/P99/最大值 —— 目标是 P99 < 0.5 ms;
//   2. 可选 --idle-ui:面板静置 5 秒的 CPU 占用、工作集峰值、整窗/局部刷新计数;
//   3. EventRing 背压计数,验证负载下高价值事件不被移动洪峰挤掉。
//   4. --fullscreen:2K/4K、96/144 DPI、1000Hz 离屏回放。
//
//  用法:
//    PerfBaselineBench
//    PerfBaselineBench --idle-ui
//    PerfBaselineBench --fullscreen
//
//  --idle-ui 会短暂显示一个测试面板(最多 8 秒),不会写入真实数据目录。
// ============================================================================

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using KeyMouseStats;

internal static class PerfBaselineBench
{
    private const int HotPathRounds = 200000;

    [STAThread]
    private static void Main(string[] args)
    {
        if (args != null && args.Length > 0
            && string.Equals(args[0], "--fullscreen", StringComparison.OrdinalIgnoreCase))
        {
            FullscreenReplay();
            return;
        }
        HotPath();
        if (args != null && args.Length > 0
            && string.Equals(args[0], "--idle-ui", StringComparison.OrdinalIgnoreCase))
            IdleUi();
        else
            Console.WriteLine("[bench] idle-ui 未运行(需要真实窗口消息泵;手动执行 PerfBaselineBench --idle-ui)");
        Console.WriteLine("PerfBaselineBench: 完成(信息性输出)");
    }

    // Offscreen replay: 1,000 synthetic moves per virtual second, one paint
    // opportunity per 16 ms. No SendInput, global hook or production data load.
    // Includes hit testing and OnPaint; DWM/present latency is deliberately excluded.
    private static void FullscreenReplay()
    {
        string sandbox = Path.Combine(Path.GetTempPath(), "kms-fullscreen-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sandbox);
        Store.DataDirectory = sandbox;
        Store.DailyReportDay = DateTime.Today;
        Store.History.Clear();
        Store.RollDay(DateTime.Today);
        Store.ThemeId = 5;
        Store.KeyboardLayout = 1;
        Store.MotionLevel = Motion.LevelOff;
        Store.Today.Keys = 10000;
        for (int k = 32; k < 91; k++) Store.Today.KeyCounts[k] = 100 + k;
        try
        {
            Console.WriteLine("[fullscreen] offscreen 1000Hz replay, 16ms budget, 120 measured frames; theme=5; pixels fixed, logical DPI simulated");
            foreach (Size size in new[] { new Size(2560, 1440), new Size(3840, 2160) })
                foreach (float scale in new[] { 1f, 1.5f })
                    foreach (int page in new[] { 3, 8, 1 })
                        ReplayPage(size, scale, page);
        }
        finally
        {
            Store.Flush(5000);
            try { Directory.Delete(sandbox, true); } catch { }
        }
    }

    private static void ReplayPage(Size size, float scale, int page)
    {
        BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        Type type = typeof(Dashboard);
        using (Dashboard form = new Dashboard())
        {
            type.GetMethod("OnLoad", flags).Invoke(form, new object[] { EventArgs.Empty });
            type.GetField("_maximized", flags).SetValue(form, true);
            form.MinimumSize = Size.Empty;
            form.ClientSize = size;
            type.GetField("_s", flags).SetValue(form, scale);
            FieldInfo tab = type.GetField("_tab", flags);
            tab.SetValue(form, Enum.ToObject(tab.FieldType, page));
            type.GetField("_keyView", flags).SetValue(form, 2);
            MethodInfo paintMethod = type.GetMethod("OnPaint", flags);
            MethodInfo moveMethod = type.GetMethod("OnMouseMove", flags);
            MethodInfo flush = type.GetMethod("FlushHoverMove", flags);
            Action<PaintEventArgs> paint = (Action<PaintEventArgs>)Delegate.CreateDelegate(typeof(Action<PaintEventArgs>), form, paintMethod);
            Action<MouseEventArgs> move = (Action<MouseEventArgs>)Delegate.CreateDelegate(typeof(Action<MouseEventArgs>), form, moveMethod);
            Action flushMove = flush == null ? (Action)delegate { } : (Action)Delegate.CreateDelegate(typeof(Action), form, flush);
            Rectangle dirty = Rectangle.Empty;
            int invalidates = 0;
            long dirtyPixels = 0;
            form.Invalidated += delegate(object sender, InvalidateEventArgs e)
            {
                dirty = dirty.IsEmpty ? e.InvalidRect : Rectangle.Union(dirty, e.InvalidRect);
                invalidates++;
            };
            using (Bitmap bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                Rectangle whole = new Rectangle(Point.Empty, size);
                // Complete async embedded-art decode before collecting samples.
                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                do
                {
                    g.ResetTransform(); g.ResetClip();
                    paint(new PaintEventArgs(g, whole));
                    if (!ThemeImages.Loading) break;
                    Thread.Sleep(10);
                } while (DateTime.UtcNow < deadline);
                List<Point> targets = new List<Point>();
                string field = page == 3 ? "_keyboardHoverRects" : page == 8 ? "_clickGridRects" : null;
                if (field != null)
                {
                    List<RectangleF> rects = (List<RectangleF>)type.GetField(field, flags).GetValue(form);
                    foreach (RectangleF rect in rects)
                        targets.Add(new Point((int)((176 + rect.X + rect.Width / 2) * scale),
                            (int)((64 + rect.Y + rect.Height / 2) * scale)));
                }
                else
                {
                    float width = size.Width / scale - 240;
                    for (int i = 0; i < 14; i++)
                        targets.Add(new Point((int)((176 + 80 + (width - 72) * i / 13) * scale), (int)(360 * scale)));
                }
                if (targets.Count == 0) throw new InvalidOperationException("No hover targets: page=" + page);
                double[] times = new double[120];
                long full0 = form.FullPaintCount, partial0 = form.PartialPaintCount;
                invalidates = 0;
                for (int frame = -12; frame < times.Length; frame++)
                {
                    dirty = Rectangle.Empty;
                    long start = Stopwatch.GetTimestamp();
                    // A continuous traversal crosses a target every 32 ms.
                    for (int tick = 0; tick < 16; tick++)
                    {
                        int n = (frame + 12) * 16 + tick;
                        Point point = targets[(n / 32) % targets.Count];
                        move(new MouseEventArgs(MouseButtons.None, 0, point.X, point.Y, 0));
                    }
                    flushMove();
                    Rectangle clip = Rectangle.Intersect(dirty, whole);
                    if (!clip.IsEmpty)
                    {
                        g.ResetTransform(); g.ResetClip(); g.SetClip(clip);
                        paint(new PaintEventArgs(g, clip));
                    }
                    if (frame >= 0)
                    {
                        times[frame] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                        dirtyPixels += (long)clip.Width * clip.Height;
                    }
                }
                Array.Sort(times);
                double sum = 0; int misses = 0;
                foreach (double ms in times) { sum += ms; if (ms > 16) misses++; }
                Console.WriteLine("[fullscreen] " + size.Width + "x" + size.Height + " dpi=" + (96 * scale).ToString("0")
                    + " page=" + page + " mean=" + (sum / times.Length).ToString("0.000", CultureInfo.InvariantCulture)
                    + " p95=" + times[(int)Math.Ceiling(times.Length * .95) - 1].ToString("0.000", CultureInfo.InvariantCulture)
                    + " max=" + times[times.Length - 1].ToString("0.000", CultureInfo.InvariantCulture)
                    + " ms over16=" + misses + "/" + times.Length
                    + " (" + (100.0 * misses / times.Length).ToString("0.0", CultureInfo.InvariantCulture) + "%)"
                    + " dirty=" + (100.0 * dirtyPixels / times.Length / size.Width / size.Height).ToString("0.00", CultureInfo.InvariantCulture) + "%"
                    + " invalidates=" + invalidates + " full=" + (form.FullPaintCount - full0) + " partial=" + (form.PartialPaintCount - partial0));
            }
        }
    }

    /// <summary>
    /// 钩子回调的等价热路径:AppActivity.Record + StatsRevision + 入环。
    /// 不含 CallNextHookEx 与真实钩子调度,用同一套 HookLatencyMonitor 统计。
    /// </summary>
    private static void HotPath()
    {
        Store.History.Clear();
        Store.RollDay(DateTime.Today);
        DayRecord day = Store.Today;
        AppUsage app = new AppUsage { ProcessPath = @"C:\bench\bench.exe", Title = "bench" };
        EventRing ring = new EventRing(EventRing.DefaultCapacity);
        RawInputEvent[] buffer = new RawInputEvent[1024];
        RawInputEvent item = new RawInputEvent();
        item.Kind = InputEventKind.KeyDown;
        item.VkOrButton = 65;

        HookLatencyMonitor.Reset();
        for (int i = 0; i < HotPathRounds; i++)
        {
            long started = Stopwatch.GetTimestamp();
            AppActivity.Record(day, app, 0, 0);
            StatsRevision.Bump();
            item.TimestampTicks = started;
            ring.TryEnqueue(ref item, false);
            HookLatencyMonitor.Record(started);
            if ((i & 511) == 0) ring.Drain(buffer, buffer.Length);
        }

        Console.WriteLine("[bench] hook-hotpath synthetic: n=" + HookLatencyMonitor.Count
            + " p50=" + MicrosecondsToMilliseconds(HookLatencyMonitor.PercentileMicroseconds(50))
            + " ms p99=" + MicrosecondsToMilliseconds(HookLatencyMonitor.PercentileMicroseconds(99))
            + " ms max=" + MicrosecondsToMilliseconds(HookLatencyMonitor.MaxMicroseconds)
            + " ms avg=" + MicrosecondsToMilliseconds(HookLatencyMonitor.AverageMicroseconds)
            + " ms target-p99<" + HookLatencyMonitor.TargetP99Milliseconds + " ms");
        Console.WriteLine("[bench] eventring: enqueued=" + ring.EnqueuedCount
            + " hard-drop=" + ring.DroppedCount
            + " backpressure-drop=" + ring.BackpressureDroppedCount
            + " pending=" + ring.PendingCount);
    }

    /// <summary>静置 5 秒:测量 Dashboard 空闲 CPU、工作集峰值与刷新计数。</summary>
    private static void IdleUi()
    {
        string previousRoot = Store.DataDirectory;
        string sandbox = Path.Combine(Path.GetTempPath(), "kms-perf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sandbox);
        Store.DataDirectory = sandbox;
        try
        {
            using (Dashboard form = new Dashboard())
            {
                form.ShowInTaskbar = false;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(0, 0);
                form.Show();
                Application.DoEvents();

                // 1) 总览页(含实时指标/实时页脚)静置 5 秒。
                MeasureIdle(form, "overview");

                // 2) 按键排行 · 全键热力图:纯静态页,静置时页面正文不应重绘。
                BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                FieldInfo tab = typeof(Dashboard).GetField("_tab", flags);
                tab.SetValue(form, Enum.ToObject(tab.FieldType, 3));
                typeof(Dashboard).GetField("_keyView", flags).SetValue(form, 2);
                form.Invalidate();
                PumpFor(1.5);
                MeasureIdle(form, "static-keys-heatmap");

                form.Close();
            }
        }
        finally
        {
            Store.DataDirectory = previousRoot;
            try
            {
                foreach (string file in Directory.GetFiles(sandbox)) File.Delete(file);
                foreach (string dir in Directory.GetDirectories(sandbox)) Directory.Delete(dir, true);
                Directory.Delete(sandbox);
            }
            catch
            {
            }
        }
    }

    /// <summary>预热 2 秒后测量 5 秒静置 CPU / 工作集 / 刷新计数。</summary>
    private static void MeasureIdle(Dashboard form, string label)
    {
        PumpFor(2.0);

        Process process = Process.GetCurrentProcess();
        process.Refresh();
        TimeSpan cpu0 = process.TotalProcessorTime;
        long peak0 = process.PeakWorkingSet64;
        long fullPaints0 = form.FullPaintCount;
        long partialPaints0 = form.PartialPaintCount;
        long fullRefresh0 = form.FullRefreshCount;
        long localRefresh0 = form.LocalRefreshCount;
        Stopwatch wall = Stopwatch.StartNew();

        PumpFor(5.0);

        wall.Stop();
        process.Refresh();
        double cpuSeconds = (process.TotalProcessorTime - cpu0).TotalSeconds;
        double cpuPercent = cpuSeconds / Math.Max(0.001, wall.Elapsed.TotalSeconds)
            / Math.Max(1, Environment.ProcessorCount) * 100.0;
        double peakMb = Math.Max(peak0, process.PeakWorkingSet64) / 1048576.0;
        Console.WriteLine("[bench] idle-ui-" + label + ": wall=" + wall.Elapsed.TotalSeconds.ToString("0.0")
            + "s cpu=" + cpuSeconds.ToString("0.000") + "s cpu%=" + cpuPercent.ToString("0.000")
            + " peak-working-set=" + peakMb.ToString("0.0") + "MB");
        Console.WriteLine("[bench] dashboard idle-" + label + ": full-paints=" + (form.FullPaintCount - fullPaints0)
            + " partial-paints=" + (form.PartialPaintCount - partialPaints0)
            + " full-refresh=" + (form.FullRefreshCount - fullRefresh0)
            + " local-refresh=" + (form.LocalRefreshCount - localRefresh0));
    }

    private static void PumpFor(double seconds)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static string MicrosecondsToMilliseconds(double microseconds)
    {
        return (microseconds / 1000.0).ToString("0.000");
    }
}
