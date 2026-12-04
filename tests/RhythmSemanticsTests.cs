using System;
using System.Collections.Generic;
using KeyMouseStats;

/// <summary>时间洞察 Phase 2 四态区间/选择的纯逻辑回归；不依赖 Graphics、窗体或数据库。</summary>
internal static class RhythmSemanticsTests
{
    private static int _checks;

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _checks++;
    }

    private static void Near(double actual, double expected, double tolerance, string message)
    {
        Check(Math.Abs(actual - expected) <= tolerance,
            message + "（期望 " + expected.ToString("0.###") + "，实际 " + actual.ToString("0.###") + "）");
    }

    private static ActiveSession Session(DateTime day, int sh, int sm, int eh, int em)
    {
        ActiveSession session = new ActiveSession();
        session.Start = day.AddHours(sh).AddMinutes(sm);
        session.End = day.AddHours(eh).AddMinutes(em);
        session.Seconds = (session.End - session.Start).TotalSeconds;
        return session;
    }

    private static RhythmInterval Find(RhythmDaySemantics day, RhythmIntervalKind kind, double start)
    {
        for (int i = 0; i < day.Intervals.Count; i++)
        {
            RhythmInterval interval = day.Intervals[i];
            if (interval.Kind == kind && Math.Abs(interval.StartSecond - start) < 0.01) return interval;
        }
        return null;
    }

    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("RhythmSemanticsTests", Run);
    }

    private static void Run()
    {
        DateTime today = new DateTime(2026, 12, 3);
        DateTime now = today.AddHours(18);
        List<ActiveSession> active = new List<ActiveSession>();
        List<ActiveSession> idle = new List<ActiveSession>();
        active.Add(Session(today, 9, 0, 10, 0));
        idle.Add(Session(today, 11, 0, 12, 0));

        RhythmDaySemantics day = RhythmDaySemantics.Build(today, active, idle, now);
        Check(day.Intervals.Count == 6, "四态区间完整覆盖一天（6 段）");
        Check(Find(day, RhythmIntervalKind.Unrecorded, 0) != null, "00:00–09:00 为无区间记录");
        Check(Find(day, RhythmIntervalKind.Active, 9 * 3600) != null, "09:00–10:00 为活跃");
        Check(Find(day, RhythmIntervalKind.Unrecorded, 10 * 3600) != null, "10:00–11:00 为无区间记录");
        Check(Find(day, RhythmIntervalKind.ObservedIdle, 11 * 3600) != null, "11:00–12:00 为观测空闲");
        Check(Find(day, RhythmIntervalKind.Unrecorded, 12 * 3600) != null, "12:00–18:00 为无区间记录");
        Check(Find(day, RhythmIntervalKind.Future, 18 * 3600) != null, "18:00–24:00 为尚未发生");
        Check(day.At(9.5 * 3600).Kind == RhythmIntervalKind.Active, "活跃时刻命中 Active");
        Check(day.At(11.5 * 3600).Kind == RhythmIntervalKind.ObservedIdle, "空闲时刻命中 ObservedIdle");
        Check(day.At(18.5 * 3600).Kind == RhythmIntervalKind.Future, "未来时刻命中 Future");
        Near(day.Intervals[0].StartSecond, 0, 0.001, "区间从 0 开始");
        Near(day.Intervals[day.Intervals.Count - 1].EndSecond, 86400, 0.001, "区间到 24:00 结束");

        RhythmDaySemantics historical = RhythmDaySemantics.Build(today.AddDays(-1), null, null, now);
        Check(historical.Intervals.Count == 1 && historical.Intervals[0].Kind == RhythmIntervalKind.Unrecorded,
            "历史无数据日不产生 Future，整天是无区间记录");
        Check(historical.Anomalies.Count == 0, "空历史日不伪造异常");

        RhythmDaySemantics aggregate = RhythmDaySemantics.Build(today, null, null, today.AddHours(12));
        Check(Find(aggregate, RhythmIntervalKind.Unrecorded, 0) != null, "有累计统计但无区间时仍显示无区间记录");
        Check(Find(aggregate, RhythmIntervalKind.Future, 12 * 3600) != null, "今天 12:00 后为 Future");

        List<ActiveSession> overlapActive = new List<ActiveSession>();
        overlapActive.Add(Session(today, 9, 0, 11, 0));
        List<ActiveSession> overlapIdle = new List<ActiveSession>();
        overlapIdle.Add(Session(today, 10, 0, 12, 0));
        RhythmDaySemantics overlap = RhythmDaySemantics.Build(today, overlapActive, overlapIdle, today.AddHours(18));
        Check(overlap.At(10.5 * 3600).Kind == RhythmIntervalKind.Active, "重叠时活跃优先");
        Check(overlap.Anomalies.Count > 0, "重叠区间必须记录异常诊断");
        Check(overlap.Intervals.Exists(delegate(RhythmInterval i) { return i.Kind == RhythmIntervalKind.ObservedIdle; }),
            "重叠异常不能静默丢弃空闲记录");

        List<ActiveSession> outside = new List<ActiveSession>();
        ActiveSession crossing = new ActiveSession();
        crossing.Start = today.AddDays(-1).AddHours(23).AddMinutes(30);
        crossing.End = today.AddMinutes(30);
        crossing.Seconds = (crossing.End - crossing.Start).TotalSeconds;
        outside.Add(crossing);
        outside.Add(Session(today, 20, 0, 22, 0));
        RhythmDaySemantics clipped = RhythmDaySemantics.Build(today, outside, null, now);
        Check(Find(clipped, RhythmIntervalKind.Active, 0) != null, "跨午夜记录裁剪到当天");
        Near(Find(clipped, RhythmIntervalKind.Active, 0).EndSecond, 1800, 0.01, "跨午夜只保留当天 30 分钟");
        Check(clipped.Anomalies.Count >= 2, "越界/未来记录都要留下诊断");
        Check(Find(clipped, RhythmIntervalKind.Active, 20 * 3600) == null, "未来记录不进入已发生区间");

        DateTime midnight = today;
        RhythmDaySemantics zero = RhythmDaySemantics.Build(today, null, null, midnight);
        Check(zero.Intervals.Count == 1 && zero.Intervals[0].Kind == RhythmIntervalKind.Future,
            "00:00 时整天为 Future");
        Near(zero.Intervals[0].EndSecond, 86400, 0.001, "00:00 的 Future 到 24:00");
        RhythmDaySemantics end = RhythmDaySemantics.Build(today, null, null, today.AddHours(23).AddMinutes(59));
        RhythmInterval endFuture = Find(end, RhythmIntervalKind.Future, 86340);
        Check(endFuture != null, "23:59 仍有最后一分钟 Future");
        Near(endFuture.Seconds, 60, 0.01, "23:59 的 Future 为 60 秒");

        List<ActiveSession> shortActive = new List<ActiveSession>();
        ActiveSession first = new ActiveSession();
        first.Start = today.AddHours(9);
        first.End = first.Start.AddSeconds(1);
        first.Seconds = 1;
        ActiveSession second = new ActiveSession();
        second.Start = first.End;
        second.End = second.Start.AddSeconds(1);
        second.Seconds = 1;
        shortActive.Add(first);
        shortActive.Add(second);
        RhythmDaySemantics shortDay = RhythmDaySemantics.Build(today, shortActive, null, now);
        Check(shortDay.At(9 * 3600 + 0.5).Kind == RhythmIntervalKind.Active, "极短区间第一秒命中");
        Check(shortDay.At(9 * 3600 + 1.5).Kind == RhythmIntervalKind.Active, "相邻极短区间第二秒命中");
        Check(shortDay.Anomalies.Count == 0, "相邻短区间不应误报异常");

        RhythmSelection selection = new RhythmSelection();
        selection.Bind(Find(shortDay, RhythmIntervalKind.Active, 9 * 3600), RhythmSelectionSource.SessionRow);
        Check(selection.AnchorTicks == first.Start.Ticks, "选择保存原始记录开始 ticks");
        ActiveSession extended = new ActiveSession();
        extended.Start = first.Start;
        extended.End = first.Start.AddSeconds(30);
        extended.Seconds = 30;
        List<ActiveSession> extendedList = new List<ActiveSession>();
        extendedList.Add(extended);
        extendedList.Add(second);
        RhythmDaySemantics extendedDay = RhythmDaySemantics.Build(today, extendedList, null, now);
        RhythmInterval rebound = extendedDay.Find(selection);
        Check(rebound != null && rebound.EndSecond > 1.0, "会话实时延长后按开始 ticks 重绑定并更新终点");
        RhythmDaySemantics disappeared = RhythmDaySemantics.Build(today, new List<ActiveSession>(), null, now);
        Check(disappeared.Find(selection) == null, "记录消失时重绑定返回 null，由调用方安全清除");

        RhythmSelection missing = new RhythmSelection();
        missing.Date = today;
        missing.StartSecond = 123;
        missing.EndSecond = 456;
        missing.Kind = RhythmIntervalKind.Active;
        missing.AnchorTicks = 999;
        Check(extendedDay.Find(missing) == null, "不存在的选择不会误绑到其他记录");

        // 2px 内的短缝隙吸附只用于极短区间边缘；明显的 Unrecorded 不能被吞掉。
        List<ActiveSession> micro = new List<ActiveSession>();
        micro.Add(Session(today, 9, 0, 9, 1));
        RhythmDaySemantics microDay = RhythmDaySemantics.Build(today, micro, null, now);
        double secondsPerPixel = 86400.0 / 1200.0;
        RhythmInterval hitEdge = microDay.Hit(9 * 3600 + 60.5, secondsPerPixel);
        Check(hitEdge != null && hitEdge.Kind == RhythmIntervalKind.Active, "极短区间边缘允许 2px 吸附");
        RhythmInterval hitGap = microDay.Hit(10 * 3600, secondsPerPixel);
        Check(hitGap != null && hitGap.Kind == RhythmIntervalKind.Unrecorded, "明显空白仍命中 Unrecorded");
        RhythmInterval hitFuture = microDay.Hit(18.5 * 3600, secondsPerPixel);
        Check(hitFuture != null && hitFuture.Kind == RhythmIntervalKind.Future, "未来时间不会被吸附成活跃");

        RhythmSelection futureSelection = new RhythmSelection();
        RhythmDaySemantics futureDay = RhythmDaySemantics.Build(today, active, idle, today.AddHours(18));
        futureSelection.Bind(Find(futureDay, RhythmIntervalKind.Future, 18 * 3600), RhythmSelectionSource.Timeline);
        RhythmDaySemantics futureTick = RhythmDaySemantics.Build(today, active, idle,
            today.AddHours(18).AddSeconds(1));
        RhythmInterval futureRebound = futureTick.Find(futureSelection);
        Check(futureRebound != null && futureRebound.Kind == RhythmIntervalKind.Future,
            "Future 选择随当前时刻推进仍能重绑定");
        Near(futureRebound.StartSecond, 18 * 3600 + 1, 0.01, "Future 重绑定更新起点");
        Near(futureRebound.EndSecond, 86400, 0.01, "Future 重绑定后终点仍为当日 24:00");
        RhythmDaySemantics nextDay = RhythmDaySemantics.Build(today.AddDays(1),
            new List<ActiveSession>(), new List<ActiveSession>(), today.AddDays(1).AddHours(8));
        Check(nextDay.Find(futureSelection) == null, "跨午夜后旧 Future 选择不再重绑定到新日期");

        Check(shortDay.Intervals.TrueForAll(delegate(RhythmInterval i)
        {
            return i.EndSecond > i.StartSecond && i.StartSecond >= 0 && i.EndSecond <= 86400;
        }), "所有区间为合法半开区间");

        Console.WriteLine("RhythmSemanticsTests: " + _checks + " 项断言通过");
    }
}
