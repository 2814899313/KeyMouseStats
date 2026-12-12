using System;
using System.Drawing;
using KeyMouseStats;

/// <summary>
/// 数据管理窗口布局回归。只覆盖纯尺寸计算，不创建 WinForms 窗体，也不读取用户数据。
/// </summary>
internal static class DataSettingsDialogLayoutTests
{
    private static int _checks;

    private static void Check(bool value, string name)
    {
        if (!value) throw new Exception(name);
        _checks++;
    }

    private static void Equal(int actual, int expected, string name)
    {
        Check(actual == expected, name + " (expected " + expected + ", got " + actual + ")");
    }

    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("DataSettingsDialogLayoutTests", Run);
    }

    private static void Run()
    {
        Size design = DataSettingsDialogLayout.DesignClientSize;
        Size nonClient = new Size(16, 39);

        // 工作区足够大时保持设计尺寸。
        Size roomy = DataSettingsDialogLayout.FitClientSize(design, new Size(2560, 1400), nonClient, 8);
        Equal(roomy.Width, 620, "宽工作区保持设计宽");
        Equal(roomy.Height, 1116, "高工作区保持设计高");

        // 在常见 100% / 125% / 150% 情况下，短工作区都能容纳窗口并滚动完整内容。
        float[] scales = new float[] { 1f, 1.25f, 1.5f };
        foreach (float scale in scales)
        {
            int scrollBarWidth = (int)Math.Ceiling(17 * scale);
            Size content = DataSettingsDialogLayout.ContentSize(scale);
            Size preferred = DataSettingsDialogLayout.PreferredClientSize(scale, scrollBarWidth);
            Size frame = new Size((int)Math.Ceiling(16 * scale), (int)Math.Ceiling(39 * scale));
            Rectangle bottomAction = DataSettingsDialogLayout.ScaleBounds(new Rectangle(200, 1038, 170, 30), scale);
            foreach (Size work in new Size[] { new Size(1920, 1040), new Size(1366, 728), new Size(1280, 560) })
            {
                Size fitted = DataSettingsDialogLayout.FitClientSize(preferred, work, frame, 8);
                Check(fitted.Width + frame.Width + 8 <= work.Width, scale + " 窗口宽度含边框不越界");
                Check(fitted.Height + frame.Height + 8 <= work.Height, scale + " 窗口高度含标题栏不越界");
                Check(content.Height > fitted.Height, scale + " 溢出内容需要滚动");
                Check(content.Width + scrollBarWidth < fitted.Width,
                    scale + " 垂直滚动条不触发横向滚动");
                Rectangle scrolledAction = bottomAction;
                scrolledAction.Offset(0, -(content.Height - fitted.Height));
                Check(new Rectangle(Point.Empty, fitted).Contains(scrolledAction), scale + " 滚动到底后完整显示末尾功能");
            }
        }

        Size narrow = DataSettingsDialogLayout.FitClientSize(design, new Size(600, 900), nonClient, 8);
        Equal(narrow.Width, 576, "窄工作区宽度夹紧");
        Check(narrow.Height < design.Height, "窄工作区仍按高度夹紧");

        // 未知工作区和异常非客户区不应把尺寸计算成零或负数。
        Size unknown = DataSettingsDialogLayout.FitClientSize(design, Size.Empty, new Size(-1, -1), -20);
        Equal(unknown.Width, 620, "未知工作区保留设计宽");
        Equal(unknown.Height, 1116, "未知工作区保留设计高");

        Size tiny = DataSettingsDialogLayout.FitClientSize(design, new Size(10, 10), nonClient, 8);
        Equal(tiny.Width, 1, "极小工作区宽度仍夹紧为正数");
        Equal(tiny.Height, 1, "极小工作区高度仍夹紧为正数");

        Check(DataSettingsDialogLayout.ContentSize(1f) == new Size(600, 1116), "100% 内容范围保留既有坐标");
        Check(DataSettingsDialogLayout.ContentSize(float.NaN) == new Size(600, 1116), "无效 DPI 回退为 100%");
        Check(DataSettingsDialogLayout.ScaleBounds(new Rectangle(20, 1038, 170, 30), 1.5f)
            == new Rectangle(30, 1557, 255, 45), "150% 底部按钮按逻辑坐标缩放");

        // 居中时必须夹进工作区；兼容左侧副屏和部分移出屏幕的父窗口。
        Rectangle secondary = new Rectangle(-1920, 40, 1920, 1000);
        Size window = new Size(640, 990);
        Point location = DataSettingsDialogLayout.CenterInWorkingArea(window, secondary,
            new Rectangle(-2400, -200, 800, 600));
        Check(secondary.Contains(new Rectangle(location, window)), "偏离屏幕的父窗口不会将对话框带出副屏");
        Point centered = DataSettingsDialogLayout.CenterInWorkingArea(new Size(620, 700),
            new Rectangle(0, 0, 1920, 1040), Rectangle.Empty);
        Equal(centered.X, 650, "无父窗口时水平居中");
        Equal(centered.Y, 170, "无父窗口时垂直居中");

        Console.WriteLine("DataSettingsDialogLayoutTests: " + _checks + " checks passed");
    }
}
