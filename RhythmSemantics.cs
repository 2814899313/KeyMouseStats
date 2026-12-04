// ============================================================================
//  KeyMouseStats v3 · RhythmSemantics.cs
//
//  时间洞察 · 单日时间轴的纯表现层语义。
//  只把已有 ActiveSession 列表、观测空闲列表和当前时刻映射成四种显示状态：
//    Active / ObservedIdle / Unrecorded / Future。
//
//  这里不写数据库、不改统计模型、不补造观测区间。
//  Unrecorded 只表示“在已发生时间里没有可定位的活跃/空闲区间”，
//  不能被解释为离开、休息、锁屏、关机或睡眠。
// ============================================================================

using System;
using System.Collections.Generic;

namespace KeyMouseStats
{
    internal enum RhythmIntervalKind
    {
        Active = 0,
        ObservedIdle = 1,
        Unrecorded = 2,
        Future = 3
    }

    internal enum RhythmSelectionSource
    {
        None = 0,
        Timeline = 1,
        SessionRow = 2,
        GapRow = 3,
        FlowCursor = 4,
        Keyboard = 5
    }

    /// <summary>一段只用于显示/命中/联动的半开区间 [StartSecond, EndSecond)。</summary>
    internal sealed class RhythmInterval
    {
        public DateTime Date;
        public double StartSecond;
        public double EndSecond;
        public RhythmIntervalKind Kind;
        /// <summary>active / idle / gap / future；仅用于诊断和稳定重绑定。</summary>
        public string SourceKey = "";
        /// <summary>原始记录的开始 ticks；活跃/空闲记录被重新创建后仍能按开始时间重绑定。</summary>
        public long AnchorTicks;
        public bool Anomaly;

        internal double Seconds
        {
            get { return EndSecond > StartSecond ? EndSecond - StartSecond : 0; }
        }

        internal bool Contains(double second)
        {
            return second >= StartSecond && second < EndSecond;
        }

        internal bool SameTarget(RhythmInterval other)
        {
            if (other == null) return false;
            return Date.Date == other.Date.Date
                && Kind == other.Kind
                && Math.Abs(StartSecond - other.StartSecond) < 0.01
                && Math.Abs(EndSecond - other.EndSecond) < 0.01;
        }

        internal string Key
        {
            get
            {
                return ((int)Kind).ToString() + ":"
                    + ((long)Math.Round(StartSecond * 1000)).ToString() + ":"
                    + ((long)Math.Round(EndSecond * 1000)).ToString() + ":"
                    + AnchorTicks.ToString();
            }
        }
    }

    /// <summary>页面级选择状态；Date + Kind + AnchorTicks/StartSecond 是稳定身份，不使用列表下标。</summary>
    internal sealed class RhythmSelection
    {
        public DateTime Date = DateTime.MinValue;
        public double StartSecond;
        public double EndSecond;
        public RhythmIntervalKind Kind;
        public RhythmSelectionSource Source;
        public long AnchorTicks;

        internal bool HasValue
        {
            get { return Date != DateTime.MinValue && EndSecond > StartSecond; }
        }

        internal void Clear()
        {
            Date = DateTime.MinValue;
            StartSecond = 0;
            EndSecond = 0;
            Kind = RhythmIntervalKind.Active;
            Source = RhythmSelectionSource.None;
            AnchorTicks = 0;
        }

        internal void Bind(RhythmInterval interval, RhythmSelectionSource source)
        {
            if (interval == null) { Clear(); return; }
            Date = interval.Date.Date;
            StartSecond = interval.StartSecond;
            EndSecond = interval.EndSecond;
            Kind = interval.Kind;
            Source = source;
            AnchorTicks = interval.AnchorTicks;
        }

        internal bool SameTarget(RhythmInterval interval)
        {
            if (!HasValue || interval == null) return false;
            return Date.Date == interval.Date.Date
                && Kind == interval.Kind
                && ((AnchorTicks > 0 && AnchorTicks == interval.AnchorTicks)
                    || Math.Abs(StartSecond - interval.StartSecond) < 0.01);
        }
    }

    internal static class RhythmSemantics
    {
        internal static RhythmDaySemantics Build(DateTime day, IList<ActiveSession> active,
            IList<ActiveSession> idle, DateTime now)
        {
            return RhythmDaySemantics.Build(day, active, idle, now);
        }
    }

    /// <summary>一天的四态区间快照。所有区间都裁剪到 [0, 86400]，使用双精度秒。</summary>
    internal sealed class RhythmDaySemantics
    {
        internal const double DaySeconds = 86400.0;

        public DateTime Day;
        public DateTime Now;
        public double ObservedEndSecond;
        public List<RhythmInterval> Intervals = new List<RhythmInterval>();
        public List<string> Anomalies = new List<string>();

        internal static RhythmDaySemantics Build(DateTime day, IList<ActiveSession> active,
            IList<ActiveSession> idle, DateTime now)
        {
            RhythmDaySemantics result = new RhythmDaySemantics();
            DateTime date = day.Date;
            result.Day = date;
            result.Now = now;
            bool today = date == now.Date;
            bool futureDay = date > now.Date;
            double observedEnd = today
                ? Math.Max(0.0, Math.Min(DaySeconds, (now - date).TotalSeconds))
                : futureDay ? 0.0 : DaySeconds;
            if (today && observedEnd < 0.0) observedEnd = 0.0;
            result.ObservedEndSecond = observedEnd;

            List<RhythmInterval> raw = new List<RhythmInterval>();
            AddSessions(result, raw, active, RhythmIntervalKind.Active, "active", date, observedEnd, today, futureDay);
            AddSessions(result, raw, idle, RhythmIntervalKind.ObservedIdle, "idle", date, observedEnd, today, futureDay);

            raw.Sort(delegate(RhythmInterval a, RhythmInterval b)
            {
                int start = a.StartSecond.CompareTo(b.StartSecond);
                if (start != 0) return start;
                return a.EndSecond.CompareTo(b.EndSecond);
            });
            RecordOverlaps(result, raw);

            // Unrecorded 只填补已发生时间里未被任何 active/idle 覆盖的部分。
            double cursor = 0.0;
            for (int i = 0; i < raw.Count; i++)
            {
                RhythmInterval interval = raw[i];
                if (interval.StartSecond > cursor + 0.001)
                    result.Intervals.Add(Make(date, cursor, interval.StartSecond, RhythmIntervalKind.Unrecorded, "gap", 0));
                if (interval.EndSecond > cursor) cursor = interval.EndSecond;
            }
            if (cursor < observedEnd - 0.001)
                result.Intervals.Add(Make(date, cursor, observedEnd, RhythmIntervalKind.Unrecorded, "gap", 0));

            // 今天当前时刻之后是 Future；历史日期没有 Future。
            if (today && observedEnd < DaySeconds - 0.001)
                result.Intervals.Add(Make(date, observedEnd, DaySeconds, RhythmIntervalKind.Future, "future", 0));
            else if (futureDay)
                result.Intervals.Add(Make(date, 0, DaySeconds, RhythmIntervalKind.Future, "future", 0));

            for (int i = 0; i < raw.Count; i++) result.Intervals.Add(raw[i]);
            result.Intervals.Sort(delegate(RhythmInterval a, RhythmInterval b)
            {
                int start = a.StartSecond.CompareTo(b.StartSecond);
                if (start != 0) return start;
                return KindPriority(a.Kind).CompareTo(KindPriority(b.Kind));
            });
            return result;
        }

        private static void AddSessions(RhythmDaySemantics result, List<RhythmInterval> target,
            IList<ActiveSession> sessions, RhythmIntervalKind kind, string source,
            DateTime date, double observedEnd, bool today, bool futureDay)
        {
            if (sessions == null) return;
            for (int i = 0; i < sessions.Count; i++)
            {
                ActiveSession session = sessions[i];
                if (session == null) continue;
                double from = (session.Start - date).TotalSeconds;
                double to = (session.End - date).TotalSeconds;
                if (to <= from)
                {
                    result.Anomalies.Add(source + " 非正区间 " + session.Start.ToString("HH:mm:ss")
                        + "–" + session.End.ToString("HH:mm:ss"));
                    continue;
                }
                bool clipped = false;
                if (from < 0.0) { from = 0.0; clipped = true; }
                if (to > DaySeconds) { to = DaySeconds; clipped = true; }
                if (today && to > observedEnd)
                {
                    // 当前会话可能正在实时延长；超出“现在”的部分不进入已发生区间，但留下诊断。
                    to = observedEnd;
                    clipped = true;
                    result.Anomalies.Add(source + " 记录越过当前时刻 " + session.Start.ToString("HH:mm:ss")
                        + "–" + session.End.ToString("HH:mm:ss"));
                }
                if (futureDay)
                {
                    result.Anomalies.Add(source + " 未来日期记录 " + session.Start.ToString("HH:mm:ss")
                        + "–" + session.End.ToString("HH:mm:ss"));
                    continue;
                }
                if (to <= from + 0.001)
                {
                    if (clipped)
                        result.Anomalies.Add(source + " 裁剪后为空 " + session.Start.ToString("HH:mm:ss")
                            + "–" + session.End.ToString("HH:mm:ss"));
                    continue;
                }
                RhythmInterval interval = Make(date, from, to, kind, source, session.Start.Ticks);
                interval.Anomaly = clipped;
                target.Add(interval);
                if (clipped)
                    result.Anomalies.Add(source + " 越界已裁剪 " + session.Start.ToString("HH:mm:ss")
                        + "–" + session.End.ToString("HH:mm:ss"));
            }
        }

        private static RhythmInterval Make(DateTime date, double start, double end,
            RhythmIntervalKind kind, string source, long anchorTicks)
        {
            RhythmInterval interval = new RhythmInterval();
            interval.Date = date;
            interval.StartSecond = start;
            interval.EndSecond = end;
            interval.Kind = kind;
            interval.SourceKey = source;
            interval.AnchorTicks = anchorTicks;
            return interval;
        }

        private static void RecordOverlaps(RhythmDaySemantics result, List<RhythmInterval> raw)
        {
            double coveredUntil = -1.0;
            for (int i = 0; i < raw.Count; i++)
            {
                RhythmInterval interval = raw[i];
                if (interval.StartSecond < coveredUntil - 0.001)
                {
                    result.Anomalies.Add("重叠区间 " + interval.SourceKey + " "
                        + interval.StartSecond.ToString("0.###") + "–"
                        + interval.EndSecond.ToString("0.###"));
                    interval.Anomaly = true;
                }
                if (interval.EndSecond > coveredUntil) coveredUntil = interval.EndSecond;
            }
        }

        /// <summary>某一真实时刻的确定性语义：活跃优先于空闲，Future/Unrecorded 只覆盖未发生/未记录部分。</summary>
        public RhythmInterval At(double second)
        {
            RhythmInterval best = null;
            for (int i = 0; i < Intervals.Count; i++)
            {
                RhythmInterval interval = Intervals[i];
                if (!interval.Contains(second)) continue;
                if (best == null || KindPriority(interval.Kind) > KindPriority(best.Kind)
                    || (KindPriority(interval.Kind) == KindPriority(best.Kind)
                        && interval.StartSecond < best.StartSecond))
                    best = interval;
            }
            return best;
        }

        /// <summary>
        /// 真实时间优先的命中：先找包含该秒的区间；若落在一个很窄的未记录缝隙里，
        /// 才在 2px 对应的秒数内吸附到相邻活跃/空闲区间。绝不把最小绘制宽度当成统计时长。
        /// </summary>
        public RhythmInterval Hit(double second, double secondsPerPixel)
        {
            RhythmInterval exact = At(second);
            if (exact == null || exact.Kind == RhythmIntervalKind.Active
                || exact.Kind == RhythmIntervalKind.ObservedIdle)
                return exact;
            if (exact.Kind != RhythmIntervalKind.Unrecorded) return exact;
            double tolerance = Math.Max(0.0, secondsPerPixel) * 2.0;
            RhythmInterval near = Nearest(second, RhythmIntervalKind.Active, tolerance);
            RhythmInterval idle = Nearest(second, RhythmIntervalKind.ObservedIdle, tolerance);
            if (near == null && idle == null) return exact;
            if (near == null) return idle;
            if (idle == null) return near;
            return Distance(second, near) <= Distance(second, idle) ? near : idle;
        }

        public RhythmInterval Nearest(double second, RhythmIntervalKind kind, double maxDistance)
        {
            RhythmInterval best = null;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < Intervals.Count; i++)
            {
                RhythmInterval interval = Intervals[i];
                if (interval.Kind != kind) continue;
                double distance = Distance(second, interval);
                if (distance > maxDistance) continue;
                if (distance < bestDistance - 0.0001
                    || (Math.Abs(distance - bestDistance) <= 0.0001
                        && (best == null || interval.StartSecond < best.StartSecond)))
                {
                    best = interval;
                    bestDistance = distance;
                }
            }
            return best;
        }

        /// <summary>按 Date + Kind + AnchorTicks/Start 重新绑定；记录消失时返回 null，由调用方清除选择。</summary>
        public RhythmInterval Find(RhythmSelection selection)
        {
            if (selection == null || !selection.HasValue || selection.Date.Date != Day.Date) return null;
            // Future 的起点每过一秒都会向 24:00 移动；它仍代表“今天剩余时间”，
            // 不能因为起点变化就丢失选择。全天只有一个 Future 段。
            if (selection.Kind == RhythmIntervalKind.Future)
            {
                for (int i = 0; i < Intervals.Count; i++)
                    if (Intervals[i].Kind == RhythmIntervalKind.Future) return Intervals[i];
            }
            RhythmInterval byStart = null;
            for (int i = 0; i < Intervals.Count; i++)
            {
                RhythmInterval interval = Intervals[i];
                if (interval.Kind != selection.Kind) continue;
                if (selection.AnchorTicks > 0 && interval.AnchorTicks == selection.AnchorTicks)
                    return interval;
                if (byStart == null && Math.Abs(interval.StartSecond - selection.StartSecond) < 0.01)
                    byStart = interval;
            }
            return byStart;
        }

        public RhythmInterval FindByAnchor(RhythmIntervalKind kind, long anchorTicks)
        {
            if (anchorTicks <= 0) return null;
            for (int i = 0; i < Intervals.Count; i++)
            {
                RhythmInterval interval = Intervals[i];
                if (interval.Kind == kind && interval.AnchorTicks == anchorTicks) return interval;
            }
            return null;
        }

        private static double Distance(double second, RhythmInterval interval)
        {
            if (second < interval.StartSecond) return interval.StartSecond - second;
            if (second >= interval.EndSecond) return second - interval.EndSecond;
            return 0.0;
        }

        internal static int KindPriority(RhythmIntervalKind kind)
        {
            if (kind == RhythmIntervalKind.Active) return 4;
            if (kind == RhythmIntervalKind.ObservedIdle) return 3;
            if (kind == RhythmIntervalKind.Unrecorded) return 2;
            return 1;
        }
    }
}
