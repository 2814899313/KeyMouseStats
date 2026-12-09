// ============================================================================
//  键鼠统计桌面小组件  KeyMouseWidget.cs
//  悬浮小组件 + 数据采集(全局钩子)+ 数据持久化(v2:按天历史/小时分布/按键细分)
//
//  编译:双击 build.bat(使用 Windows 自带的 .NET Framework csc,无需安装任何东西)
//  数据保存在:%AppData%\键鼠统计\stats.txt
// ============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KeyMouseStats
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            if (Array.IndexOf(arguments, "--battery-probe") >= 0 || Array.IndexOf(arguments, "--battery-list") >= 0)
            {
                try
                {
                    if (Array.IndexOf(arguments, "--battery-list") >= 0) BatteryProbeWorker.ListChannels();
                    else BatteryProbeWorker.Run();
                }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); Environment.ExitCode = 1; }
                return;
            }
            AppDomain.CurrentDomain.UnhandledException+=delegate(object sender,UnhandledExceptionEventArgs error)
            { LogFailure("Unhandled",error.ExceptionObject as Exception); };
            try { SetProcessDPIAware(); } catch { }

            // 计划任务如果被错误地配成非交互/会话 0,窗口、托盘和低级钩子都不可用。
            // 记录后直接退出,不要留下一个「进程活着但不干活」的僵尸。
            int sessionId = System.Diagnostics.Process.GetCurrentProcess().SessionId;
            if (sessionId == 0 || !Environment.UserInteractive)
            {
                LogEvent("启动中止: 非交互会话 session=" + sessionId
                    + " interactive=" + Environment.UserInteractive);
                return;
            }

            bool createdNew;
            Mutex mutex = new Mutex(true, "KeyMouseStats_Widget_SingleInstance", out createdNew);
            if (!createdNew)
            {
                // 已在运行:请求打开详细统计面板
                try
                {
                    using (EventWaitHandle ev = EventWaitHandle.OpenExisting("KeyMouseStats_DashboardEvent"))
                    {
                        ev.Set();
                    }
                }
                catch
                {
                    ThemeMessage.Show("键鼠统计小组件已经在运行了(可查看系统托盘)。",
                        "键鼠统计", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return;
            }

            bool eventCreated;
            EventWaitHandle dashEvent = new EventWaitHandle(
                false, EventResetMode.AutoReset, "KeyMouseStats_DashboardEvent", out eventCreated);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Store.RepairOnLoad = true;
            // 只有产品进程允许把内存状态写回数据目录。测试/预览进程不设这个开关,
            // 除非自己把 Store.DataDirectory 重定向到临时目录,否则一切保存都会被丢弃。
            Store.PersistenceArmed = true;
            // v3.0:SQLite 阴影双写(专用后台线程)。原生库不可用或初始化失败时自动降级,
            // 绝不阻塞 v13 文本主链路。
            ShadowPipeline.Start();
            AppDomain.CurrentDomain.ProcessExit += delegate { ShadowPipeline.Flush(2000); };
            LogEvent("启动: session=" + sessionId + " shell=" + Native.GetShellWindow()
                + " 数据目录=" + Store.DataDirectory
                + " 阴影=" + ShadowPipeline.Diagnosis);
            // 登录瞬间任务栏可能还没建好;等 shell 出现后再创建托盘/安装钩子。
            WaitForShell();
            StatsWidget widget = new StatsWidget();
            widget.ListenForDashboard(dashEvent);
            Application.Run(widget);

            ShadowPipeline.Flush(3000);
            ShadowPipeline.Stop();

            GC.KeepAlive(mutex);
            GC.KeepAlive(dashEvent);
        }

        /// <summary>
        /// 等 Explorer / 任务栏就绪,最多 30 秒。登录触发比 shell 创建更早时,
        /// 直接创建 NotifyIcon 会静默失败;先等 shell,托盘和输入桌面都更可靠。
        /// </summary>
        private static void WaitForShell()
        {
            if (Native.GetShellWindow() != IntPtr.Zero) return;
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.Elapsed < TimeSpan.FromSeconds(30))
            {
                Thread.Sleep(250);
                if (Native.GetShellWindow() != IntPtr.Zero)
                {
                    LogEvent("桌面就绪:等待 " + (long)watch.Elapsed.TotalMilliseconds + " ms");
                    return;
                }
            }
            LogEvent("桌面等待超时: 30 秒内没有 shell 窗口,继续启动");
        }

        /// <summary>UI 线程停顿与关键动作的诊断记录(仅追加一行,超过 256 KB 轮换)。</summary>
        internal static void LogStall(string context, double seconds)
        {
            try
            {
                lock (LogGate)
                {
                    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyMouseStats");
                    Directory.CreateDirectory(folder);
                    string path = Path.Combine(folder, "ui-stalls.log");
                    if (File.Exists(path) && new FileInfo(path).Length > 262144) File.Delete(path);
                    File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + "  +" + seconds.ToString("0.0", CultureInfo.InvariantCulture) + "s  " + context + Environment.NewLine);
                }
            }
            catch { }
        }
        private static readonly object LogGate=new object();
        /// <summary>往 diagnostics.log 记一行事件(钩子自愈、日历滚动这类)。超 1 MB 轮换。</summary>
        internal static void LogEvent(string context)
        {
            try
            {
                lock (LogGate)
                {
                    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyMouseStats");
                    Directory.CreateDirectory(folder);
                    string path = Path.Combine(folder, "diagnostics.log");
                    if (File.Exists(path) && new FileInfo(path).Length > 1048576) File.Delete(path);
                    File.AppendAllText(path, DateTime.Now.ToString("O") + " " + context + Environment.NewLine);
                }
            }
            catch { }
        }
        internal static void LogFailure(string context,Exception error)
        {
            try
            {
                lock(LogGate)
                {
                    string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KeyMouseStats");
                    Directory.CreateDirectory(folder);string path=Path.Combine(folder,"diagnostics.log");
                    if(File.Exists(path) && new FileInfo(path).Length>1048576)File.Delete(path);
                    File.AppendAllText(path,DateTime.Now.ToString("O")+" "+context+Environment.NewLine+(error==null?"Unknown error":error.ToString())+Environment.NewLine);
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// 统计数据版本号。只由「可见数据发生变化」的路径递增:
    /// 键鼠输入、点击/滚轮、窗口切换、跨日滚动等。
    /// 面板用长轮询比较版本号决定是否整窗重绘;静置无输入时版本不变,
    /// 因此静态页面不会产生任何重绘。
    /// </summary>
    internal static class StatsRevision
    {
        private static long _value;
        internal static long Value { get { return Interlocked.Read(ref _value); } }
        internal static void Bump() { Interlocked.Increment(ref _value); }
        internal static void ResetForTest() { Interlocked.Exchange(ref _value, 0); }
    }

    /// <summary>
    /// 低级钩子回调耗时直方图(10 µs/桶,0–5.11 ms,超出落最后一桶)。
    /// 只做 Interlocked 累加,不分配、不加锁;P99 由诊断/基准按需读取。
    /// 目标:回调 P99 &lt; 0.5 ms。
    /// </summary>
    internal static class HookLatencyMonitor
    {
        internal const int BucketMicroseconds = 10;
        internal const int BucketCount = 512;
        internal const double TargetP99Milliseconds = 0.5;

        private static readonly int[] Buckets = new int[BucketCount];
        private static long _count;
        private static long _maxTicks;
        private static long _totalTicks;
        private static readonly object ReadGate = new object();

        internal static long Count { get { return Interlocked.Read(ref _count); } }

        internal static void Record(long startTimestamp)
        {
            long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - startTimestamp;
            RecordTicks(elapsed);
        }

        internal static void RecordTicks(long elapsedTicks)
        {
            if (elapsedTicks < 0) elapsedTicks = 0;
            double microseconds = elapsedTicks * 1000000.0 / System.Diagnostics.Stopwatch.Frequency;
            AddSample(microseconds);
            Interlocked.Add(ref _totalTicks, elapsedTicks);
            long current;
            for (; ; )
            {
                current = Interlocked.Read(ref _maxTicks);
                if (elapsedTicks <= current) break;
                if (Interlocked.CompareExchange(ref _maxTicks, elapsedTicks, current) == current) break;
            }
        }

        internal static void RecordMicroseconds(double microseconds)
        {
            if (microseconds < 0 || double.IsNaN(microseconds) || double.IsInfinity(microseconds)) microseconds = 0;
            AddSample(microseconds);
            long ticks = (long)Math.Round(microseconds * System.Diagnostics.Stopwatch.Frequency / 1000000.0);
            Interlocked.Add(ref _totalTicks, ticks);
            long current;
            for (; ; )
            {
                current = Interlocked.Read(ref _maxTicks);
                if (ticks <= current) break;
                if (Interlocked.CompareExchange(ref _maxTicks, ticks, current) == current) break;
            }
        }

        private static void AddSample(double microseconds)
        {
            int bucket = (int)(microseconds / BucketMicroseconds);
            if (bucket < 0) bucket = 0;
            if (bucket >= BucketCount) bucket = BucketCount - 1;
            Interlocked.Increment(ref Buckets[bucket]);
            Interlocked.Increment(ref _count);
        }

        /// <summary>返回该百分位的保守上界(桶上沿),单位微秒。</summary>
        internal static double PercentileMicroseconds(int percentile)
        {
            if (percentile <= 0) percentile = 1;
            if (percentile > 100) percentile = 100;
            lock (ReadGate)
            {
                long count = Interlocked.Read(ref _count);
                if (count <= 0) return 0;
                long target = (count * percentile + 99) / 100;
                long seen = 0;
                for (int i = 0; i < BucketCount; i++)
                {
                    seen += System.Threading.Volatile.Read(ref Buckets[i]);
                    if (seen >= target) return (i + 1) * (double)BucketMicroseconds;
                }
                return BucketCount * (double)BucketMicroseconds;
            }
        }

        internal static double MaxMicroseconds
        {
            get { return Interlocked.Read(ref _maxTicks) * 1000000.0 / System.Diagnostics.Stopwatch.Frequency; }
        }

        internal static double AverageMicroseconds
        {
            get
            {
                long count = Interlocked.Read(ref _count);
                return count <= 0 ? 0 : Interlocked.Read(ref _totalTicks) * 1000000.0 / System.Diagnostics.Stopwatch.Frequency / count;
            }
        }

        internal static string Describe()
        {
            return "回调 " + Count + " 次 · P50 " + PercentileMicroseconds(50).ToString("0.0", CultureInfo.InvariantCulture)
                + " µs · P99 " + PercentileMicroseconds(99).ToString("0.0", CultureInfo.InvariantCulture)
                + " µs · 最大 " + MaxMicroseconds.ToString("0.0", CultureInfo.InvariantCulture)
                + " µs · 均值 " + AverageMicroseconds.ToString("0.0", CultureInfo.InvariantCulture) + " µs";
        }

        internal static void Reset()
        {
            lock (ReadGate)
            {
                for (int i = 0; i < Buckets.Length; i++) System.Threading.Volatile.Write(ref Buckets[i], 0);
                Interlocked.Exchange(ref _count, 0);
                Interlocked.Exchange(ref _maxTicks, 0);
                Interlocked.Exchange(ref _totalTicks, 0);
            }
        }
    }

    /// <summary>全量累计(仅总数,不含细分)。</summary>
    internal sealed class Counters
    {
        public long Keys;
        public long Clicks;
        public long Left;
        public long Right;
        public long Middle;
        public long XButtons;
        public long Wheel;
        /// <summary>Wheel 中属于横向滚动(WM_MOUSEHWHEEL / RI_MOUSE_HWHEEL)的子集。</summary>
        public long HWheel;
        public double MovePx;
        public double MoveMeters;
        /// <summary>1.7.6:按住时长的全量累计(跨归档、不随保留期清理而减少)。</summary>
        public long HoldCount, HoldDiscarded;
        public double HoldTotalMs, HoldMaxMs, HoldActiveSeconds;
    }

    /// <summary>单日完整记录(含小时分布与按键细分)。</summary>
    internal sealed class DayRecord
    {
        public DateTime Date;
        public long Keys;
        public long Clicks;
        public long Left;
        public long Right;
        public long Middle;
        public long XButtons;
        public long Wheel;
        /// <summary>Wheel 中属于横向滚动(WM_MOUSEHWHEEL / RI_MOUSE_HWHEEL)的子集。</summary>
        public long HWheel;
        public double MovePx;
        public double MoveMeters;
        public long[] HourKeys = new long[24];
        public long[] HourClicks = new long[24];
        /// <summary>2.0.7:屏幕点击热区的采样格(key = ClickHeat.CellKey)与次数。只保留最近 30 天。</summary>
        public Dictionary<int, long> ClickCells = new Dictionary<int, long>();
        /// <summary>v3.0:三通道热区。key = ((long)channel &lt;&lt; 32) | (uint)ClickHeat.CellKey(cellX,cellY);
        /// 通道 1=左 2=右 3=中 4=侧,0=legacy(历史单通道档读入时映射到 0)。
        /// ClickCells 仍然是全通道汇总,保证「全部点击」视图与旧版逐格完全一致。</summary>
        public Dictionary<long, long> ClickCellsV1 = new Dictionary<long, long>();
        public Dictionary<int, long> KeyCounts = new Dictionary<int, long>();
        public Dictionary<int, long> PhysicalKeys = new Dictionary<int, long>();
        public Dictionary<int, long> PhysicalVks = new Dictionary<int, long>();
        public Dictionary<string, long> ComboCounts = new Dictionary<string, long>(StringComparer.Ordinal);
        public Dictionary<string, AppUsage> Apps = new Dictionary<string, AppUsage>(StringComparer.Ordinal);
        public double ActiveSeconds, IdleSeconds;
        public double[] ActiveHours = new double[24];
        public List<ActiveSession> Sessions = new List<ActiveSession>();
        public List<ActiveSession> IdlePeriods = new List<ActiveSession>();
        public double AppObservedSeconds;
        public long AppSwitches, PeakApm;
        public readonly CrossDay Cross=new CrossDay();
        /// <summary>按键时长(1.7.3 起采集):逐键聚合、8 档直方图与丢弃计数。1.7.6 起增加墙钟占用。</summary>
        public readonly Dictionary<int, KeyHold> Holds = new Dictionary<int, KeyHold>();
        /// <summary>
        /// 修正某天的派生计数：以 keys / clicks 这两个日总数为准，按原分布等比缩放到
        /// 小时桶、按键桶再补齐舍入余数。历史旧格式可能只写了日总数，没有完整的
        /// 派生桶，这时不能凭空造数据；只有原桶合计大于 0 且与日总数不一致时才修。
        /// </summary>
        internal bool RepairDerivedCounts(bool repairButtons)
        {
            bool changed = false;
            if (Keys > 0)
            {
                changed |= ScaleBuckets(HourKeys, Keys);
                changed |= ScaleCounts(KeyCounts, Keys);
            }
            if (Clicks > 0)
            {
                changed |= ScaleBuckets(HourClicks, Clicks);
                if (repairButtons)
                {
                    long buttons = Left + Right + Middle + XButtons;
                    if (buttons < Clicks)
                    {
                        // 旧版没有逐键位按钮记录，缺失部分几乎都是左键；保留已有右键/中键。
                        Left += Clicks - buttons;
                        changed = true;
                    }
                }
            }
            return changed;
        }

        private static bool ScaleBuckets(long[] values, long total)
        {
            if (values == null || total <= 0) return false;
            long current = 0;
            int largest = 0;
            for (int i = 0; i < values.Length; i++)
            {
                current += values[i];
                if (values[i] > values[largest]) largest = i;
            }
            if (current <= 0 || current == total) return false;
            double factor = total / (double)current;
            long assigned = 0;
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = Math.Max(0, (long)Math.Round(values[i] * factor));
                assigned += values[i];
            }
            values[largest] = Math.Max(0, values[largest] + total - assigned);
            return true;
        }

        private static bool ScaleCounts(Dictionary<int, long> values, long total)
        {
            if (values == null || values.Count == 0 || total <= 0) return false;
            List<int> keys = new List<int>(values.Keys);
            keys.Sort();
            long current = 0;
            int largest = keys[0];
            foreach (int key in keys)
            {
                current += values[key];
                if (values[key] > values[largest]) largest = key;
            }
            if (current <= 0 || current == total) return false;
            double factor = total / (double)current;
            long assigned = 0;
            foreach (int key in keys)
            {
                long scaled = Math.Max(0, (long)Math.Round(values[key] * factor));
                values[key] = scaled;
                assigned += scaled;
            }
            values[largest] = Math.Max(0, values[largest] + total - assigned);
            return true;
        }

        public readonly long[] HoldBuckets = new long[HoldTracker.BucketCount];
        public long HoldCount, HoldDiscarded;
        public double HoldTotalMs, HoldMaxMs;
        /// <summary>1.7.6:至少有一个键被按住的墙钟秒数(区间并集,不重复计同时按下的键)。</summary>
        public double HoldActiveSeconds;

        public bool IsEmpty
        {
            get { return Keys == 0 && Clicks == 0 && Wheel == 0 && HWheel == 0 && MovePx < 0.5 && MoveMeters == 0 && ActiveSeconds == 0 && IdleSeconds == 0 && Cross.Packets==0 && Cross.Clicks==0 && HoldCount == 0 && HoldActiveSeconds == 0; }
        }

        /// <summary>合并另一份同日记录(多机合并的「相加」策略)。</summary>
        public void AddFrom(DayRecord other)
        {
            if (other == null) return;
            Keys += other.Keys; Clicks += other.Clicks; Left += other.Left; Right += other.Right;
            Middle += other.Middle; XButtons += other.XButtons; Wheel += other.Wheel; HWheel += other.HWheel;
            MovePx += other.MovePx; MoveMeters += other.MoveMeters;
            ActiveSeconds += other.ActiveSeconds; IdleSeconds += other.IdleSeconds;
            AppObservedSeconds += other.AppObservedSeconds; AppSwitches += other.AppSwitches;
            if (other.PeakApm > PeakApm) PeakApm = other.PeakApm;
            for (int i = 0; i < 24; i++)
            {
                HourKeys[i] += other.HourKeys[i];
                HourClicks[i] += other.HourClicks[i];
                ActiveHours[i] += other.ActiveHours[i];
            }
            AddCounts(KeyCounts, other.KeyCounts);
            AddCounts(PhysicalKeys, other.PhysicalKeys);
            AddCounts(PhysicalVks, other.PhysicalVks);
            foreach (KeyValuePair<int, long> cell in other.ClickCells)
            {
                long value; ClickCells.TryGetValue(cell.Key, out value);
                ClickCells[cell.Key] = value + cell.Value;
            }
            foreach (KeyValuePair<long, long> cell in other.ClickCellsV1)
            {
                long value; ClickCellsV1.TryGetValue(cell.Key, out value);
                ClickCellsV1[cell.Key] = value + cell.Value;
            }
            foreach (KeyValuePair<string, long> combo in other.ComboCounts)
            {
                long value; ComboCounts.TryGetValue(combo.Key, out value);
                ComboCounts[combo.Key] = value + combo.Value;
            }
            foreach (ActiveSession session in other.Sessions) Sessions.Add(session.Copy());
            foreach (ActiveSession period in other.IdlePeriods) IdlePeriods.Add(period.Copy());
            foreach (AppUsage app in other.Apps.Values)
            {
                AppUsage existing;
                if (Apps.TryGetValue(app.Id, out existing))
                {
                    existing.Keys += app.Keys; existing.Clicks += app.Clicks;
                    existing.Wheel += app.Wheel; existing.ActiveSeconds += app.ActiveSeconds;
                    if (app.HasKeyGroups)
                    {
                        existing.HasKeyGroups = true;
                        for (int g = 0; g < existing.KeyGroups.Length && g < app.KeyGroups.Length; g++) existing.KeyGroups[g] += app.KeyGroups[g];
                    }
                }
                else Apps[app.Id] = app.Copy();
            }
            HoldCount += other.HoldCount;
            HoldDiscarded += other.HoldDiscarded;
            HoldTotalMs += other.HoldTotalMs;
            HoldActiveSeconds += other.HoldActiveSeconds;
            if (other.HoldMaxMs > HoldMaxMs) HoldMaxMs = other.HoldMaxMs;
            for (int i = 0; i < HoldBuckets.Length && i < other.HoldBuckets.Length; i++) HoldBuckets[i] += other.HoldBuckets[i];
            foreach (KeyValuePair<int, KeyHold> pair in other.Holds)
            {
                KeyHold hold;
                if (!Holds.TryGetValue(pair.Key, out hold)) { hold = new KeyHold(); Holds[pair.Key] = hold; }
                hold.Count += pair.Value.Count;
                hold.TotalMs += pair.Value.TotalMs;
                if (pair.Value.MaxMs > hold.MaxMs) hold.MaxMs = pair.Value.MaxMs;
            }
            Cross.AddFrom(other.Cross);
        }

        private static void AddCounts(Dictionary<int, long> target, Dictionary<int, long> source)
        {
            foreach (KeyValuePair<int, long> pair in source)
            {
                long value; target.TryGetValue(pair.Key, out value);
                target[pair.Key] = value + pair.Value;
            }
        }
    }

    /// <summary>实时速率(最近 60 秒滑动窗口)。</summary>
    internal static class LiveRate
    {
        private static readonly long[] _kb = new long[60];
        private static readonly long[] _ms = new long[60];
        private static int _idx;
        // 300 个 1 秒桶:供 FocusMonitor 读取最近 5 分钟累计输入,不影响 60 秒 APM。
        private static readonly long[] _kb5 = new long[300];
        private static readonly long[] _ms5 = new long[300];
        private static int _idx5;
        private static readonly long[] _trend = NewTrend();
        private static int _trendIndex;
        public static long TrendVersion { get; private set; }
        private static long[] NewTrend(){long[] values=new long[300];for(int i=0;i<300;i++)values[i]=-1;return values;}
        public static long[] Trend(){long[] values=new long[300];for(int i=0;i<300;i++)values[i]=_trend[(_trendIndex+1+i)%300];values[299]=Apm;return values;}
        private static long _rateStart = System.Diagnostics.Stopwatch.GetTimestamp();
        public static double ActiveSeconds { get { return Store.Today.ActiveSeconds; } }
        public static long Apm { get { return KeysPerMin + ClicksPerMin; } }

        public static void AddKey() { Tick(); _kb[_idx]++; _kb5[_idx5]++; RateMemory.Add(DateTime.Now); }
        public static void AddClick() { Tick(); _ms[_idx]++; _ms5[_idx5]++; RateMemory.Add(DateTime.Now); }
        public static void Reset()
        {
            Array.Clear(_kb, 0, 60); Array.Clear(_ms, 0, 60); _idx = 0;
            Array.Clear(_kb5, 0, 300); Array.Clear(_ms5, 0, 300); _idx5 = 0;
            _trendIndex=0;for(int i=0;i<300;i++)_trend[i]=-1;TrendVersion++;
            _rateStart = System.Diagnostics.Stopwatch.GetTimestamp(); RateMemory.Clear();
        }

        public static void Tick(){TickAt(System.Diagnostics.Stopwatch.GetTimestamp());}
        internal static void TickAt(long now)
        {
            long frequency=System.Diagnostics.Stopwatch.Frequency;
            long steps=(now-_rateStart)/frequency;
            if(steps<=0)return;
            _trend[_trendIndex]=Apm;
            bool gap=steps>5;
            if(steps>=300)
            {
                Array.Clear(_kb,0,60);Array.Clear(_ms,0,60);
                Array.Clear(_kb5,0,300);Array.Clear(_ms5,0,300);
                for(int i=0;i<300;i++)_trend[i]=-1;
                _idx=0;_idx5=0;_trendIndex=0;
            }
            else for(int i=0;i<steps;i++)
            {
                _idx=(_idx+1)%60;_kb[_idx]=0;_ms[_idx]=0;
                _idx5=(_idx5+1)%300;_kb5[_idx5]=0;_ms5[_idx5]=0;
                _trendIndex=(_trendIndex+1)%300;
                _trend[_trendIndex]=gap?-1:Apm;
            }
            _trend[_trendIndex]=Apm;
            _rateStart+=steps*frequency;TrendVersion++;
        }
        public static void PaintTrend(Graphics g,RectangleF rect,Color color)
        {
            long[] values=Trend();long peak=1;
            foreach(long value in values)peak=Math.Max(peak,value);
            using(Pen baseline=new Pen(Color.FromArgb(45,color)))g.DrawLine(baseline,rect.Left,rect.Bottom,rect.Right,rect.Bottom);
            using(Pen line=new Pen(color,1.6f))
            {
                PointF previous=PointF.Empty;bool hasPrevious=false;
                for(int i=0;i<values.Length;i++)
                {
                    if(values[i]<0){hasPrevious=false;continue;}
                    PointF point=new PointF(rect.Left+rect.Width*i/299f,rect.Bottom-(float)(rect.Height*values[i]/peak));
                    if(hasPrevious)g.DrawLine(line,previous,point);
                    previous=point;hasPrevious=true;
                }
                if(hasPrevious)using(SolidBrush dot=new SolidBrush(color))g.FillEllipse(dot,previous.X-2,previous.Y-2,4,4);
            }
        }
        public static long KeysPerMin
        {
            get { long s = 0; for (int i = 0; i < 60; i++) s += _kb[i]; return s; }
        }

        public static long ClicksPerMin
        {
            get { long s = 0; for (int i = 0; i < 60; i++) s += _ms[i]; return s; }
        }

        /// <summary>最近 5 分钟累计击键(300 个 1 秒桶)。</summary>
        public static long Keys5m
        {
            get { long s = 0; for (int i = 0; i < 300; i++) s += _kb5[i]; return s; }
        }

        /// <summary>最近 5 分钟累计点击(300 个 1 秒桶)。</summary>
        public static long Clicks5m
        {
            get { long s = 0; for (int i = 0; i < 300; i++) s += _ms5[i]; return s; }
        }

        /// <summary>最近 5 分钟键盘 + 点击有效输入。</summary>
        public static long Input5m { get { return Keys5m + Clicks5m; } }
    }

    /// <summary>
    /// 数据持久化 v2:key=value 文本。
    /// 头部为 pos/total,其后为若干 [day=yyyy-MM-dd] 分节(按天历史)。
    /// 兼容读取 v1(扁平 today_* / total_*)。
    /// </summary>
    /// <summary>
    /// History 的字典外壳:任何结构性写入(索引器新增/替换、Remove、Clear、Add)
    /// 都自动让 SnapshotHistory 缓存失效。这样旧代码/测试直接写 History 也不会读到旧快照。
    /// 只拦截结构写;DayRecord 内部的计数更新仍走原对象,不增加钩子热路径开销。
    /// </summary>
    internal sealed class HistoryMap : Dictionary<DateTime, DayRecord>
    {
        public new DayRecord this[DateTime key]
        {
            get { return base[key]; }
            set { base[key] = value; Store.InvalidateHistorySnapshot(); }
        }

        public new void Add(DateTime key, DayRecord value)
        {
            base.Add(key, value);
            Store.InvalidateHistorySnapshot();
        }

        public new bool Remove(DateTime key)
        {
            bool removed = base.Remove(key);
            if (removed) Store.InvalidateHistorySnapshot();
            return removed;
        }

        public new void Clear()
        {
            base.Clear();
            Store.InvalidateHistorySnapshot();
        }
    }

    /// <summary>
    /// 长路径文件小工具。.NET Framework 4.x 的 File/Directory API 即使收到 \\?\ 前缀,
    /// 仍可能在 Path.GetFullPath 阶段抛 PathTooLongException;因此超过 240 字符的
    /// stats.txt / 月归档改用 Win32 W 系列 API,短路径仍走原有 System.IO。
    /// </summary>
    internal static class LongPathIO
    {
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint CREATE_ALWAYS = 2;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
        private const uint INVALID_FILE_ATTRIBUTES = 0xFFFFFFFF;
        private const uint MOVEFILE_REPLACE_EXISTING = 0x1;
        private const uint MOVEFILE_WRITE_THROUGH = 0x8;
        private const int ERROR_ALREADY_EXISTS = 183;
        private static readonly IntPtr INVALID_HANDLE = new IntPtr(-1);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFileAttributesW(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateDirectoryW(string path, IntPtr security);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string path, uint access, uint share,
            IntPtr security, uint disposition, uint attributes, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(IntPtr handle, byte[] buffer, uint count, out uint read, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(IntPtr handle, byte[] buffer, uint count, out uint written, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FlushFileBuffers(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileExW(string existing, string target, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CopyFileW(string existing, string target, bool failIfExists);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool DeleteFileW(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool RemoveDirectoryW(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFileW(string pattern, out WIN32_FIND_DATA data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool FindNextFileW(IntPtr handle, out WIN32_FIND_DATA data);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FindClose(IntPtr handle);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WIN32_FIND_DATA
        {
            public uint Attributes;
            public long CreationTime;
            public long LastAccessTime;
            public long LastWriteTime;
            public uint SizeHigh;
            public uint SizeLow;
            public uint Reserved0;
            public uint Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string FileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string AlternateName;
        }

        internal static bool IsLong(string path)
        {
            return path != null && path.StartsWith(@"\\?\", StringComparison.Ordinal);
        }

        internal static bool FileExists(string path)
        {
            if (!IsLong(path)) return File.Exists(path);
            uint attributes = GetFileAttributesW(path);
            return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY) == 0;
        }

        internal static bool DirectoryExists(string path)
        {
            if (!IsLong(path)) return Directory.Exists(path);
            uint attributes = GetFileAttributesW(path);
            return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
        }

        internal static void CreateDirectory(string path)
        {
            if (!IsLong(path)) { Directory.CreateDirectory(path); return; }
            string raw = path;
            string prefix = "";
            bool unc = false;
            if (raw.StartsWith(@"\\?\UNC\", StringComparison.Ordinal))
            {
                prefix = @"\\?\UNC\";
                raw = raw.Substring(8);   // server\share\...
                unc = true;
            }
            else if (raw.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                prefix = @"\\?\";
                raw = raw.Substring(4);   // C:\...
            }

            int start;
            string current;
            if (unc)
            {
                int slash1 = raw.IndexOf('\\');
                int slash2 = slash1 < 0 ? -1 : raw.IndexOf('\\', slash1 + 1);
                if (slash1 < 0) return;
                start = slash2 < 0 ? raw.Length : slash2;
                current = raw.Substring(0, start);   // server\share
            }
            else if (raw.StartsWith(@"\\", StringComparison.Ordinal))
            {
                int slash1 = raw.IndexOf('\\', 2);
                int slash2 = slash1 < 0 ? -1 : raw.IndexOf('\\', slash1 + 1);
                if (slash1 < 0) return;
                start = slash2 < 0 ? raw.Length : slash2;
                current = raw.Substring(0, start);
            }
            else
            {
                start = raw.Length >= 2 && raw[1] == ':' ? 3 : 0;
                current = start > 0 ? raw.Substring(0, start).TrimEnd('\\') : "";
            }
            while (start < raw.Length)
            {
                while (start < raw.Length && (raw[start] == '\\' || raw[start] == '/')) start++;
                if (start >= raw.Length) break;
                int next = raw.IndexOfAny(new char[] { '\\', '/' }, start);
                if (next < 0) next = raw.Length;
                current = current.Length == 0 ? raw.Substring(start, next - start) : current + "\\" + raw.Substring(start, next - start);
                string full = prefix + current;
                if (!CreateDirectoryW(full, IntPtr.Zero))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error != ERROR_ALREADY_EXISTS) throw new IOException("CreateDirectory 失败(Win32=" + error + "): " + full);
                }
                start = next;
            }
        }

        private static string ReadAllText(string path)
        {
            if (!IsLong(path)) return File.ReadAllText(path, Encoding.UTF8);
            IntPtr handle = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
            if (handle == INVALID_HANDLE) throw new IOException("ReadFile 打开失败(Win32=" + Marshal.GetLastWin32Error() + "): " + path);
            try
            {
                using (MemoryStream stream = new MemoryStream())
                {
                    byte[] buffer = new byte[81920];
                    for (; ; )
                    {
                        uint read;
                        if (!ReadFile(handle, buffer, (uint)buffer.Length, out read, IntPtr.Zero))
                            throw new IOException("ReadFile 失败(Win32=" + Marshal.GetLastWin32Error() + "): " + path);
                        if (read == 0) break;
                        stream.Write(buffer, 0, (int)read);
                    }
                    string text = Encoding.UTF8.GetString(stream.ToArray());
                    return text.Length > 0 && text[0] == '\uFEFF' ? text.Substring(1) : text;
                }
            }
            finally { CloseHandle(handle); }
        }

        internal static string[] ReadAllLines(string path)
        {
            if (!IsLong(path)) return File.ReadAllLines(path, Encoding.UTF8);
            string text = ReadAllText(path);
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        internal static void WriteAllText(string path, string text, Encoding encoding)
        {
            if (!IsLong(path)) { File.WriteAllText(path, text, encoding); return; }
            IntPtr handle = CreateFileW(path, GENERIC_WRITE, FILE_SHARE_READ,
                IntPtr.Zero, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
            if (handle == INVALID_HANDLE) throw new IOException("WriteFile 打开失败(Win32=" + Marshal.GetLastWin32Error() + "): " + path);
            try
            {
                byte[] preamble = encoding.GetPreamble();
                if (preamble.Length > 0) WriteBytes(handle, preamble, path);
                WriteBytes(handle, encoding.GetBytes(text ?? ""), path);
                FlushFileBuffers(handle);
            }
            finally { CloseHandle(handle); }
        }

        private static void WriteBytes(IntPtr handle, byte[] bytes, string path)
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                int count = Math.Min(81920, bytes.Length - offset);
                byte[] block = new byte[count];
                Buffer.BlockCopy(bytes, offset, block, 0, count);
                uint written;
                if (!WriteFile(handle, block, (uint)count, out written, IntPtr.Zero) || written != (uint)count)
                    throw new IOException("WriteFile 失败(Win32=" + Marshal.GetLastWin32Error() + "): " + path);
                offset += count;
            }
        }

        internal static void ReplaceOrMove(string temp, string target, string backup)
        {
            if (!IsLong(temp) && !IsLong(target))
            {
                if (File.Exists(target)) File.Replace(temp, target, backup);
                else File.Move(temp, target);
                return;
            }
            if (FileExists(target) && !CopyFileW(target, backup, false))
                throw new IOException("备份旧文件失败(Win32=" + Marshal.GetLastWin32Error() + "): " + backup);
            if (!MoveFileExW(temp, target, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
                throw new IOException("替换文件失败(Win32=" + Marshal.GetLastWin32Error() + "): " + target);
        }

        internal static string[] GetDirectories(string path)
        {
            if (!IsLong(path)) return Directory.GetDirectories(path);
            return FindEntries(path, true, "*");
        }

        internal static string[] GetFiles(string path, string pattern)
        {
            if (!IsLong(path)) return Directory.GetFiles(path, pattern);
            return FindEntries(path, false, pattern);
        }

        private static string[] FindEntries(string path, bool directories, string pattern)
        {
            List<string> result = new List<string>();
            string search = path.TrimEnd('\\') + "\\*";
            WIN32_FIND_DATA data;
            IntPtr handle = FindFirstFileW(search, out data);
            if (handle == INVALID_HANDLE) return result.ToArray();
            try
            {
                do
                {
                    if (string.IsNullOrEmpty(data.FileName) || data.FileName == "." || data.FileName == "..") continue;
                    bool isDirectory = (data.Attributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
                    if (isDirectory != directories) continue;
                    if (!directories && pattern != null && pattern != "*" &&
                        pattern.StartsWith("*.", StringComparison.Ordinal) &&
                        !data.FileName.EndsWith(pattern.Substring(1), StringComparison.OrdinalIgnoreCase)) continue;
                    string child = path.TrimEnd('\\') + "\\" + data.FileName;
                    if (!string.Equals(child, path, StringComparison.OrdinalIgnoreCase)) result.Add(child);
                }
                while (FindNextFileW(handle, out data));
            }
            finally { FindClose(handle); }
            return result.ToArray();
        }

        internal static void DeleteDirectory(string path)
        {
            string safe = Store.LongPath(path);
            if (!IsLong(safe)) { Directory.Delete(path, true); return; }
            foreach (string file in GetFiles(safe, "*")) DeleteFileW(file);
            foreach (string dir in GetDirectories(safe))
                if (!string.Equals(dir.TrimEnd('\\'), safe.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    DeleteDirectory(dir);
            RemoveDirectoryW(safe);
        }
    }

    /// <summary>一次过期明细维护的结果。</summary>
    internal sealed class PruneOutcome
    {
        public int RemovedDays;
        public int FoldedMonths;
        public long ReleasedBytes;
    }

    internal static class Store
    {
        /// <summary>保留天数;0 表示永久保留。超期数据先按月归档再移除。</summary>
        public static int KeepDays = 0;
        /// <summary>启动时自动执行过期明细维护（折叠归档 + 清理月文件），默认关闭。</summary>
        public static bool AutoPrune = false;
        /// <summary>读取到的文件格式版本(缺失按 10 计)。</summary>
        public static int DetectedFormat = 10;
        /// <summary>文件由更新版本写入时为 true,此时只提示不阻止。</summary>
        public static bool FileFromNewerVersion;
        public const int FormatVersion = 13;
        /// <summary>按月归档(保留期之外的数据)。</summary>
        public static readonly Dictionary<string, MonthArchive> Archives = new Dictionary<string, MonthArchive>(StringComparer.Ordinal);
        private static readonly HashSet<string> MonthlyKnown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool _monthlyMigration;
        private static string Dir = DefaultDirectory();
        private static string FilePath = Path.Combine(Dir, "stats.txt");

        private static string DefaultDirectory()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "键鼠统计");
        }

        /// <summary>
        /// 数据目录。仅供测试在首次读写之前重定向到自己的临时目录,产品代码不要修改。
        /// </summary>
        internal static string DataDirectory
        {
            get { return Dir; }
            set { Dir = value; FilePath = Path.Combine(value, "stats.txt"); _redirected = true; MonthlyKnown.Clear(); _monthlyMigration = false; CustomThemeStore.InvalidateForDataDirectoryChange(); IconPack.InvalidateForDataDirectoryChange(); }
        }

        /// <summary>
        /// 超长本地路径加 \\?\ 前缀;UNC 路径用 \\?\UNC\。短路径原样返回,
        /// 避免改变既有 File.Replace / .bak 行为。
        /// </summary>
        internal static string LongPath(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length <= 240) return path;
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            if (path.Length >= 3 && path[1] == ':' &&
                ((path[0] >= 'A' && path[0] <= 'Z') || (path[0] >= 'a' && path[0] <= 'z')))
                return @"\\?\" + path;
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
                return @"\\?\UNC\" + path.Substring(2);
            return path;
        }

        /// <summary>去掉 \\?\ / \\?\UNC\ 前缀,供 Path.GetFileName 等受长度/字符校验影响的 API 使用。</summary>
        internal static string StripLongPrefix(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) return @"\\" + path.Substring(8);
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path.Substring(4);
            return path;
        }

        internal static void ReportSaveFailure(Exception error, string context)
        {
            string detail = error == null ? "未知错误" : error.GetType().Name + " · " + error.Message;
            LastSaveError = (context == null ? "" : context + "：") + detail;
            Interlocked.Increment(ref _saveFailureVersion);
            // 测试进程不要往真实 LOCALAPPDATA 写诊断;产品进程才记录。
            if (PersistenceArmed) Program.LogEvent("本地保存失败: " + LastSaveError);
        }

        internal static void ReportSaveSuccess()
        {
            LastSaveError = "";
        }

        public static HistoryMap History = new HistoryMap();
        public static DayRecord Today = new DayRecord();

        // C1:结构快照。钩子线程只在跨天时改 History 的结构,UI/导出线程读快照;
        // 结构锁只在 RollDay / 导入 / 清空 / 删除时进入,绝不在击键计数热路径上加锁。
        private static readonly object HistoryGate = new object();
        private static readonly object HistorySnapshotGate = new object();
        private static volatile DayRecord[] _historySnapshot;
        private static volatile int _historySnapshotVersion = -1;
        private static int _historyVersion;
        public static Counters Total = new Counters();
        /// <summary>产品启动时启用；测试默认关闭，避免测试夹具的简化桶被自动改写。</summary>
        public static bool RepairOnLoad;
        /// <summary>
        /// 产品进程启动时置 true，表示允许把内存状态写回数据目录。
        /// 测试 / 预览 / 渲染进程保持 false：它们可能装载夹具数据，一旦落盘就会覆盖用户的真实历史。
        /// </summary>
        public static bool PersistenceArmed;
        /// <summary>DataDirectory 被显式重定向过（测试自己的临时目录），此时允许保存。</summary>
        private static bool _redirected;
        /// <summary>是否可以写数据目录。产品进程恒 true；测试必须先把 DataDirectory 指到临时目录。</summary>
        public static bool CanPersist { get { return PersistenceArmed || _redirected; } }
        /// <summary>
        /// 上次 Load 判定为「文件存在但读不出来 / 解析不出任何日记录」。
        /// 为 true 时拒绝一切保存，避免把用户的完整历史静默覆盖成「只有今天」。
        /// </summary>
        public static bool LoadFailed;
        /// <summary>最近一次持久化失败的用户可读原因;成功写入后清空。</summary>
        internal static string LastSaveError = "";
        private static long _saveFailureVersion;
        internal static long SaveFailureVersion { get { return Interlocked.Read(ref _saveFailureVersion); } }
        public static DateTime Day = DateTime.Today;
        public static int ThemeId;
        /// <summary>v3.1:当前启用的自定义壁纸 id;null 表示使用内置主题。实际配置在 themes/custom-themes.json。</summary>
        public static string CustomThemeId;
        public static int KeyboardLayout;
        public static long AllTimePeakApm;
        public static int PosX = -1;
        public static int PosY = -1;
        public static double MouseDpi; // 0: 用户尚未设置，不猜测硬件 DPI。
        public static int IdleThresholdSeconds = 60;
        public const int MinIdleThresholdSeconds = 10;
        public const int MaxIdleThresholdSeconds = 500;
        /// <summary>备份轮转保留的份数。</summary>
        public static int BackupKeep = 7;
        /// <summary>1.8.0:动效档位(0 关 / 1 精简 / 2 完整),默认完整。</summary>
        public static int MotionLevel = Motion.LevelFull;
        /// <summary>1.8.0:跟随系统的「减少动态效果」。</summary>
        public static bool MotionFollowSystem = true;
        /// <summary>1.8.0:全局快捷键(打开面板),默认关闭。</summary>
        public static bool GlobalHotkey;
        /// <summary>Milestone 2 / 3.1:窗口记忆(画布单位,0 = 未记录)。</summary>
        public static int WindowW, WindowH;
        public static bool WindowMaximized;
        /// <summary>v3.4:点击热区选中的显示器身份(DeviceName 优先,边界签名兜底)。</summary>
        public static string ClickScreenDevice = "";
        public static Rectangle ClickScreenBounds = Rectangle.Empty;
        /// <summary>1.9.0:字符内容页重新读取 Rime 日志的最小间隔(秒);0 = 只在文件改动时重读。</summary>
        public static int TextRefreshSeconds = 15;
        /// <summary>2.0:最近一次在「每日首次打开面板」时生成日报的日期。用来保证一天只生成一次。</summary>
        public static DateTime DailyReportDay = DateTime.MinValue;

        static Store()
        {
            Today.Date = DateTime.Today;
            History[DateTime.Today] = Today;
            // 1.7.6:按住时长的全量累计。回调读的是调用时的 Store.Total,所以导入整体替换
            // (Total 会被换成解析出来的新对象)之后,后续样本仍然记到新对象上。
            HoldTracker.Settled = delegate(double milliseconds)
            {
                Total.HoldCount++;
                Total.HoldTotalMs += milliseconds;
                if (milliseconds > Total.HoldMaxMs) Total.HoldMaxMs = milliseconds;
            };
            HoldTracker.Discarded = delegate { Total.HoldDiscarded++; };
            HoldTracker.Active = delegate(double seconds) { Total.HoldActiveSeconds += seconds; };
        }

        public static void RollDay(DateTime newDay)
        {
            // 只在跨天/首次建档时进入结构锁,普通击键不会走到这里。
            lock (HistoryGate)
            {
                Day = newDay;
                DayRecord rec;
                if (!History.TryGetValue(newDay, out rec))
                {
                    rec = new DayRecord();
                    rec.Date = newDay;
                    History[newDay] = rec;
                }
                Today = rec;
                Interlocked.Increment(ref _historyVersion);
            }
        }

        /// <summary>取某天的记录,缺失时补建。结构变化走 HistoryGate,不在输入热路径。</summary>
        internal static DayRecord GetOrCreateDay(DateTime date)
        {
            lock (HistoryGate)
            {
                DayRecord day;
                if (!History.TryGetValue(date, out day))
                {
                    day = new DayRecord();
                    day.Date = date;
                    History[date] = day;
                    Interlocked.Increment(ref _historyVersion);
                }
                return day;
            }
        }

        /// <summary>
        /// History 的只读结构快照:版本未变时直接复用缓存数组,变了才在内部轻锁里复制。
        /// 返回的 DayRecord 仍是活动对象(计数会继续更新),但数组本身不会被修改;调用方只读。
        /// </summary>
        internal static DayRecord[] SnapshotHistory()
        {
            int version = Interlocked.CompareExchange(ref _historyVersion, 0, 0);
            DayRecord[] cached = _historySnapshot;
            // 长度兜底:测试/旧代码可能直接改 History 而忘记失效版本;结构变了至少不会返回旧数组。
            if (cached != null && _historySnapshotVersion == version && cached.Length == History.Count) return cached;
            lock (HistorySnapshotGate)
            {
                version = Interlocked.CompareExchange(ref _historyVersion, 0, 0);
                if (_historySnapshot == null || _historySnapshotVersion != version || _historySnapshot.Length != History.Count)
                {
                    DayRecord[] copy;
                    lock (HistoryGate)
                    {
                        copy = new DayRecord[History.Count];
                        History.Values.CopyTo(copy, 0);
                    }
                    _historySnapshot = copy;
                    _historySnapshotVersion = version;
                }
                return _historySnapshot;
            }
        }

        /// <summary>结构变化后失效快照。只允许在 History 的结构写操作之后调用。</summary>
        internal static void InvalidateHistorySnapshot()
        {
            Interlocked.Increment(ref _historyVersion);
        }

        /// <summary>清空历史(重置全部统计/导入替换),结构锁内完成并失效快照。</summary>
        internal static void ClearHistory()
        {
            lock (HistoryGate)
            {
                History.Clear();
                Interlocked.Increment(ref _historyVersion);
            }
        }

        /// <summary>修复日总数与小时/按键派生桶不一致的记录。返回修复的天数。</summary>
        internal static int RepairDerivedTotals(bool repairButtons)
        {
            int repaired = 0;
            foreach (DayRecord day in SnapshotHistory())
                if (day != null && day.RepairDerivedCounts(repairButtons)) repaired++;
            return repaired;
        }

        /// <summary>按日记录和月归档重建全局累计，避免 total_* 丢失后总览与日明细分离。</summary>
        internal static void RebuildTotalFromHistory()
        {
            Counters total = new Counters();
            foreach (DayRecord day in SnapshotHistory())
            {
                if (day == null) continue;
                total.Keys += day.Keys;
                total.Clicks += day.Clicks;
                total.Left += day.Left;
                total.Right += day.Right;
                total.Middle += day.Middle;
                total.XButtons += day.XButtons;
                total.Wheel += day.Wheel;
                total.HWheel += day.HWheel;
                total.MovePx += day.MovePx;
                total.MoveMeters += day.MoveMeters;
                total.HoldCount += day.HoldCount;
                total.HoldDiscarded += day.HoldDiscarded;
                total.HoldTotalMs += day.HoldTotalMs;
                total.HoldActiveSeconds += day.HoldActiveSeconds;
                if (day.HoldMaxMs > total.HoldMaxMs) total.HoldMaxMs = day.HoldMaxMs;
            }
            foreach (MonthArchive archive in Archives.Values)
            {
                if (archive == null) continue;
                total.Keys += archive.Keys;
                total.Clicks += archive.Clicks;
                total.Wheel += archive.Wheel;
                total.HWheel += archive.HWheel;
                total.MoveMeters += archive.MoveMeters;
                total.HoldCount += archive.HoldCount;
                total.HoldDiscarded += archive.HoldDiscarded;
                total.HoldTotalMs += archive.HoldTotalMs;
                total.HoldActiveSeconds += archive.HoldActiveSeconds;
                if (archive.HoldMaxMs > total.HoldMaxMs) total.HoldMaxMs = archive.HoldMaxMs;
            }
            Total = total;
        }

        private static long ParseL(string s)
        {
            long v; long.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out v); return v;
        }
        private static double ParseD(string s)
        {
            double v; double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out v); return v;
        }

        /// <summary>解析结果。解析过程不触碰任何静态状态,便于导入、合并与校验。</summary>
        internal sealed class Parsed
        {
            public readonly Dictionary<DateTime, DayRecord> History = new Dictionary<DateTime, DayRecord>();
            public readonly List<string> AppRules = new List<string>();
            public Counters Total = new Counters();
            public string StoredDate = "", ShortcutModel;
            public DayRecord LegacyToday;
            public int PosX = -1, PosY = -1, ThemeId, KeyboardLayout, IdleThresholdSeconds = 60;
            public long AllTimePeakApm;
            public double MouseDpi;
            public int BackupKeep = 7;
            public string Wellbeing;
            public int KeepDays = 365, FormatVersion = 10;
            public bool HasKeepDays;
            public bool AutoPrune;
            public bool HasAutoPrune;
            public readonly Dictionary<string, MonthArchive> Archives = new Dictionary<string, MonthArchive>(StringComparer.Ordinal);
            public bool HasMouseDpi, HasIdleThreshold, HasBackupKeep;
            /// <summary>1.8.0:动效档位 / 跟随系统 / 全局快捷键(默认关)。</summary>
            public int MotionLevel = Motion.LevelFull;
            public bool MotionFollowSystem = true, GlobalHotkey;
            public bool HasMotion;
            /// <summary>1.9.0:字符内容页自动重读间隔(秒),0 = 手动。</summary>
            public int TextRefreshSeconds = 15;
            public bool HasTextRefresh;
        public int WindowW, WindowH;
        public bool WindowMaximized;
        public bool HasWindowLayout;
            /// <summary>2.0:上次自动生成日报的日期(字符串形式,便于和文件里那一行直读)。</summary>
            public string DailyReportDay = "";
            /// <summary>v3.4:外设硬件纪元配置/计数器与点击热区选屏身份。</summary>
            public string Hardware, WearKeys, WearMouse;
            public bool HasWearKeys, HasWearMouse;
            public readonly List<string> KeyboardProfiles = new List<string>();
            public readonly List<string> KeyboardKeys = new List<string>();
            public readonly List<string> MouseProfiles = new List<string>();
            public readonly List<string> MouseButtons = new List<string>();
            public readonly List<string> MouseDays = new List<string>();
            public string ClickScreenDevice = "";
            public Rectangle ClickScreenBounds = Rectangle.Empty;
            public bool HasClickScreen;
        }

        private static Parsed Parse(string[] lines)
        {
            Parsed result = new Parsed();
            DayRecord cur = null;

            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;

                if (line.StartsWith("[day=") && line.EndsWith("]"))
                {
                    DateTime d;
                    string ds = line.Substring(5, line.Length - 6).Trim();
                    if (DateTime.TryParseExact(ds, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out d))
                    {
                        // 同一天出现第二个 [day=] 节时，旧解析器会复用同一个对象：
                        // 标量 keys 被后一节覆盖，而 hk/kk/hc 却继续累加，最终生成
                        // 一个自己都对不上的日记录。异常文件里以第一节为准，后续重复节忽略。
                        if (result.History.ContainsKey(d))
                        {
                            cur = null;
                            continue;
                        }
                        DayRecord r = new DayRecord();
                        r.Date = d;
                        result.History[d] = r;
                        cur = r;
                    }
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();

                if (cur != null)
                {
                    switch (key)
                    {
                        case "keys": cur.Keys = ParseL(val); break;
                        case "clicks": cur.Clicks = ParseL(val); break;
                        case "left": cur.Left = ParseL(val); break;
                        case "right": cur.Right = ParseL(val); break;
                        case "middle": cur.Middle = ParseL(val); break;
                        case "xbuttons": cur.XButtons = ParseL(val); break;
                        case "wheel": cur.Wheel = ParseL(val); break;
                        case "hwheel": cur.HWheel = ParseL(val); break;
                        case "move": cur.MovePx = ParseD(val); break;
                        case "move_m": cur.MoveMeters = NonNegative(ParseD(val)); break;
                        case "hk": ParseHourBuckets(val, cur.HourKeys); break;
                        case "hc": ParseHourBuckets(val, cur.HourClicks); break;
                        case "ch": ClickHeat.Decode(val, cur.ClickCells); break;
                        case "chv1": ClickHeat.DecodeV1(val, cur.ClickCellsV1); break;
                        case "kk": ParseKeyCounts(val, cur.KeyCounts); break;
                        case "physical_keys": ParseKeyCounts(val, cur.PhysicalKeys, 768); break;
                        case "physical_vks": ParseKeyCounts(val, cur.PhysicalVks); break;
                        case "combo": ShortcutStats.Load(cur, val); break;
                        case "app": AppActivity.LoadRecord(cur, val); break;
                        case "active_seconds": cur.ActiveSeconds = ActivityMonitor.ParseSeconds(val); break;
                        case "app_observed_seconds": cur.AppObservedSeconds = ActivityMonitor.ParseSeconds(val); break;
                        case "app_switches": cur.AppSwitches = Math.Max(0, ParseL(val)); break;
                        case "peak_apm": cur.PeakApm = Math.Max(0, ParseL(val)); break;
                        case "idle_seconds": cur.IdleSeconds = ActivityMonitor.ParseSeconds(val); break;
                        case "active_hours": ActivityMonitor.LoadHours(cur.ActiveHours, val); break;
                        case "idle_period": ActivityMonitor.LoadPeriod(cur, val, true); break;
                        case "session": ActivityMonitor.LoadSession(cur, val); break;
                        case "session_reason_v1": ActivityMonitor.LoadSessionReason(cur,val);break;
                        case "cross_hours_v1": case "app_hours_v1": case "session_coverage_v1": case "session_app_v1": case "mouse_vector_v1": CrossTelemetry.Load(cur,key,val);break;
                        case "hold_v1": HoldCodec.Load(cur,val);break;
                        case "hold_key_v1": HoldCodec.LoadKeys(cur,val);break;
                        case "hold_active_v1": HoldCodec.LoadActive(cur,val);break;
                        case "app_keys_v1": AppKeyCodec.Load(cur,val);break;
                    }
                }
                else
                {
                    switch (key)
                    {
                        case "date": result.StoredDate = val; break;
                        case "art_theme": result.ThemeId = ArtTheme.Validate((int)ParseL(val)); break;
                        case "keyboard_layout": result.KeyboardLayout = KeyboardHeat.Valid((int)ParseL(val)); break;
                        case "all_time_peak_apm": result.AllTimePeakApm = Math.Max(0, ParseL(val)); break;
                        case "app_rule": result.AppRules.Add(val); break;
                        case "wellbeing_v1": result.Wellbeing = val; break;
                        case "hardware_v1": result.Hardware = val; break;
                        case "wear_keys_v1": result.WearKeys = val; result.HasWearKeys = true; break;
                        case "wear_mouse_v1": result.WearMouse = val; result.HasWearMouse = true; break;
                        case "keyboard_v1": result.KeyboardProfiles.Add(val); break;
                        case "keyboard_keys_v1": result.KeyboardKeys.Add(val); break;
                        case "mouse_v1": result.MouseProfiles.Add(val); break;
                        case "mouse_buttons_v1": result.MouseButtons.Add(val); break;
                        case "mouse_days_v1": result.MouseDays.Add(val); break;
                        case "keep_days":
                            int keepDays = (int)ParseL(val);
                            result.KeepDays = keepDays <= 0 ? 0 : Math.Max(30, Math.Min(3650, keepDays));
                            result.HasKeepDays = true;
                            break;
                        case "auto_prune_v1":
                            result.AutoPrune = ParseL(val) != 0;
                            result.HasAutoPrune = true;
                            break;
                        case "format": result.FormatVersion = (int)ParseL(val); break;
                        // 1.8.0 新增的可选行:动效档位 | 跟随系统 | 全局快捷键
                        case "motion_v1":
                            string[] motion = (val ?? "").Split('|');
                            int motionLevel = motion.Length > 0 ? (int)ParseL(motion[0]) : Motion.LevelFull;
                            result.MotionLevel = motionLevel < Motion.LevelOff || motionLevel > Motion.LevelFull ? Motion.LevelFull : motionLevel;
                            result.MotionFollowSystem = motion.Length < 2 || ParseL(motion[1]) != 0;
                            result.GlobalHotkey = motion.Length >= 3 && ParseL(motion[2]) != 0;
                            result.HasMotion = true;
                            break;
                        // 1.9.0 新增的可选行:字符内容页的自动重读间隔(秒),0 = 手动
                        // Milestone 2 / 3.1:窗口宽 | 高 | 是否最大化;缺省即不干预。
                case "window_layout_v1":
                {
                    string[] layout = val.Split('|');
                    result.WindowW = layout.Length > 0 ? (int)ParseL(layout[0]) : 0;
                    result.WindowH = layout.Length > 1 ? (int)ParseL(layout[1]) : 0;
                    result.WindowMaximized = layout.Length >= 3 && ParseL(layout[2]) != 0;
                    result.HasWindowLayout = true;
                    break;
                }
                case "click_screen_v1":
                {
                    string[] screen = (val ?? "").Split('|');
                    if (screen.Length >= 5)
                    {
                        int x = (int)ParseL(screen[1]);
                        int y = (int)ParseL(screen[2]);
                        int width = (int)ParseL(screen[3]);
                        int height = (int)ParseL(screen[4]);
                        if (width > 0 && height > 0)
                        {
                            result.ClickScreenDevice = screen[0] ?? "";
                            result.ClickScreenBounds = new Rectangle(x, y, width, height);
                            result.HasClickScreen = true;
                        }
                    }
                    break;
                }
                case "text_refresh_v1":
                            result.TextRefreshSeconds = RimeTextStats.NormalizeRefresh((int)ParseL(val));
                            result.HasTextRefresh = true;
                            break;
                        case "daily_report_v1": result.DailyReportDay = val; break;
                        case "archive_v1": MonthArchive.AddTo(result.Archives, val); break;
                        case "backup_keep":
                            int keep = (int)ParseL(val);
                            result.BackupKeep = keep >= 1 && keep <= 60 ? keep : 7;
                            result.HasBackupKeep = true;
                            break;
                        case "shortcut_model_v1": result.ShortcutModel = val;break;
                        case "idle_threshold":
                            long seconds = ParseL(val);
                            result.IdleThresholdSeconds = seconds < MinIdleThresholdSeconds ? 60
                                : (seconds > MaxIdleThresholdSeconds ? MaxIdleThresholdSeconds : (int)seconds);
                            result.HasIdleThreshold = true;
                            break;
                        case "pos_x": result.PosX = (int)ParseL(val); break;
                        case "pos_y": result.PosY = (int)ParseL(val); break;
                        // v1 total_*
                        case "total_keys": result.Total.Keys = ParseL(val); break;
                        case "total_clicks": result.Total.Clicks = ParseL(val); break;
                        case "total_left": result.Total.Left = ParseL(val); break;
                        case "total_right": result.Total.Right = ParseL(val); break;
                        case "total_middle": result.Total.Middle = ParseL(val); break;
                        case "total_xbuttons": result.Total.XButtons = ParseL(val); break;
                        case "total_wheel": result.Total.Wheel = ParseL(val); break;
                        case "total_hwheel": result.Total.HWheel = ParseL(val); break;
                        case "total_move": result.Total.MovePx = ParseD(val); break;
                        case "total_move_m": result.Total.MoveMeters = NonNegative(ParseD(val)); break;
                        // 1.7.6 新增的可选行:按住时长的全量累计
                        case "total_hold_count": result.Total.HoldCount = Math.Max(0, ParseL(val)); break;
                        case "total_hold_ms": result.Total.HoldTotalMs = NonNegative(ParseD(val)); break;
                        case "total_hold_max": result.Total.HoldMaxMs = NonNegative(ParseD(val)); break;
                        case "total_hold_active": result.Total.HoldActiveSeconds = NonNegative(ParseD(val)); break;
                        case "total_hold_discarded": result.Total.HoldDiscarded = Math.Max(0, ParseL(val)); break;
                        case "mouse_dpi":
                            double dpi = ParseD(val);
                            result.MouseDpi = MouseDistance.ValidDpi(dpi) ? dpi : 0;
                            result.HasMouseDpi = true;
                            break;
                        // v1 today_* → 暂存,稍后并入分节
                        case "today_keys":
                            if (result.LegacyToday == null) result.LegacyToday = new DayRecord();
                            result.LegacyToday.Keys = ParseL(val); break;
                        case "today_clicks":
                            if (result.LegacyToday == null) result.LegacyToday = new DayRecord();
                            result.LegacyToday.Clicks = ParseL(val); break;
                        case "today_left":
                            if (result.LegacyToday == null) result.LegacyToday = new DayRecord();
                            result.LegacyToday.Left = ParseL(val); break;
                        case "today_right":
                            if (result.LegacyToday == null) result.LegacyToday = new DayRecord();
                            result.LegacyToday.Right = ParseL(val); break;
                        case "today_middle":
                            if (result.LegacyToday == null) result.LegacyToday = new DayRecord();
                            result.LegacyToday.Middle = ParseL(val); break;
                        case "today_xbuttons":
                            if (result.LegacyToday == null) result.LegacyToday = new DayRecord();
                            result.LegacyToday.XButtons = ParseL(val); break;
                        case "today_wheel":
                            if (result.LegacyToday == null) result.LegacyToday = new DayRecord();
                            result.LegacyToday.Wheel = ParseL(val); break;
                        case "today_hwheel":
                            if (result.LegacyToday == null) result.LegacyToday = new DayRecord();
                            result.LegacyToday.HWheel = ParseL(val); break;
                        case "today_move":
                            if (result.LegacyToday == null) result.LegacyToday = new DayRecord();
                            result.LegacyToday.MovePx = ParseD(val); break;
                    }
                }
            }
            return result;
        }

        /// <summary>从文本解析,供导入与校验使用。</summary>
        internal static Parsed ParseText(string text)
        {
            string normalized = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
            return Parse(normalized.Split('\n'));
        }

        public static void Load()
        {
            // 每次读取都重新判定:成功的读取会清掉上一次的失败标记。
            LoadFailed = false;
            ClickScreenDevice = "";
            ClickScreenBounds = Rectangle.Empty;
            PeripheralWear.BeginLoad();
            bool fileExisted = false;
            bool readFailed = false;
            bool hasDayLines = false;
            int parsedDays = 0;
            bool loaded = false;
            try
            {
                string loadPath = LongPath(FilePath);
                if (LongPathIO.FileExists(loadPath))
                {
                    fileExisted = true;
                    try
                    {
                        string[] lines = LongPathIO.ReadAllLines(loadPath);
                        foreach (string line in lines)
                            if (line.TrimStart().StartsWith("[day=", StringComparison.Ordinal)) { hasDayLines = true; break; }
                        Parsed parsed = Parse(lines);
                        parsedDays = parsed.History.Count;
                        DateTime currentMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                        foreach (DateTime d in parsed.History.Keys)
                            if (d < currentMonth) { _monthlyMigration = true; break; }
                        // 迁移旧版单文件时必须先把保留期设为永久，否则 ApplyParsed 里的
                        // Prune 会在按月拆分之前把老记录折进月度汇总、丢掉逐日明细。
                        if (_monthlyMigration)
                        {
                            parsed.KeepDays = 0;
                            parsed.HasKeepDays = true;
                        }
                        ApplyParsed(parsed, true);
                        loaded = true;
                    }
                    catch { readFailed = true; }
                }
                // 文件存在却读不出来,或文件里明明有 [day=] 分节却一条日记录都没解析出来:
                // 都把这次读取判为失败,后续任何 Save 一律拒绝,避免静默清空历史。
                if (fileExisted && (readFailed || (hasDayLines && parsedDays == 0)))
                {
                    LoadFailed = true;
                    Program.LogEvent("数据读取失败: 已拒绝覆盖");
                }
                MergeMonthlyFiles();
                if (!loaded && History.Count > 0) { RollDay(DateTime.Today); Prune(); }
                if (RepairOnLoad && History.Count > 0)
                {
                    int repaired = RepairDerivedTotals(false);
                    // 今天缺失的按钮明细可以安全补到左键；历史日保留原样。
                    if (Today != null && Today.RepairDerivedCounts(true)) repaired++;
                    RebuildTotalFromHistory();
                    if (repaired > 0) Program.LogEvent("数据自检:修正 " + repaired + " 天的派生计数，以 keys/clicks 为准");
                }
                PeripheralWear.EnsureSeeded(SnapshotHistory(), Total);
            }
            catch { }
        }

        /// <summary>把年/月目录里的完整日期记录并入内存;stats.txt 中的当前月记录优先。</summary>
        private static void MergeMonthlyFiles()
        {
            MonthlyKnown.Clear();
            try
            {
                string root = LongPath(Dir);
                if (!LongPathIO.DirectoryExists(root)) return;
                foreach (string yearDir in LongPathIO.GetDirectories(root))
                {
                    string yearName = Path.GetFileName(StripLongPrefix(yearDir));
                    int year;
                    if (yearName.Length != 4 || !int.TryParse(yearName, NumberStyles.Integer, CultureInfo.InvariantCulture, out year)) continue;
                    foreach (string file in LongPathIO.GetFiles(yearDir, "*.txt"))
                    {
                        string monthName = Path.GetFileNameWithoutExtension(StripLongPrefix(file));
                        DateTime month;
                        if (!DateTime.TryParseExact(monthName + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out month)) continue;
                        MonthlyKnown.Add(monthName);
                        Parsed parsed = Parse(LongPathIO.ReadAllLines(LongPath(file)));
                        bool added = false;
                        lock (HistoryGate)
                        {
                            foreach (KeyValuePair<DateTime, DayRecord> day in parsed.History)
                                if (!History.ContainsKey(day.Key)) { History[day.Key] = day.Value; added = true; }
                        }
                        if (added) Interlocked.Increment(ref _historyVersion);
                    }
                }
            }
            catch { }
        }

        /// <summary>把解析结果写入静态状态。applySettings 为 false 时只接管日记录(导入合并用)。</summary>
        internal static void ApplyParsed(Parsed parsed, bool applySettings, bool applyHardware = true)
        {
            // 整体替换会丢掉所有旧的 DayRecord 对象:还按着的键必须在这里丢弃,
            // 否则之后那次抬起会结算到一个已经脱离 History 的记录上,样本既不落盘也不计丢弃。
            HoldTracker.DiscardPending();
            lock (HistoryGate)
            {
                History.Clear();
                foreach (KeyValuePair<DateTime, DayRecord> day in parsed.History) History[day.Key] = day.Value;
                Interlocked.Increment(ref _historyVersion);
            }
            Total = parsed.Total;
            DetectedFormat = parsed.FormatVersion;
            FileFromNewerVersion = parsed.FormatVersion > FormatVersion;
            Archives.Clear();
            foreach (KeyValuePair<string, MonthArchive> archive in parsed.Archives) Archives[archive.Key] = archive.Value;
            if (applySettings)
            {
                ThemeId = parsed.ThemeId;
                KeyboardLayout = parsed.KeyboardLayout;
                AllTimePeakApm = parsed.AllTimePeakApm;
                if (parsed.HasMouseDpi) MouseDpi = parsed.MouseDpi;
                if (parsed.HasIdleThreshold) IdleThresholdSeconds = parsed.IdleThresholdSeconds;
                if (parsed.HasBackupKeep) BackupKeep = parsed.BackupKeep;
                if (!string.IsNullOrEmpty(parsed.Wellbeing)) WellbeingSettings.Load(parsed.Wellbeing);
                if (parsed.HasKeepDays) KeepDays = parsed.KeepDays;
                if (parsed.HasAutoPrune) AutoPrune = parsed.AutoPrune;
                if (parsed.HasMotion)
                {
                    MotionLevel = parsed.MotionLevel < Motion.LevelOff || parsed.MotionLevel > Motion.LevelFull ? Motion.LevelFull : parsed.MotionLevel;
                    MotionFollowSystem = parsed.MotionFollowSystem;
                    GlobalHotkey = parsed.GlobalHotkey;
                }
                if (parsed.HasWindowLayout)
            {
                WindowW = parsed.WindowW > 0 ? parsed.WindowW : 0;
                WindowH = parsed.WindowH > 0 ? parsed.WindowH : 0;
                WindowMaximized = parsed.WindowMaximized;
            }
            if (parsed.HasTextRefresh) TextRefreshSeconds = RimeTextStats.NormalizeRefresh(parsed.TextRefreshSeconds);
                DateTime reportDay;
                if (DateTime.TryParseExact(parsed.DailyReportDay, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out reportDay))
                    DailyReportDay = reportDay;
                PosX = parsed.PosX; PosY = parsed.PosY;
                AppActivity.Rules.Clear();
                foreach (string rule in parsed.AppRules) AppActivity.LoadRule(rule);
                if (!string.IsNullOrEmpty(parsed.ShortcutModel)) ShortcutSavings.LoadModel(parsed.ShortcutModel);
                if (applyHardware)
                {
                    if (parsed.HasClickScreen)
                    {
                        ClickScreenDevice = parsed.ClickScreenDevice ?? "";
                        ClickScreenBounds = parsed.ClickScreenBounds;
                    }
                    PeripheralWear.LoadRaw(parsed.Hardware, parsed.WearKeys, parsed.WearMouse,
                        parsed.HasWearKeys, parsed.HasWearMouse,
                        parsed.KeyboardProfiles, parsed.KeyboardKeys,
                        parsed.MouseProfiles, parsed.MouseButtons, parsed.MouseDays);
                }
            }

            // v1 数据迁移:把扁平 today_* 并入对应日期的分节(已存在则合并)
            DateTime legacyDay;
            if (parsed.LegacyToday != null && DateTime.TryParseExact(parsed.StoredDate, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out legacyDay))
            {
                parsed.LegacyToday.Date = legacyDay;
                DayRecord existing;
                if (History.TryGetValue(legacyDay, out existing))
                {
                    existing.Keys += parsed.LegacyToday.Keys;
                    existing.Clicks += parsed.LegacyToday.Clicks;
                    existing.Left += parsed.LegacyToday.Left;
                    existing.Right += parsed.LegacyToday.Right;
                    existing.Middle += parsed.LegacyToday.Middle;
                    existing.XButtons += parsed.LegacyToday.XButtons;
                    existing.Wheel += parsed.LegacyToday.Wheel;
                    existing.HWheel += parsed.LegacyToday.HWheel;
                    existing.MovePx += parsed.LegacyToday.MovePx;
                }
                else if (!parsed.LegacyToday.IsEmpty)
                {
                    History[legacyDay] = parsed.LegacyToday;
                }
                InvalidateHistorySnapshot();
            }

            DailySignal.Clear();
            foreach(DayRecord record in SnapshotHistory())ActivityMonitor.RemoveLegacyPhantomSessions(record);
            RollDay(DateTime.Today);
            Prune();
            if (CanPersist) CustomThemeStore.Load();
            if (CanPersist) IconPack.Load();
        }

        private static void ParseHourBuckets(string val, long[] buckets)
        {
            string[] parts = val.Split(',');
            foreach (string p in parts)
            {
                int c = p.IndexOf(':');
                if (c <= 0) continue;
                int h = (int)ParseL(p.Substring(0, c).Trim());
                long v = ParseL(p.Substring(c + 1).Trim());
                if (h >= 0 && h < 24) buckets[h] += v;
            }
        }

        private static void ParseKeyCounts(string val, Dictionary<int, long> dict, int limit = 256)
        {
            string[] parts = val.Split(',');
            foreach (string p in parts)
            {
                int c = p.IndexOf(':');
                if (c <= 0) continue;
                int vk = (int)ParseL(p.Substring(0, c).Trim());
                long v = ParseL(p.Substring(c + 1).Trim());
                if (vk > 0 && vk < limit && v > 0)
                {
                    long old; dict.TryGetValue(vk, out old);
                    dict[vk] = old + v;
                }
            }
        }

        private static PruneOutcome Prune()
        {
            PruneOutcome outcome = new PruneOutcome();
            lock (HistoryGate)
            {
                // 完整计数按 KeepDays 保留,点击位置明细只留最近 30 天(见 ClickHeat.KeepDays)。
                ClickHeat.Prune(History);
            }
            if (KeepDays <= 0) return outcome;   // 永久保留,不归档也不移除
            DateTime oldest = DateTime.Today.AddDays(-(KeepDays - 1));
            bool anyExpired = false;
            lock (HistoryGate)
            {
                foreach (KeyValuePair<DateTime, DayRecord> kv in History)
                    if (kv.Key < oldest) { anyExpired = true; break; }
            }
            if (anyExpired)
            {
                // 隐式保存触发的清理也要先留安全备份；备份失败就绝不删除。
                bool backedUp = false;
                try { backedUp = !string.IsNullOrEmpty(RetentionService.EnsureDailyBackup()); }
                catch (Exception) { }
                if (!backedUp) return outcome;
                bool medalsPreserved = false;
                try { medalsPreserved = RetentionService.PreserveMedalDates(false); }
                catch (Exception) { }
                if (!medalsPreserved) return outcome;
                // 大小估算放在锁外，避免清理大量旧日时卡住输入线程。
                foreach (DayRecord day in SnapshotHistory())
                    if (day != null && day.Date < oldest) outcome.ReleasedBytes += MeasureDayBytes(day);
            }
            lock (HistoryGate)
            {
                List<DateTime> remove = new List<DateTime>();
                foreach (KeyValuePair<DateTime, DayRecord> kv in History)
                {
                    if (kv.Key < oldest) remove.Add(kv.Key);
                }
                bool removed = false;
                HashSet<string> months = new HashSet<string>(StringComparer.Ordinal);
                foreach (DateTime d in remove)
                {
                    // 超期数据先折进月度归档,再移除明细,避免一年前的记录无声消失。
                    DayRecord day = History[d];
                    MonthArchive.Fold(Archives, day);
                    months.Add(d.ToString("yyyy-MM", CultureInfo.InvariantCulture));
                    History.Remove(d);
                    outcome.RemovedDays++;
                    removed = true;
                }
                outcome.FoldedMonths = months.Count;
                if (removed) Interlocked.Increment(ref _historyVersion);
                return outcome;
            }
        }

        /// <summary>供设置中心「立即清理」调用：返回本次移除的天数、折叠月份与估算释放字节。</summary>
        internal static PruneOutcome PruneForMaintenance()
        {
            return Prune();
        }

        /// <summary>单日明细在 UTF-8 存档里的近似字节数，用于空间分段与释放预览。</summary>
        internal static long MeasureDayBytes(DayRecord day)
        {
            if (day == null) return 0;
            try
            {
                StringBuilder sb = new StringBuilder();
                AppendDay(sb, day.Date, day);
                return Encoding.UTF8.GetByteCount(sb.ToString());
            }
            catch (Exception) { return 0; }
        }

        /// <summary>
        /// 清理真正占磁盘的旧月文件：整月都过期就删文件；跨截止日就按保留明细重写。
        /// 必须在 Prune 之后调用，否则重写会把尚未折叠的明细丢掉。
        /// </summary>
        internal static int TrimMonthlyDetailFiles(DateTime oldest)
        {
            int changed = 0;
            try
            {
                if (!Directory.Exists(Dir)) return 0;
                foreach (string yearDir in Directory.GetDirectories(Dir))
                {
                    string yearName = Path.GetFileName(yearDir);
                    int year;
                    if (yearName.Length != 4 || !int.TryParse(yearName, NumberStyles.Integer, CultureInfo.InvariantCulture, out year)) continue;
                    foreach (string file in Directory.GetFiles(yearDir, "*.txt"))
                    {
                        string name = Path.GetFileNameWithoutExtension(file);
                        DateTime month;
                        if (!DateTime.TryParseExact(name + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out month)) continue;
                        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
                        if (monthEnd < oldest.Date)
                        {
                            try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                            try { File.Delete(file + ".bak"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                            changed++;
                            MonthlyKnown.Remove(name);
                        }
                        else if (month < oldest.Date)
                        {
                            try
                            {
                                WriteTextAtomic(file, SerializeMonth(month.Year, month.Month, SnapshotHistory()));
                                try { File.Delete(file + ".bak"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                                changed++;
                            }
                            catch (Exception) { }
                        }
                    }
                }
                return changed;
            }
            catch (Exception) { return changed; }
        }

        private static double NonNegative(double value)
        {
            return double.IsNaN(value) || double.IsInfinity(value) || value < 0 ? 0 : value;
        }

        // ---------------------------------------------------------------- 保存
        // 序列化在调用线程完成(它读取的是活动中的记录对象),落盘可以交给后台线程。
        // 每个快照带一个递增序号:旧快照永远不能覆盖新快照,后台写入也不会与同步写入交错。
        private static readonly object WriteGate = new object(), FileGate = new object();
        private static string _pendingText;
        private static DayRecord[] _pendingSnapshot;
        private static long _pendingSequence, _saveSequence, _writtenSequence;
        private static bool _writerActive;

        /// <summary>同步保存:返回时文件已落盘。设置对话框与测试使用。</summary>
        public static void Save()
        {
            if (SampleData.Active) return;            // 示例预览模式:绝不写盘
            if (!CanPersist || LoadFailed) return;   // 测试/预览进程或读取失败:不序列化、不写盘
            DayRecord[] snapshot;
            string text = Prepare(out snapshot);
            if (text == null) return;
            long sequence;
            lock (WriteGate)
            {
                sequence = ++_saveSequence;
                _pendingText = null;   // 同步写入的状态不旧于任何待写快照
                _pendingSnapshot = null;
            }
            WriteSnapshot(text, sequence, snapshot);
        }

        /// <summary>异步保存:序列化仍在调用线程完成,写盘交给后台线程,不阻塞输入处理。</summary>
        public static void SaveAsync()
        {
            if (SampleData.Active) return;            // 示例预览模式:绝不写盘
            if (!CanPersist || LoadFailed) return;   // 测试/预览进程或读取失败:不序列化、不写盘
            DayRecord[] snapshot;
            string text = Prepare(out snapshot);
            if (text == null) return;
            lock (WriteGate)
            {
                _pendingText = text;
                _pendingSnapshot = snapshot;
                _pendingSequence = ++_saveSequence;
                if (_writerActive) return;   // 已有写入线程会取走这份最新快照
                _writerActive = true;
            }
            ThreadPool.QueueUserWorkItem(WriteWorker);
        }

        /// <summary>等待后台写入完成,超时返回 false。退出前调用。</summary>
        public static bool Flush(int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(0, timeoutMs));
            for (; ; )
            {
                lock (WriteGate) { if (_pendingText == null && !_writerActive) return true; }
                if (DateTime.UtcNow > deadline) return false;
                Thread.Sleep(5);
            }
        }

        private static string Prepare(out DayRecord[] snapshot)
        {
            snapshot = null;
            try
            {
                Prune();
                snapshot = SnapshotHistory();
                return Serialize(false, snapshot);
            }
            catch (Exception error)
            {
                ReportSaveFailure(error, "序列化本地统计快照失败");
                return null;
            }
        }

        private static void WriteWorker(object state)
        {
            for (; ; )
            {
                string text;
                DayRecord[] snapshot;
                long sequence;
                lock (WriteGate)
                {
                    text = _pendingText;
                    snapshot = _pendingSnapshot;
                    sequence = _pendingSequence;
                    _pendingText = null;
                    _pendingSnapshot = null;
                    if (text == null) { _writerActive = false; return; }
                }
                WriteSnapshot(text, sequence, snapshot);
            }
        }

        private static void WriteSnapshot(string text, long sequence, DayRecord[] snapshot)
        {
            // 兜底:调用方可能在排队后才被判定为不允许写盘(如读取失败标记),这里再挡一次。
            if (SampleData.Active) return;
            if (!CanPersist || LoadFailed) return;
            // 状态锁只保护计数与待写快照;真正写盘用独立的 FileGate,
            // 这样 UI 线程排队保存时不会等在前一次磁盘写入后面。
            lock (FileGate)
            {
                lock (WriteGate)
                {
                    if (sequence <= _writtenSequence) return;   // 更新的快照已经落盘
                    _writtenSequence = sequence;
                }
                try
                {
                    string dir = LongPath(Dir);
                    string file = LongPath(FilePath);
                    if (!LongPathIO.DirectoryExists(dir)) LongPathIO.CreateDirectory(dir);
                    WriteMonthlyFiles(snapshot);
                    string tmp = file + ".tmp";
                    LongPathIO.WriteAllText(tmp, text, Encoding.UTF8);
                    LongPathIO.ReplaceOrMove(tmp, file, file + ".bak");
                    ReportSaveSuccess();
                }
                catch (Exception error)
                {
                    ReportSaveFailure(error, "写入本地统计文件失败");
                }
            }
        }

        /// <summary>
        /// 旧月份写进年目录/月文件。迁移时覆盖旧文件，正常运行时只写尚不存在的
        /// 月份；用户手动删掉的月份不会在后续保存时被重新生成。
        /// </summary>
        private static void WriteMonthlyFiles(DayRecord[] snapshot)
        {
            if (snapshot == null) snapshot = SnapshotHistory();
            DateTime currentMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            List<DateTime> months = new List<DateTime>();
            for (int i = 0; i < snapshot.Length; i++)
            {
                DayRecord record = snapshot[i];
                if (record == null) continue;
                DateTime d = record.Date;
                DateTime month = new DateTime(d.Year, d.Month, 1);
                if (month < currentMonth && !months.Contains(month)) months.Add(month);
            }
            for (int i = 0; i < months.Count; i++)
            {
                DateTime month = months[i];
                string key = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                string path = Path.Combine(Dir, month.Year.ToString("0000", CultureInfo.InvariantCulture), key + ".txt");
                string safePath = LongPath(path);
                if (!_monthlyMigration && MonthlyKnown.Contains(key)) continue;
                if (!_monthlyMigration && LongPathIO.FileExists(safePath)) { MonthlyKnown.Add(key); continue; }
                WriteTextAtomic(safePath, SerializeMonth(month.Year, month.Month, snapshot));
                MonthlyKnown.Add(key);
            }
            _monthlyMigration = false;
        }

        private static string SerializeMonth(int year, int month, DayRecord[] snapshot)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# 键鼠统计月度数据 " + year.ToString("0000", CultureInfo.InvariantCulture) + "-" + month.ToString("00", CultureInfo.InvariantCulture));
            sb.AppendLine("format=13");
            sb.AppendLine("storage_layout=monthly-v1");
            List<DayRecord> days = new List<DayRecord>();
            for (int i = 0; i < snapshot.Length; i++)
            {
                DayRecord record = snapshot[i];
                if (record != null && record.Date.Year == year && record.Date.Month == month) days.Add(record);
            }
            days.Sort(delegate(DayRecord a, DayRecord b) { return a.Date.CompareTo(b.Date); });
            for (int i = 0; i < days.Count; i++) AppendDay(sb, days[i].Date, days[i]);
            return sb.ToString();
        }

        private static void WriteTextAtomic(string path, string text)
        {
            string safe = LongPath(path);
            string dir = Path.GetDirectoryName(StripLongPrefix(safe));
            if (!string.IsNullOrEmpty(dir)) LongPathIO.CreateDirectory(LongPath(dir));
            string tmp = safe + ".tmp";
            LongPathIO.WriteAllText(tmp, text, Encoding.UTF8);
            LongPathIO.ReplaceOrMove(tmp, safe, safe + ".bak");
        }

        /// <summary>导出用的文本,与落盘内容一致;失败返回 null。</summary>
        internal static string ExportPayload()
        {
            try { Prune(); return Serialize(true, SnapshotHistory()); }
            catch { return null; }
        }

        private static string Serialize(bool allDays, DayRecord[] snapshot)
        {
            if (snapshot == null) snapshot = SnapshotHistory();
            StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 键鼠统计数据文件 v13 / 正式版 " + BuildInfo.Version);
                sb.AppendLine("format=13");
                sb.AppendLine("storage_layout=monthly-v1");
                sb.AppendLine("shortcut_model_v1="+ShortcutSavings.EncodeModel());
                sb.AppendLine("idle_threshold=" + IdleThresholdSeconds.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("backup_keep=" + BackupKeep.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("wellbeing_v1=" + WellbeingSettings.Encode());
                sb.AppendLine("hardware_v1=" + PeripheralWear.EncodeProfile());
                sb.AppendLine("wear_keys_v1=" + PeripheralWear.EncodeKeys());
                sb.AppendLine("wear_mouse_v1=" + PeripheralWear.EncodeMouse());
                PeripheralWear.AppendProfiles(sb);
                PeripheralWear.AppendMice(sb);
                sb.AppendLine("keep_days=" + KeepDays.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("auto_prune_v1=" + (AutoPrune ? "1" : "0"));
                // 1.8.0 新增的可选行:动效档位 | 跟随系统 | 全局快捷键
                sb.AppendLine("motion_v1=" + MotionLevel.ToString(CultureInfo.InvariantCulture) + "|" + (MotionFollowSystem ? "1" : "0") + "|" + (GlobalHotkey ? "1" : "0"));
                sb.AppendLine("text_refresh_v1=" + TextRefreshSeconds.ToString(CultureInfo.InvariantCulture));
                // Milestone 2 / 3.1:窗口宽 | 高 | 是否最大化(format 仍为 13,旧版忽略未知行)
                sb.AppendLine("window_layout_v1=" + WindowW.ToString(CultureInfo.InvariantCulture) + "|"
                    + WindowH.ToString(CultureInfo.InvariantCulture) + "|" + (WindowMaximized ? "1" : "0"));
                sb.AppendLine("click_screen_v1=" + EncodeClickScreen());
                sb.AppendLine("daily_report_v1=" + (DailyReportDay == DateTime.MinValue ? "" : DailyReportDay.ToString("yyyy-MM-dd")));
                foreach (MonthArchive archive in Archives.Values) sb.AppendLine("archive_v1=" + MonthArchive.Encode(archive));
                sb.AppendLine("art_theme=" + ArtTheme.Validate(ThemeId).ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("keyboard_layout=" + KeyboardHeat.Valid(KeyboardLayout).ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("all_time_peak_apm=" + AllTimePeakApm.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("mouse_dpi=" + MouseDpi.ToString("R", CultureInfo.InvariantCulture));
                foreach (KeyValuePair<string, int> rule in AppActivity.Rules)
                    sb.AppendLine("app_rule=" + AppActivity.Encode(rule.Key) + "|" + rule.Value.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("date=" + Day.ToString("yyyy-MM-dd"));
                sb.AppendLine("pos_x=" + PosX.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("pos_y=" + PosY.ToString(CultureInfo.InvariantCulture));
                AppendTotals(sb, Total);

                List<DayRecord> days = new List<DayRecord>(snapshot);
                days.Sort(delegate(DayRecord a, DayRecord b) { return a.Date.CompareTo(b.Date); });
                for (int i = 0; i < days.Count; i++)
                {
                    DayRecord r = days[i];
                    DateTime d = r.Date;
                    if (r.IsEmpty && d != Day) continue;
                    if (!allDays && (d.Year != DateTime.Today.Year || d.Month != DateTime.Today.Month)) continue;
                    AppendDay(sb, d, r);
                }

                return sb.ToString();
        }

        private static void AppendDay(StringBuilder sb, DateTime d, DayRecord r)
        {
                    sb.AppendLine("[day=" + d.ToString("yyyy-MM-dd") + "]");
                    sb.AppendLine("keys=" + r.Keys.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("clicks=" + r.Clicks.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("left=" + r.Left.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("right=" + r.Right.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("middle=" + r.Middle.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("xbuttons=" + r.XButtons.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("wheel=" + r.Wheel.ToString(CultureInfo.InvariantCulture));
                    if (r.HWheel > 0) sb.AppendLine("hwheel=" + r.HWheel.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("move=" + r.MovePx.ToString("0.###", CultureInfo.InvariantCulture));
                    sb.AppendLine("move_m=" + r.MoveMeters.ToString("R", CultureInfo.InvariantCulture));
                    sb.AppendLine("hk=" + EncodeHourBuckets(r.HourKeys));
                    sb.AppendLine("hc=" + EncodeHourBuckets(r.HourClicks));
                    if (r.ClickCells.Count > 0) sb.AppendLine("ch=" + ClickHeat.Encode(r.ClickCells));
                    if (r.ClickCellsV1.Count > 0) sb.AppendLine("chv1=" + ClickHeat.EncodeV1(r.ClickCellsV1));
                    sb.AppendLine("kk=" + EncodeKeyCounts(r.KeyCounts));
                    sb.AppendLine("physical_keys=" + EncodeKeyCounts(r.PhysicalKeys));
                    sb.AppendLine("physical_vks=" + EncodeKeyCounts(r.PhysicalVks));
                    foreach (KeyValuePair<string, long> combo in r.ComboCounts)
                        sb.AppendLine("combo=" + combo.Key + ":" + combo.Value.ToString(CultureInfo.InvariantCulture));
                    foreach (AppUsage app in r.Apps.Values)
                        sb.AppendLine("app=" + AppActivity.Serialize(app));
                    sb.AppendLine("active_seconds=" + r.ActiveSeconds.ToString("R", CultureInfo.InvariantCulture));
                    sb.AppendLine("app_observed_seconds=" + r.AppObservedSeconds.ToString("R", CultureInfo.InvariantCulture));
                    sb.AppendLine("app_switches=" + r.AppSwitches.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("peak_apm=" + r.PeakApm.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("idle_seconds=" + r.IdleSeconds.ToString("R", CultureInfo.InvariantCulture));
                    sb.AppendLine("active_hours=" + ActivityMonitor.EncodeHours(r.ActiveHours));
                    foreach (ActiveSession session in r.Sessions)
                        sb.AppendLine("session=" + ActivityMonitor.EncodeSession(session));
                    foreach(ActiveSession session in r.Sessions)if(session.StartReason!=SessionStartReason.Legacy)sb.AppendLine("session_reason_v1="+session.Start.Ticks+"|"+(int)session.StartReason);
                    foreach (ActiveSession period in r.IdlePeriods)
                        sb.AppendLine("idle_period=" + period.Start.ToString("O", CultureInfo.InvariantCulture) + "|"
                            + period.End.ToString("O", CultureInfo.InvariantCulture) + "|" + period.Seconds.ToString("R", CultureInfo.InvariantCulture));
                    foreach(string holdLine in HoldCodec.EncodeAll(r))sb.AppendLine(holdLine);
                    foreach(string appKeyLine in AppKeyCodec.EncodeAll(r))sb.AppendLine(appKeyLine);
                    CrossTelemetry.Save(sb,r);
        }

        private static string EncodeClickScreen()
        {
            if (string.IsNullOrEmpty(ClickScreenDevice)
                && (ClickScreenBounds.Width <= 0 || ClickScreenBounds.Height <= 0)) return "";
            string device = (ClickScreenDevice ?? "").Replace("|", "/");
            return device + "|" + ClickScreenBounds.X.ToString(CultureInfo.InvariantCulture)
                + "|" + ClickScreenBounds.Y.ToString(CultureInfo.InvariantCulture)
                + "|" + ClickScreenBounds.Width.ToString(CultureInfo.InvariantCulture)
                + "|" + ClickScreenBounds.Height.ToString(CultureInfo.InvariantCulture);
        }

        private static void AppendTotals(StringBuilder sb, Counters c)
        {
            sb.AppendLine("total_keys=" + c.Keys.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("total_clicks=" + c.Clicks.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("total_left=" + c.Left.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("total_right=" + c.Right.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("total_middle=" + c.Middle.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("total_xbuttons=" + c.XButtons.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("total_wheel=" + c.Wheel.ToString(CultureInfo.InvariantCulture));
            if (c.HWheel > 0) sb.AppendLine("total_hwheel=" + c.HWheel.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("total_move=" + c.MovePx.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("total_move_m=" + c.MoveMeters.ToString("R", CultureInfo.InvariantCulture));
            // 1.7.6 新增的可选行:按住时长的全量累计。旧版本读到会忽略。
            sb.AppendLine("total_hold_count=" + c.HoldCount.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("total_hold_ms=" + c.HoldTotalMs.ToString("R", CultureInfo.InvariantCulture));
            sb.AppendLine("total_hold_max=" + c.HoldMaxMs.ToString("R", CultureInfo.InvariantCulture));
            sb.AppendLine("total_hold_active=" + c.HoldActiveSeconds.ToString("R", CultureInfo.InvariantCulture));
            sb.AppendLine("total_hold_discarded=" + c.HoldDiscarded.ToString(CultureInfo.InvariantCulture));
        }

        private static string EncodeHourBuckets(long[] buckets)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < buckets.Length; i++)
            {
                if (buckets[i] == 0) continue;
                if (sb.Length > 0) sb.Append(',');
                sb.Append(i.ToString(CultureInfo.InvariantCulture));
                sb.Append(':');
                sb.Append(buckets[i].ToString(CultureInfo.InvariantCulture));
            }
            return sb.Length == 0 ? "-" : sb.ToString();
        }

        private static string EncodeKeyCounts(Dictionary<int, long> dict)
        {
            if (dict.Count == 0) return "-";
            List<int> vks = new List<int>(dict.Keys);
            vks.Sort();
            StringBuilder sb = new StringBuilder();
            foreach (int vk in vks)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(vk.ToString(CultureInfo.InvariantCulture));
                sb.Append(':');
                sb.Append(dict[vk].ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }

    /// <summary>Win32 低级钩子相关。</summary>
    internal static class Native
    {
        public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        // v3.0:钩子只取这个廉价的本地窗口句柄,跨进程解析交给后台写线程。
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        /// <summary>Explorer 的桌面窗口。为零表示 shell / 任务栏还没就绪。</summary>
        [DllImport("user32.dll")]
        public static extern IntPtr GetShellWindow();

        /// <summary>注册「TaskbarCreated」广播:Explorer 重启后重新把托盘图标加回去。</summary>
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern uint RegisterWindowMessage(string lpString);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        // 1.8.0:全局快捷键(默认关闭)。Ctrl+Alt+K 打开详细面板。
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr window, int id);
        public const int WM_HOTKEY = 0x0312;
        public const int HotkeyId = 0x4B53;   // "KS"
        public const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_NOREPEAT = 0x4000;
        public const uint HotkeyKey = 0x4B;   // K

        public const int WH_KEYBOARD_LL = 13;
        public const int WH_MOUSE_LL = 14;

        public const int WM_KEYDOWN = 0x0100;
        public const int WM_KEYUP = 0x0101;
        public const int WM_SYSKEYDOWN = 0x0104;
        public const int WM_SYSKEYUP = 0x0105;
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        public static bool IsKeyDown(int key) { return GetAsyncKeyState(key) < 0; }
        /// <summary>光标位置。原始输入的点击包没有绝对坐标,只能在这里读当前光标。</summary>
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
        public const int WM_MOUSEMOVE = 0x0200;
        public const int WM_LBUTTONDOWN = 0x0201;
        public const int WM_LBUTTONUP = 0x0202;
        public const int WM_RBUTTONDOWN = 0x0204;
        public const int WM_RBUTTONUP = 0x0205;
        public const int WM_MBUTTONDOWN = 0x0207;
        public const int WM_MBUTTONUP = 0x0208;
        public const int WM_XBUTTONDOWN = 0x020B;
        public const int WM_XBUTTONUP = 0x020C;
        public const int WM_MOUSEWHEEL = 0x020A;
        public const int WM_MOUSEHWHEEL = 0x020E;
        public const int WM_DISPLAYCHANGE = 0x007E;
        public const int WM_INPUT_DEVICE_CHANGE = 0x00FE;

        /// <summary>
        /// 把鼠标消息统一成统计编号:1=左 2=右 3=中 4=XButton1 5=XButton2。
        /// 钩子与 Raw Input 必须共用这一套编号,否则按下/抬起会消不掉同一个 held 项。
        /// </summary>
        public static int MouseButtonId(int message, uint mouseData)
        {
            if (message == WM_LBUTTONDOWN || message == WM_LBUTTONUP) return 1;
            if (message == WM_RBUTTONDOWN || message == WM_RBUTTONUP) return 2;
            if (message == WM_MBUTTONDOWN || message == WM_MBUTTONUP) return 3;
            if (message == WM_XBUTTONDOWN || message == WM_XBUTTONUP)
            {
                int x = (int)((mouseData >> 16) & 0xFFFF);
                return x >= 1 && x <= 2 ? 3 + x : 0;
            }
            return 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }
    }

    /// <summary>
    /// 低级钩子的唯一安装/卸载线程。它只发布值包,不访问窗体/Store,不等待 UI。
    /// 测试可禁用系统钩子,仍运行同一个 STA 消息泵和队列生命周期。
    /// </summary>
    internal sealed class LowLevelHookThread : IDisposable
    {
        internal const int InputReadyMessage = 0x8000 + 0x4B1;
        private const int CommandMessage = 0x8000 + 0x4B2;
        private readonly HookPacketQueue _packets = new HookPacketQueue();
        private readonly Queue<Action> _commands = new Queue<Action>();
        private readonly object _commandGate = new object();
        private readonly ManualResetEvent _ready = new ManualResetEvent(false);
        private readonly bool _installNativeHooks;
        private readonly Native.HookProc _keyboardProc, _mouseProc;
        private Thread _thread;
        private IntPtr _commandWindow, _notifyWindow, _keyboardHook, _mouseHook;
        private int _notified, _stopping, _started, _threadId;
        private long _sequence, _lastKeyboardTick, _lastMouseTick;
        private Exception _failure;
        private bool _accepting;
        private HookInputPacket _pendingMove;
        private bool _hasPendingMove;
        private long _moveWindowStarted;

        internal LowLevelHookThread() : this(true) { }
        internal LowLevelHookThread(bool installNativeHooks)
        {
            _installNativeHooks = installNativeHooks;
            _keyboardProc = KeyboardCallback; _mouseProc = MouseCallback;
        }
        internal HookPacketQueue Packets { get { return _packets; } }
        internal int ManagedThreadId { get { return Volatile.Read(ref _threadId); } }
        internal bool KeyboardAlive { get { return Interlocked.CompareExchange(ref _keyboardHook, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero; } }
        internal bool MouseAlive { get { return Interlocked.CompareExchange(ref _mouseHook, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero; } }
        internal long LastKeyboardTick { get { return Interlocked.Read(ref _lastKeyboardTick); } }
        internal long LastMouseTick { get { return Interlocked.Read(ref _lastMouseTick); } }
        internal Exception Failure { get { return _failure; } }

        internal bool Start()
        {
            if (Interlocked.CompareExchange(ref _started, 1, 0) == 0)
            {
                _thread = new Thread(Run);
                _thread.IsBackground = true; _thread.Name = "kms-input-hooks";
                _thread.SetApartmentState(ApartmentState.STA);
                _thread.Start();
            }
            return _ready.WaitOne(3000) && _failure == null;
        }

        private void Run()
        {
            MessageWindow window = null;
            System.Windows.Forms.Timer timer = null;
            try
            {
                Volatile.Write(ref _threadId, Thread.CurrentThread.ManagedThreadId);
                window = new MessageWindow(this);
                Interlocked.Exchange(ref _commandWindow, window.Handle);
                _accepting = true;
                RepairOnThread(true, true);
                timer = new System.Windows.Forms.Timer(); timer.Interval = 10;
                timer.Tick += delegate
                {
                    FlushPendingMove();
                    ExecuteCommands();
                    NotifyUi();
                };
                timer.Start();
                _ready.Set();
                Application.Run();
            }
            catch (Exception error) { _failure = error; }
            finally
            {
                FlushPendingMove();
                _accepting = false;
                Unhook(true, true);
                if (timer != null) timer.Dispose();
                Interlocked.Exchange(ref _commandWindow, IntPtr.Zero);
                if (window != null) window.Destroy();
                _ready.Set();
            }
        }

        internal void SetNotificationWindow(IntPtr window)
        {
            Interlocked.Exchange(ref _notifyWindow, window);
            Interlocked.Exchange(ref _notified, 0);
            if (window != IntPtr.Zero) NotifyUi();
        }

        private void NotifyUi()
        {
            IntPtr target = Interlocked.CompareExchange(ref _notifyWindow, IntPtr.Zero, IntPtr.Zero);
            if (target == IntPtr.Zero || _packets.PendingCount == 0) return;
            if (Interlocked.Exchange(ref _notified, 1) != 0) return;
            if (!Native.PostMessage(target, InputReadyMessage, IntPtr.Zero, IntPtr.Zero))
                Interlocked.Exchange(ref _notified, 0); // 句柄重建/队列满:下一次 timer 重试。
        }

        internal void AcknowledgeNotification() { Interlocked.Exchange(ref _notified, 0); }

        private bool Post(Action command)
        {
            if (Volatile.Read(ref _stopping) != 0) return false;
            lock (_commandGate)
            {
                if (_stopping != 0) return false;
                _commands.Enqueue(command);
            }
            IntPtr window = Interlocked.CompareExchange(ref _commandWindow, IntPtr.Zero, IntPtr.Zero);
            return window != IntPtr.Zero && Native.PostMessage(window, CommandMessage, IntPtr.Zero, IntPtr.Zero);
        }

        private void ExecuteCommands()
        {
            for (;;)
            {
                Action command;
                lock (_commandGate)
                {
                    if (_commands.Count == 0) return;
                    command = _commands.Dequeue();
                }
                command();
            }
        }

        internal bool Repair(bool keyboard, bool mouse)
        {
            return Post(delegate { RepairOnThread(keyboard, mouse); });
        }

        private void RepairOnThread(bool keyboard, bool mouse)
        {
            Unhook(keyboard, mouse);
            HookInputPacket reset = Capture(HookInputPacket.Reset, (keyboard ? 1 : 0) | (mouse ? 2 : 0));
            if (keyboard && _installNativeHooks)
            {
                for (int key = 8; key < 255; key++)
                {
                    if (key == 16 || key == 17 || key == 18 || !Native.IsKeyDown(key)) continue;
                    long bit = 1L << (key & 63);
                    if (key < 64) reset.Seed0 |= bit; else if (key < 128) reset.Seed1 |= bit;
                    else if (key < 192) reset.Seed2 |= bit; else reset.Seed3 |= bit;
                }
            }
            Publish(reset);
            IntPtr module = _installNativeHooks ? Native.GetModuleHandle(null) : IntPtr.Zero;
            if (keyboard)
            {
                Interlocked.Exchange(ref _lastKeyboardTick, Environment.TickCount);
                if (_installNativeHooks) Interlocked.Exchange(ref _keyboardHook, Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _keyboardProc, module, 0));
            }
            if (mouse)
            {
                Interlocked.Exchange(ref _lastMouseTick, Environment.TickCount);
                if (_installNativeHooks) Interlocked.Exchange(ref _mouseHook, Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, module, 0));
            }
        }

        private void Unhook(bool keyboard, bool mouse)
        {
            IntPtr hook;
            if (keyboard) { hook = Interlocked.Exchange(ref _keyboardHook, IntPtr.Zero); if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook); }
            if (mouse) { hook = Interlocked.Exchange(ref _mouseHook, IntPtr.Zero); if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook); }
        }

        private HookInputPacket Capture(int kind, int message)
        {
            HookInputPacket packet = new HookInputPacket();
            packet.Kind = kind; packet.Message = message;
            packet.Ticks = System.Diagnostics.Stopwatch.GetTimestamp();
            packet.WallTime = DateTime.Now; packet.TickCount = Environment.TickCount;
            Thread.MemoryBarrier(); packet.SampleActive = SampleData.Active;
            packet.Window = _installNativeHooks ? Native.GetForegroundWindow() : IntPtr.Zero;
            return packet;
        }

        private void Publish(HookInputPacket packet)
        {
            if (!_accepting) return;
            packet.Sequence = packet.LastSequence = ++_sequence;
            if (!packet.IsMove)
            {
                FlushPendingMove();
                _packets.Enqueue(packet);
                return;
            }
            if (_hasPendingMove && _pendingMove.WallTime.Date == packet.WallTime.Date
                && _pendingMove.SampleActive == packet.SampleActive && _pendingMove.Window == packet.Window)
            {
                double dx = (double)packet.FirstX - _pendingMove.X;
                double dy = (double)packet.FirstY - _pendingMove.Y;
                _pendingMove.InteriorDistance += Math.Sqrt(dx * dx + dy * dy) + packet.InteriorDistance;
                _pendingMove.X = packet.X; _pendingMove.Y = packet.Y;
                _pendingMove.Ticks = packet.Ticks; _pendingMove.TickCount = packet.TickCount;
                _pendingMove.WallTime = packet.WallTime; _pendingMove.NativeTime = packet.NativeTime;
                _pendingMove.LastSequence = packet.Sequence;
                _pendingMove.MoveSamples += packet.MoveSamples;
                _packets.NoteCoalescedMove();
            }
            else
            {
                FlushPendingMove();
                _pendingMove = packet; _hasPendingMove = true;
                _moveWindowStarted = packet.Ticks;
            }
            long window = (long)(10.0 / 1000.0 * System.Diagnostics.Stopwatch.Frequency);
            if (packet.Ticks - _moveWindowStarted >= window) FlushPendingMove();
        }

        private void FlushPendingMove()
        {
            if (!_hasPendingMove) return;
            _packets.Enqueue(_pendingMove);
            _pendingMove = default(HookInputPacket);
            _hasPendingMove = false;
            _moveWindowStarted = 0;
        }

        private IntPtr KeyboardCallback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && _accepting)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
                    HookInputPacket packet = Capture(HookInputPacket.Keyboard, unchecked((int)wParam.ToInt64()));
                    Native.KBDLLHOOKSTRUCT data = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                    packet.Vk = data.vkCode; packet.Scan = data.scanCode; packet.Flags = data.flags;
                    packet.NativeTime = data.time; packet.ExtraInfo = data.dwExtraInfo;
                    Interlocked.Exchange(ref _lastKeyboardTick, packet.TickCount);
                    Publish(packet);
                }
                catch (Exception error) { _failure = error; }
                finally { HookLatencyMonitor.Record(start); }
            }
            return Native.CallNextHookEx(_keyboardHook, code, wParam, lParam);
        }

        private IntPtr MouseCallback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && _accepting)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
                    HookInputPacket packet = Capture(HookInputPacket.Mouse, unchecked((int)wParam.ToInt64()));
                    Native.MSLLHOOKSTRUCT data = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                    packet.FirstX = packet.X = data.pt.X; packet.FirstY = packet.Y = data.pt.Y;
                    packet.MouseData = data.mouseData; packet.Flags = data.flags;
                    packet.NativeTime = data.time; packet.ExtraInfo = data.dwExtraInfo; packet.MoveSamples = 1;
                    Interlocked.Exchange(ref _lastMouseTick, packet.TickCount);
                    Publish(packet);
                }
                catch (Exception error) { _failure = error; }
                finally { HookLatencyMonitor.Record(start); }
            }
            return Native.CallNextHookEx(_mouseHook, code, wParam, lParam);
        }

        // 仅模拟测试使用;仍通过同一个消息线程,绝不调用真实系统输入 API。
        internal bool PostForTest(Action command)
        {
            if (_installNativeHooks) throw new InvalidOperationException("simulation only");
            return Post(command);
        }
        internal bool PublishForTest(HookInputPacket packet)
        {
            return PostForTest(delegate { Publish(packet); });
        }
        internal bool PublishBatchForTest(HookInputPacket[] packets, ManualResetEvent completed)
        {
            if (_installNativeHooks) throw new InvalidOperationException("simulation only");
            return PostForTest(delegate
            {
                if (packets != null) for (int i = 0; i < packets.Length; i++) Publish(packets[i]);
                if (completed != null) completed.Set();
            });
        }

        internal bool Stop(int timeoutMs)
        {
            Thread thread = _thread;
            if (thread == null) return true;
            lock (_commandGate)
            {
                if (_stopping == 0)
                {
                    _stopping = 1;
                    _commands.Enqueue(delegate { _accepting = false; Unhook(true, true); Application.ExitThread(); });
                }
            }
            IntPtr window = Interlocked.CompareExchange(ref _commandWindow, IntPtr.Zero, IntPtr.Zero);
            if (window != IntPtr.Zero) Native.PostMessage(window, CommandMessage, IntPtr.Zero, IntPtr.Zero);
            return thread.Join(Math.Max(0, timeoutMs));
        }
        public void Dispose() { if (Stop(3000)) _ready.Close(); }

        private sealed class MessageWindow : NativeWindow
        {
            private readonly LowLevelHookThread _owner;
            internal MessageWindow(LowLevelHookThread owner)
            {
                _owner = owner;
                CreateParams cp = new CreateParams(); cp.Parent = new IntPtr(-3);
                cp.Caption = "KeyMouseStats input"; CreateHandle(cp);
            }
            protected override void WndProc(ref Message message)
            {
                if (message.Msg == CommandMessage) { _owner.ExecuteCommands(); return; }
                base.WndProc(ref message);
            }
            internal void Destroy() { DestroyHandle(); }
        }
    }

    /// <summary>
    /// 钩子看门狗。Windows 会在两种情况下**静默**摘掉低级键鼠钩子:
    ///  1. 回调超过 LowLevelHooksTimeout(默认 300 ms)—— 我们的回调里做过跨进程取标题;
    ///  2. 安全软件 / 会话切换主动卸载。
    /// 摘掉之后界面照常刷新、计数却永久停住,只有重启程序才恢复 —— 这就是「抽风」的来源。
    /// 这里把判断抽成纯函数,便于回归:什么情况下该重装钩子、什么情况下不该动。
    /// </summary>
    internal static class HookWatchdog
    {
        /// <summary>多久检查一次。</summary>
        public const int CheckIntervalMs = 5000;
        /// <summary>「系统一直在收输入,我们却这么久没记到任何事件」就判定钩子死了。</summary>
        public const int StallWindowMs = 30000;
        /// <summary>系统空闲超过这么久,说明用户本来就没在动,不能当成钩子坏了。</summary>
        public const uint SystemIdleLimitMs = 10000;

        /// <summary>
        /// 是否该重装钩子。
        /// alive:两个钩子句柄都非零;busy:锁屏/休眠/断连;systemIdleMs:系统空闲毫秒(uint.MaxValue = 读不到);
        /// msSinceLastEvent:距离上一次收到键鼠事件的毫秒数。
        /// </summary>
        public static bool ShouldRepair(bool alive, bool busy, uint systemIdleMs, long msSinceLastEvent)
        {
            // 锁屏 / 休眠 / 会话断开:钩子本来就收不到输入,重装没有意义,反而会打断仍在按住的状态。
            if (busy) return false;
            // 句柄丢了(或启动时就没装上):无条件重装。
            if (!alive) return true;
            // 读不到空闲时间:只信句柄,不做「停滞」判断,避免误杀。
            if (systemIdleMs == uint.MaxValue) return false;
            // 用户本来就没动,不算停滞。
            if (systemIdleMs >= SystemIdleLimitMs) return false;
            return msSinceLastEvent > StallWindowMs;
        }

        /// <summary>
        /// 键盘/鼠标分别判定。两条时间线互不掩盖:键盘停了但鼠标在动,仍会修键盘;反之亦然。
        /// </summary>
        public static void Evaluate(bool keyboardAlive, bool mouseAlive, bool busy,
            uint systemIdleMs, long msSinceLastKeyboardEvent, long msSinceLastMouseEvent,
            out bool repairKeyboard, out bool repairMouse)
        {
            repairKeyboard = ShouldRepair(keyboardAlive, busy, systemIdleMs, msSinceLastKeyboardEvent);
            repairMouse = ShouldRepair(mouseAlive, busy, systemIdleMs, msSinceLastMouseEvent);
        }

        /// <summary>TickCount 差值按 32 位无符号处理,跨越约 49.7 天回绕时不会变成负数。</summary>
        public static long Elapsed(long now, long then)
        {
            return unchecked((uint)(now - then));
        }
    }

    /// <summary>悬浮小组件窗体。</summary>

    /// <summary>
    /// 悬浮窗顶部微控件(Milestone 2 / 3.4)的几何与绘制。
    /// 命中判定抽成纯函数(只吃 Size/scale/Point),不依赖窗体实例,便于单测。
    /// </summary>
    internal static class WidgetChrome
    {
        internal const int None = 0;
        internal const int Expand = 5;
        internal const int DotCount = 4;

        internal const float DividerY = 36f;
        internal const float DotSpacing = 14f;   // 与 2*HitPad 相等:相邻命中区恰好相接而不重叠
        internal const float DotRadius = 2.4f;
        internal const float HitPad = 7f;

        /// <summary>第 index 个分页圆点的命中区(设备像素)。</summary>
        internal static RectangleF DotRect(Size client, float s, int index)
        {
            if (s <= 0f) s = 1f;
            float cx = client.Width / 2f;
            float x = cx + (index - 1.5f) * DotSpacing * s;
            float y = DividerY * s;
            return new RectangleF(x - HitPad * s, y - HitPad * s, 2f * HitPad * s, 2f * HitPad * s);
        }

        /// <summary>⤢ 展开图标的命中区(设备像素),贴在分隔线右端。</summary>
        internal static RectangleF ExpandRect(Size client, float s)
        {
            if (s <= 0f) s = 1f;
            return new RectangleF(client.Width - 24f * s, (DividerY - 9f) * s, 18f * s, 18f * s);
        }

        /// <summary>true = 这个位置可以武装拖拽/翻页;命中微控件时必须为 false。</summary>
        internal static bool ShouldArmDrag(int chrome)
        {
            return chrome == None;
        }

        /// <summary>0 = 没命中;1..4 = 第 1..4 个分页圆点;5 = ⤢ 展开。</summary>
        internal static int HitHoverChrome(Size client, float s, Point pt)
        {
            for (int i = 0; i < DotCount; i++)
                if (DotRect(client, s, i).Contains(pt.X, pt.Y)) return i + 1;
            if (ExpandRect(client, s).Contains(pt.X, pt.Y)) return Expand;
            return None;
        }

        internal static void Paint(Graphics g, Size client, float s, int mode, double alpha, Color ink, Color accent)
        {
            if (alpha <= 0.01) return;
            if (s <= 0f) s = 1f;
            int a = (int)Math.Round(235 * Math.Min(1, alpha));
            float cy = DividerY * s;
            float r = DotRadius * s;
            using (SolidBrush idle = new SolidBrush(Color.FromArgb(Math.Max(0, a / 3), ink)))
            using (SolidBrush active = new SolidBrush(Color.FromArgb(a, accent)))
            {
                for (int i = 0; i < DotCount; i++)
                {
                    RectangleF dot = DotRect(client, s, i);
                    float cx = dot.X + dot.Width / 2f;
                    if (i == mode) g.FillEllipse(active, cx - r, cy - r, r * 2f, r * 2f);
                    else g.FillEllipse(idle, cx - r * 0.8f, cy - r * 0.8f, r * 1.6f, r * 1.6f);
                }
            }
            RectangleF box = ExpandRect(client, s);
            float pad = 4f * s;
            using (Pen pen = new Pen(Color.FromArgb(a, ink), Math.Max(1f, 1.2f * s)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float x0 = box.X + pad, y0 = box.Y + pad;
                float x1 = box.Right - pad, y1 = box.Bottom - pad;
                float arm = Math.Max(1f, (x1 - x0) * 0.42f);
                g.DrawLine(pen, x0, y0, x0 + arm, y0);
                g.DrawLine(pen, x0, y0, x0, y0 + arm);
                g.DrawLine(pen, x1, y1, x1 - arm, y1);
                g.DrawLine(pen, x1, y1, x1, y1 - arm);
            }
        }
    }
    /// <summary>把悬浮窗夹到最近的有效工作区。纯函数,便于多屏/负坐标回归。</summary>
    internal static class WidgetPlacement
    {
        internal static Rectangle Clamp(Rectangle window, Rectangle[] workAreas, Rectangle fallback)
        {
            if (workAreas == null || workAreas.Length == 0)
                workAreas = new Rectangle[] { fallback.Width > 0 && fallback.Height > 0 ? fallback : new Rectangle(0, 0, 1920, 1080) };

            int bestIndex = 0;
            long bestScore = long.MinValue;
            int wx = window.X + window.Width / 2;
            int wy = window.Y + window.Height / 2;
            for (int i = 0; i < workAreas.Length; i++)
            {
                Rectangle area = workAreas[i];
                if (area.Width <= 0 || area.Height <= 0) continue;
                Rectangle overlap = Rectangle.Intersect(window, area);
                long score;
                if (overlap.Width > 0 && overlap.Height > 0)
                {
                    score = (long)overlap.Width * overlap.Height;
                }
                else
                {
                    long dx = wx - (area.Left + area.Width / 2);
                    long dy = wy - (area.Top + area.Height / 2);
                    score = -(dx * dx + dy * dy);
                }
                if (score > bestScore) { bestScore = score; bestIndex = i; }
            }

            Rectangle target = workAreas[bestIndex];
            int maxX = Math.Max(target.Left, target.Right - window.Width);
            int maxY = Math.Max(target.Top, target.Bottom - window.Height);
            int x = Math.Min(Math.Max(window.X, target.Left), maxX);
            int y = Math.Min(Math.Max(window.Y, target.Top), maxY);
            return new Rectangle(x, y, window.Width, window.Height);
        }

        internal static Rectangle[] WorkingAreas()
        {
            Screen[] screens = Screen.AllScreens;
            Rectangle[] areas = new Rectangle[screens.Length];
            for (int i = 0; i < screens.Length; i++) areas[i] = screens[i].WorkingArea;
            return areas;
        }
    }

    internal sealed class StatsWidget : Form
    {
        private const int BaseW = 248;
        /// <summary>基准高 208 → 216:给底部「最近 5 分钟 APM」留出 8px 安全内边距,不再贴边。</summary>
        private const int BaseH = 216;
        private readonly LowLevelHookThread _hookThread = new LowLevelHookThread();
        private readonly HookInputPacket[] _hookDrain = new HookInputPacket[2048];
        private readonly Queue<HookInputPacket> _deferredHookPackets = new Queue<HookInputPacket>();
        /// <summary>钩子来源时刻与 UI 处理时刻分开;由 UI 唯一读写。</summary>
        private long _lastHookBacklogLogTick;
        private long _lastMouseRepairTick;
        private long _lastHealthTick;
        private long _lastLatencyLogTick;
        private int _healthFailures;
        private bool _hookWarningShown;

        private float _s = 1f;
        private int _mode;   // 0 今日 / 1 目标 / 2 累计 / 3 存储
        private StorageUsage _storage;
        private DateTime _storageAt = DateTime.MinValue;
        private readonly object _storageGate = new object();
        private System.Threading.Timer _storageTimer;
        private int _storageBusy;
        private bool _clickThrough = false;
        private bool _initialized = false;
        private Dashboard _dash;
        private readonly RawMouseInput _rawMouse = new RawMouseInput();
        // 垂直/水平各自保留 WHEEL_DELTA 余数,避免高分辨率滚轮按包虚增次数。
        private readonly WheelAccumulator _wheelVertical = new WheelAccumulator();
        private readonly WheelAccumulator _wheelHorizontal = new WheelAccumulator();
        /// <summary>键盘原始输入探针:只报「有按键」,计数仍由低级钩子做。</summary>
        private readonly RawKeyInput _rawKeys = new RawKeyInput();
        private long _lastProbeRepairTick;
        private readonly MouseVectorTracker _mouseVectors=new MouseVectorTracker();
        private readonly ShortcutTracker _combos = new ShortcutTracker();
        private DistanceSettings _distanceSettings;

        private bool _dragging = false;
        private bool _displaySettingsHooked;
        // --- 悬停微控件(Milestone 2 / 3.4):分页圆点 + 展开图标,只在悬停时淡入 ---
        private System.Windows.Forms.Timer _hoverTimer;
        private double _hoverAlpha;
        private double _hoverTarget;
        private double _hoverStart;
        private double _hoverStartAlpha;
        private int _hoverDurationMs;
        private int _hoverChrome;
        private bool _suppressClick;
        private bool _dragMoved = false;
        private Point _dragFormStart;
        private Point _dragMouseStart;

        private int _lastX, _lastY;
        private bool _lastValid = false;
        // ShadowPipeline 的 Move 合并:8 kHz 下每包一条会把 32768 环很快灌满。
        private const int MoveCoalesceMs = 10;
        private bool _shadowMovePending;
        private double _shadowMoveDistance;
        private long _shadowMoveStart;
        private long _shadowMoveLast;
        private int _shadowMoveX, _shadowMoveY;
        private bool _dirtyUI = false;
        private bool _dirtySave = false;
        private DateTime _lastSave = DateTime.Now;
        private long _lastSaveFailureVersion;

        private NotifyIcon _tray;
        private System.Windows.Forms.Timer _trayTimer;
        private int _trayRetries;
        private long _lastSessionRetry;
        private static readonly int WM_TASKBARCREATED = unchecked((int)Native.RegisterWindowMessage("TaskbarCreated"));
        private ContextMenuStrip _menu;
        private ToolStripMenuItem _miShow;
        private ToolStripMenuItem _miTopMost;
        private ToolStripMenuItem _miClickThrough;
        private ToolStripMenuItem _miFocusStatus;
        private ToolStripMenuItem _miFocusSnooze;
        private ToolStripMenuItem _miFocusMute;
        private readonly FocusMonitor _focusMonitor = new FocusMonitor();
        private readonly FocusBreak _focusBreak;
        private FocusPillForm _focusPill;
        private FocusBreakToast _focusToast;
        private FocusSnapshot _focusSnapshot;
        private bool _focusPillActive;
        private bool _focusPillManualHidden;
        private bool _widgetVisibleBeforePill;
        private System.Windows.Forms.Timer _timer;
        private Font _fTitle, _fMode, _fLabel, _fValue;
        private StringFormat _rightAlign;
        private ToolTip _tip;
        private RegisteredWaitHandle _dashWait;

        public StatsWidget()
        {
            Store.Load();
            // 每天首次启动留一份带日期的备份,并按保留份数清理旧备份。
            try { DataManagement.EnsureDailyBackup(); } catch { }
            // 用户开启「启动时自动维护」后，启动即折叠并清理超期明细；默认关闭。
            try { RetentionService.RunStartupMaintenance(); } catch { }

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = ArtTheme.Current.Card;
            Opacity = 0.96;
            TopMost = false;

            KeyboardDeviceRegistry.ResolveCompleted = OnKeyboardResolveCompleted;
            MouseDeviceRegistry.ResolveCompleted = OnMouseResolveCompleted;
            PeripheralBattery.Start();

            FocusBreakConfig focusConfig = new FocusBreakConfig();
            focusConfig.AfterMinutes = WellbeingSettings.FocusBreakAfterMinutes;
            focusConfig.IdleBufferSeconds = WellbeingSettings.FocusBreakIdleSeconds;
            _focusBreak = new FocusBreak(focusConfig);
            _focusBreak.SnoozeUntil = WellbeingSettings.BreakSnoozeUntil;
            _focusBreak.MutedDay = WellbeingSettings.BreakMutedDay;

            BuildMenu();
            BuildTray();
            ContextMenuStrip = _menu;

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 250;
            _timer.Tick += OnTick;

            _rightAlign = new StringFormat();
            _rightAlign.Alignment = StringAlignment.Far;
            _rightAlign.LineAlignment = StringAlignment.Near;

            _tip = new ToolTip();
            _tip.SetToolTip(this, "键鼠统计小组件\r\n单击:切换 今日 / 目标 / 累计 / 存储\r\n双击:详细统计面板\r\n拖动:移动位置\r\n右键:菜单");
        }

        public void ListenForDashboard(EventWaitHandle ev)
        {
            _dashWait = ThreadPool.RegisterWaitForSingleObject(ev,
                delegate { try { BeginInvoke(new MethodInvoker(OpenDashboard)); } catch { } },
                null, -1, false);
        }

        /// <summary>1.8.0:按设置注册 / 注销全局快捷键(默认关闭)。注册失败不打扰用户:
        /// 多半是被别的程序占用,菜单里的勾选状态会在下次打开菜单时按实际结果修正。</summary>
        private bool _hotkeyRegistered;
        private void ApplyGlobalHotkey()
        {
            if (Handle == IntPtr.Zero) return;
            bool wanted = Store.GlobalHotkey;
            if (wanted == _hotkeyRegistered) return;
            try
            {
                if (wanted) _hotkeyRegistered = Native.RegisterHotKey(Handle, Native.HotkeyId, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, Native.HotkeyKey);
                else { Native.UnregisterHotKey(Handle, Native.HotkeyId); _hotkeyRegistered = false; }
            }
            catch { _hotkeyRegistered = false; }
            if (wanted && !_hotkeyRegistered) Store.GlobalHotkey = false;   // 被占用:回退成关闭,不留一个假的勾
        }

        /// <summary>
        /// 重建字体缓存。3.0:字号统一成「逻辑像素 × _s」,与几何的 ×s 完全同一口径。
        ///
        /// 旧版这里是点单位(GraphicsUnit.Point),注释写「点数不变,GDI+ 会按新 DPI 自行渲染」——
        /// 这条前提只在「绘制 DC 的 DPI 恰好等于 96×_s」时成立。一旦小窗落在一块缩放不同的显示器上
        /// (系统没补发 WM_DPICHANGED,或 DC 报的是系统 DPI),几何还按旧 _s、文字却按新 DPI 渲染,
        /// 字就会撑破行距、右侧数值被窗口边缘截断 —— 也就是小窗那处错位。
        /// 改成像素单位后,文字与几何共用唯一的 _s,DC 报什么 DPI 都不再影响排版。
        /// </summary>
        private void RebuildWidgetFonts()
        {
            Font[] previous = new Font[] { _fTitle, _fMode, _fLabel, _fValue };
            float s = LayoutFrame.Sanitize(_s);
            _fTitle = new Font("Microsoft YaHei UI", 14f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            _fMode = new Font("Microsoft YaHei UI", 11f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fLabel = new Font("Microsoft YaHei UI", 11f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fValue = new Font("Segoe UI", 18f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            for (int i = 0; i < previous.Length; i++) if (previous[i] != null) previous[i].Dispose();
        }

        private void OpenDashboard()
        {
            try
            {
                if (_dash == null || _dash.IsDisposed)
                {
                    _dash = new Dashboard();
                    _dash.Owner = this;
                }
                Program.LogStall("面板 显示", 0);
                if (_dash.Visible && _dash.WindowState != FormWindowState.Minimized) _dash.Activate();
                else
                {
                    if (_dash.Visible) _dash.Hide();
                    _dash.PrepareForShow(Screen.FromPoint(Cursor.Position));
                    _dash.Show();
                }
                _dash.BringToFront();
            }
            catch { }
        }

        // ---------------------------------------------------------------- 窗口

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ResetHover();   // 句柄重建(切穿透/改主题)后悬停状态必须归零,否则圆点会常亮
            _rawMouse.Register(Handle); // 鼠标穿透会重建句柄，需要重新注册。
            _rawKeys.Register(Handle);  // 键盘探针:只用来发现「钩子被摘」,不计数
            _hookThread.SetNotificationWindow(Handle);
            ActivityMonitor.Register(Handle);
            _hotkeyRegistered = false;  // 句柄重建后快捷键注册也失效,按设置重来
            ApplyGlobalHotkey();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            _rawMouse.Unregister();
            _rawKeys.Unregister();
            _hookThread.SetNotificationWindow(IntPtr.Zero);
            ActivityMonitor.Unregister(Handle);
            if (_hotkeyRegistered) { try { Native.UnregisterHotKey(Handle, Native.HotkeyId); } catch { } _hotkeyRegistered = false; }
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == LowLevelHookThread.InputReadyMessage)
            {
                DrainHookPackets(4096);
                return;
            }
            // Raw Input 与 LL 包共同写 UI 统计和 Shadow SPSC 环;先消费所有已发布 LL 包,
            // 再处理 WM_INPUT,避免消息泵调度顺序翻转同一按键/点击的边沿。
            if (m.Msg == 0x00FF) DrainHookPackets(_hookThread.Packets.PendingCount);
            ActivityMonitor.Message(m.Msg, m.WParam);
            // Explorer 重启/登录后才建好任务栏:收到广播就把托盘图标重新加回去。
            if (WM_TASKBARCREATED != 0 && m.Msg == WM_TASKBARCREATED)
            {
                if (!EnsureTrayVisible()) StartTrayWatch();
            }
            if (m.Msg == Native.WM_DISPLAYCHANGE)
            {
                ClampWidgetToScreen();
                Invalidate();
            }
            // 1.8.0:全局快捷键(默认关闭)打开详细面板。
            if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == Native.HotkeyId) OpenDashboard();
            if(m.Msg==0x02B1||m.Msg==0x0218)_mouseVectors.Reset();
            // 解锁 / 休眠唤醒:钩子是会话级对象,恢复后重新装一次最稳(幂等,代价只有两次系统调用)。
            if (m.Msg == 0x02B1 && m.WParam.ToInt64() == 8)
            {
                InstallHooks();
                ActivityMonitor.EnsureRegistered(Handle);
            }
            else if (m.Msg == 0x0218 && (m.WParam.ToInt64() == 0x07 || m.WParam.ToInt64() == 0x12)) InstallHooks();
            if (_combos != null && (m.Msg == 0x02B1 || m.Msg == 0x0218
                && (m.WParam.ToInt64() == 4 || m.WParam.ToInt64() == 7 || m.WParam.ToInt64() == 18))) _combos.Reset();
            if (m.Msg == 0x02B1 || m.Msg == 0x0218) KeyboardDeviceRegistry.ClearPressed();
            // Milestone 2 / 3.1:跨 DPI 显示器时按新缩放重建布局(点字号由 GDI+ 自行按 DPI 缩放,这里只换 _s)。
            if (m.Msg == 0x02E0)
            {
                int dpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                if (dpi > 0)
                {
                    _s = Math.Max(1f, dpi / 96f);
                    ClientSize = new Size((int)Math.Round(BaseW * _s), (int)Math.Round(BaseH * _s));
                    RebuildWidgetFonts();
                    ApplyRoundedRegion();
                    ResetHover();
                    Invalidate();
                }
                base.WndProc(ref m);
                return;
            }
            if (m.Msg == Native.WM_INPUT_DEVICE_CHANGE)
            {
                PeripheralBattery.Refresh();
                IntPtr changed = m.LParam;
                if (m.WParam.ToInt64() == 2 && changed != IntPtr.Zero)
                {
                    KeyboardDeviceRegistry.OnDeviceRemoved(changed);
                    MouseDeviceRegistry.OnDeviceRemoved(changed);
                    if (_dash != null && !_dash.IsDisposed) _dash.RefreshHealthAfterDeviceChange();
                }
            }
            if (m.Msg == 0x00FF && _rawMouse != null)
            {
                // 键盘探针 + 多设备路由:RawInput 负责每设备磨损,钩子负责全局统计。
                if (_rawKeys != null && _rawKeys.Registered)
                {
                    RawKeyData rawKey;
                    if (_rawKeys.Read(m.LParam, out rawKey))
                    {
                        // 示例预览只验证钩子/原始输入是否活着,绝不污染真实磨损档案。
                        if (!SampleData.Active)
                            KeyboardDeviceRegistry.HandleRawKey(rawKey.Device, rawKey.VKey,
                                rawKey.MakeCode, rawKey.Flags, rawKey.Down);
                        if (rawKey.Down) PeripheralBattery.NoteActivity();
                        NoteRawKeyArrived();
                    }
                }

                double counts;
                if (_rawMouse.Read(m.LParam, out counts))
                {
                    // 点击与滚轮改由原始输入计数:这条路径不经过低级钩子,
                    // 不会被 LowLevelHooksTimeout 摘掉,所以鼠标计数不再有「停摆」这种状态。
                    DispatchRawButtons(_rawMouse.LastButtonFlags, _rawMouse.LastWheelDelta);
                    if (!ActivityMonitor.Busy
                        && (counts > 0 || _rawMouse.LastButtonFlags != 0 || _rawMouse.LastWheelDelta != 0)
                        && HookWatchdog.Elapsed(Environment.TickCount, _hookThread.LastMouseTick) > 1500
                        && HookWatchdog.Elapsed(Environment.TickCount, _lastMouseRepairTick) >= 2000)
                    {
                        _lastMouseRepairTick = Environment.TickCount;
                        _hookThread.Repair(false, true);
                    }

                    bool calibrating = _distanceSettings != null && _distanceSettings.Collect(counts);
                    if(calibrating)_mouseVectors.Reset();
                    else if(counts>0&&!SampleData.Active)
                    {
                        if(Store.Day!=DateTime.Today)Store.RollDay(DateTime.Today);
                        _mouseVectors.Move(Store.Today,VectorNow(),_rawMouse.LastDevice,_rawMouse.LastDx,_rawMouse.LastDy,Store.MouseDpi);MarkDirty();
                    }
                    if (!calibrating && !SampleData.Active && MouseDistance.ValidDpi(Store.MouseDpi) && counts > 0)
                    {
                        if (Store.Day != DateTime.Today) Store.RollDay(DateTime.Today);
                        double meters = MouseDistance.ToMeters(counts, Store.MouseDpi);
                        MouseDeviceRegistry.HandleMovement((IntPtr)_rawMouse.LastDevice, meters);
                        PeripheralBattery.NoteActivity();
                        Store.Today.MoveMeters += meters;
                        Store.Total.MoveMeters += meters;
                        MarkDirty();
                    }
                }
            }
            // WM_INPUT 前台消息必须交给默认窗口过程清理。
            base.WndProc(ref m);
        }

        private void OpenDistanceSettings()
        {
            OpenDistanceSettings(this);
        }

        private void OpenDistanceSettings(IWin32Window owner)
        {
            using (DistanceSettings dialog = new DistanceSettings(_rawMouse))
            {
                _distanceSettings = dialog;
                try { dialog.ShowDialog(owner); }
                finally { _distanceSettings = null; }
            }
            MarkDirty();
            SaveNow(true);   // 用户刚改完 DPI/校准,等它真正落盘
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80;  // WS_EX_TOOLWINDOW:不出现在 Alt+Tab
                if (_clickThrough) cp.ExStyle |= 0x20 | 0x80000;
                return cp;
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (_initialized) return;
            _initialized = true;

            try
            {
                using (Graphics g = CreateGraphics())
                {
                    if (g.DpiX > 96f) _s = g.DpiX / 96f;
                }
            }
            catch { }

            ClientSize = new Size((int)Math.Round(BaseW * _s), (int)Math.Round(BaseH * _s));
            ApplyRoundedRegion();

            RebuildWidgetFonts();   // 3.0:字号与几何共用 _s,不再用点单位交给 GDI+ 二次缩放

            if (Store.PosX != -1)
            {
                Rectangle saved = new Rectangle(Store.PosX, Store.PosY, ClientSize.Width, ClientSize.Height);
                Rectangle clamped = WidgetPlacement.Clamp(saved, WidgetPlacement.WorkingAreas(),
                    SystemInformation.WorkingArea);
                Location = clamped.Location;
                if (Store.PosX != Location.X || Store.PosY != Location.Y)
                {
                    Store.PosX = Location.X;
                    Store.PosY = Location.Y;
                }
            }
            else
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(wa.Right - Width - (int)(24 * _s),
                                     wa.Bottom - Height - (int)(24 * _s));
            }
            ClampWidgetToScreen();

            // 显示器分辨率/拓扑变化:Windows 会发 WM_DISPLAYCHANGE,但远程桌面/驱动
            // 有时只触发 SystemEvents;两个入口都接,避免小组件留在屏幕外。
            if (!_displaySettingsHooked)
            {
                try
                {
                    SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
                    _displaySettingsHooked = true;
                }
                catch { }
            }

            InstallHooks();
            // 前台窗口解析从 UI 定时器/钩子彻底拆到独立后台线程(默认 250 ms)。
            // UI 与钩子此后只读 Volatile 快照,OpenProcess/GetWindowText 不再阻塞消息泵。
            ForegroundApp.StartSampler();
            // 自启是「计划任务」而不是注册表 Run:每次启动同步一次,把旧 Run 项迁过来、
            // 并保证任务指向当前这个 exe(复制改名之后自启才不会指向旧文件)。
            // 放到线程池:这一串要经过计划任务服务,万一它卡住,不能把装好钩子的 UI 线程一起拖住。
            string exePath = Application.ExecutablePath;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { AutoStart.Sync(exePath); });
            // 存储页的日增量需要跨天快照；启动时后台记录一次，之后由 30 秒定时器刷新缓存。
            RefreshStorageAsync();
            _storageTimer = new System.Threading.Timer(delegate
            {
                if (_mode == 3) RefreshStorageAsync();
            }, null, 30000, 30000);
            if (!_rawMouse.Registered)
                _tray.ShowBalloonTip(5000, "移动距离无法采集", _rawMouse.Status, ToolTipIcon.Warning);
            else if (!MouseDistance.ValidDpi(Store.MouseDpi))
                _tray.ShowBalloonTip(6000, "请设置鼠标 DPI", "右键菜单 → 鼠标 DPI / 距离校准，设置后开始估算实际移动距离。", ToolTipIcon.Info);
            _timer.Start();
            Program.LogEvent("启动完成: session=" + System.Diagnostics.Process.GetCurrentProcess().SessionId
                + " shell=" + Native.GetShellWindow()
                + " 读取失败=" + Store.LoadFailed
                + " 托盘请求=" + (_tray != null && _tray.Visible)
                + " 会话通知=" + ActivityMonitor.NotificationsReady
                 + " 键盘钩子=" + _hookThread.KeyboardAlive
                 + " 鼠标钩子=" + _hookThread.MouseAlive);
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke(new MethodInvoker(ClampWidgetToScreen)); }
            catch { }
        }

        /// <summary>把窗口夹到最近有效屏幕工作区;拖拽结束与显示器变更都走这里。</summary>
        private void ClampWidgetToScreen()
        {
            if (!IsHandleCreated || IsDisposed) return;
            Rectangle clamped = WidgetPlacement.Clamp(Bounds, WidgetPlacement.WorkingAreas(),
                SystemInformation.WorkingArea);
            if (clamped.Location != Location)
            {
                Location = clamped.Location;
                Invalidate();
            }
            if (Store.PosX != Location.X || Store.PosY != Location.Y)
            {
                Store.PosX = Location.X;
                Store.PosY = Location.Y;
                _dirtySave = true;
            }
        }

        private void ApplyRoundedRegion()
        {
            try
            {
                using (GraphicsPath p = RoundedPath(new Rectangle(Point.Empty, ClientSize), (int)Math.Round(16 * _s)))
                {
                    Region old = Region;
                    Region = new Region(p);
                    if (old != null) old.Dispose();
                }
            }
            catch { }
        }

        private void OnKeyboardResolveCompleted(KeyboardDeviceSlot slot, KeyboardProfile pending, KeyboardIdentity identity)
        {
            if (IsDisposed || slot == null || pending == null) return;
            try
            {
                if (IsHandleCreated)
                {
                    BeginInvoke(new MethodInvoker(delegate { ApplyKeyboardResolution(slot, pending, identity); }));
                    return;
                }
            }
            catch { }
            ApplyKeyboardResolution(slot, pending, identity);
        }

        private void ApplyKeyboardResolution(KeyboardDeviceSlot slot, KeyboardProfile pending, KeyboardIdentity identity)
        {
            if (slot == null || pending == null) return;
            KeyboardProfile resolved = PeripheralWear.ResolvePending(pending, identity);
            if (slot.Profile == pending && resolved != null) slot.Profile = resolved;
            slot.Resolving = false;
            if (_dash != null && !_dash.IsDisposed && _dash.Visible) _dash.RefreshHealthAfterDeviceChange();
        }

        private void OnMouseResolveCompleted(MouseDeviceSlot slot, MouseProfile pending, MouseIdentity identity)
        {
            if (IsDisposed || slot == null || pending == null) return;
            try
            {
                if (IsHandleCreated)
                {
                    BeginInvoke(new MethodInvoker(delegate { ApplyMouseResolution(slot, pending, identity); }));
                    return;
                }
            }
            catch { }
            ApplyMouseResolution(slot, pending, identity);
        }

        private void ApplyMouseResolution(MouseDeviceSlot slot, MouseProfile pending, MouseIdentity identity)
        {
            if (slot == null || pending == null) return;
            MouseProfile resolved = PeripheralMouseWear.ResolvePending(pending, identity);
            if (slot.Profile == pending && resolved != null) slot.Profile = resolved;
            slot.Resolving = false;
            if (_dash != null && !_dash.IsDisposed && _dash.Visible) _dash.RefreshHealthAfterDeviceChange();
        }

        private void InstallHooks()
        {
            bool alreadyStarted = _hookThread.ManagedThreadId != 0;
            if (!_hookThread.Start()) WarnHookInstallFailure();
            else if (!_hookThread.KeyboardAlive || !_hookThread.MouseAlive) WarnHookInstallFailure();
            else if (alreadyStarted) _hookThread.Repair(true, true);
        }

        private void WarnHookInstallFailure()
        {
            if (_tray == null || _hookWarningShown) return;
            _hookWarningShown = true;
            _tray.ShowBalloonTip(6000, "键鼠统计",
                "统计钩子安装失败(可能被安全软件拦截),计数可能不准确。程序会每 5 秒自动重试。",
                ToolTipIcon.Warning);
        }

        /// <summary>
        /// 每 5 秒检查句柄;被系统静默摘掉但句柄仍在时,由 RawInput 键盘/鼠标探针按设备活动快速修复。
        /// </summary>
        private void HookHealth()
        {
            long now = Environment.TickCount;
            if (HookWatchdog.Elapsed(now, _lastHealthTick) < HookWatchdog.CheckIntervalMs) return;
            _lastHealthTick = now;
            bool repairKeyboard = !_hookThread.KeyboardAlive;
            bool repairMouse = !_hookThread.MouseAlive;
            EventRing shadow = ShadowPipeline.Ring;
            int shadowPending = shadow == null ? 0 : shadow.PendingCount;
            if ((_hookThread.Packets.PendingCount >= HookPacketQueue.BacklogWarningThreshold
                    || _deferredHookPackets.Count >= HookPacketQueue.BacklogWarningThreshold
                    || shadowPending >= HookPacketQueue.BacklogWarningThreshold)
                && HookWatchdog.Elapsed(now, _lastHookBacklogLogTick) >= 60000)
            {
                _lastHookBacklogLogTick = now;
                Program.LogEvent("输入队列积压=" + _hookThread.Packets.PendingCount
                    + " 峰值=" + _hookThread.Packets.PeakPending
                    + " 合并移动=" + _hookThread.Packets.CoalescedMoves
                    + " 扩容=" + _hookThread.Packets.OverflowGrowths
                    + " 示例前待处理=" + _deferredHookPackets.Count
                    + " Shadow积压=" + shadowPending
                    + " Shadow转应急=" + (shadow == null ? 0 : shadow.ReroutedCount));
            }
            if (ActivityMonitor.Busy || (!repairKeyboard && !repairMouse)) return;
            if (!_hookThread.Start())
            {
                _healthFailures++;
                if (_healthFailures == 3 && _tray != null)
                    _tray.ShowBalloonTip(8000, "统计可能已经停摆", "键鼠钩子线程启动失败。", ToolTipIcon.Error);
                return;
            }
            if (_hookThread.Repair(repairKeyboard, repairMouse))
            {
                _healthFailures = 0;
                Program.LogEvent("钩子自愈:键盘=" + repairKeyboard + " 鼠标=" + repairMouse + " → 已排队重装");
            }
            else _healthFailures++;
        }

        private void DrainHookPackets(int maximum)
        {
            if (_hookThread == null) return;
            _hookThread.AcknowledgeNotification();
            int drained = 0;
            while (!SampleData.Active && _deferredHookPackets.Count > 0 && drained < maximum)
            {
                ProcessHookPacket(_deferredHookPackets.Dequeue());
                drained++;
            }
            for (;;)
            {
                int count = _hookThread.Packets.Drain(_hookDrain, Math.Min(_hookDrain.Length, maximum - drained));
                if (count <= 0) break;
                for (int i = 0; i < count; i++) ProcessHookPacket(_hookDrain[i]);
                drained += count;
                if (drained >= maximum) break;
            }
            if (_hookThread.Packets.PendingCount > 0) _hookThread.SetNotificationWindow(Handle);
        }

        // ---------------------------------------------------------------- 钩子

        private void MarkDirty()
        {
            // 版本号只在这里递增:钩子/原始输入/距离累计等真正改变可见数据的路径。
            // Dashboard 据此做脏标记刷新;静置时版本不变,不会产生整窗重绘。
            StatsRevision.Bump();
            _dirtyUI = true;
            _dirtySave = true;
        }

        /// <summary>
        /// Move 入环前按 8–12 ms 窗口合并。文本路程仍在每个钩子回调里同步累加,
        /// 这里只减少 ShadowPipeline 的事件条数,不影响总路程/会话判定。
        /// </summary>
        private void QueueShadowMove(int x, int y, double distance, long ticks)
        {
            if (distance <= 0 || SampleData.Active) return;
            if (!_shadowMovePending)
            {
                _shadowMovePending = true;
                _shadowMoveDistance = 0;
                _shadowMoveStart = ticks;
            }
            _shadowMoveDistance += distance;
            _shadowMoveX = x;
            _shadowMoveY = y;
            _shadowMoveLast = ticks;

            long window = (long)(MoveCoalesceMs / 1000.0 * System.Diagnostics.Stopwatch.Frequency);
            if (ticks - _shadowMoveStart >= window) FlushShadowMove();
        }

        /// <summary>把当前窗口累计的 Move 写入环。余数留到下一窗口,避免逐窗口四舍五入损失路程。</summary>
        private void FlushShadowMove()
        {
            if (!_shadowMovePending) return;
            if (_shadowMoveDistance > 0.0)
            {
                bool accepted = ShadowPipeline.EnqueueMove(_shadowMoveDistance, _shadowMoveX,
                    _shadowMoveY, _shadowMoveLast);
                if (!accepted) { _shadowMoveStart = _shadowMoveLast; return; }
                _shadowMoveDistance = 0;
            }
            _shadowMovePending = false;
            _shadowMoveStart = 0;
            _shadowMoveLast = 0;
        }

        private void ProcessHookPacket(HookInputPacket packet)
        {
            if (packet.Kind == HookInputPacket.Reset)
            {
                if ((packet.Message & 1) != 0)
                {
                    _combos.Seed(delegate(int key) { return packet.Seeded(key); });
                }
                if ((packet.Message & 2) != 0)
                {
                    _lastValid = false;
                    _mouseVectors.Reset();
                }
                return;
            }
            if (packet.SampleActive) return;
            if (SampleData.Active)
            {
                _deferredHookPackets.Enqueue(packet);
                return;
            }
            if (packet.Kind == HookInputPacket.Keyboard) ProcessKeyboardPacket(packet);
            else if (packet.Kind == HookInputPacket.Mouse) ProcessMousePacket(packet);
        }

        private void ProcessKeyboardPacket(HookInputPacket packet)
        {
            int msg = packet.Message;
            FlushShadowMove();
            if (msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP)
            {
                _combos.Process(msg, (int)packet.Vk, packet.Scan, packet.Flags);
                int released = ShortcutTracker.Normalize((int)packet.Vk, packet.Scan, packet.Flags);
                HoldTracker.Release(released, packet.Ticks);
                ShadowPipeline.Enqueue(InputEventKind.KeyUp, packet.Window, released, 0, 0, 0, packet.Ticks);
                MarkDirty();
            }
            if ((msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN) && packet.Vk != 0)
            {
                int vk = (int)packet.Vk;
                bool firstPress;
                string combo = _combos.Process(msg, vk, packet.Scan, packet.Flags, packet.Ticks, out firstPress);
                if (!firstPress) return;
                DateTime now = packet.WallTime;
                if (Store.Day != now.Date) Store.RollDay(now.Date);
                AppUsage foreground = ForegroundApp.Cached();
                vk = ShortcutTracker.Normalize(vk, packet.Scan, packet.Flags);
                ShadowPipeline.Enqueue(InputEventKind.KeyDown, packet.Window, vk, 0, 0, 0, packet.Ticks);
                DayRecord t = Store.Today;
                ShortcutStats.Add(t, combo);
                t.Keys++; t.HourKeys[now.Hour]++;
                long c; t.KeyCounts.TryGetValue(vk, out c); t.KeyCounts[vk] = c + 1;
                if (_rawKeys == null || !_rawKeys.Registered || _rawKeys.ReadFailed) PeripheralWear.CountUnknown(vk);
                KeyboardHeat.Record(t, vk, packet.Scan, packet.Flags);
                Store.Total.Keys++;
                HoldTracker.Press(t, vk, packet.Ticks);
                AppActivity.Record(t, foreground, 0, KeySemantics.Group(vk));
                LiveRate.AddKey(); MarkDirty();
            }
        }

        private void ProcessMousePacket(HookInputPacket packet)
        {
            int msg = packet.Message;
            DateTime now = packet.WallTime;
            if (Store.Day != now.Date) Store.RollDay(now.Date);
            bool isClick = msg == Native.WM_LBUTTONDOWN || msg == Native.WM_RBUTTONDOWN
                || msg == Native.WM_MBUTTONDOWN || msg == Native.WM_XBUTTONDOWN;
            bool isWheel = msg == Native.WM_MOUSEWHEEL || msg == Native.WM_MOUSEHWHEEL;
            if (isClick || isWheel) FlushShadowMove();
            bool countHere = !(_rawMouse.Registered && !_rawMouse.ReadFailed);
            DayRecord t = Store.Today;
            Counters g = Store.Total;
            int button = Native.MouseButtonId(msg, packet.MouseData);
            long vectorNow = (long)(packet.Ticks * (1000.0 / System.Diagnostics.Stopwatch.Frequency));
            bool calibrating = _distanceSettings != null && _distanceSettings.Collect(0);
            if (button != 0)
            {
                if (isClick && button <= 5) ClickHeat.Record(t, packet.X, packet.Y, button);
                // 按下和抬起都只由 LL 路径更新 held;RawInput 仍负责全局点击计数/设备磨损。
                if (!calibrating) _mouseVectors.Button(t, vectorNow, button, isClick);
            }
            int h = now.Hour;
            if (msg == Native.WM_MOUSEMOVE)
            {
                double distance = packet.InteriorDistance;
                if (_lastValid)
                {
                    int dx = packet.FirstX - _lastX, dy = packet.FirstY - _lastY;
                    distance += Math.Sqrt((double)dx * dx + (double)dy * dy);
                }
                t.MovePx += distance; g.MovePx += distance;
                QueueShadowMove(packet.X, packet.Y, distance, packet.Ticks);
                _lastX = packet.X; _lastY = packet.Y; _lastValid = true;
                MarkDirty(); return;
            }
            if (isClick && countHere && button != 0)
            {
                AppActivity.Record(t, ForegroundApp.Cached(), 1);
                t.Clicks++; t.HourClicks[h]++; g.Clicks++;
                switch (button)
                {
                    case 1: t.Left++; g.Left++; break;
                    case 2: t.Right++; g.Right++; break;
                    case 3: t.Middle++; g.Middle++; break;
                    default: t.XButtons++; g.XButtons++; break;
                }
                ShadowPipeline.Enqueue(InputEventKind.MouseDown, packet.Window, button, packet.X, packet.Y, 0, packet.Ticks);
                LiveRate.AddClick(); MarkDirty();
                PeripheralMouseWear.CountUnknown(button, packet.WallTime);
            }
            else if (isWheel && countHere)
            {
                t.Wheel++; g.Wheel++;
                if (msg == Native.WM_MOUSEHWHEEL) { t.HWheel++; g.HWheel++; }
                ShadowPipeline.Enqueue(InputEventKind.Wheel, packet.Window, 0, packet.X, packet.Y,
                    (short)((packet.MouseData >> 16) & 0xFFFF), packet.Ticks);
                MarkDirty();
            }
        }

        // ---------------------------------------------------------------- 原始输入计数(点击/滚轮)

        /// <summary>
        /// 把一个 RAWMOUSE 包的按钮位派发成计数。RI_MOUSE_* 的「按下」位:
        /// 左 0x0001 / 右 0x0004 / 中 0x0010 / 侧键 4、5 为 0x0040、0x0100;滚轮 0x0400、横滚 0x0800。
        /// </summary>
        private void DispatchRawButtons(ushort flags, short wheelDelta)
        {
            if (SampleData.Active) return;   // 示例预览期间原始输入不计数
            if (flags == 0) return;
            if ((flags & 0x0001) != 0) CountClick(1);
            if ((flags & 0x0004) != 0) CountClick(2);
            if ((flags & 0x0010) != 0) CountClick(3);
            if ((flags & 0x0040) != 0) CountClick(4);
            if ((flags & 0x0100) != 0) CountClick(5);
            // 磨损按 RawInput 的 hDevice 归到具体鼠标档案;上面的 CountClick 只做全局日统计。
            MouseDeviceRegistry.HandleButtons((IntPtr)_rawMouse.LastDevice, flags, DateTime.Now);
            if ((flags & 0x0155) != 0) PeripheralBattery.NoteActivity();
            // 垂直与水平各自累计 WHEEL_DELTA 余数,不能把两种方向的 delta 混在一起。
            // Wheel 总数仍保持“垂直 + 水平”的旧口径,不影响现有 UI 与导出。
            if ((flags & 0x0400) != 0) SettleWheel(_wheelVertical, wheelDelta, false);
            if ((flags & 0x0800) != 0) SettleWheel(_wheelHorizontal, wheelDelta, true);
        }

        private void SettleWheel(WheelAccumulator accumulator, short delta, bool horizontal)
        {
            int steps = accumulator.Add(delta);
            if (steps > 0)
            {
                for (int i = 0; i < steps; i++) CountWheel(horizontal);
            }
            else if (steps < 0)
            {
                for (int i = 0; i < -steps; i++) CountWheel(horizontal);
            }
        }

        private void CountClick(int button)
        {
            DateTime now = DateTime.Now;
            if (Store.Day != now.Date) Store.RollDay(now.Date);
            AppActivity.Record(Store.Today, ForegroundApp.Cached(), 1);
            DayRecord t = Store.Today;
            Counters g = Store.Total;
            t.Clicks++;
            t.HourClicks[now.Hour]++;
            g.Clicks++;
            switch (button)
            {
                case 1: t.Left++; g.Left++; break;
                case 2: t.Right++; g.Right++; break;
                case 3: t.Middle++; g.Middle++; break;
                default: t.XButtons++; g.XButtons++; break;
            }
            // 2.0.7:钩子被系统摘掉时点击仍由原始输入计数,位置用当前光标补上。
            Native.POINT cursor;
            bool haveCursor = Native.GetCursorPos(out cursor);
            if (haveCursor) ClickHeat.Record(t, cursor.X, cursor.Y, button);
            ShadowPipeline.Enqueue(InputEventKind.MouseDown, Native.GetForegroundWindow(), button,
                haveCursor ? cursor.X : 0, haveCursor ? cursor.Y : 0, 0,
                System.Diagnostics.Stopwatch.GetTimestamp());
            LiveRate.AddClick();
            MarkDirty();
        }

        private void CountWheel(bool horizontal)
        {
            DateTime now = DateTime.Now;
            if (Store.Day != now.Date) Store.RollDay(now.Date);
            AppActivity.Record(Store.Today, ForegroundApp.Cached(), 2);
            Native.POINT wheelCursor;
            bool wheelPos = Native.GetCursorPos(out wheelCursor);
            // Delta 高 16 位带方向标记:0x0400=垂直,0x0800=水平;当前 SQLite 只累计次数,
            // 但保留方向能让后续版本无损补上横滚维度。
            int axis = horizontal ? 0x0800 : 0x0400;
            ShadowPipeline.Enqueue(InputEventKind.Wheel, Native.GetForegroundWindow(), 0,
                wheelPos ? wheelCursor.X : 0, wheelPos ? wheelCursor.Y : 0, axis,
                System.Diagnostics.Stopwatch.GetTimestamp());
            Store.Today.Wheel++;
            Store.Total.Wheel++;
            if (horizontal)
            {
                Store.Today.HWheel++;
                Store.Total.HWheel++;
            }
            MarkDirty();
        }

        /// <summary>
        /// 键盘探针:原始输入看到按键,但低级钩子 1.5 秒没有任何事件 —— 钩子已经被摘了。
        /// 立刻重装,比 30 秒的看门狗快一个数量级。
        /// </summary>
        private void NoteRawKeyArrived()
        {
            if (ActivityMonitor.Busy) return;
            long now = Environment.TickCount;
            if (HookWatchdog.Elapsed(now, _hookThread.LastKeyboardTick) <= 1500) return;
            if (HookWatchdog.Elapsed(now, _lastProbeRepairTick) < 2000) return;
            _lastProbeRepairTick = now;
            Program.LogEvent("键盘探针:系统有按键但钩子 1.5 秒无事件 → 重装");
            if (_hookThread.Start()) _hookThread.Repair(true, false);
        }

        // ---------------------------------------------------------------- 绘制
        private static long VectorNow(){return (long)(System.Diagnostics.Stopwatch.GetTimestamp()*(1000.0/System.Diagnostics.Stopwatch.Frequency));}

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float s = _s;
            // 3.0 自愈:小窗被拖到另一块缩放不同的显示器、而系统没有补发 WM_DPICHANGED 时,
            // _s 会滞留。绘制 DC 报出的 DPI 是最可靠的现场值 —— 不一致就当场重建几何、字体与圆角。
            float liveScale = s;
            try { liveScale = Math.Max(1f, g.DpiX / 96f); } catch { }
            if (Visible && Math.Abs(liveScale - s) > 0.02f)
            {
                _s = liveScale;
                s = liveScale;
                try { ClientSize = new Size((int)Math.Round(BaseW * _s), (int)Math.Round(BaseH * _s)); } catch { }
                RebuildWidgetFonts();
                ApplyRoundedRegion();
            }

            // 底色兜底:先把整个客户区铺满不透明的卡片色。
            // 圆角 FillPath 的抗锯齿边缘会留一圈半透明像素,叠上 Region 的圆角裁剪后,
            // 右下角偶尔会透出下层窗口的文字。先铺满、再画圆角路径,边缘就是实心的。
            using (SolidBrush baseFill = new SolidBrush(ArtTheme.Current.Card))
                g.FillRectangle(baseFill, 0, 0, ClientSize.Width, ClientSize.Height);

            using (GraphicsPath path = RoundedPath(new Rectangle(Point.Empty, ClientSize), (int)Math.Round(16 * s)))
            {
                using (SolidBrush bg = new SolidBrush(ArtTheme.Current.Card)) g.FillPath(bg, path);
                if(GujianArt.Active){GraphicsState artState=g.Save();g.SetClip(path);GujianArt.DrawWidget(g,new RectangleF(0,0,ClientSize.Width,ClientSize.Height));g.Restore(artState);}
                else if(OriArt.Active){GraphicsState artState=g.Save();g.SetClip(path);OriArt.DrawWidget(g,new RectangleF(0,0,ClientSize.Width,ClientSize.Height));g.Restore(artState);}
                else if(EuroTruckArt.Active){GraphicsState artState=g.Save();g.SetClip(path);EuroTruckArt.DrawWidget(g,new RectangleF(0,0,ClientSize.Width,ClientSize.Height));g.Restore(artState);}
                else if(WuxiaArt.Active){GraphicsState artState=g.Save();g.SetClip(path);WuxiaArt.DrawWidget(g,new RectangleF(0,0,ClientSize.Width,ClientSize.Height));g.Restore(artState);}
                if(ThemeArt.Active)
                {
                    GraphicsState state=g.Save();g.SetClip(path);ThemeArt.Sticker(g,ActivityMonitor.CurrentSession==null?3:0,new RectangleF(107*s,3*s,30*s,30*s));g.Restore(state);
                }
                using (Pen edge = new Pen(ArtTheme.Current.Line)) g.DrawPath(edge, path);
            }

            using (SolidBrush b = new SolidBrush(ArtTheme.Current.Text))
                g.DrawString(BuildFlavor.ProductName, _fTitle, b, 16 * s, 9 * s);
            // 1.8.0:目标达成的庆祝(一次性,播完自动停表;按住键/锁屏时由 Motion.Paused 停住)。
            PaintCelebration(g, s);

            string modeName = _mode == 2 ? "累计" : _mode == 1 ? "目标" : _mode == 3 ? "存储" : "今日";
            string modeText = _mode == 3 ? "存储 · 占用" : string.Format("{0} · {1:MM-dd}", modeName, Store.Day);
            RectangleF modeRect = new RectangleF(0, 13 * s, ClientSize.Width - 16 * s, 20 * s);
            using (SolidBrush b = new SolidBrush(ArtTheme.Current.Muted))
                g.DrawString(modeText, _fMode, b, modeRect, _rightAlign);

            using (Pen pen = new Pen(ArtTheme.Current.Line))
                g.DrawLine(pen, 14 * s, 36 * s, ClientSize.Width - 14 * s, 36 * s);
            // 悬停才浮现:四个分页圆点 + 右端 ⤢ 展开图标(半透明,不抢标题与数值)。
            WidgetChrome.Paint(g, ClientSize, s, _mode, _hoverAlpha, ArtTheme.Current.Muted, ArtTheme.Current.Accent);

            if (_mode == 1) { PaintGoal(g); return; }
            if (_mode == 3) { PaintStorage(g); return; }
            DayRecord c = _mode == 2 ? ToDayRecord(Store.Total) : Store.Today;
            float col2 = ClientSize.Width / 2f + 6;

            // 1.8.0:数值滚动——小部件每 250 ms 才刷新一次,直接跳变很生硬;这里让显示值追上真实值。
            DrawCard(g, 18 * s, 46 * s, ArtTheme.Current.Accent, "键盘击键", Analysis.FmtCount(Motion.Roll("w-keys", c.Keys, 200)));
            DrawCard(g, 18 * s, 92 * s, ArtTheme.Current.Green, "鼠标点击", Analysis.FmtCount(Motion.Roll("w-clicks", c.Clicks, 200)));
            DrawCard(g, col2, 46 * s, ArtTheme.Current.Orange, "滚轮滚动", Analysis.FmtCount(Motion.Roll("w-wheel", c.Wheel, 200)));
            DrawCard(g, col2, 92 * s, ArtTheme.Current.Purple, "鼠标路程",
                !_rawMouse.Registered ? "采集不可用" : Analysis.FmtDistance(Motion.Roll("w-meters", c.MoveMeters, 200)));
            using (Pen line = new Pen(ArtTheme.Current.Line)) g.DrawLine(line, 14 * s, 137 * s, ClientSize.Width - 14 * s, 137 * s);
            ActiveSession current = ActivityMonitor.CurrentSession;
            string live = "APM " + Motion.Roll("w-apm", LiveRate.Apm, 200) + " · 本段 " + (current == null ? "--" : ActivityMonitor.FormatDuration(current.Seconds));
            using (SolidBrush text = new SolidBrush(ArtTheme.Current.Muted))
            using (StringFormat format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(live, _fMode, text, new RectangleF(16 * s, 143 * s, ClientSize.Width - 32 * s, 22 * s), format);
            LiveRate.PaintTrend(g,new RectangleF(16*s,172*s,ClientSize.Width-32*s,19*s),ArtTheme.Current.Cyan);
            using(SolidBrush label=new SolidBrush(ArtTheme.Current.Muted))g.DrawString("最近 5 分钟 APM",_fMode,label,16*s,192*s);
            // 数值滚动期间按 30 ms 出帧;没有动效时立刻停表。
            if (Motion.Active || Motion.AnyChaseMoving(0.4, "w-")) EnsureMotionFrames();
        }

        private static DayRecord ToDayRecord(Counters c)
        {
            DayRecord r = new DayRecord();
            r.Keys = c.Keys; r.Clicks = c.Clicks; r.Wheel = c.Wheel; r.HWheel = c.HWheel; r.MovePx = c.MovePx;
            r.MoveMeters = c.MoveMeters;
            r.HoldCount = c.HoldCount; r.HoldDiscarded = c.HoldDiscarded;
            r.HoldTotalMs = c.HoldTotalMs; r.HoldMaxMs = c.HoldMaxMs;
            r.HoldActiveSeconds = c.HoldActiveSeconds;
            return r;
        }

        private void DrawCard(Graphics g, float x, float y, Color dot, string label, string value)
        {
            float s = _s;
            if(GujianArt.Active)
            {
                RectangleF panel=new RectangleF(x-5*s,y-3*s,ClientSize.Width/2f-17*s,42*s);
                using(GraphicsPath root=RoundedPath(Rectangle.Round(panel),(int)Math.Round(7*s)))
                using(SolidBrush shade=new SolidBrush(Color.FromArgb(112,ArtTheme.Current.Sidebar)))
                using(Pen edge=new Pen(Color.FromArgb(120,ArtTheme.Current.Orange),.8f)){g.FillPath(shade,root);g.DrawPath(edge,root);}
                using(SolidBrush jade=new SolidBrush(Color.FromArgb(205,ArtTheme.Current.Cyan)))g.FillEllipse(jade,panel.Right-8*s,panel.Y+4*s,3*s,3*s);
            }
            else if(OriArt.Active)
            {
                RectangleF panel=new RectangleF(x-5*s,y-3*s,ClientSize.Width/2f-17*s,42*s);
                using(GraphicsPath root=RoundedPath(Rectangle.Round(panel),(int)Math.Round(10*s)))
                using(SolidBrush shade=new SolidBrush(Color.FromArgb(102,ArtTheme.Current.Sidebar)))
                using(Pen edge=new Pen(Color.FromArgb(100,ArtTheme.Current.Cyan),.8f)){g.FillPath(shade,root);g.DrawPath(edge,root);}
                using(SolidBrush mote=new SolidBrush(Color.FromArgb(190,ArtTheme.Current.Cyan)))g.FillEllipse(mote,panel.Right-8*s,panel.Y+4*s,3*s,3*s);
            }
            else if(WuxiaArt.Active)
            {
                RectangleF panel=new RectangleF(x-5*s,y-3*s,ClientSize.Width/2f-17*s,42*s);
                using(SolidBrush shade=new SolidBrush(Color.FromArgb(116,ArtTheme.Current.Sidebar)))g.FillRectangle(shade,panel);
                using(Pen edge=new Pen(Color.FromArgb(145,ArtTheme.Current.Orange),.8f))g.DrawRectangle(edge,panel.X,panel.Y,panel.Width,panel.Height);
            }
            using (SolidBrush db = new SolidBrush(dot))
                g.FillEllipse(db, x, y + 4.5f * s, 7 * s, 7 * s);
            using (SolidBrush lb = new SolidBrush(ArtTheme.Current.Muted))
                g.DrawString(label, _fLabel, lb, x + 13 * s, y);
            using (SolidBrush vb = new SolidBrush(ArtTheme.Current.Text))
                g.DrawString(value, _fValue, vb, x, y + 15 * s);
        }

        /// <summary>目标模式:进度环 + 已用 / 目标 / 剩余。</summary>
        private void PaintGoal(Graphics g)
        {
            float s = _s;
            ArtTheme theme = ArtTheme.Current;
            DayRecord day = Store.Today;
            if (!WellbeingSettings.GoalEnabled)
            {
                using (SolidBrush text = new SolidBrush(theme.Muted))
                using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                {
                    g.DrawString("未设置每日目标", _fMode, text, new RectangleF(16 * s, 78 * s, ClientSize.Width - 32 * s, 24 * s), center);
                    g.DrawString("右键小组件 → 目标 / 提醒…", _fMode, text, new RectangleF(16 * s, 108 * s, ClientSize.Width - 32 * s, 24 * s), center);
                }
                return;
            }

            double progress = WellbeingSettings.Progress(day);
            if (!RangeMath.IsNumber(progress)) progress = 0;
            bool done = progress >= 1;
            float size = 88 * s;
            RectangleF ring = new RectangleF(ClientSize.Width / 2f - size / 2f, 44 * s, size, size);
            using (Pen track = new Pen(Color.FromArgb(70, theme.Line), 9 * s)) g.DrawArc(track, ring, -90, 360);
            using (Pen arc = new Pen(done ? theme.Green : theme.Accent, 9 * s))
            {
                arc.StartCap = LineCap.Round;
                arc.EndCap = LineCap.Round;
                g.DrawArc(arc, ring, -90, (float)(360 * Math.Min(1, progress)));
            }
            using (Font percent = new Font("Segoe UI", 20 * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush text = new SolidBrush(theme.Text))
            using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString((progress * 100).ToString("0") + "%", percent, text, ring, center);

            using (SolidBrush text = new SolidBrush(theme.Muted))
            using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(WellbeingSettings.UsedText(day) + " / " + WellbeingSettings.TargetText, _fMode, text,
                    new RectangleF(12 * s, 140 * s, ClientSize.Width - 24 * s, 20 * s), center);
                g.DrawString(WellbeingSettings.RemainingText(day), _fMode, text,
                    new RectangleF(12 * s, 160 * s, ClientSize.Width - 24 * s, 20 * s), center);
                g.DrawString("目标：" + WellbeingSettings.GoalName + " · 右键修改", _fMode, text,
                    new RectangleF(12 * s, 182 * s, ClientSize.Width - 24 * s, 20 * s), center);
            }
        }

        /// <summary>后台测量存储占用;绘制路径只读缓存,绝不扫描目录/写文件。</summary>
        private void RefreshStorageAsync()
        {
            if (Interlocked.Exchange(ref _storageBusy, 1) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    StorageUsage measured = StorageUsage.Measure();
                    lock (_storageGate) { _storage = measured; _storageAt = DateTime.Now; }
                    if (_mode == 3)
                    {
                        try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)Invalidate); }
                        catch { }
                    }
                }
                catch { }
                finally { Interlocked.Exchange(ref _storageBusy, 0); }
            });
        }

        /// <summary>
        /// 存储页:本程序共占用 + 五块明细 + 近 90 天占用曲线 + 外部字符日志。只读,不改任何数据。
        /// 测量由 RefreshStorageAsync 在后台周期完成;这里只消费缓存。
        /// </summary>
        private void PaintStorage(Graphics g)
        {
            float s = _s;
            ArtTheme theme = ArtTheme.Current;
            StorageUsage usage;
            lock (_storageGate) usage = _storage;
            if (usage == null) usage = new StorageUsage();
            long total = usage.ProgramTotal;
            float right = ClientSize.Width - 16 * s;

            using (SolidBrush muted = new SolidBrush(theme.Muted))
                g.DrawString("本程序共占用", _fLabel, muted, 16 * s, 42 * s);
            using (SolidBrush text = new SolidBrush(theme.Text))
                g.DrawString(StorageUsage.FormatSize(total), _fValue, text, 16 * s, 54 * s);
            using (StringFormat far = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Near })
            {
                string todayText = usage.HasTodayGrowth ? "今日 " + StorageUsage.FormatDelta(usage.TodayGrowthBytes) : "今日 —";
                string yesterdayText = usage.HasYesterdayGrowth ? "昨日 " + StorageUsage.FormatDelta(usage.YesterdayGrowthBytes) : "昨日 —";
                using (SolidBrush todayBrush = new SolidBrush(GrowthColor(theme, usage.HasTodayGrowth, usage.TodayGrowthBytes)))
                    g.DrawString(todayText, _fLabel, todayBrush, new RectangleF(104 * s, 54 * s, ClientSize.Width - 120 * s, 13 * s), far);
                using (SolidBrush yesterdayBrush = new SolidBrush(GrowthColor(theme, usage.HasYesterdayGrowth, usage.YesterdayGrowthBytes)))
                    g.DrawString(yesterdayText, _fLabel, yesterdayBrush, new RectangleF(104 * s, 67 * s, ClientSize.Width - 120 * s, 13 * s), far);
            }

            string[] names = { "程序本体", "历史备份", "核心统计", "日报归档", "主题图标" };
            long[] values = { usage.ProgramBytes, usage.BackupBytes, usage.CoreBytes, usage.ReportBytes, usage.ThemeBytes };
            Color[] colors = { theme.Accent, theme.Orange, theme.Green, theme.Purple, theme.Cyan };

            // 堆叠条:按占比铺色,裁剪到圆角轨道内。
            RectangleF bar = new RectangleF(16 * s, 80 * s, ClientSize.Width - 32 * s, 8 * s);
            using (GraphicsPath track = RoundedPath(new Rectangle((int)bar.X, (int)bar.Y, (int)bar.Width, (int)bar.Height), (int)Math.Round(4 * s)))
            {
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(46, theme.Line))) g.FillPath(bg, track);
                if (total > 0)
                {
                    int[] order = { 0, 1, 2, 3, 4 };
                    Array.Sort(order, delegate(int a, int b) { return values[b].CompareTo(values[a]); });
                    GraphicsState state = g.Save();
                    g.SetClip(track);
                    float x = bar.X;
                    for (int i = 0; i < order.Length; i++)
                    {
                        long value = values[order[i]];
                        if (value <= 0) continue;
                        float width = (float)(bar.Width * (double)value / total);
                        if (width < 1f) width = 1f;
                        using (SolidBrush segment = new SolidBrush(colors[order[i]]))
                            g.FillRectangle(segment, x, bar.Y, width, bar.Height);
                        x += width;
                    }
                    g.Restore(state);
                }
                using (Pen edge = new Pen(Color.FromArgb(55, theme.Line))) g.DrawPath(edge, track);
            }

            // 明细按大小降序排列,右侧浮百分比。
            float rowY = 94 * s;
            float rowStep = 14 * s;
            int[] rows = { 0, 1, 2, 3, 4 };
            Array.Sort(rows, delegate(int a, int b) { return values[b].CompareTo(values[a]); });
            using (StringFormat far = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Near })
            {
                for (int i = 0; i < rows.Length; i++)
                {
                    int index = rows[i];
                    using (SolidBrush dot = new SolidBrush(colors[index]))
                        g.FillEllipse(dot, 18 * s, rowY + 3 * s, 4 * s, 4 * s);
                    using (SolidBrush muted = new SolidBrush(theme.Muted))
                        g.DrawString(names[index], _fLabel, muted, 28 * s, rowY);
                    using (SolidBrush text = new SolidBrush(theme.Text))
                        g.DrawString(StorageUsage.FormatSize(values[index]), _fLabel, text,
                            new RectangleF(84 * s, rowY, ClientSize.Width - 84 * s - 58 * s, 14 * s), far);
                    using (SolidBrush muted = new SolidBrush(theme.Muted))
                        g.DrawString(StorageUsage.PercentText(values[index], total), _fLabel, muted,
                            new RectangleF(right - 44 * s, rowY, 44 * s, 14 * s), far);
                    rowY += rowStep;
                }
            }

            PaintStorageTrend(g, usage, new RectangleF(16 * s, 175 * s, ClientSize.Width - 32 * s, 24 * s), theme);

            string footnote = usage.CharacterExists
                ? "* 字符日志 " + StorageUsage.FormatSizePrecise(usage.CharacterBytes) + " 外部只读，未计入"
                : "* 字符日志未启用 · 外部只读";
            using (Font foot = new Font("Microsoft YaHei UI", 9f * s, GraphicsUnit.Pixel))
            using (SolidBrush muted = new SolidBrush(theme.Muted))
            using (StringFormat trim = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(footnote, foot, muted, new RectangleF(16 * s, 201 * s, ClientSize.Width - 32 * s, 12 * s), trim);
        }

        /// <summary>占用变化的配色：增长用绿、下降用正文色、没有可比快照或零变化用弱化色。</summary>
        private static Color GrowthColor(ArtTheme theme, bool has, long delta)
        {
            if (!has || delta == 0) return theme.Muted;
            return delta > 0 ? theme.Green : theme.Text;
        }

        /// <summary>
        /// 近 90 天占用曲线,全部画在同一个总量刻度上。弱化线是当日原始值,备份轮转会把它
        /// 拉出锯齿;亮线是 7 日滑动平均,代表真实趋势;彩色分层只在有分项快照的日子填充
        /// (底=业务数据,中=主题包,顶=历史备份),旧格式只记总量的日子只留原始线。
        /// </summary>
        private void PaintStorageTrend(Graphics g, StorageUsage usage, RectangleF band, ArtTheme theme)
        {
            using (Pen baseline = new Pen(Color.FromArgb(45, theme.Line)))
                g.DrawLine(baseline, band.Left, band.Bottom, band.Right, band.Bottom);

            List<StorageSample> history = usage.History;
            int count = history == null ? 0 : history.Count;
            if (count >= 2)
            {
                long peak = 1;
                foreach (StorageSample sample in history) peak = Math.Max(peak, sample.Data);
                float step = band.Width / (count - 1);

                using (SolidBrush contentFill = new SolidBrush(Color.FromArgb(130, theme.Green)))
                using (SolidBrush themeFill = new SolidBrush(Color.FromArgb(105, theme.Cyan)))
                using (SolidBrush backupFill = new SolidBrush(Color.FromArgb(105, theme.Orange)))
                {
                    List<PointF> floor = new List<PointF>();
                    List<PointF> contentTop = new List<PointF>();
                    List<PointF> themeTop = new List<PointF>();
                    List<PointF> totalTop = new List<PointF>();
                    for (int i = 0; i <= count; i++)
                    {
                        if (i < count && history[i].HasSplit)
                        {
                            StorageSample sample = history[i];
                            float x = band.Left + step * i;
                            floor.Add(new PointF(x, band.Bottom));
                            contentTop.Add(new PointF(x, BandY(band, sample.Core + sample.Report, peak)));
                            themeTop.Add(new PointF(x, BandY(band, sample.Core + sample.Report + sample.Theme, peak)));
                            totalTop.Add(new PointF(x, BandY(band, sample.Data, peak)));
                            continue;
                        }
                        if (floor.Count > 1)
                        {
                            FillBand(g, contentFill, floor, contentTop);
                            FillBand(g, themeFill, contentTop, themeTop);
                            FillBand(g, backupFill, themeTop, totalTop);
                        }
                        floor.Clear();
                        contentTop.Clear();
                        themeTop.Clear();
                        totalTop.Clear();
                    }
                }

                using (Pen rawPen = new Pen(Color.FromArgb(160, theme.Muted), 1f))
                using (Pen trendPen = new Pen(theme.Text, 1.4f))
                {
                    PointF rawPrevious = PointF.Empty, trendPrevious = PointF.Empty;
                    for (int i = 0; i < count; i++)
                    {
                        PointF raw = new PointF(band.Left + step * i, BandY(band, history[i].Data, peak));
                        PointF trend = new PointF(band.Left + step * i, BandY(band, MovingAverage(history, i), peak));
                        if (i > 0)
                        {
                            g.DrawLine(rawPen, rawPrevious, raw);
                            g.DrawLine(trendPen, trendPrevious, trend);
                        }
                        rawPrevious = raw;
                        trendPrevious = trend;
                    }
                }
            }

            string caption = count < 2 ? "曲线积累中" : "近 " + count + " 天 · 亮线为 7 日均值";
            using (Font label = new Font("Microsoft YaHei UI", 9f * _s, GraphicsUnit.Pixel))
            using (SolidBrush muted = new SolidBrush(theme.Muted))
                g.DrawString(caption, label, muted, band.Left, band.Top - 11f * _s);
        }

        private static float BandY(RectangleF band, long value, long peak)
        {
            return band.Bottom - (float)(band.Height * value / peak);
        }

        private static long MovingAverage(List<StorageSample> history, int index)
        {
            int from = Math.Max(0, index - 6);
            long sum = 0;
            for (int i = from; i <= index; i++) sum += history[i].Data;
            return sum / (index - from + 1);
        }

        private static void FillBand(Graphics g, Brush brush, List<PointF> lower, List<PointF> upper)
        {
            PointF[] area = new PointF[lower.Count + upper.Count];
            lower.CopyTo(area);
            for (int i = 0; i < upper.Count; i++) area[lower.Count + i] = upper[upper.Count - 1 - i];
            g.FillPolygon(brush, area);
        }

        /// <summary>目标达成、连续使用与每日摘要的提示。三者都默认关闭。</summary>
        private void CheckWellbeing()
        {
            try
            {
                DateTime now = DateTime.Now;
                string message = Wellbeing.GoalMessage(now, Store.Today);
                // 1.8.0:目标达成时在小部件上放一次庆祝动效(贴纸弹入 + 一次光晕),只播一次。
                if (message != null) StartCelebration();
                string continuous = Wellbeing.ContinuousMessage(now, ActivityMonitor.CurrentSession);
                if (message == null) message = continuous;
                if (message == null) message = Wellbeing.SummaryMessage(now);
                if (message == null) return;
                // 4.2:久坐提醒同时异步投递本地触发器(后台线程,绝不阻塞这个 250ms 定时器)。
                if (continuous != null)
                {
                    try
                    {
                        AutomationTrigger.Log = Program.LogEvent;
                        AutomationTrigger.Fire(WellbeingSettings.ScriptPath, WellbeingSettings.WebhookUrl,
                            WellbeingSettings.ContinuousMinutes, WellbeingSettings.CooldownMinutes);
                    }
                    catch { }
                }
                if (_tray != null) _tray.ShowBalloonTip(8000, "键鼠统计", message, ToolTipIcon.Info);
                MarkDirty();
            }
            catch { }
        }

        // ------------------------------------------------------------ 悬停微控件
        /// <summary>
        /// 悬停淡入淡出。动效关闭时零延迟直出;「降低动效」档位限时 120 ms,
        /// 与 Motion 的全局策略保持一致。
        /// </summary>
        private void SetHoverTarget(double target)
        {
            if (Math.Abs(_hoverTarget - target) < 0.001) return;
            _hoverTarget = target;
            if (!Motion.Enabled)
            {
                _hoverAlpha = target;
                if (_hoverTimer != null) _hoverTimer.Stop();
                InvalidateChrome();
                return;
            }
            _hoverStartAlpha = _hoverAlpha;
            _hoverStart = Environment.TickCount;
            _hoverDurationMs = Motion.Level == Motion.LevelReduced ? 120 : 180;
            EnsureHoverFrames();
        }

        private void EnsureHoverFrames()
        {
            if (_hoverTimer == null)
            {
                _hoverTimer = new System.Windows.Forms.Timer();
                _hoverTimer.Interval = 30;
                _hoverTimer.Tick += delegate { StepHover(); };
            }
            if (!_hoverTimer.Enabled) _hoverTimer.Start();
        }

        private void StepHover()
        {
            double elapsed = Environment.TickCount - _hoverStart;
            double t = _hoverDurationMs <= 0 ? 1 : Math.Min(1, elapsed / _hoverDurationMs);
            _hoverAlpha = _hoverStartAlpha + (_hoverTarget - _hoverStartAlpha) * Ease.Apply(Ease.OutCubic, t);
            if (t >= 1)
            {
                _hoverAlpha = _hoverTarget;
                if (_hoverTimer != null) _hoverTimer.Stop();
            }
            InvalidateChrome();
        }

        private void InvalidateChrome()
        {
            if (!IsHandleCreated || !Visible) return;
            int top = (int)Math.Max(0, (WidgetChrome.DividerY - 10f) * _s);
            int height = (int)Math.Max(1, 20f * _s);
            Invalidate(new Rectangle(0, top, ClientSize.Width, height));
        }

        /// <summary>把悬停状态清空:切穿透、重建句柄时调用,防止穿透模式下圆点常亮。</summary>
        private void ResetHover()
        {
            _hoverAlpha = 0;
            _hoverTarget = 0;
            _hoverChrome = WidgetChrome.None;
            _suppressClick = false;
            if (_hoverTimer != null) _hoverTimer.Stop();
            InvalidateChrome();
        }

        // ------------------------------------------------------------ 目标达成庆祝
        /// <summary>1.8.0:小部件的动效帧定时器(30 ms)。只在有动效或数值滚动时运行,其余时间完全停表。</summary>
        private System.Windows.Forms.Timer _celebrateTimer;
        /// <summary>按需启动帧定时器。</summary>
        private void EnsureMotionFrames()
        {
            if (_celebrateTimer == null)
            {
                _celebrateTimer = new System.Windows.Forms.Timer();
                _celebrateTimer.Interval = 30;
                _celebrateTimer.Tick += delegate
                {
                    Motion.Paused = ActivityMonitor.Busy || HoldTracker.PendingCount > 0;
                    Invalidate();
                    if (!Motion.Active && !Motion.AnyChaseMoving(0.4, "w-"))
                    {
                        if (!Motion.Paused) Motion.SettleChases("w-");
                        _celebrateTimer.Stop();
                        Motion.Sweep();
                    }
                };
            }
            if (!_celebrateTimer.Enabled) _celebrateTimer.Start();
        }
        /// <summary>开始一次庆祝(重复调用会重新开始,不会叠加)。</summary>
        internal void StartCelebration()
        {
            if (!Motion.Enabled) return;
            Motion.Start("celebrate", 900, Ease.OutCubic);
            EnsureMotionFrames();
            Invalidate();
        }
        /// <summary>是否正在庆祝(供测试与绘制判断)。</summary>
        internal bool Celebrating { get { return Motion.Running("celebrate"); } }

        /// <summary>庆祝动效:一次光晕 + 贴纸弹入。全部画在小部件自己的矩形里,不额外分配位图。</summary>
        private void PaintCelebration(Graphics g, float s)
        {
            if (!Motion.Running("celebrate")) return;
            double progress = Motion.Progress("celebrate");
            // 前 55% 弹入,后 45% 淡出。
            double appear = Math.Min(1, progress / 0.55);
            double fade = progress <= 0.55 ? 1 : 1 - (progress - 0.55) / 0.45;
            if (fade <= 0) return;
            double pop = Ease.Apply(Ease.OutQuad, appear);
            RectangleF bounds = new RectangleF(0, 0, ClientSize.Width, ClientSize.Height);
            for (int ring = 3; ring >= 1; ring--)
            {
                int alpha = (int)(38 * fade * pop / ring);
                if (alpha <= 0) continue;
                float inset = -(ring - 1) * 4 * s;
                using (GraphicsPath halo = RoundedPath(Rectangle.Round(new RectangleF(bounds.X + inset, bounds.Y + inset, bounds.Width - inset * 2, bounds.Height - inset * 2)), (int)Math.Round(16 * s)))
                using (Pen pen = new Pen(Color.FromArgb(alpha, ArtTheme.Current.OnAccent), 2f * s)) g.DrawPath(pen, halo);
            }
            float size = (float)(30 * s * (0.4 + 0.6 * pop));
            float x = ClientSize.Width - size - 8 * s;
            float y = 3 * s - (size - 30 * s) / 2;
            // 贴纸不带 alpha(不为一次庆祝分配中间位图);淡出由光晕轮廓与缩放共同表达。
            if (ThemeArt.Active) ThemeArt.Sticker(g, 2, new RectangleF(x, y, size, size));
        }

        internal static GraphicsPath RoundedPath(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = Math.Max(2, radius * 2);
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------------------------------------------------------------- 交互

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (_clickThrough) return;   // 穿透模式下本就收不到消息,这里是兜底
            SetHoverTarget(1);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoverChrome = WidgetChrome.None;
            SetHoverTarget(0);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            // 命中区判定必须早于拖拽武装:否则从圆点或 ⤢ 按下会把整个窗口拖走。
            int chrome = WidgetChrome.HitHoverChrome(ClientSize, _s, e.Location);
            if (!WidgetChrome.ShouldArmDrag(chrome))
            {
                _hoverChrome = chrome;
                _dragging = false;
                _dragMoved = false;
                return;
            }
            _suppressClick = false;
            _dragging = true;
            _dragMoved = false;
            _dragMouseStart = Control.MousePosition;
            _dragFormStart = Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                Point now = Control.MousePosition;
                int dx = now.X - _dragMouseStart.X;
                int dy = now.Y - _dragMouseStart.Y;
                if (Math.Abs(dx) > 4 || Math.Abs(dy) > 4) _dragMoved = true;
                if (_dragMoved) Location = new Point(_dragFormStart.X + dx, _dragFormStart.Y + dy);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            // 微控件上的点击:只执行对应动作,绝不拖窗、绝不再顺带翻页。
            if (e.Button == MouseButtons.Left && _hoverChrome != WidgetChrome.None)
            {
                int chrome = _hoverChrome;
                _hoverChrome = WidgetChrome.None;
                _dragging = false;
                _suppressClick = true;
                if (chrome == WidgetChrome.Expand)
                {
                    OpenDashboard();
                }
                else
                {
                    _mode = chrome - 1;
                    if (_mode == 3) RefreshStorageAsync();
                    _dirtyUI = true;
                }
                Invalidate();
                return;
            }
            if (e.Button == MouseButtons.Left && _dragging)
            {
                _dragging = false;
                if (_dragMoved)
                {
                    ClampWidgetToScreen();
                    Store.PosX = Location.X;
                    Store.PosY = Location.Y;
                    _dirtySave = true;
                }
                else
                {
                    _mode = (_mode + 1) % 4;
                    if (_mode == 3) RefreshStorageAsync();   // 进入存储页时后台重算,绘制只读缓存
                    _dirtyUI = true;
                }
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (_suppressClick) { _suppressClick = false; return; }   // 刚点过圆点/⤢:不要顺带展开面板
            // 在圆点/⤢ 上连点两下不应顺带展开面板。
            if (WidgetChrome.HitHoverChrome(ClientSize, _s, e.Location) != WidgetChrome.None) return;
            OpenDashboard();
        }

        // ---------------------------------------------------------------- 菜单 / 托盘

        private GameHud _hud;
        private GameHud Hud { get { if(_hud==null||_hud.IsDisposed)_hud=new GameHud();return _hud; } }
        private void BuildMenu()
        {
            _menu = new ContextMenuStrip();
            NikkiArt.Menu(_menu);

            ToolStripMenuItem miDash = new ToolStripMenuItem("打开详细统计面板", null,
                delegate { OpenDashboard(); });
            miDash.Font = new Font(SystemFonts.MenuFont, FontStyle.Bold);

            ToolStripMenuItem miSessions = new ToolStripMenuItem("今日连续使用段…", null,
                delegate { using (SessionDetails dialog = new SessionDetails()) dialog.ShowDialog(this); });

            ToolStripMenuItem hudMenu=new ToolStripMenuItem("游戏 HUD");
            ToolStripMenuItem hudShow=new ToolStripMenuItem("显示 HUD（鼠标穿透）");
            hudShow.Click+=delegate{if(Hud.Visible)Hud.Hide();else Hud.Show();hudShow.Checked=Hud.Visible;};
            ToolStripMenuItem hudEdit=new ToolStripMenuItem("调整位置（临时取消穿透）");
            hudEdit.Click+=delegate{Hud.Editing=!Hud.Editing;hudEdit.Checked=Hud.Editing;if(!Hud.Visible)Hud.Show();hudShow.Checked=true;};
            hudMenu.DropDownOpening+=delegate{hudShow.Checked=_hud!=null&&!_hud.IsDisposed&&_hud.Visible;hudEdit.Checked=_hud!=null&&!_hud.IsDisposed&&_hud.Editing;};
            hudMenu.DropDownItems.Add(hudShow);hudMenu.DropDownItems.Add(hudEdit);
            hudMenu.DropDownItems.Add("移到当前屏幕左上角",null,delegate{Hud.Place(false);});
            hudMenu.DropDownItems.Add("移到当前屏幕右上角",null,delegate{Hud.Place(true);});
            ToolStripMenuItem alpha=new ToolStripMenuItem("不透明度");
            foreach(int level in new[]{50,70,80,95}){int opacity=level;alpha.DropDownItems.Add(level+"%",null,delegate{Hud.Opacity=opacity/100.0;});}
            hudMenu.DropDownItems.Add(alpha);
            hudMenu.DropDownItems.Add(new ToolStripMenuItem("适用于窗口化 / 无边框游戏"){Enabled=false});

            _miShow = new ToolStripMenuItem("隐藏小组件", null, delegate { ToggleVisible(); });

            _miTopMost = new ToolStripMenuItem("窗口置顶", null, delegate
            {
                _miTopMost.Checked = !_miTopMost.Checked;
                TopMost = _miTopMost.Checked;
            });
            _miTopMost.Checked = false;

            _miClickThrough = new ToolStripMenuItem("鼠标穿透（点击穿过小组件）", null, delegate
            {
                _miClickThrough.Checked = !_miClickThrough.Checked;
                SetClickThrough(_miClickThrough.Checked);
            });

            ToolStripMenuItem focusMenu = new ToolStripMenuItem("心流护航");
            _miFocusStatus = new ToolStripMenuItem("当前：等待采样") { Enabled = false };
            _miFocusSnooze = new ToolStripMenuItem("延后休息 10 分钟", null,
                delegate { SnoozeFocusBreak(DateTime.Now); });
            _miFocusMute = new ToolStripMenuItem("今日静音休息提示", null,
                delegate { MuteFocusBreak(DateTime.Now); });
            focusMenu.DropDownItems.AddRange(new ToolStripItem[] {
                _miFocusStatus, new ToolStripSeparator(), _miFocusSnooze, _miFocusMute });
            focusMenu.DropDownOpening += delegate { UpdateFocusMenu(); };

            ToolStripMenuItem miPrefs = new ToolStripMenuItem("偏好设置…", null, delegate { OpenPreferences(); });
            ToolStripMenuItem miExit = new ToolStripMenuItem("退出", null, delegate { Close(); });

            _menu.Items.AddRange(new ToolStripItem[] {
                miDash, miSessions, focusMenu, hudMenu,
                new ToolStripSeparator(),
                _miTopMost, _miClickThrough, _miShow,
                new ToolStripSeparator(),
                miPrefs,
                new ToolStripSeparator(),
                miExit });
        }

        private void OpenPreferences()
        {
            PreferencesHooks hooks = new PreferencesHooks();
            hooks.OpenDistance = OpenDistanceSettings;
            hooks.ApplyHotkey = ApplyGlobalHotkey;
            hooks.ResetToday = ResetTodayStats;
            hooks.ResetAll = ResetAllStats;
            hooks.ThemeChanged = delegate
            {
                RefreshTheme();
                if (_dash != null && !_dash.IsDisposed) _dash.Invalidate();
                Invalidate();
            };
            using (PreferencesCenter dialog = new PreferencesCenter(hooks)) dialog.ShowDialog(this);
            ApplyGlobalHotkey();
            if (_dash != null && !_dash.IsDisposed) _dash.Invalidate();
            Invalidate();
        }

        private void ResetTodayStats()
        {
            ResetTodayStats(this);
        }

        private void ResetTodayStats(IWin32Window owner)
        {
            DialogResult confirm = ThemeMessage.Show(owner,
                "确定要重置今日统计吗？\n只清空今天正在累计的键鼠计数，历史记录不变。",
                "重置今日统计", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;
            Store.RollDay(DateTime.Today);
            Store.Today = new DayRecord();
            Store.Today.Date = DateTime.Today;
            Store.History[DateTime.Today] = Store.Today;
            ActivityMonitor.Reset();
            LiveRate.Reset();
            _combos.Seed(Native.IsKeyDown);
            _dirtySave = true;
            _dirtyUI = true;
        }

        private void ResetAllStats()
        {
            ResetAllStats(this);
        }

        private void ResetAllStats(IWin32Window owner)
        {
            DialogResult r = ThemeMessage.Show(owner,
                "确定要清空全部统计吗？\n今日和历史数据都会归零，历史月明细文件也会删除；建议先导出备份。\n外设电量采样与历史不会清除，可在「按键排行 → 外设电量」查看。",
                "重置全部统计", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
            Store.ClearHistory();
            Store.Archives.Clear();
            Store.TrimMonthlyDetailFiles(DateTime.MaxValue);
            Store.Total = new Counters();
            Store.RollDay(DateTime.Today);
            MedalLedger.Clear();
            ActivityMonitor.Reset(); _mouseVectors.Reset(); DailySignal.Clear();
            Store.AllTimePeakApm = 0; LiveRate.Reset();
            _combos.Seed(Native.IsKeyDown);
            _dirtySave = true;
            _dirtyUI = true;
        }

        private void BuildTray()
        {
            _tray = new NotifyIcon();
            _tray.Icon = MakeIcon();
            _tray.Text = BuildFlavor.ProductName + " " + BuildInfo.Version;
            _tray.Visible = true;
            _tray.ContextMenuStrip = _menu;
            _tray.MouseDoubleClick += delegate { ToggleVisible(); };
            StartTrayWatch();
        }

        /// <summary>
        /// 登录瞬间 Explorer / 任务栏可能还没建好,Shell_NotifyIcon 会静默失败。
        /// 每 2 秒检查一次 shell 窗口,就绪后重新添加一次图标;60 秒后放弃。
        /// </summary>
        private void StartTrayWatch()
        {
            if (IsDisposed || Disposing) return;
            if (_trayTimer == null)
            {
                _trayTimer = new System.Windows.Forms.Timer();
                _trayTimer.Interval = 2000;
                _trayTimer.Tick += delegate
                {
                    if (EnsureTrayVisible()) { _trayTimer.Stop(); return; }
                    if (++_trayRetries >= 30) _trayTimer.Stop();
                };
            }
            _trayRetries = 0;
            _trayTimer.Start();
        }

        /// <summary>把托盘图标重新加一遍。返回 true 表示 shell 已就绪且本次已尝试。</summary>
        private bool EnsureTrayVisible()
        {
            if (_tray == null || IsDisposed || Disposing) return false;
            try
            {
                if (Native.GetShellWindow() == IntPtr.Zero) return false;
                // 先关再开:NotifyIcon 内部仍以为图标在时,单给 Visible=true 不会重发 NIM_ADD。
                _tray.Visible = false;
                _tray.Visible = true;
                return true;
            }
            catch (Exception) { return false; }
        }

        private void ToggleVisible()
        {
            if (_focusPillActive)
            {
                _focusPillManualHidden = true;
                _widgetVisibleBeforePill = false;
                HideFocusPill(false);
                _miShow.Text = "显示小组件";
                return;
            }
            if (Visible)
            {
                Hide();
                _miShow.Text = "显示小组件";
            }
            else
            {
                Show();
                _miShow.Text = "隐藏小组件";
            }
        }

        private void SetClickThrough(bool on)
        {
            _clickThrough = on;
            ResetHover();   // 穿透模式收不到鼠标消息,必须先把悬停清掉
            RecreateHandle();
        }

        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
        internal void RefreshTheme()
        {
            NikkiArt.SyncTheme();
            BackColor=ArtTheme.Current.Card;
            if(_tray!=null) { Icon previous=_tray.Icon;_tray.Icon=MakeIcon();if(previous!=null)previous.Dispose(); }
            if(_tip!=null) { _tip.BackColor=ArtTheme.Current.Card;_tip.ForeColor=ArtTheme.Current.Text; }
            Invalidate();
        }
        private static Icon _brandIcon;
        /// <summary>2.0.6:程序图标改为内嵌的 32 位多尺寸 ICO(奥日定制版同款 K 标)。
        /// 正式版嵌入 AppIcon 资源;清爽版没有资源,回退到 exe 自身的文件图标,最后才是旧的手绘图标。</summary>
        internal static Icon MakeIcon()
        {
            try
            {
                if (_brandIcon == null)
                {
                    using (Stream stream = typeof(StatsWidget).Assembly.GetManifestResourceStream("AppIcon"))
                        if (stream != null) _brandIcon = new Icon(stream, SystemInformation.SmallIconSize);
                }
                if (_brandIcon != null) return (Icon)_brandIcon.Clone();
            }
            catch { }
            try
            {
                Icon associated = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (associated != null) return associated;
            }
            catch { }
            return DrawnIcon();
        }
        private static Icon DrawnIcon()
        {
            try
            {
                using(Bitmap bmp = new Bitmap(32, 32))
                {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath p = RoundedPath(new Rectangle(1, 1, 30, 30), 8))
                    using (SolidBrush b = new SolidBrush(ArtTheme.Current.Accent))
                        g.FillPath(b, p);
                    using (SolidBrush w = new SolidBrush(Color.White))
                    {
                        if(ThemeArt.Dark)ThemeArt.Sticker(g,0,new RectangleF(3,3,26,26));
                        else if(NikkiArt.Active)NikkiArt.Star(g,16,16,11,Color.White);
                        else {
                        for (int r = 0; r < 3; r++)
                            for (int c = 0; c < 6; c++)
                                g.FillRectangle(w, 6 + c * 4, 7 + r * 4, 3, 3);
                        g.FillRectangle(w, 6, 21, 21, 3);
                        }
                    }
                }
                IntPtr handle=bmp.GetHicon();
                try { using(Icon icon=Icon.FromHandle(handle)) return (Icon)icon.Clone(); }
                finally { DestroyIcon(handle); }
                }
            }
            catch { return (Icon)SystemIcons.Application.Clone(); }
        }

        // ---------------------------------------------------------------- 定时 / 生命周期

        private int _artRevision;
        private long _lastTickStamp;
        private void OnTick(object sender, EventArgs e)
        {
            DrainHookPackets(4096);
            FlushShadowMove();
            long saveFailure = Store.SaveFailureVersion;
            if (saveFailure != _lastSaveFailureVersion)
            {
                _lastSaveFailureVersion = saveFailure;
                if (_tray != null && !string.IsNullOrEmpty(Store.LastSaveError))
                    _tray.ShowBalloonTip(8000, "本地保存失败", Store.LastSaveError, ToolTipIcon.Error);
            }
            int revision=System.Threading.Volatile.Read(ref ThemeImages.Revision);
            if(revision!=_artRevision)
            {
                _artRevision=revision;RefreshTheme();
                foreach(Form form in Application.OpenForms)if(form.Visible)form.Invalidate();
            }
            // UI 线程停顿探针:定时器每 250 ms 触发,间隔异常说明界面被阻塞。
            long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_lastTickStamp != 0)
            {
                double gap = (nowTicks - _lastTickStamp) / (double)System.Diagnostics.Stopwatch.Frequency;
                if (gap > 2.0) Program.LogStall("界面定时器停顿 " + _mode, gap);
            }
            _lastTickStamp = nowTicks;

            // 钩子体检:每 5 秒一次,被系统/安全软件摘掉后自己装回来,不用用户重启。
            try { HookHealth(); } catch (Exception error) { Program.LogFailure("钩子体检", error); }

            // 钩子耗时基线:每分钟写一行 P50/P99/最大,便于现场回归 LowLevelHooksTimeout。
            if (HookLatencyMonitor.Count > 0 &&
                HookWatchdog.Elapsed(Environment.TickCount, _lastLatencyLogTick) >= 60000)
            {
                _lastLatencyLogTick = Environment.TickCount;
                Program.LogEvent("钩子耗时 " + HookLatencyMonitor.Describe());
            }

            // 会话通知注册:登录瞬间可能失败;每 5 秒重试,成功后不再调用。
            if (!ActivityMonitor.NotificationsReady &&
                HookWatchdog.Elapsed(Environment.TickCount, _lastSessionRetry) >= 5000)
            {
                _lastSessionRetry = Environment.TickCount;
                if (ActivityMonitor.EnsureRegistered(Handle))
                    Program.LogEvent("会话通知注册成功(启动失败后重试)");
            }

            long previousTrend=LiveRate.TrendVersion;
            long previousApm = LiveRate.Apm;
            ActiveSession previousSession = ActivityMonitor.CurrentSession;
            LiveRate.Tick();
            CheckWellbeing();
            // 时间积分(活跃秒/空闲秒)只影响本窗口的计时显示,不算「可见数据版本变化」;
            // 否则静置时也会每秒整窗重绘 Dashboard。版本号只由真实输入/窗口切换递增。
            if (ActivityMonitor.Tick()) { _dirtyUI = true; _dirtySave = true; }
            UpdateFocusState(DateTime.Now);
            if (previousTrend != LiveRate.TrendVersion || previousApm != LiveRate.Apm || !object.ReferenceEquals(previousSession, ActivityMonitor.CurrentSession)) _dirtyUI = true;

            if (Store.Day != DateTime.Today)
            {
                Store.SaveAsync();   // 序列化已捕获昨天,滚动日期不会影响它
                Store.RollDay(DateTime.Today);
                StatsRevision.Bump();   // 跨日:今日卡片/排行全部换数据
                _dirtySave = true;
                _dirtyUI = true;
            }
            if (_dirtyUI)
            {
                _dirtyUI = false;
                Invalidate();
            }
            // 保存间隔决定磁盘写入量:每次保存都会重写整份历史(含 .bak)。
            // 30 秒意味着崩溃最多丢失 30 秒计数,写入量约为原来每 3 秒保存的十分之一。
            if (_dirtySave && (DateTime.Now - _lastSave).TotalSeconds >= SaveIntervalSeconds)
            {
                SaveNow(false);
            }
        }

        // ---------------------------------------------------------------- 心流护航

        private void UpdateFocusState(DateTime now)
        {
            _focusSnapshot = _focusMonitor.SampleLive();
            FocusBreakConfig config = _focusBreak.Config;
            if (config != null)
            {
                config.AfterMinutes = WellbeingSettings.FocusBreakAfterMinutes;
                config.IdleBufferSeconds = WellbeingSettings.FocusBreakIdleSeconds;
            }

            bool enabled = WellbeingSettings.FocusBreakEnabled;
            bool dnd = enabled && _focusBreak.Pending && FocusDnd.Active();
            FocusBreakStatus status = _focusBreak.Update(now, _focusSnapshot, dnd);
            if (enabled && status == FocusBreakStatus.Ready) ShowFocusBreakToast(now, _focusSnapshot);
            if (!enabled && _focusToast != null && _focusToast.Visible) _focusToast.HideToast();

            UpdateFocusPill();
        }

        private void UpdateFocusPill()
        {
            bool focus = _focusSnapshot != null
                && (_focusSnapshot.State == FlowState.Deep || _focusSnapshot.State == FlowState.Normal)
                && _focusSnapshot.FocusSeconds >= WellbeingSettings.FocusPillAfterMinutes * 60.0;
            if (!focus)
            {
                _focusPillManualHidden = false;
                if (_focusPillActive) HideFocusPill(true);
                return;
            }
            if (!WellbeingSettings.FocusPillEnabled)
            {
                _focusPillManualHidden = false;
                if (_focusPillActive) HideFocusPill(true);
                return;
            }
            if (_focusPillActive)
            {
                if (_focusPill != null) _focusPill.UpdateSnapshot(_focusSnapshot);
                return;
            }
            if (!Visible || _focusPillManualHidden) return;
            ShowFocusPill();
        }

        private void ShowFocusPill()
        {
            if (!Visible) return;
            if (_focusPill == null || _focusPill.IsDisposed)
            {
                _focusPill = new FocusPillForm(
                    delegate { OpenDashboard(); },
                    delegate { _focusPillManualHidden = true; HideFocusPill(true); });
            }
            _widgetVisibleBeforePill = true;
            _focusPill.ShowAt(Location, _focusSnapshot);
            _focusPillActive = true;
            Hide();
        }

        private void HideFocusPill(bool restoreWidget)
        {
            _focusPillActive = false;
            if (_focusPill != null && !_focusPill.IsDisposed)
            {
                if (restoreWidget && _widgetVisibleBeforePill) Location = _focusPill.Location;
                _focusPill.HidePill();
            }
            if (restoreWidget && _widgetVisibleBeforePill && !IsDisposed)
            {
                ClampWidgetToScreen();
                Show();
                _miShow.Text = "隐藏小组件";
            }
            _widgetVisibleBeforePill = false;
        }

        private void ShowFocusBreakToast(DateTime now, FocusSnapshot snapshot)
        {
            if (!WellbeingSettings.FocusBreakEnabled) return;
            if (_focusToast == null || _focusToast.IsDisposed)
            {
                _focusToast = new FocusBreakToast(
                    delegate { SnoozeFocusBreak(DateTime.Now); },
                    delegate { MuteFocusBreak(DateTime.Now); });
            }
            int minutes = snapshot == null ? 0 : (int)Math.Round(snapshot.FocusSeconds / 60.0);
            if (minutes <= 0) minutes = WellbeingSettings.FocusBreakAfterMinutes;
            _focusToast.ShowToast(minutes, snapshot == null ? "当前应用" : snapshot.MainAppName,
                Screen.FromControl(this).WorkingArea);
        }

        private void SnoozeFocusBreak(DateTime now)
        {
            _focusBreak.Snooze(now);
            WellbeingSettings.BreakSnoozeUntil = _focusBreak.SnoozeUntil;
            Store.SaveAsync();
            if (_focusToast != null) _focusToast.HideToast();
            UpdateFocusMenu();
        }

        private void MuteFocusBreak(DateTime now)
        {
            _focusBreak.MuteToday(now);
            WellbeingSettings.BreakMutedDay = _focusBreak.MutedDay;
            Store.SaveAsync();
            if (_focusToast != null) _focusToast.HideToast();
            UpdateFocusMenu();
        }

        private void UpdateFocusMenu()
        {
            if (_miFocusStatus == null) return;
            if (_focusSnapshot == null)
            {
                _miFocusStatus.Text = "当前：等待采样";
            }
            else
            {
                int minutes = (int)Math.Floor(Math.Max(0, _focusSnapshot.FocusSeconds) / 60.0);
                string text = "当前：" + FocusPillForm.StateName(_focusSnapshot.State) + " · " + minutes + "m";
                if (_focusBreak.Pending) text += " · 待休息";
                if (_focusBreak.IsSnoozed(DateTime.Now)) text += " · 已延后";
                if (_focusBreak.IsMuted(DateTime.Now)) text += " · 今日静音";
                _miFocusStatus.Text = text;
            }
            _miFocusSnooze.Enabled = WellbeingSettings.FocusBreakEnabled;
            _miFocusMute.Enabled = WellbeingSettings.FocusBreakEnabled;
        }

        // v3.0:SQLite 阴影双写接管高频事实,文本快照降频为「每日一次 + 退出时」,
        // 不再每 30 秒重写整份历史(旧注释见 OnTick)。
        private const int SaveIntervalSeconds = 86400;

        private void SaveNow(bool waitForDisk)
        {
            _lastSave = DateTime.Now;
            _dirtySave = false;
            Store.SaveAsync();
            if (waitForDisk) Store.Flush(3000);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel) return;
            PeripheralBattery.Stop();
            // 停止生产者并等待专属消息线程卸钩;Run finally 会先发布最后一个 Move。
            if (!_hookThread.Stop(3000)) Program.LogEvent("退出:钩子线程停止超时");
            // 示例页只暂存真实统计引用;退出时先还原,再处理进入预览前已采样的包。
            if (SampleData.Active) SampleData.Exit();
            while (_hookThread.Packets.PendingCount > 0) DrainHookPackets(65536);
            while (_deferredHookPackets.Count > 0) ProcessHookPacket(_deferredHookPackets.Dequeue());
            FlushShadowMove();
            long deadline = System.Diagnostics.Stopwatch.GetTimestamp() + 3 * System.Diagnostics.Stopwatch.Frequency;
            while (_shadowMovePending && System.Diagnostics.Stopwatch.GetTimestamp() < deadline)
            {
                ShadowPipeline.Flush(50);
                FlushShadowMove();
            }
            // 退出前把环形缓冲里剩下的样本落库,最多等 3 秒;文本快照也只在此后生成。
            ShadowPipeline.Flush(3000);
            SaveNow(true);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            KeyboardDeviceRegistry.ResolveCompleted = null;
            KeyboardDeviceRegistry.ClearPressed();
            MouseDeviceRegistry.ResolveCompleted = null;
            HoldTracker.DiscardPending();   // 退出时未抬起的按键不计入时长
            if(_hud!=null){_hud.Close();_hud.Dispose();}
            if (_focusPill != null) { _focusPill.Close(); _focusPill.Dispose(); _focusPill = null; }
            if (_focusToast != null) { _focusToast.Close(); _focusToast.Dispose(); _focusToast = null; }
            if (_dashWait != null) { try { _dashWait.Unregister(null); } catch { } }
            if (_displaySettingsHooked)
            {
                try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
                _displaySettingsHooked = false;
            }
            _hookThread.Dispose();
            ForegroundApp.StopSampler();
            if (HookLatencyMonitor.Count > 0) Program.LogEvent("钩子耗时(退出) " + HookLatencyMonitor.Describe());
            if (_storageTimer != null) { _storageTimer.Dispose(); _storageTimer = null; }
            if (_trayTimer != null) { _trayTimer.Stop(); _trayTimer.Dispose(); _trayTimer = null; }
            if (_timer != null) { _timer.Stop(); _timer.Dispose(); }
            if (_tray != null) { _tray.Visible = false; Icon icon=_tray.Icon;_tray.Dispose();if(icon!=null)icon.Dispose(); }
        }
    }
}




