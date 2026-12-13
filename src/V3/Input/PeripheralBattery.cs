// Peripheral battery history. C# 5, shared by the full and clean editions.
// Hardware I/O runs in a disposable child process; input hooks only keep their existing counters.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace KeyMouseStats
{
    internal sealed class BatterySample
    {
        public long UtcMs;
        public int Level;
        public int Charging = -1; // unknown / no / yes
        public long Keys = -1, Clicks = -1;
        public double DistanceMeters = -1;
        public double Dpi = -1; // DPI used to convert this sample's distance; -1 when distance is unavailable.
        public string Binding = "";
        public bool BreakBefore;
        public BatterySample Copy() { return (BatterySample)MemberwiseClone(); }
    }

    internal sealed class BatteryDevice
    {
        public string Id = "", Name = "", Alias = "", Kind = "", Source = "";
        public string Container = "", Instance = "", KeyBinding = "", MouseBinding = "";
        public string Status = "等待读取";
        public bool Supported, Online, SharedReceiver;
        public int Vendor, Product;
        public BatterySample Last;
        public List<BatterySample> History = new List<BatterySample>();
        public string DisplayName { get { return string.IsNullOrEmpty(Alias) ? Name : Alias; } }
        public BatteryDevice Copy()
        {
            BatteryDevice d = (BatteryDevice)MemberwiseClone();
            d.History = new List<BatterySample>(History);
            return d;
        }
    }

    internal static class BatteryAnalysis
    {
        internal const int TimeAxis = 0, ClickAxis = 1, KeyAxis = 2, DistanceAxis = 3;
        internal static bool IsInputDevice(BatteryDevice d) { return d != null && (d.Kind == "mouse" || d.Kind == "keyboard"); }
        internal static bool SupportsAxis(BatteryDevice d, int axis)
        {
            return IsInputDevice(d) && (axis == TimeAxis || d.Kind == "mouse" && (axis == ClickAxis || axis == DistanceAxis)
                || d.Kind == "keyboard" && axis == KeyAxis);
        }
        internal const long MaxGapMs = 15 * 60 * 1000;
        // Distance is converted with the DPI in effect when the sample was taken, so a DPI
        // change makes the two sides of an interval incomparable. Clicks and keys are unaffected.
        internal static bool SameScale(BatterySample a, BatterySample b, int axis)
        { return axis != DistanceAxis || a.Dpi < 0 || b.Dpi < 0 || a.Dpi == b.Dpi; }
        internal static bool Continuous(BatterySample a, BatterySample b) { return Continuous(a, b, TimeAxis); }
        internal static bool Continuous(BatterySample a, BatterySample b, int axis)
        {
            return a != null && b != null && b.UtcMs > a.UtcMs && b.UtcMs - a.UtcMs <= MaxGapMs
                && a.Binding == b.Binding && !b.BreakBefore && SameScale(a, b, axis);
        }

        internal static double UsageValue(BatterySample p, int axis)
        { return axis == DistanceAxis ? p.DistanceMeters : axis == KeyAxis ? p.Keys : p.Clicks; }

        // A missed observation does not start a new battery cycle. Keep the measured
        // endpoints across sleep/restarts; Continuous still excludes those gaps from drain estimates.
        internal static List<BatterySample> UsageRows(List<BatterySample> rows, bool keyboard)
        { return UsageRows(rows, keyboard ? KeyAxis : ClickAxis); }
        internal static List<BatterySample> UsageRows(List<BatterySample> rows, int axis)
        {
            if (rows.Count == 0) return new List<BatterySample>();
            int start = rows.Count - 1;
            bool charging = rows[start].Charging == 1;
            while (start > 0)
            {
                BatterySample a = rows[start - 1], b = rows[start];
                double before = UsageValue(a, axis), after = UsageValue(b, axis);
                if (b.UtcMs <= a.UtcMs || a.Binding != b.Binding || before < 0 || after < before
                    || !SameScale(a, b, axis)
                    || (a.Charging == 1) != charging || (b.Charging == 1) != charging
                    || !charging && b.Level > a.Level + 1) break;
                start--;
            }
            List<BatterySample> result = rows.GetRange(start, rows.Count - start);
            result.RemoveAll(delegate(BatterySample p) { return UsageValue(p, axis) < 0; });
            return result;
        }

        // Same rule as UsageRows, without the counter checks: this is the battery segment the
        // device is in right now, and it is the only window a forecast may be drawn from.
        internal static List<BatterySample> CurrentCycle(List<BatterySample> rows)
        {
            if (rows.Count == 0) return new List<BatterySample>();
            int start = rows.Count - 1;
            bool charging = rows[start].Charging == 1;
            while (start > 0)
            {
                BatterySample a = rows[start - 1], b = rows[start];
                if (b.UtcMs <= a.UtcMs || a.Binding != b.Binding
                    || (a.Charging == 1) != charging || (b.Charging == 1) != charging
                    || !charging && b.Level > a.Level + 1) break;
                start--;
            }
            return rows.GetRange(start, rows.Count - start);
        }
        // Last moment the device was still seen charging before it went back on battery; -1 when
        // the retained history never caught a charge ending.
        internal static long LastChargeEndMs(List<BatterySample> rows)
        {
            for (int i = rows.Count - 1; i > 0; i--)
                if (rows[i].Charging != 1 && rows[i - 1].Charging == 1) return rows[i - 1].UtcMs;
            return -1;
        }

        // Only adjacent, continuously observed discharging intervals. Percentage points, not percent.
        // Levels are quantised, so a window ending mid-step can be off by a whole step; requiring
        // several observed steps keeps that edge error below a third of the measured drop.
        internal const int MinDrainSteps = 3;
        internal static double? DrainPerThousand(IList<BatterySample> rows, bool keyboard)
        { return DrainPerUnit(rows, keyboard ? KeyAxis : ClickAxis); }
        internal static double? DrainPerUnit(IList<BatterySample> rows, int axis)
        {
            double count = 0;
            double drop = 0;
            int steps = 0;
            for (int i = 1; i < rows.Count; i++)
            {
                BatterySample a = rows[i - 1], b = rows[i];
                if (!Continuous(a, b, axis) || a.Charging == 1 || b.Charging == 1 || b.Level > a.Level) continue;
                double x = UsageValue(a, axis), y = UsageValue(b, axis);
                if (x < 0 || y < x) continue;
                count += y - x;
                drop += a.Level - b.Level;
                if (a.Level != b.Level) steps++;
            }
            double unit = axis == DistanceAxis ? 100 : 1000;
            return count >= unit && steps >= MinDrainSteps ? (double?)(drop * unit / count) : null;
        }

        // The same observed intervals measured against wall-clock time instead of usage counters.
        // Standby and lighting drain never reach a usage-normalised rate, so this is the only
        // figure that describes how fast the battery actually goes down while we are watching.
        internal static void Discharge(IList<BatterySample> rows, out double hours, out double drop, out int steps)
        {
            hours = 0;
            drop = 0;
            steps = 0;
            for (int i = 1; i < rows.Count; i++)
            {
                BatterySample a = rows[i - 1], b = rows[i];
                if (!Continuous(a, b) || a.Charging == 1 || b.Charging == 1 || b.Level > a.Level) continue;
                hours += (b.UtcMs - a.UtcMs) / 3600000.0;
                drop += a.Level - b.Level;
                if (a.Level != b.Level) steps++;
            }
        }
        // A forecast multiplies the rate by hours the device has not lived yet, so the quantisation
        // guard alone is not enough: a few steps inside one hour say nothing about a week.
        internal const double MinForecastHours = 1;
        internal static double? ForecastRate(double hours, double drop, int steps)
        {
            return hours >= MinForecastHours && steps >= MinDrainSteps && drop > 0
                ? (double?)(drop / hours) : null;
        }

        internal static string Csv(BatteryDevice d, IList<BatterySample> rows)
        {
            bool keyboard = d.Kind == "keyboard";
            StringBuilder s = new StringBuilder("设备,时间(UTC),电量(%),充电状态," + (keyboard ? "累计击键" : "累计点击,累计移动距离(m),换算DPI") + ",计数关联,读取来源\r\n");
            foreach (BatterySample p in rows)
                s.Append(Quote(d.DisplayName)).Append(',').Append(Epoch.AddMilliseconds(p.UtcMs).ToString("O", CultureInfo.InvariantCulture))
                    .Append(',').Append(p.Level).Append(',').Append(p.Charging < 0 ? "未知" : p.Charging == 1 ? "充电中" : "未充电")
                    .Append(',').Append(keyboard ? p.Keys < 0 ? "" : p.Keys.ToString(CultureInfo.InvariantCulture)
                        : (p.Clicks < 0 ? "" : p.Clicks.ToString(CultureInfo.InvariantCulture)) + ","
                            + (p.DistanceMeters < 0 ? "" : p.DistanceMeters.ToString("R", CultureInfo.InvariantCulture)) + ","
                            + (p.Dpi < 0 ? "" : p.Dpi.ToString("R", CultureInfo.InvariantCulture)))
                    .Append(',').Append(Quote(p.Binding)).Append(',').Append(Quote(d.Source)).AppendLine();
            return s.ToString();
        }
        private static string Quote(string text)
        {
            text = text ?? "";
            if (text.Length > 0 && "=+-@".IndexOf(text[0]) >= 0) text = "'" + text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }
        internal static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        internal const int RetentionDays = 91;
        internal static long NowMs { get { return (DateTime.UtcNow.Ticks - Epoch.Ticks) / TimeSpan.TicksPerMillisecond; } }
    }

    internal sealed class BatteryHistoryStore
    {
        internal readonly Dictionary<string, BatteryDevice> Devices = new Dictionary<string, BatteryDevice>(StringComparer.Ordinal);
        private readonly string _root;
        private readonly bool _persist;
        private readonly HashSet<string> _sessionStarted = new HashSet<string>(StringComparer.Ordinal);
        internal string Error = "";
        internal BatteryHistoryStore(string dataRoot, bool persist)
            : this(dataRoot, persist, false) { }
        internal BatteryHistoryStore(string dataRoot, bool persist, bool skipLoad)
        {
            _root = Path.Combine(dataRoot, "battery");
            _persist = persist;
            if (!skipLoad) Load();
        }
        internal static string Enc(string s) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? "")); }
        internal static string Dec(string s) { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); }

        private void Load()
        {
            if (!Directory.Exists(_root)) return;
            string catalog = Path.Combine(_root, "devices-v1.txt");
            if (File.Exists(catalog))
            {
                foreach (string line in File.ReadLines(catalog))
                {
                    try
                    {
                        string[] p = line.Split('|');
                        if (p.Length != 12) continue;
                        BatteryDevice d = new BatteryDevice();
                        d.Id = Dec(p[0]); d.Name = Dec(p[1]); d.Alias = Dec(p[2]); d.Kind = p[3];
                        d.Source = Dec(p[4]); d.KeyBinding = Dec(p[5]); d.MouseBinding = Dec(p[6]);
                        d.Container = Dec(p[7]); d.Instance = Dec(p[8]); d.Vendor = int.Parse(p[9], CultureInfo.InvariantCulture);
                        d.Product = int.Parse(p[10], CultureInfo.InvariantCulture); d.SharedReceiver = p[11] == "1";
                        Devices[d.Id] = d;
                    }
                    catch (FormatException) { Error = "部分设备记录损坏，已跳过"; }
                    catch (OverflowException) { Error = "部分设备记录损坏，已跳过"; }
                }
            }
            long cutoff = BatteryAnalysis.NowMs - BatteryAnalysis.RetentionDays * 86400000L;
            string[] files = Directory.GetFiles(_root, "history-????-??.txt");
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string file in files)
            {
                string month = Path.GetFileNameWithoutExtension(file).Substring(8);
                DateTime date;
                if (!DateTime.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                    || date < DateTime.UtcNow.AddDays(-BatteryAnalysis.RetentionDays).AddMonths(-1)) continue;
                foreach (string line in File.ReadLines(file))
                {
                    string id; BatterySample sample;
                    if (!TryParse(line, out id, out sample)) { Error = "部分电量历史损坏，已跳过"; continue; }
                    BatteryDevice d;
                    if (!Devices.TryGetValue(id, out d)) continue;
                    if (d.Last == null || sample.UtcMs > d.Last.UtcMs) d.Last = sample;
                    if (sample.UtcMs >= cutoff) d.History.Add(sample);
                }
            }
            foreach (BatteryDevice d in Devices.Values)
            {
                d.History.Sort(delegate(BatterySample a, BatterySample b) { return a.UtcMs.CompareTo(b.UtcMs); });
                d.Status = d.Last == null ? "等待读取" : "上次读数 · 设备未连接";
            }
        }

        internal static string Serialize(string id, BatterySample p)
        {
            return Enc(id) + "|" + p.UtcMs.ToString(CultureInfo.InvariantCulture) + "|" + p.Level + "|" + p.Charging
                + "|" + p.Keys + "|" + p.Clicks + "|" + Enc(p.Binding) + "|" + (p.BreakBefore ? "1" : "0")
                + "|" + p.DistanceMeters.ToString("R", CultureInfo.InvariantCulture)
                + "|" + p.Dpi.ToString("R", CultureInfo.InvariantCulture);
        }
        internal static bool TryParse(string line, out string id, out BatterySample sample)
        {
            id = ""; sample = null;
            try
            {
                string[] a = line.Split('|');
                if (a.Length != 7 && a.Length != 8 && a.Length != 9 && a.Length != 10) return false;
                BatterySample p = new BatterySample();
                id = Dec(a[0]); p.UtcMs = long.Parse(a[1], CultureInfo.InvariantCulture);
                p.Level = int.Parse(a[2], CultureInfo.InvariantCulture); p.Charging = int.Parse(a[3], CultureInfo.InvariantCulture);
                p.Keys = long.Parse(a[4], CultureInfo.InvariantCulture); p.Clicks = long.Parse(a[5], CultureInfo.InvariantCulture); p.Binding = Dec(a[6]);
                p.BreakBefore = a.Length >= 8 && a[7] == "1";
                if (a.Length >= 9) p.DistanceMeters = double.Parse(a[8], CultureInfo.InvariantCulture);
                if (a.Length >= 10) p.Dpi = double.Parse(a[9], CultureInfo.InvariantCulture);
                if (id.Length == 0 || p.UtcMs < 0 || p.UtcMs > 253402300799999L || p.Level < 0 || p.Level > 100
                    || p.Charging < -1 || p.Charging > 1 || p.Keys < -1 || p.Clicks < -1
                    || double.IsNaN(p.DistanceMeters) || double.IsInfinity(p.DistanceMeters) || p.DistanceMeters < 0 && p.DistanceMeters != -1
                    || double.IsNaN(p.Dpi) || double.IsInfinity(p.Dpi) || p.Dpi <= 0 && p.Dpi != -1) return false;
                sample = p; return true;
            }
            catch (FormatException) { return false; }
            catch (OverflowException) { return false; }
        }

        internal bool Append(BatteryDevice d, BatterySample p)
        {
            BatterySample saved = d.History.Count == 0 ? null : d.History[d.History.Count - 1];
            bool first = !_sessionStarted.Contains(d.Id);
            BatterySample last = saved;
            p.BreakBefore |= first || !d.Online || saved != null && (p.Keys >= 0 && saved.Keys >= 0 && p.Keys < saved.Keys
                || p.Clicks >= 0 && saved.Clicks >= 0 && p.Clicks < saved.Clicks
                || p.DistanceMeters >= 0 && saved.DistanceMeters >= 0 && p.DistanceMeters < saved.DistanceMeters);
            bool changed = first || p.BreakBefore || last == null || p.Level != last.Level || p.Charging != last.Charging || p.Binding != last.Binding
                || p.Dpi != last.Dpi;
            d.Last = p;
            if (!changed && saved != null && p.UtcMs - saved.UtcMs < 300000) return false;
            if (saved != null && p.UtcMs <= saved.UtcMs) return false;
            // Save before publishing the point; a failed append is retried on the next poll.
            if (_persist)
            {
                Directory.CreateDirectory(_root);
                string file = Path.Combine(_root, "history-" + BatteryAnalysis.Epoch.AddMilliseconds(p.UtcMs).ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".txt");
                File.AppendAllText(file, Serialize(d.Id, p) + "\n", new UTF8Encoding(false));
            }
            d.History.Add(p);
            _sessionStarted.Add(d.Id);
            d.History.RemoveAll(delegate(BatterySample x) { return x.UtcMs < p.UtcMs - BatteryAnalysis.RetentionDays * 86400000L; });
            return true;
        }

        internal void SaveDevices()
        {
            if (!_persist) return;
            StringBuilder s = new StringBuilder();
            foreach (BatteryDevice d in Devices.Values)
                s.Append(Enc(d.Id)).Append('|').Append(Enc(d.Name)).Append('|').Append(Enc(d.Alias)).Append('|').Append(d.Kind)
                    .Append('|').Append(Enc(d.Source)).Append('|').Append(Enc(d.KeyBinding)).Append('|').Append(Enc(d.MouseBinding))
                    .Append('|').Append(Enc(d.Container)).Append('|').Append(Enc(d.Instance)).Append('|').Append(d.Vendor)
                    .Append('|').Append(d.Product).Append('|').Append(d.SharedReceiver ? "1" : "0").AppendLine();
            Directory.CreateDirectory(_root);
            string file = Path.Combine(_root, "devices-v1.txt"), temp = file + ".tmp";
            File.WriteAllText(temp, s.ToString(), new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }
    }

    internal static class PeripheralBattery
    {
        private static readonly object Gate = new object();
        private static BatteryHistoryStore _store;
        private static System.Threading.Timer _timer;
        private static int _busy;
        private static long _revision;
        private static string _root = "", _diagnosis = "尚未扫描";
        private static bool _stopped;
        private static volatile bool _started;
        private static Process _child;
        private static volatile bool _wakeWanted;
        private static int _wakeAt;
        internal static long Revision { get { return Interlocked.Read(ref _revision); } }
        internal static bool Busy { get { return Interlocked.CompareExchange(ref _busy, 0, 0) != 0; } }
        internal static string Diagnosis { get { lock (Gate) return _diagnosis; } }
        internal static int LowestLevel
        {
            get
            {
                lock (Gate)
                {
                    int lowest = 101;
                    if (_store != null) foreach (BatteryDevice d in _store.Devices.Values)
                        if (d.Online && d.Last != null) lowest = Math.Min(lowest, d.Last.Level);
                    return lowest;
                }
            }
        }

        internal static void Start()
        {
            // Persistence tests also arm saves. Only the product entry assembly may
            // launch itself as a hardware worker; a test entry would rerun its tests.
            System.Reflection.Assembly entry = System.Reflection.Assembly.GetEntryAssembly();
            if (!Store.PersistenceArmed || entry != typeof(PeripheralBattery).Assembly
                || entry.EntryPoint == null || entry.EntryPoint.DeclaringType != typeof(Program)) return;
            lock (Gate)
            {
                if (_timer != null) return;
                _stopped = false;
                EnsureStore();
                _timer = new System.Threading.Timer(delegate { Refresh(); }, null, 1500, 60000);
                _started = true;
            }
        }
        private static void EnsureStore()
        {
            if (_store != null && _root == Store.DataDirectory) return;
            _root = Store.DataDirectory;
            try { _store = new BatteryHistoryStore(_root, Store.CanPersist && !Store.LoadFailed); }
            catch (Exception ex) { _store = new BatteryHistoryStore("", false, true); _diagnosis = "电量历史读取失败：" + ex.Message; }
        }
        internal static List<BatteryDevice> Snapshot()
        {
            lock (Gate)
            {
                EnsureStore();
                List<BatteryDevice> rows = new List<BatteryDevice>();
                foreach (BatteryDevice d in _store.Devices.Values) if (BatteryAnalysis.IsInputDevice(d)) rows.Add(d.Copy());
                rows.Sort(delegate(BatteryDevice a, BatteryDevice b) { int c = b.Supported.CompareTo(a.Supported); return c != 0 ? c : string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCulture); });
                return rows;
            }
        }
        internal static void Refresh()
        {
            if (!_started || !Store.PersistenceArmed || SampleData.Active || _stopped || Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Scan(); }
                catch (Exception ex) { lock (Gate) _diagnosis = "电量扫描失败：" + ex.Message; }
                finally { Interlocked.Increment(ref _revision); Interlocked.Exchange(ref _busy, 0); }
            });
        }
        internal static void NoteActivity()
        {
            if (!_started || !_wakeWanted || !Store.PersistenceArmed || SampleData.Active) return;
            int now = Environment.TickCount, previous = Interlocked.CompareExchange(ref _wakeAt, 0, 0);
            if (unchecked((uint)(now - previous)) < 15000) return;
            if (Interlocked.CompareExchange(ref _wakeAt, now, previous) == previous) Refresh();
        }
        private static void Scan()
        {
            ProcessStartInfo info = new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath, "--battery-probe");
            info.UseShellExecute = false; info.CreateNoWindow = true; info.RedirectStandardOutput = true; info.RedirectStandardError = true;
            info.StandardOutputEncoding = Encoding.UTF8; info.StandardErrorEncoding = Encoding.UTF8;
            List<BatteryDevice> found = new List<BatteryDevice>();
            StringBuilder errors = new StringBuilder();
            using (Process child = new Process())
            {
                child.StartInfo = info;
                child.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    BatteryDevice d;
                    if (BatteryProbeWorker.TryDecode(e.Data, out d)) lock (found) found.Add(d);
                };
                child.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (string.IsNullOrEmpty(e.Data)) return;
                    lock (errors) if (errors.Length < 240) errors.Append(e.Data.Substring(0, Math.Min(e.Data.Length, 240 - errors.Length))).Append(' ');
                };
                lock (Gate) { if (_stopped) return; child.Start(); _child = child; }
                child.BeginOutputReadLine(); child.BeginErrorReadLine();
                bool completed = child.WaitForExit(40000);
                if (!completed) { try { child.Kill(); } catch (InvalidOperationException) { } }
                child.WaitForExit(); // drain the async stdout callbacks
                lock (Gate) { if (_child == child) _child = null; }
                lock (Gate)
                {
                    if (_stopped) return;
                    EnsureStore();
                    HashSet<string> current = new HashSet<string>();
                    foreach (BatteryDevice incoming in found) current.Add(incoming.Id);
                    foreach (BatteryDevice old in _store.Devices.Values)
                        if (!current.Contains(old.Id)) { old.Online = false; old.Status = "设备未连接 / 休眠"; }
                    foreach (BatteryDevice incoming in found) Commit(incoming);
                    _wakeWanted = false;
                    foreach (BatteryDevice d in _store.Devices.Values)
                        if (d.Supported && !d.Online) { _wakeWanted = true; break; }
                    _store.SaveDevices();
                    _diagnosis = !completed ? "部分设备读取超时，可稍后刷新" : child.ExitCode != 0
                        ? "设备读取失败：" + (errors.Length > 0 ? errors.ToString().Trim() : "读取进程异常，将自动重试")
                        : "每分钟自动读取 · 历史从启用后开始积累";
                    if (_store.Error.Length > 0) _diagnosis = _store.Error;
                }
            }
        }

        private static void Commit(BatteryDevice incoming)
        {
            if (!BatteryAnalysis.IsInputDevice(incoming)) return;
            BatteryDevice d;
            if (!_store.Devices.TryGetValue(incoming.Id, out d)) { d = incoming; _store.Devices[d.Id] = d; }
            bool wasOffline = !d.Online;
            d.Name = incoming.Name; d.Kind = incoming.Kind; d.Source = incoming.Source; d.Container = incoming.Container;
            d.Instance = incoming.Instance; d.Supported = incoming.Supported; d.Online = incoming.Online;
            d.Status = incoming.Status; d.Vendor = incoming.Vendor; d.Product = incoming.Product; d.SharedReceiver = incoming.SharedReceiver;
            if (incoming.Last == null) return;
            BatterySample p = incoming.Last.Copy();
            p.BreakBefore = wasOffline;
            // A container can contain a gaming mouse's synthetic keyboard. Only bind the declared kind.
            CaptureUsage(d, p);
            p.Binding = d.KeyBinding + ":" + d.MouseBinding;
            _store.Append(d, p);
        }

        private static long ResolveKeys(BatteryDevice d)
        {
            if (d.Kind != "keyboard") return -1;
            if (d.KeyBinding == "-") return -1;
            if (d.KeyBinding.Length > 0)
            {
                KeyboardProfile p = PeripheralWear.FindKeyboard(d.KeyBinding);
                return p == null || p.Legacy || p.Pending ? -1 : p.TotalKeyPresses;
            }
            if (d.Kind != "keyboard" || d.SharedReceiver) return -1;
            KeyboardProfile match = null;
            foreach (KeyboardProfile p in PeripheralWear.SnapshotKeyboards(false))
                if (!p.Legacy && !p.Pending && BatteryNative.SameContainer(p.InstanceKey, d.Container, d.Instance))
                { if (match != null) return -1; match = p; }
            if (match == null) return -1;
            d.KeyBinding = match.Id; return match.TotalKeyPresses;
        }
        private static MouseProfile ResolveMouse(BatteryDevice d)
        {
            if (d.Kind != "mouse" || d.MouseBinding == "-") return null;
            if (d.MouseBinding.Length > 0)
            {
                MouseProfile p = PeripheralMouseWear.Find(d.MouseBinding);
                return p == null || p.Legacy || p.Pending ? null : p;
            }
            if (d.SharedReceiver) return null;
            MouseProfile match = null;
            foreach (MouseProfile p in PeripheralMouseWear.SnapshotMice(false))
                if (!p.Legacy && !p.Pending && BatteryNative.SameContainer(p.InstanceKey, d.Container, d.Instance))
                { if (match != null) return null; match = p; }
            if (match == null) return null;
            d.MouseBinding = match.Id; return match;
        }
        internal static void CaptureUsage(BatteryDevice d, BatterySample p)
        {
            p.Keys = ResolveKeys(d); p.Clicks = -1; p.DistanceMeters = -1; p.Dpi = -1;
            MouseProfile mouse = ResolveMouse(d);
            if (mouse != null)
            {
                p.Clicks = mouse.TotalClicks;
                if (MouseDistance.ValidDpi(Store.MouseDpi)) { p.DistanceMeters = mouse.TotalMoveMeters; p.Dpi = Store.MouseDpi; }
            }
        }
        internal static void Bind(string id, string profile, bool keyboard)
        {
            lock (Gate)
            {
                EnsureStore(); BatteryDevice d;
                if (!_store.Devices.TryGetValue(id, out d)) return;
                if (keyboard ? d.Kind != "keyboard" : d.Kind != "mouse") return;
                if (keyboard) d.KeyBinding = profile ?? ""; else d.MouseBinding = profile ?? "";
                try { _store.SaveDevices(); } catch (Exception ex) { _diagnosis = "关联保存失败：" + ex.Message; }
                Interlocked.Increment(ref _revision);
            }
            Refresh();
        }
        internal static void Stop()
        {
            lock (Gate)
            {
                _stopped = true;
                _started = false;
                if (_timer != null) { _timer.Dispose(); _timer = null; }
                if (_child != null) { try { _child.Kill(); } catch (InvalidOperationException) { } _child = null; }
            }
        }
        internal static void InvalidateBindingsForSampleMode()
        {
            lock (Gate)
            {
                if (_store == null) return;
                foreach (BatteryDevice d in _store.Devices.Values) d.Online = false;
            }
        }
    }
}
