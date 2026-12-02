using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace KeyMouseStats
{
    /// <summary>Small detached facts, captured on the owner/UI thread before worker evaluation.</summary>
    internal sealed class MedalDayFacts
    {
        internal DateTime Day;
        internal long Keys, Clicks, Left, Right, Wheel, Backspace, CopyPaste, Space, Saves, PeakApm;
        internal double Meters, ActiveSeconds;
        internal readonly long[] HourInputs = new long[24];
        internal int FirstHour = -1;
        // v3.5 扩容：全部来自已有逐日记录，不新增采集。
        internal long Side, Combos, DistinctKeys, ShortSessions;
        internal double HoldSeconds, IdleSeconds, NoonSeconds, LateSeconds, EarlySeconds;
        internal static MedalDayFacts Capture(DayRecord day)
        {
            MedalDayFacts f = new MedalDayFacts(); f.Day = day.Date.Date;
            f.Keys = Math.Max(0, day.Keys); f.Clicks = Math.Max(0, day.Clicks); f.Left = Math.Max(0, day.Left);
            f.Right = Math.Max(0, day.Right); f.Wheel = Math.Max(0, day.Wheel); f.PeakApm = Math.Max(0, day.PeakApm);
            f.Meters = Finite(day.MoveMeters); f.ActiveSeconds = Finite(day.ActiveSeconds);
            f.Backspace = Key(day, 8) + Key(day, 46); f.Space = Key(day, 32);
            f.CopyPaste = Combo(day, "ctrl_c") + Combo(day, "ctrl_v"); f.Saves = Combo(day, "ctrl_s");
            for (int h = 0; h < 24; h++)
            {
                f.HourInputs[h] = Math.Max(0, day.HourKeys[h]) + Math.Max(0, day.HourClicks[h]);
                if (f.FirstHour < 0 && f.HourInputs[h] > 0) f.FirstHour = h;
            }
            f.Side = Math.Max(0, day.Middle) + Math.Max(0, day.XButtons);
            f.HoldSeconds = Finite(day.HoldActiveSeconds); f.IdleSeconds = Finite(day.IdleSeconds);
            foreach (long value in day.ComboCounts.Values) f.Combos += Math.Max(0, value);
            f.DistinctKeys = Distinct(day.PhysicalKeys);
            if (f.DistinctKeys == 0) f.DistinctKeys = Distinct(day.KeyCounts);
            DateTime d0 = f.Day;
            foreach (ActiveSession s in day.Sessions)
            {
                if (s == null || s.End <= s.Start) continue;
                double seconds = Finite(s.Seconds);
                if (seconds >= 600 && seconds <= 2400) f.ShortSessions++;
                f.NoonSeconds += Overlap(s, d0.AddHours(12), d0.AddMinutes(13 * 60 + 30));
                f.LateSeconds += Overlap(s, d0.AddMinutes(23 * 60 + 30), d0.AddDays(1));
                f.EarlySeconds += Overlap(s, d0, d0.AddMinutes(30));
            }
            return f;
        }
        private static long Key(DayRecord d, int key) { long v; return d.KeyCounts.TryGetValue(key, out v) ? Math.Max(0, v) : 0; }
        private static long Combo(DayRecord d, string key) { long v; return d.ComboCounts.TryGetValue(key, out v) ? Math.Max(0, v) : 0; }
        private static long Distinct(Dictionary<int, long> counts)
        { long n = 0; foreach (long v in counts.Values) if (v > 0) n++; return n; }
        private static double Overlap(ActiveSession s, DateTime from, DateTime until)
        {
            DateTime a = s.Start > from ? s.Start : from, b = s.End < until ? s.End : until;
            return b > a ? (b - a).TotalSeconds : 0;
        }
        internal static double Finite(double value) { return double.IsNaN(value) || double.IsInfinity(value) ? 0 : Math.Max(0, value); }
    }

    internal sealed class MedalEvaluationInput
    {
        internal readonly List<MedalDayFacts> Days = new List<MedalDayFacts>();
        internal double TotalKeys, TotalLeft, TotalWheel, TotalMeters, PeakApm, ArchivedActiveHours;
        internal double TotalHoldHours, TotalSide, ArchivedCombos, ArchivedDays;
        internal bool HasMonthlyArchives;
        /// <summary>面板功能首次使用日期（秘境探索者）。键为 MedalExploration.Features。</summary>
        internal readonly Dictionary<string, DateTime> Exploration = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        internal static MedalEvaluationInput Capture()
        {
            MedalEvaluationInput input = new MedalEvaluationInput();
            foreach (DayRecord d in Store.SnapshotHistory()) if (d != null) input.Days.Add(MedalDayFacts.Capture(d));
            input.TotalKeys = Math.Max(0, Store.Total.Keys); input.TotalLeft = Math.Max(0, Store.Total.Left);
            input.TotalWheel = Math.Max(0, Store.Total.Wheel); input.TotalMeters = MedalDayFacts.Finite(Store.Total.MoveMeters);
            input.PeakApm = Math.Max(0, Store.AllTimePeakApm);
            input.TotalHoldHours = MedalDayFacts.Finite(Store.Total.HoldActiveSeconds) / 3600;
            input.TotalSide = Math.Max(0, Store.Total.Middle) + Math.Max(0, Store.Total.XButtons);
            foreach (MonthArchive archive in Store.Archives.Values)
            {
                if (archive == null) continue;
                input.HasMonthlyArchives = true;
                input.ArchivedActiveHours += MedalDayFacts.Finite(archive.ActiveSeconds) / 3600;
                input.ArchivedCombos += Math.Max(0, archive.Combos);
                input.ArchivedDays += Math.Max(0, archive.Days);
            }
            foreach (KeyValuePair<string, DateTime> seen in MedalExploration.Snapshot()) input.Exploration[seen.Key] = seen.Value;
            return input;
        }
    }

    internal sealed class MedalDeepSpan
    {
        internal readonly DateTime Start, End;
        internal MedalDeepSpan(DateTime start, DateTime end) { Start = start; End = end; }
    }

    internal sealed class MedalFlowHistory
    {
        internal readonly List<MedalDeepSpan> Deep = new List<MedalDeepSpan>();
        internal DateTime? NewYearInput = null;
        internal bool Available = false;
        internal string Status = "尚无分钟级专注记录";
    }

    /// <summary>Pure all-history settlement. No persistence, UI, hooks or clock reads.</summary>
    internal sealed class MedalEvaluationService
    {
        /// <summary>按日取最大值（峰值 / 连续天数 / 彩蛋）的指标；其余指标逐日累加。</summary>
        private static readonly bool[] MaximumMetric = BuildMaximum();
        private static bool[] BuildMaximum()
        {
            bool[] maximum = new bool[MedalCatalog.All.Length];
            foreach (int i in new[] { 1, 9, 10, 12, 20, 21, 22, 23, 27, 30, 31, 32, 34, 35, 39, 44, 46 }) maximum[i] = true;
            return maximum;
        }
        private static readonly ChineseLunisolarCalendar Lunar = new ChineseLunisolarCalendar();

        internal static bool IsNewYearInput(DateTime at)
        {
            return (at.Month == 12 && at.Day == 31 && at.TimeOfDay >= new TimeSpan(23, 55, 0))
                || (at.Month == 1 && at.Day == 1 && at.TimeOfDay <= new TimeSpan(0, 5, 0));
        }
        internal static bool IsSymmetricCount(long value)
        {
            if (value <= 0) return false;
            if (value % 10000 == 0) return true;
            if (value < 1000) return false;
            string s = value.ToString(CultureInfo.InvariantCulture);
            for (int i = 0, j = s.Length - 1; i < j; i++, j--) if (s[i] != s[j]) return false;
            return true;
        }

        /// <summary>
        /// 法定节日当天（现行《全国年节及纪念日放假办法》）：元旦、除夕至初三、清明、5/1–5/2、
        /// 端午、中秋、10/1–10/3。只认节日本身，不含调休与拼假；农历按 ChineseLunisolarCalendar。
        /// </summary>
        internal static bool IsStatutoryHoliday(DateTime day)
        {
            day = day.Date; int m = day.Month, d = day.Day;
            if (m == 1 && d == 1) return true;
            if (m == 5 && d <= 2) return true;
            if (m == 10 && d <= 3) return true;
            if (m == 4 && d == QingMingDay(day.Year)) return true;
            int month, date;
            if (LunarDate(day, out month, out date) && (month == 1 && date <= 3 || month == 5 && date == 5 || month == 8 && date == 15)) return true;
            return LunarDate(day.AddDays(1), out month, out date) && month == 1 && date == 1;   // 除夕
        }
        /// <summary>清明（寿星通式，1901–2099 误差为 0 天，范围外返回 -1）。</summary>
        internal static int QingMingDay(int year)
        {
            if (year < 1901 || year > 2099) return -1;
            int y = year % 100; double c = year >= 2000 ? 4.81 : 5.59;
            return (int)Math.Floor(y * 0.2422 + c) - y / 4;
        }
        /// <summary>农历月（剔除闰月，闰月返回 false）与日。</summary>
        private static bool LunarDate(DateTime day, out int month, out int date)
        {
            month = date = 0;
            if (day < Lunar.MinSupportedDateTime || day > Lunar.MaxSupportedDateTime) return false;
            int year = Lunar.GetYear(day), leap = Lunar.GetLeapMonth(year);
            month = Lunar.GetMonth(day); date = Lunar.GetDayOfMonth(day);
            if (leap > 0)
            {
                if (month == leap) return false;
                if (month > leap) month--;
            }
            return true;
        }

        private static DateTime? Earlier(DateTime? a, DateTime? b)
        { return !a.HasValue ? b : !b.HasValue ? a : a.Value <= b.Value ? a : b; }

        private static double[] At(SortedDictionary<DateTime, double[]> days, DateTime date)
        {
            double[] values; date = date.Date;
            if (!days.TryGetValue(date, out values)) { values = new double[MedalCatalog.All.Length]; days.Add(date, values); }
            return values;
        }
        private static void Add(Dictionary<DateTime, double> map, DateTime day, double value)
        { double old; map.TryGetValue(day.Date, out old); map[day.Date] = old + value; }
        private static double Get(Dictionary<DateTime, double> map, DateTime day)
        { double value; return map.TryGetValue(day.Date, out value) ? value : 0; }

        internal static MedalHallSnapshot Evaluate(MedalEvaluationInput input, HanziCollectionSnapshot hanzi,
            MedalFlowHistory flow, DateTime evaluatedAt)
        {
            return Evaluate(input, hanzi, flow, evaluatedAt, null);
        }

        internal static MedalHallSnapshot Evaluate(MedalEvaluationInput input, HanziCollectionSnapshot hanzi,
            MedalFlowHistory flow, DateTime evaluatedAt, MedalLedgerSnapshot ledger)
        {
            if (input == null) input = new MedalEvaluationInput();
            if (flow == null) flow = new MedalFlowHistory();
            int count = MedalCatalog.All.Length;
            SortedDictionary<DateTime, double[]> days = new SortedDictionary<DateTime, double[]>();
            SortedDictionary<DateTime, bool> activeDays = new SortedDictionary<DateTime, bool>();
            Dictionary<DateTime, double> active = new Dictionary<DateTime, double>(), inputs = new Dictionary<DateTime, double>();
            Dictionary<DateTime, double> late = new Dictionary<DateTime, double>(), early = new Dictionary<DateTime, double>();
            foreach (MedalDayFacts f in input.Days)
            {
                double[] d = At(days, f.Day);
                d[0] += f.Keys; d[1] = Math.Max(d[1], f.Keys); d[2] += f.Backspace; d[3] += f.CopyPaste;
                d[4] += f.Space; d[5] += f.Saves; d[6] += f.Left; d[7] += f.Wheel; d[8] += f.Meters;
                d[9] = Math.Max(d[9], f.PeakApm); d[11] += f.ActiveSeconds / 3600;
                if (f.Keys > 0 || f.Clicks > 0 || f.Wheel > 0 || f.Meters > 0 || f.ActiveSeconds > 0) activeDays[f.Day.Date] = true;
                if (f.HourInputs[2] + f.HourInputs[3] + f.HourInputs[4] >= 120) d[14] = 1;
                if (f.FirstHour >= 6 && f.FirstHour < 8) d[15] = 1;
                if ((f.Day.DayOfWeek == DayOfWeek.Saturday || f.Day.DayOfWeek == DayOfWeek.Sunday) && f.ActiveSeconds >= 21600) d[16] = 1;
                if (f.Clicks >= 500 && f.Right > f.Left) d[21] = 1;
                if (f.Clicks >= 1000 && f.Keys <= 20) d[22] = 1;
                if (IsSymmetricCount(f.Keys) || IsSymmetricCount(f.Clicks)) d[23] = 1;
                // ---- v3.5 扩容指标 ----
                d[24] += f.HoldSeconds / 3600; d[25] += f.Combos; d[27] = Math.Max(d[27], f.Wheel);
                if (f.Keys >= 8000 && f.Clicks >= 2000) d[28] = 1;
                double observed = f.ActiveSeconds + f.IdleSeconds;
                if (f.ShortSessions >= 6 && observed > 0 && f.IdleSeconds <= observed * .3) d[33] = 1;
                int lit = 0; long hourPeak = 0;
                for (int h = 0; h < 24; h++) { if (f.HourInputs[h] > 0) lit++; hourPeak = Math.Max(hourPeak, f.HourInputs[h]); }
                d[35] = Math.Max(d[35], hourPeak); d[39] = Math.Max(d[39], lit); d[37] += f.NoonSeconds / 3600;
                if (f.HourInputs[17] + f.HourInputs[18] >= 2000) d[38] = 1;
                if (f.HourInputs[9] >= 1500) d[42] = 1;
                d[44] = Math.Max(d[44], f.DistinctKeys); d[45] += f.Side;
                if (f.Clicks >= 300 && f.Left > 0 && f.Right > 0)
                    d[46] = Math.Max(d[46], 100.0 * Math.Min(f.Left, f.Right) / Math.Max(f.Left, f.Right));
                Add(active, f.Day, f.ActiveSeconds); Add(inputs, f.Day, f.Keys + f.Clicks);
                Add(late, f.Day, f.LateSeconds); Add(early, f.Day, f.EarlySeconds);
            }
            int streak = 0; DateTime last = DateTime.MinValue;
            foreach (DateTime day in activeDays.Keys)
            {
                streak = last != DateTime.MinValue && (day - last).TotalDays == 1 ? streak + 1 : 1;
                double[] d = At(days, day); d[12] = streak; d[29] = 1; last = day;
            }
            DerivedDays(days, active, inputs, late, early);
            DateTime? newYear = flow.NewYearInput;
            if (hanzi != null)
            {
                foreach (HanziAchievement entry in hanzi.Entries)
                    if (entry.Count > 0 && entry.FirstLit.HasValue)
                    {
                        double[] d = At(days, entry.FirstLit.Value); d[17]++;
                        if (entry.Volume == 4) d[18]++;
                    }
                foreach (HanziInputDay day in hanzi.InputDays)
                    if (day.Chars >= 500 && day.Candidates > 0 && day.FirstCandidates * 1.0 / day.Candidates >= .95)
                        At(days, day.Day)[19] = 1;
                foreach (HanziTextDay day in hanzi.TextDays)
                {
                    double[] d = At(days, day.Day);
                    d[26] += day.Chars; d[31] = Math.Max(d[31], day.PeakMinute); d[34] = Math.Max(d[34], day.LongestRun);
                    if (day.NightChars >= 300) d[43] = 1;
                }
                newYear = Earlier(newYear, hanzi.NewYearInput);
            }
            if (newYear.HasValue && IsNewYearInput(newYear.Value)) At(days, newYear.Value)[20] = 1;

            // Join genuinely adjacent Deep intervals, including midnight splits. Never substitute ActiveSession.
            List<MedalDeepSpan> spans = new List<MedalDeepSpan>(flow.Deep);
            spans.Sort(delegate(MedalDeepSpan a, MedalDeepSpan b) { return a.Start.CompareTo(b.Start); });
            List<MedalDeepSpan> merged = new List<MedalDeepSpan>();
            foreach (MedalDeepSpan s in spans)
            {
                if (s.End <= s.Start) continue;
                if (merged.Count > 0 && merged[merged.Count - 1].End >= s.Start)
                {
                    MedalDeepSpan previous = merged[merged.Count - 1];
                    merged[merged.Count - 1] = new MedalDeepSpan(previous.Start, s.End > previous.End ? s.End : previous.End);
                }
                else merged.Add(s);
            }
            DateTime?[] deepDates = new DateTime?[4];
            foreach (MedalDeepSpan s in merged)
            {
                double minutes = (s.End - s.Start).TotalMinutes;
                double[] d = At(days, s.End); d[10] = Math.Max(d[10], minutes);
                if (minutes >= 45) d[13]++;
                for (int t = 0; t < 4; t++)
                    if (minutes >= MedalCatalog.All[10].Thresholds[t])
                        deepDates[t] = Earlier(deepDates[t], s.Start.AddMinutes(MedalCatalog.All[10].Thresholds[t]).Date);
                // 单日深度专注累计：跨零点的段按自然日切开分别计入。
                for (DateTime cursor = s.Start; cursor < s.End; )
                {
                    DateTime next = cursor.Date.AddDays(1) < s.End ? cursor.Date.AddDays(1) : s.End;
                    At(days, cursor)[30] += (next - cursor).TotalMinutes; cursor = next;
                }
            }
            foreach (KeyValuePair<string, DateTime> seen in input.Exploration)
                if (MedalExploration.IsKnown(seen.Key)) At(days, seen.Value)[47]++;

            double[] metrics = new double[count]; DateTime?[][] dates = new DateTime?[count][];
            for (int i = 0; i < count; i++) dates[i] = new DateTime?[4];
            foreach (KeyValuePair<DateTime, double[]> day in days)
            {
                for (int i = 0; i < count; i++)
                {
                    metrics[i] = MaximumMetric[i] ? Math.Max(metrics[i], day.Value[i]) : metrics[i] + day.Value[i];
                    ProceduralMedalSpec spec = MedalCatalog.All[i];
                    if (spec.IsEgg)
                    {
                        if (metrics[i] > 0 && !dates[i][(int)spec.EggTier - 1].HasValue) dates[i][(int)spec.EggTier - 1] = day.Key;
                    }
                    else for (int t = 0; t < 4; t++)
                        if (!dates[i][t].HasValue && metrics[i] >= spec.Thresholds[t]) dates[i][t] = day.Key;
                }
            }
            dates[10] = deepDates;
            string[] evidence = new string[count];
            // All-time scalar counters survive pruning. They can unlock a tier, never invent its first date.
            ApplyUndatedTotal(0, input.TotalKeys, metrics, dates, evidence);
            ApplyUndatedTotal(6, input.TotalLeft, metrics, dates, evidence);
            ApplyUndatedTotal(7, input.TotalWheel, metrics, dates, evidence);
            ApplyUndatedTotal(8, input.TotalMeters, metrics, dates, evidence);
            ApplyUndatedTotal(9, input.PeakApm, metrics, dates, evidence);
            if (input.ArchivedActiveHours > 0) ApplyUndatedTotal(11, metrics[11] + input.ArchivedActiveHours, metrics, dates, evidence);
            ApplyUndatedTotal(24, input.TotalHoldHours, metrics, dates, evidence);
            if (input.ArchivedCombos > 0) ApplyUndatedTotal(25, metrics[25] + input.ArchivedCombos, metrics, dates, evidence);
            if (input.ArchivedDays > 0) ApplyUndatedTotal(29, metrics[29] + input.ArchivedDays, metrics, dates, evidence);
            ApplyUndatedTotal(45, input.TotalSide, metrics, dates, evidence);
            if (hanzi != null)
            {
                ApplyUndatedTotal(17, hanzi.Unlocked, metrics, dates, evidence);
                ApplyUndatedTotal(18, hanzi.Volumes[3].Unlocked, metrics, dates, evidence);
            }
            const string ArchiveNote = "已核对全部可用日记录；旧月汇总缺少逐日明细";
            if (input.HasMonthlyArchives)
                foreach (int i in new[] { 1, 2, 3, 4, 5, 12, 14, 15, 16, 21, 22, 23 }) evidence[i] = ArchiveNote;
            evidence[10] = evidence[13] = evidence[30] = flow.Status;
            evidence[14] = "高频标准：02:00–05:00 合计 ≥120 次击键或点击";
            evidence[15] = "按当日最早非零击键 / 点击小时桶判定";
            evidence[19] = hanzi == null ? "等待 Rime 全历史候选快照" : "完整候选样本按上屏次数计算首选率；旧三列不参与";
            evidence[20] = "仅使用输入突发 / 会话起点及 Rime 上屏时刻；小时桶不作证据";
            string rime = hanzi == null ? "等待 Rime 全历史上屏日志" : "按 Rime 全历史逐条上屏时刻计算";
            evidence[26] = evidence[31] = evidence[34] = evidence[43] = rime;
            evidence[32] = "高效日：有效时长 ≥1 小时且（击键 + 点击）/ 有效分钟 ≥40；缺记录日会中断连续";
            evidence[36] = "按活跃段起止时刻计算覆盖，跨零点的夜晚记在次日";
            evidence[40] = "对比前 7 个自然日的日均有效时长，无记录日按 0 计";
            evidence[41] = "元旦、除夕至初三、清明、劳动节、端午、中秋、国庆当天；不含调休";
            evidence[44] = "优先按物理扫描码统计，旧记录退回虚拟键码";
            evidence[47] = "仅记录面板功能的首次使用日期；升级前的浏览无法回溯";
            if (input.HasMonthlyArchives)
                foreach (int i in new[] { 27, 28, 32, 33, 35, 36, 37, 38, 39, 40, 41, 42, 44, 46 })
                    evidence[i] = string.IsNullOrEmpty(evidence[i]) ? ArchiveNote : evidence[i] + "；" + ArchiveNote;
            MedalLedger.ApplyTo(ledger, dates, metrics, MedalCatalog.All);
            MedalAchievement[] entries = new MedalAchievement[count];
            for (int i = 0; i < count; i++) entries[i] = new MedalAchievement(MedalCatalog.All[i], metrics[i], dates[i], evidence[i]);
            return new MedalHallSnapshot(entries, evaluatedAt);
        }

        /// <summary>需要跨日比较的指标：连续高效日、周一对比前一周、子夜跨零点、法定节日。</summary>
        private static void DerivedDays(SortedDictionary<DateTime, double[]> days, Dictionary<DateTime, double> active,
            Dictionary<DateTime, double> inputs, Dictionary<DateTime, double> late, Dictionary<DateTime, double> early)
        {
            List<DateTime> ordered = new List<DateTime>(active.Keys); ordered.Sort();
            int steady = 0; DateTime last = DateTime.MinValue;
            foreach (DateTime day in ordered)
            {
                double seconds = active[day], minutes = seconds / 60;
                bool efficient = seconds >= 3600 && Get(inputs, day) >= minutes * 40;
                steady = !efficient ? 0 : last != DateTime.MinValue && (day - last).TotalDays == 1 ? steady + 1 : 1;
                if (efficient) { At(days, day)[32] = steady; last = day; }
                if (seconds >= 1800 && IsStatutoryHoliday(day)) At(days, day)[41] = 1;
                if (day.DayOfWeek == DayOfWeek.Monday && seconds >= 3600)
                {
                    double week = 0; for (int back = 1; back <= 7; back++) week += Get(active, day.AddDays(-back));
                    if (seconds > week / 7) At(days, day)[40] = 1;
                }
            }
            foreach (KeyValuePair<DateTime, double> night in late)
                if (night.Value + Get(early, night.Key.AddDays(1)) >= 2700) At(days, night.Key.AddDays(1))[36] = 1;
        }

        private static void ApplyUndatedTotal(int index, double total, double[] values, DateTime?[][] dates, string[] evidence)
        {
            total = MedalDayFacts.Finite(total);
            if (total <= values[index] + .000001) return;
            values[index] = total;
            // The missing earlier contributions may have moved every crossing earlier, so preserve no false date.
            dates[index] = new DateTime?[4];
            evidence[index] = "全历史累计含已归档记录；首次达成日期缺少逐日证据";
        }
    }

    /// <summary>One worker owns this reader. Explicit read-only DB path, no semantic tagging or writes.</summary>
    internal sealed class MedalFlowHistoryReader
    {
        internal static string CurrentPath
        {
            get
            {
#if !CLEAN_EDITION
                return FlowBoard.DatabasePath;
#else
                return null;
#endif
            }
        }
#if !CLEAN_EDITION
        private string _path;
        private DateTime _created;
        private readonly Dictionary<string, CachedDay> _cache = new Dictionary<string, CachedDay>(StringComparer.Ordinal);
        private sealed class CachedDay
        {
            internal string Signature;
            internal readonly List<MedalDeepSpan> Spans = new List<MedalDeepSpan>();
            internal DateTime? NewYear;
        }
#endif
        internal MedalFlowHistory Read(string path, Func<bool> cancelled)
        {
            MedalFlowHistory result = new MedalFlowHistory();
#if !CLEAN_EDITION
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return result;
            DateTime created = File.GetCreationTimeUtc(path);
            if (_path != path || _created != created) { _cache.Clear(); _path = path; _created = created; }
            using (KmsDb db = KmsDb.OpenReader(path))
            {
                List<string[]> days = new List<string[]>();
                using (KmsStmt stmt = db.Prepare("SELECT day, COUNT(*), MAX(id), MAX(end_ts_ms), SUM(key_count), SUM(active_ms) FROM events_window_session GROUP BY day ORDER BY day;"))
                    while (stmt.Step()) days.Add(new[] { stmt.ColumnText(0), stmt.ColumnLong(1) + ":" + stmt.ColumnLong(2) + ":" + stmt.ColumnLong(3) + ":" + stmt.ColumnLong(4) + ":" + stmt.ColumnLong(5) });
                Dictionary<string, string> bursts = new Dictionary<string, string>(StringComparer.Ordinal);
                using (KmsStmt stmt = db.Prepare("SELECT day, COUNT(*), MAX(id), MAX(end_ts_ms), SUM(key_count) FROM events_input_burst GROUP BY day;"))
                    while (stmt.Step()) bursts[stmt.ColumnText(0)] = stmt.ColumnLong(1) + ":" + stmt.ColumnLong(2) + ":" + stmt.ColumnLong(3) + ":" + stmt.ColumnLong(4);
                HashSet<string> present = new HashSet<string>(StringComparer.Ordinal);
                foreach (string[] day in days) present.Add(day[0]);
                foreach (string day in bursts.Keys) if (present.Add(day)) days.Add(new[] { day, "" });
                foreach (string[] day in days)
                {
                    if (cancelled != null && cancelled()) throw new OperationCanceledException();
                    DateTime date;
                    if (!DateTime.TryParseExact(day[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) continue;
                    string burstSig; bursts.TryGetValue(day[0], out burstSig);
                    string signature = day[1] + "/" + burstSig;
                    CachedDay cached;
                    if (!_cache.TryGetValue(day[0], out cached) || cached.Signature != signature)
                    {
                        cached = new CachedDay(); cached.Signature = signature;
                        List<FlowSessionRow> sessions = db.ReadSessionsForDay(day[0]);
                        List<FlowBurstRow> input = db.ReadBurstsForDay(day[0]);
                        FlowReport report = FlowAnalyzer.Analyze(sessions, input, new FlowConfig());
                        foreach (FlowSegment segment in report.Segments)
                            if (segment.State == FlowState.Deep) cached.Spans.Add(new MedalDeepSpan(Local(segment.StartMs), Local(segment.EndMs)));
                        foreach (FlowBurstRow b in input)
                            if (b.KeyCount > 0) RecordNewYear(cached, Local(b.StartMs));
                        foreach (FlowSessionRow s in sessions)
                            if (s.InputCount > 0) RecordNewYear(cached, Local(s.StartMs));
                        _cache[day[0]] = cached;
                    }
                    result.Deep.AddRange(cached.Spans);
                    if (cached.NewYear.HasValue && (!result.NewYearInput.HasValue || cached.NewYear < result.NewYearInput)) result.NewYearInput = cached.NewYear;
                }
                List<string> removed = new List<string>();
                foreach (string day in _cache.Keys) if (!present.Contains(day)) removed.Add(day);
                foreach (string day in removed) _cache.Remove(day);
                result.Available = true; result.Status = "全历史分钟级心流 · " + days.Count + " 个记录日";
            }
#else
            result.Status = "当前版本没有分钟级心流证据，等待标准版专注记录";
#endif
            return result;
        }
#if !CLEAN_EDITION
        private static DateTime Local(long ms) { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime(); }
        private static void RecordNewYear(CachedDay day, DateTime at)
        { if (MedalEvaluationService.IsNewYearInput(at) && (!day.NewYear.HasValue || at < day.NewYear.Value)) day.NewYear = at; }
#endif
    }
}
