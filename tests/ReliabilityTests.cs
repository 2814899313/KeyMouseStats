// ============================================================================
//  tests/ReliabilityTests.cs  ·  v3 性能优化与可靠性加固
//
//  覆盖三块新增的纯逻辑/后台基础设施:
//   1. 前台窗口异步采样器:后台线程持续采样、CancellationToken 优雅退出、
//      可重复启动,失败计数不抛出;
//   2. 不可变前台快照:Volatile 发布/读取、序号递增、清理;
//   3. Dashboard 脏标记刷新决策:静置同秒零重绘、秒变化仅局部刷新、
//      数据版本变化才整窗重绘并失效场景缓存。
//  另外验证钩子耗时直方图的 P99 计算与 0.5 ms 回归门槛。
// ============================================================================

using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using KeyMouseStats;

internal static class ReliabilityTests
{
    private static int _checks;

    private static void Check(bool value, string name)
    {
        if (!value) throw new Exception(name);
        _checks++;
    }

    private static void Equal(long actual, long expected, string name)
    {
        Check(actual == expected, name + "(期望 " + expected + ",实际 " + actual + ")");
    }

    [STAThread]
    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("ReliabilityTests", Run);
    }

    private static void Run()
    {
        SamplerLifecycle();
        SamplerFailureIsolation();
        RealSamplerLifecycle();
        SnapshotPublication();
        RevisionMonotonic();
        RefreshPolicy();
        LiveRegionGeometry();
        HoverFrameLeadingAndTrailing();
        HoverLeaveClearsPendingState();
        HookLatencyPercentile();
        Console.WriteLine("ReliabilityTests: " + _checks + " 项断言通过");
    }

    /// <summary>1. 后台采样器:持续采样、CancellationToken 停止、可重复启动。</summary>
    private static void SamplerLifecycle()
    {
        int captures = 0;
        AppUsage published = null;
        ForegroundSampler sampler = new ForegroundSampler(
            delegate
            {
                Interlocked.Increment(ref captures);
                return new AppUsage { ProcessPath = @"C:\test\editor.exe", Title = "可靠性测试" };
            },
            delegate(AppUsage app) { published = app; },
            50);

        Check(sampler.Start(), "首次启动采样器");
        Check(!sampler.Start(), "重复 Start 必须幂等");
        DateTime deadline = DateTime.UtcNow.AddSeconds(3);
        while (sampler.SampleCount < 3 && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Check(sampler.SampleCount >= 3, "后台线程应持续采样");
        Check(published != null && published.ProcessPath.Length > 0, "采集结果应发布");

        sampler.Stop();
        Check(!sampler.IsRunning, "Stop 后 IsRunning 必须为 false");
        long frozen = sampler.SampleCount;
        Thread.Sleep(200);
        Equal(sampler.SampleCount, frozen, "取消后不得继续采样");

        Check(sampler.Start(), "停止后应允许再次启动");
        deadline = DateTime.UtcNow.AddSeconds(3);
        long restartBaseline = sampler.SampleCount;
        while (sampler.SampleCount <= restartBaseline && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Check(sampler.SampleCount > restartBaseline, "重启后应继续采样");
        sampler.Dispose();
    }

    /// <summary>2. 采集异常只累加失败计数,不能把后台线程 / 调用方打崩。</summary>
    private static void SamplerFailureIsolation()
    {
        ForegroundSampler sampler = new ForegroundSampler(
            delegate { throw new InvalidOperationException("模拟跨进程调用失败"); },
            null, 50);
        Check(sampler.Start(), "异常采集器仍应启动");
        DateTime deadline = DateTime.UtcNow.AddSeconds(3);
        while (sampler.FailureCount < 2 && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Check(sampler.FailureCount >= 2, "异常应计入 FailureCount");
        Check(sampler.IsRunning, "单次异常不应杀死采样线程");
        sampler.Stop();
        Check(!sampler.IsRunning, "异常后仍可优雅停止");
    }

    /// <summary>2b. 真实采样器:启动即开始发布前台快照,Stop 后线程退出且可重启。</summary>
    private static void RealSamplerLifecycle()
    {
        ForegroundApp.ClearWindowCacheForTest();
        Check(ForegroundApp.StartSampler(100), "真实采样器应可启动");
        Check(ForegroundApp.SamplerRunning, "启动后 SamplerRunning 应为真");
        DateTime deadline = DateTime.UtcNow.AddSeconds(3);
        while (ForegroundApp.SamplerSampleCount < 2 && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Check(ForegroundApp.SamplerSampleCount >= 2, "真实采样器应至少采样两次");
        Check(ForegroundApp.HasSnapshot, "真实采样器应发布前台快照");

        ForegroundApp.StopSampler();
        Check(!ForegroundApp.SamplerRunning, "StopSampler 后线程必须退出");
        long frozen = ForegroundApp.SamplerSampleCount;
        Thread.Sleep(200);
        Equal(ForegroundApp.SamplerSampleCount, frozen, "停止后不得继续采样");
        ForegroundApp.ClearWindowCacheForTest();
    }

    /// <summary>3. 快照发布:Volatile 读、序号递增、校验清理。</summary>
    private static void SnapshotPublication()
    {
        ForegroundApp.ClearWindowCacheForTest();
        Check(!ForegroundApp.HasSnapshot, "清理后不应残留快照");
        Check(ForegroundApp.Cached() != null, "无快照时仍返回明确兜底");

        AppUsage first = new AppUsage { ProcessPath = @"C:\a.exe", Title = "A" };
        ForegroundApp.PublishForTest(first, new IntPtr(101));
        Check(ForegroundApp.HasSnapshot, "发布后 HasSnapshot 应为真");
        Check(object.ReferenceEquals(ForegroundApp.Cached(), first), "Cached 应返回同一不可变快照");
        Check(ForegroundApp.LastSnapshotWindow == new IntPtr(101), "窗口句柄应保真");
        long sequence = ForegroundApp.SnapshotSequence;
        Check(sequence > 0, "快照序号应从 1 开始");
        Check(ForegroundApp.SnapshotAgeMilliseconds >= 0 && ForegroundApp.SnapshotAgeMilliseconds < 5000,
            "快照年龄应为非负且新鲜");

        AppUsage second = new AppUsage { ProcessPath = @"C:\b.exe", Title = "B" };
        ForegroundApp.PublishForTest(second, new IntPtr(202));
        Equal(ForegroundApp.SnapshotSequence, sequence + 1, "每次发布序号必须递增");
        Check(ForegroundApp.LastSnapshotWindow == new IntPtr(202), "新快照应覆盖旧句柄");

        ForegroundApp.ClearWindowCacheForTest();
        Check(!ForegroundApp.HasSnapshot, "测试清理后快照必须为空");
    }

    /// <summary>4. 数据版本号只增不减,供脏标记刷新做长轮询。</summary>
    private static void RevisionMonotonic()
    {
        StatsRevision.ResetForTest();
        long start = StatsRevision.Value;
        StatsRevision.Bump();
        StatsRevision.Bump();
        Equal(StatsRevision.Value, start + 2, "版本号应按 Bump 次数递增");
        Check(StatsRevision.Value > start, "版本号必须单调递增");
    }

    /// <summary>
    /// 5. 刷新决策:
    ///    静置同秒 → None;
    ///    秒变化 → 仅时钟/实时局部;
    ///    数据版本变化 → Full(只有它失效场景缓存)。
    /// </summary>
    private static void RefreshPolicy()
    {
        long revision = 100;
        Equal((long)DashboardRefreshPlanner.Decide(revision, revision, 7, 7, false, false, false, 0),
            (long)DashboardRefreshMode.None, "同一秒且版本未变不得重绘");

        Equal((long)DashboardRefreshPlanner.Decide(revision, revision, 8, 7, false, false, false, 0),
            (long)DashboardRefreshMode.ClockOnly, "秒变化只刷新头部时钟");
        Equal((long)DashboardRefreshPlanner.Decide(revision, revision, 8, 7, true, false, false, 4),
            (long)DashboardRefreshMode.OverviewLive, "总览实时指标行走局部刷新");
        Equal((long)DashboardRefreshPlanner.Decide(revision, revision, 8, 7, true, false, false, 5),
            (long)DashboardRefreshMode.FooterLive, "总览页脚实时状态走局部刷新");
        Equal((long)DashboardRefreshPlanner.Decide(revision, revision, 8, 7, false, false, false, 5),
            (long)DashboardRefreshMode.ClockOnly, "静态页页脚不参与每秒刷新");

        Equal((long)DashboardRefreshPlanner.Decide(revision + 1, revision, 8, 7, false, false, false, 0),
            (long)DashboardRefreshMode.Full, "数据版本变化必须整窗重绘");
        Equal((long)DashboardRefreshPlanner.Decide(revision + 1, revision, 8, 7, true, true, true, 0),
            (long)DashboardRefreshMode.DetailOnly, "实时详情打开时只刷新卡片");
        Equal((long)DashboardRefreshPlanner.Decide(revision + 1, revision, 8, 7, true, true, false, 0),
            (long)DashboardRefreshMode.None, "静态详情打开时数据变化不必要重绘");

        Check(DashboardRefreshPlanner.InvalidatesSceneCache(DashboardRefreshMode.Full),
            "只有 Full 需要销毁场景缓存");
        Check(!DashboardRefreshPlanner.InvalidatesSceneCache(DashboardRefreshMode.ClockOnly), "时钟局部刷新保留底板");
        Check(!DashboardRefreshPlanner.InvalidatesSceneCache(DashboardRefreshMode.OverviewLive), "实时指标保留底板");
        Check(!DashboardRefreshPlanner.InvalidatesSceneCache(DashboardRefreshMode.FooterLive), "页脚刷新保留底板");
        Check(!DashboardRefreshPlanner.InvalidatesSceneCache(DashboardRefreshMode.DetailOnly), "详情刷新保留底板");
        Check(!DashboardRefreshPlanner.InvalidatesSceneCache(DashboardRefreshMode.None), "无刷新不动底板");

        // 阶段值回绕(负数、超大值)不得越界。
        DashboardRefreshMode negative = DashboardRefreshPlanner.Decide(revision, revision, 9, 8, true, false, false, -1);
        Check(negative == DashboardRefreshMode.FooterLive, "负 phase 应按模 6 归一");
        DashboardRefreshMode large = DashboardRefreshPlanner.Decide(revision, revision, 9, 8, true, false, false, 6000004);
        Check(large == DashboardRefreshMode.OverviewLive, "超大 phase 应按模 6 归一");
    }

    /// <summary>
    /// 5b. 局部刷新矩形必须落在真实绘制坐标系里:
    ///     时钟/页脚是窗口坐标,总览卡片/详情卡是内容坐标(需加 ContentX/Y)。
    ///     这里防止出现「刷到页眉/侧栏」这类静默错位。
    /// </summary>
    private static void LiveRegionGeometry()
    {
        Rectangle clock = DashboardLiveRegions.Clock(1072, 724, 1f, false);
        Check(clock.Top >= 0 && clock.Bottom <= 130, "时钟区域应在页眉上部");
        Check(clock.Right <= 1072 && clock.Width > 100, "时钟区域应贴右上角且不越界");

        Rectangle residentClock = DashboardLiveRegions.Clock(1072, 724, 1f, true);
        Check(residentClock.Left < clock.Left && residentClock.Top < clock.Top,
            "Resident 主题时钟区域应跟随(-398,-52)平移");

        Rectangle overview = DashboardLiveRegions.OverviewLive(1072, 724, 1f);
        // 内容原点 (176,64) + 第二行卡片 y=98+104;允许 6px 外扩。
        Check(overview.Left >= 176 + 24 - 8, "总览实时指标区域应在内容区内,实际 " + overview);
        Check(overview.Top >= 64 + 98 + 104 - 8, "总览实时指标区域应在页眉下方,实际 " + overview);
        Check(overview.Bottom <= 64 + 98 + 104 + 96, "总览实时指标区域不应越过卡片行,实际 " + overview);

        Rectangle detail = DashboardLiveRegions.DetailCard(1072, 724, 1f);
        Check(detail.Left >= 176 + 24 - 10 && detail.Top >= 64 + 94 - 10,
            "详情卡区域应包含内容偏移,实际 " + detail);
        Check(detail.Right <= 1072 - 20, "详情卡区域不应越出内容右边距,实际 " + detail);

        Rectangle footer = DashboardLiveRegions.Footer(1072, 724, 1f);
        Check(footer.Top >= 724 - 60 && footer.Bottom <= 724, "页脚区域应贴近底部,实际 " + footer);

        // DPI 1.5x:所有区域同比例放大,不能仍按 1x 像素硬编码。
        Rectangle scaled = DashboardLiveRegions.OverviewLive(1608, 1086, 1.5f);
        Check(scaled.Top >= (64 + 98 + 104 - 8) * 1.5f - 1 && scaled.Height > overview.Height,
            "1.5x 下总览区域应同步缩放,实际 " + scaled);
        Check(scaled.Right <= 1608, "1.5x 下总览区域不应越界");
    }

    /// <summary>悬停首沿即时、帧内合并到最新位置、尾沿到 16ms 时必达。</summary>
    private static void HoverFrameLeadingAndTrailing()
    {
        HoverMoveFrameGate gate = new HoverMoveFrameGate(1000); // 一 tick = 1ms,便于确定性验证
        Point ready;
        Check(gate.Offer(new Point(0, 0), 0, out ready) && ready.X == 0,
            "首个悬停位置必须 leading-edge 立即放行");

        // 模拟 1000Hz 连续移动:每毫秒更新一次,尾帧必须保留最终的目标位置。
        for (int i = 1; i <= 15; i++)
            Check(!gate.Offer(new Point(i, i * 3), i, out ready), "16ms 窗口内只排队最新鼠标位置");
        Check(gate.HasPending && gate.RemainingMilliseconds(15) == 1,
            "尾帧定时器按最后一帧剩余时间对齐");
        Check(!gate.TryFlush(15, out ready), "16ms 到期前不得提前提交尾帧");
        Check(gate.TryFlush(16, out ready), "16ms 到期时必须提交尾帧");
        Equal(ready.X, 15, "高频连续移动最终位置 X 不得丢失");
        Equal(ready.Y, 45, "高频连续移动最终位置 Y 不得丢失");

        Check(gate.Offer(new Point(40, 80), 32, out ready) && ready.X == 40,
            "距离上一帧达到 16ms 后,目标切换再次即时放行");
        Check(!gate.Offer(new Point(50, 100), 33, out ready) && gate.HasPending,
            "帧间最后位置进入尾沿队列");
        gate.Cancel();
        Check(!gate.HasPending && !gate.TryFlush(100, out ready),
            "取消悬停队列后不再补发过期位置");
    }

    /// <summary>离开窗口同步清除各页面悬停状态并取消尾沿回调。</summary>
    private static void HoverLeaveClearsPendingState()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        using (Dashboard form = new Dashboard())
        {
            HoverMoveFrameGate gate = (HoverMoveFrameGate)typeof(Dashboard)
                .GetField("_hoverMoveGate", flags).GetValue(form);
            Point ready;
            long now = Stopwatch.GetTimestamp();
            gate.Offer(new Point(1, 1), now, out ready);
            Check(!gate.Offer(new Point(2, 2), now + 1, out ready) && gate.HasPending,
                "离开前确实存在待补发悬停状态");

            typeof(Dashboard).GetField("_hover", flags).SetValue(form, 4);
            typeof(Dashboard).GetField("_distributionHoverSlice", flags).SetValue(form, 2);
            typeof(Dashboard).GetField("_clickGridHover", flags).SetValue(form, 3);
            typeof(Dashboard).GetField("_clickCellHover", flags).SetValue(form, 8);
            typeof(Dashboard).GetField("_mouseActionInfoHover", flags).SetValue(form, true);
            typeof(Dashboard).GetField("_customThemeHover", flags).SetValue(form, true);
            typeof(Dashboard).GetField("_textHoverKind", flags).SetValue(form, 7);
            typeof(Dashboard).GetField("_textHoverIndex", flags).SetValue(form, 9);
            typeof(Dashboard).GetField("_textHoverText", flags).SetValue(form, "stale hover");
            ((System.Windows.Forms.Timer)typeof(Dashboard).GetField("_mouseMoveTimer", flags).GetValue(form)).Start();

            typeof(Dashboard).GetMethod("OnMouseLeave", flags).Invoke(form, new object[] { EventArgs.Empty });

            Check(!gate.HasPending, "鼠标离开立即取消尾帧位置");
            Check(!((System.Windows.Forms.Timer)typeof(Dashboard).GetField("_mouseMoveTimer", flags).GetValue(form)).Enabled,
                "鼠标离开立即停止尾帧定时器");
            Equal((int)typeof(Dashboard).GetField("_hover", flags).GetValue(form), -1,
                "离开时清除图表悬停索引");
            Equal((int)typeof(Dashboard).GetField("_distributionHoverSlice", flags).GetValue(form), -1,
                "离开时清除分布悬停索引");
            Equal((int)typeof(Dashboard).GetField("_clickGridHover", flags).GetValue(form), -1,
                "离开时清除点击热区九宫格索引");
            Equal((int)typeof(Dashboard).GetField("_clickCellHover", flags).GetValue(form), -1,
                "离开时清除点击热力格索引");
            Check(!(bool)typeof(Dashboard).GetField("_mouseActionInfoHover", flags).GetValue(form)
                && !(bool)typeof(Dashboard).GetField("_customThemeHover", flags).GetValue(form),
                "离开时清除按钮与主题悬停态");
            Equal((int)typeof(Dashboard).GetField("_textHoverKind", flags).GetValue(form), -1,
                "离开时清除文本悬停类型");
            Equal((int)typeof(Dashboard).GetField("_textHoverIndex", flags).GetValue(form), -1,
                "离开时清除文本悬停索引");
            Check(((string)typeof(Dashboard).GetField("_textHoverText", flags).GetValue(form)).Length == 0,
                "离开时清除文本悬浮提示内容");
        }
    }

    /// <summary>6. 钩子耗时直方图:P99 采用保守桶上沿,并验证 0.5 ms 门槛。</summary>
    private static void HookLatencyPercentile()
    {
        HookLatencyMonitor.Reset();
        for (int i = 0; i < 99; i++) HookLatencyMonitor.RecordMicroseconds(100);
        HookLatencyMonitor.RecordMicroseconds(1000);
        Equal(HookLatencyMonitor.Count, 100, "样本数应准确");
        double p99 = HookLatencyMonitor.PercentileMicroseconds(99);
        Check(p99 >= 100 && p99 <= 110, "P99 应落在 100 µs 桶上沿,实际 " + p99);
        Check(HookLatencyMonitor.PercentileMicroseconds(100) >= 1000, "P100 应反映最大样本");
        Check(HookLatencyMonitor.MaxMicroseconds >= 1000, "最大值应记录 1000 µs");
        Check(HookLatencyMonitor.AverageMicroseconds > 100, "均值应被长尾抬升");

        HookLatencyMonitor.Reset();
        for (int i = 0; i < 200; i++) HookLatencyMonitor.RecordMicroseconds(250);
        double withinBudget = HookLatencyMonitor.PercentileMicroseconds(99);
        Check(withinBudget < HookLatencyMonitor.TargetP99Milliseconds * 1000.0,
            "250 µs 样本的 P99 必须低于 0.5 ms 门槛,实际 " + withinBudget + " µs");
        Check(HookLatencyMonitor.Describe().Contains("P99"), "诊断文案应包含 P99");

        // Record(long startTimestamp) 走真实 Stopwatch 路径,不应抛异常。
        HookLatencyMonitor.Record(Stopwatch.GetTimestamp());
        Equal(HookLatencyMonitor.Count, 201, "Stopwatch 入口也应累加样本");
    }
}
