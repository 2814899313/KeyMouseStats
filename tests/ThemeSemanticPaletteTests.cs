using System;
using System.Collections.Generic;
using System.Drawing;
using KeyMouseStats;

/// <summary>Phase 3 语义色解析、对比度与缓存失效的纯逻辑回归。</summary>
internal static class ThemeSemanticPaletteTests
{
    private static int _checks;

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _checks++;
    }

    private static ArtTheme Named(string name)
    {
        for (int i = 0; i < ArtTheme.All.Length; i++)
            if (ArtTheme.All[i].Name == name) return ArtTheme.All[i];
        throw new Exception("找不到主题 " + name);
    }

    private static void Near(double actual, double expected, double tolerance, string message)
    {
        if (Math.Abs(actual - expected) > tolerance)
            throw new Exception(message + " expected=" + expected + " actual=" + actual);
        _checks++;
    }

    private static void Main()
    {
        // sRGB / 对比度基础。
        Near(ColorContrast.RelativeLuminance(Color.Black), 0.0, 0.0001, "黑色相对亮度为 0");
        Near(ColorContrast.RelativeLuminance(Color.White), 1.0, 0.0001, "白色相对亮度为 1");
        Near(ColorContrast.ContrastRatio(Color.Black, Color.White), 21.0, 0.01, "黑白对比度 21:1");
        Check(ColorContrast.ContrastRatio(Color.Gray, Color.Gray) == 1.0, "同色对比度为 1:1");
        Color composite = ColorContrast.Composite(Color.White, 128, Color.Black);
        Check(composite.R >= 127 && composite.R <= 128, "alpha 合成中点为半灰");

        // 全部内置主题都能解析，并满足工程目标。
        Dictionary<string, int> names = new Dictionary<string, int>();
        for (int i = 0; i < ArtTheme.All.Length; i++)
        {
            ArtTheme theme = ArtTheme.All[i];
            Check(!names.ContainsKey(theme.Name), "主题名唯一: " + theme.Name);
            names[theme.Name] = i;
            InsightSemanticColors p = InsightSemanticColors.Build(theme, i);
            string prefix = theme.Name + " / ";

            Check(p.Text != Color.Empty && p.DataActive != Color.Empty, prefix + "令牌非空");
            Check(ColorContrast.ContrastRatio(p.Text, p.Surface) >= 4.5,
                prefix + "正文对比度 ≥4.5");
            Check(ColorContrast.ContrastRatio(p.InsightMuted, p.Surface) >= 4.5,
                prefix + "辅助文字对比度 ≥4.5");
            Check(ColorContrast.ContrastRatio(p.DataActive, p.Surface) >= 3.0,
                prefix + "活跃色对比度 ≥3");
            Check(ColorContrast.ContrastRatio(p.DataObservedIdle, p.Surface) >= 3.0,
                prefix + "空闲色对比度 ≥3");
            Check(ColorContrast.ContrastRatio(p.FlowDeep, p.Surface) >= 3.0,
                prefix + "心流深色对比度 ≥3");
            Check(ColorContrast.ContrastRatio(p.FlowNormal, p.Surface) >= 3.0,
                prefix + "心流常规色对比度 ≥3");
            Check(ColorContrast.ContrastRatio(p.FlowFragmented, p.Surface) >= 3.0,
                prefix + "心流碎片色对比度 ≥3");
            Check(ColorContrast.ContrastRatio(p.InteractionSelected, p.Surface) >= 3.0,
                prefix + "选中描边对比度 ≥3");
            Check(ColorContrast.ContrastRatio(p.InteractionFocus, p.Surface) >= 3.0,
                prefix + "焦点环对比度 ≥3");
            Check(ColorContrast.ContrastRatio(p.TimelineNow, p.Surface) >= 3.0,
                prefix + "当前线对比度 ≥3");
            Check(ColorContrast.ContrastRatio(p.TimelineCursor, p.Surface) >= 3.0,
                prefix + "心流游标对比度 ≥3");
            Check(ColorContrast.ContrastRatio(p.InsightHighlight, p.Surface) >= 4.5,
                prefix + "黄金时段文字对比度 ≥4.5");
            Check(ColorContrast.Distance(p.FlowDeep, p.FlowNormal) >= 28.0,
                prefix + "心流深色/常规色不混淆");
            Check(ColorContrast.Distance(p.FlowNormal, p.FlowFragmented) >= 28.0,
                prefix + "心流常规/碎片色不混淆");
            Check(ColorContrast.Distance(p.FlowDeep, p.FlowFragmented) >= 28.0,
                prefix + "心流深色/碎片色不混淆");
            Check(ColorContrast.Distance(p.DataFuture, p.DataUnrecorded) >= 10.0,
                prefix + "Future 与 Unrecorded 不只靠图例区分");
            Check(p.DataUnrecordedHatch.A > 0 && p.DataUnrecordedHatch.A < 255,
                prefix + "Unrecorded 斜纹保留半透明");
            Check(p.FlowIdle.A < p.FlowFragmented.A, prefix + "FlowIdle 保持低干扰");
            Check(ColorContrast.ContrastRatio(p.DisabledText, p.Surface) <
                ColorContrast.ContrastRatio(p.InsightMuted, p.Surface),
                prefix + "禁用文字低于普通辅助文字");

            // 图例、轨道、比例条通过同一 DataColor/FlowColor 取色。
            Check(p.DataColor(RhythmIntervalKind.Active) == p.DataActive, prefix + "图例与轨道 Active 同色");
            Check(p.DataColor(RhythmIntervalKind.ObservedIdle) == p.DataObservedIdle,
                prefix + "图例与轨道 ObservedIdle 同色");
            Check(p.DataColor(RhythmIntervalKind.Unrecorded) == p.DataUnrecorded,
                prefix + "图例与轨道 Unrecorded 同色");
            Check(p.DataColor(RhythmIntervalKind.Future) == p.DataFuture,
                prefix + "图例与轨道 Future 同色");
            Check(p.FlowColor(FlowState.Deep) == p.FlowDeep, prefix + "心流图例/柱形 Deep 同色");
            Check(p.FlowColor(FlowState.Normal) == p.FlowNormal, prefix + "心流图例/柱形 Normal 同色");
            Check(p.FlowColor(FlowState.Fragmented) == p.FlowFragmented,
                prefix + "心流图例/柱形 Fragmented 同色");
            Check(p.FlowColor(FlowState.Idle) == p.FlowIdle, prefix + "心流图例/柱形 Idle 同色");
        }

        // 显式覆盖优先级：三种重点主题使用设计候选色，而不是被通用派生规则覆盖。
        InsightSemanticColors midnight = InsightSemanticColors.Build(Named("午夜蓝"), 0);
        Check(midnight.FlowDeep.R == 0x64 && midnight.FlowDeep.G == 0x8D && midnight.FlowDeep.B == 0xE6,
            "午夜蓝 Deep 使用显式覆盖 #648DE6");
        InsightSemanticColors gujian = InsightSemanticColors.Build(Named("古剑奇谭 · 琴心剑魄"), 12);
        Check(gujian.FlowNormal.G > gujian.FlowNormal.B, "琴心剑魄 Normal 保持青绿色相");
        InsightSemanticColors cream = InsightSemanticColors.Build(Named("奶油手账"), 1);
        Check(ColorContrast.ContrastRatio(cream.InsightHighlight, cream.Card) >= 4.5,
            "奶油手账黄金时段使用深琥珀并通过 4.5:1");
        Check(ColorContrast.RelativeLuminance(cream.InsightHighlight) < 0.35,
            "奶油手账黄金时段不使用过浅金色");

        // 解析确定性 + 缓存失效。
        int oldTheme = Store.ThemeId;
        try
        {
            Store.ThemeId = 0;
            InsightSemanticColors.Invalidate();
            int before = InsightSemanticColors.BuildCount;
            InsightSemanticColors first = InsightSemanticColors.Current;
            InsightSemanticColors second = InsightSemanticColors.Current;
            Check(object.ReferenceEquals(first, second), "同一主题重复取色复用缓存");
            Check(InsightSemanticColors.BuildCount == before + 1, "重复取色不重复解析");

            Store.ThemeId = 1;
            InsightSemanticColors third = InsightSemanticColors.Current;
            Check(!object.ReferenceEquals(first, third), "ThemeId 变化后缓存失效");
            Check(InsightSemanticColors.BuildCount == before + 2, "主题变化只重建一次");

            InsightSemanticColors.Invalidate();
            InsightSemanticColors fourth = InsightSemanticColors.Current;
            Check(!object.ReferenceEquals(third, fourth), "显式 Invalidate 后缓存失效");
            Check(InsightSemanticColors.BuildCount == before + 3, "失效后只重建一次");
        }
        finally
        {
            Store.ThemeId = oldTheme;
            InsightSemanticColors.Invalidate();
        }

        Console.WriteLine("ThemeSemanticPaletteTests: " + _checks + " 项断言通过");
    }
}
