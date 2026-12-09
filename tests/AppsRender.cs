using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>
/// 应用统计页的离屏渲染验收:次数列表 / APM 交叉分析 / 时长占比环图 / 悬停 / 150% / 空状态。
/// 不装钩子、不碰用户数据(数据目录临时重定向)。
/// </summary>
internal static class AppsRender
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static void SetField(object target, string name, object value)
    {
        target.GetType().GetField(name, Private).SetValue(target, value);
    }

    private static object GetField(object target, string name)
    {
        return target.GetType().GetField(name, Private).GetValue(target);
    }

    /// <summary>按窗口坐标点某个胶囊:走 OnMouseClick → 命中登记 → ApplyChip 的真实路径。</summary>
    private static void ClickChip(Dashboard form, int id)
    {
        List<int> ids = (List<int>)GetField(form, "_chipIds");
        List<RectangleF> rects = (List<RectangleF>)GetField(form, "_chips");
        int index = ids.IndexOf(id);
        if (index < 0) throw new Exception("chip " + id + " 未登记到本帧");
        RectangleF rect = rects[index];
        float scale = (float)GetField(form, "_s");
        typeof(Dashboard).GetMethod("OnMouseClick", Private).Invoke(form, new object[]
        {
            new MouseEventArgs(MouseButtons.Left, 1,
                (int)((rect.X + rect.Width / 2 + 176) * scale),
                (int)((rect.Y + rect.Height / 2 + 64) * scale), 0)
        });
    }

    /// <summary>以 peak 为中心、±4 小时的钟形逐小时秒数;模拟「某个应用集中在某段时间用」。</summary>
    private static double[] Shape(int peak, double weight)
    {
        double[] hours = new double[24];
        for (int h = 0; h < 24; h++)
        {
            int distance = Math.Abs(h - peak);
            hours[h] = distance <= 4 ? weight * (5 - distance) * 60 : 0;
        }
        return hours;
    }

    private static void Main()
    {
        try { Run(); }
        catch (Exception error)
        {
            string path = Path.Combine(Path.GetTempPath(), "apps-render-error.txt");
            try { File.WriteAllText(path, error.ToString()); } catch { }
            Console.WriteLine("Apps render failed, see " + path);
            Environment.ExitCode = 1;
        }
    }

    private static void Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "AppsRender-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Store.DataDirectory = dir;
        string output = Environment.GetEnvironmentVariable("CLICKHEAT_PREVIEW_DIR");
        if (string.IsNullOrEmpty(output)) output = "previews";
        try
        {
            Store.History.Clear();
            Store.Total = new Counters();
            AppActivity.Rules.Clear();
            // 用系统自带的 exe,才能看到真实的 16×16 图标;分类用显式应用规则钉死。
            string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            object[][] apps =
            {
                new object[] { Path.Combine(system, "notepad.exe"), "main.cs - 记事本", 4800, 420, 3600.0, 0 },
                new object[] { Path.Combine(system, "cmd.exe"), "命令提示符", 300, 260, 1800.0, 0 },
                new object[] { Path.Combine(system, "mspaint.exe"), "未命名 - 画图", 220, 3200, 1200.0, 4 },
                new object[] { Path.Combine(system, "control.exe"), "控制面板", 1800, 120, 900.0, 5 },
                new object[] { Path.Combine(system, "explorer.exe"), "文件资源管理器", 600, 180, 700.0, 3 },
                new object[] { Path.Combine(system, "charmap.exe"), "字符映射表", 60, 20, 45.0, 4 },
                new object[] { Path.Combine(system, "mmc.exe"), "控制台", 20, 10, 15.0, 4 }
            };
            foreach (object[] app in apps) AppActivity.Rules[AppActivity.AppRuleKey((string)app[0])] = (int)app[5];
            for (int back = 6; back >= 0; back--)
            {
                DayRecord day = new DayRecord();
                day.Date = DateTime.Today.AddDays(-back);
                day.ActiveSeconds = 2400;
                day.AppObservedSeconds = 7200;
                day.AppSwitches = 38 + (6 - back) * 11 + (back % 3) * 17;
                double factor = 0.75 + (6 - back) * 0.04;
                foreach (object[] app in apps)
                {
                    AppUsage usage = new AppUsage
                    {
                        ProcessPath = (string)app[0],
                        Title = (string)app[1],
                        Keys = (long)((int)app[2] * factor),
                        Clicks = (long)((int)app[3] * factor),
                        Wheel = (long)((int)app[3] * factor / 4),
                        ActiveSeconds = (double)app[4] * factor
                    };
                    day.Apps[usage.Id] = usage;
                }
                // 应用 × 时段:逐小时前台停留秒数。观测总量比各应用之和多 10%,留出「未归因」。
                double[][] shapes = { Shape(14, 3.0), Shape(10, 1.2), Shape(21, 2.0), Shape(15, 1.5), Shape(11, 0.8), Shape(16, 0.3), Shape(13, 0.2) };
                for (int a = 0; a < apps.Length; a++)
                {
                    double[] hours = new double[24];
                    for (int h = 0; h < 24; h++) hours[h] = shapes[a][h] * factor;
                    day.Cross.AppHours[(string)apps[a][0]] = hours;
                    for (int h = 0; h < 24; h++) day.Cross.ObservedHours[h] += hours[h] * 1.1;
                }
                Store.History[day.Date] = day;
            }
            Store.RollDay(DateTime.Today);
            Directory.CreateDirectory(output);

            using (Dashboard form = new Dashboard())
            {
                typeof(Dashboard).GetMethod("OnLoad", Private).Invoke(form, new object[] { EventArgs.Empty });
                SetField(form, "_s", 1f);
                form.ClientSize = new Size(1072, 724);
                object appsTab = Enum.ToObject(typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 4);
                SetField(form, "_tab", appsTab);
                SetField(form, "_appDays", 7);

                SetField(form, "_appView", 0);
                Render(form, "apps-list", 1f);
                // 点击回归:「时段分布」胶囊必须真的切到视图 3(它的 id 80 曾被 Dashboard 的 id<70 闸门吞掉)。
                ClickChip(form, 80);
                if ((int)GetField(form, "_appView") != 3) throw new Exception("点击「时段分布」没有切到视图 3");
                SetField(form, "_appView", 0);
                SetField(form, "_appCategory", 5);
                Render(form, "apps-category", 1f);
                SetField(form, "_appCategory", -1);
                SetField(form, "_appKeyGroups", true);
                Render(form, "apps-keygroups", 1f);
                SetField(form, "_appKeyGroups", false);

                SetField(form, "_appView", 1);
                Render(form, "apps-apm", 1f);
                SetField(form, "_mouse", new Point(500, 410));
                Render(form, "apps-apm-hover", 1f);
                SetField(form, "_mouse", new Point(-100, -100));
                Render(form, "apps-apm-150", 1.5f);

                SetField(form, "_appView", 2);
                Render(form, "apps-share", 1f);
                SetField(form, "_mouse", new Point(576, 344));
                Render(form, "apps-share-hover", 1f);
                SetField(form, "_mouse", new Point(-100, -100));
                SetField(form, "_mouse", new Point(500, 410));
                Render(form, "apps-share-hover", 1f);
                SetField(form, "_mouse", new Point(420, 500));
                Render(form, "apps-share-donut-hover", 1f);
                SetField(form, "_mouse", new Point(-100, -100));
                Render(form, "apps-share-150", 1.5f);

                SetField(form, "_appView", 3);
                Render(form, "apps-hours", 1f);
                SetField(form, "_mouse", new Point(621, 454));
                Render(form, "apps-hours-hover", 1f);
                SetField(form, "_mouse", new Point(-100, -100));
                Render(form, "apps-hours-150", 1.5f);

                // 点击回归:「切换」胶囊的 id 81 同样在 Dashboard 的 id<70 闸门之外,必须单独放行。
                ClickChip(form, 81);
                if ((int)GetField(form, "_appView") != 4) throw new Exception("点击「切换」没有切到视图 4");
                SetField(form, "_appView", 4);
                Render(form, "apps-switches", 1f);
                SetField(form, "_mouse", new Point(746, 500));
                Render(form, "apps-switches-hover", 1f);
                SetField(form, "_mouse", new Point(-100, -100));
                Render(form, "apps-switches-150", 1.5f);

                // 空状态:清空后画 APM 与占比。
                Store.History.Clear();
                Store.Total = new Counters();
                Store.RollDay(DateTime.Today);
                SetField(form, "_appView", 1);
                Render(form, "apps-apm-empty", 1f);
                SetField(form, "_appView", 2);
                Render(form, "apps-share-empty", 1f);
                SetField(form, "_appView", 3);
                Render(form, "apps-hours-empty", 1f);
                SetField(form, "_appView", 4);
                Render(form, "apps-switches-empty", 1f);

                typeof(Dashboard).GetMethod("OnFormClosed", Private).Invoke(form, new object[] { new FormClosedEventArgs(CloseReason.None) });
            }
            Console.WriteLine("Apps render: previews/apps-*.png written");
        }
        finally
        {
            try { foreach (string file in Directory.GetFiles(dir)) File.Delete(file); Directory.Delete(dir); } catch { }
            AppActivity.Rules.Clear();
        }
    }

    private static void Render(Dashboard form, string name, float scale)
    {
        // 客户区必须跟着缩放一起放大,否则 Cw = 1072/1.5 - 240 会把整页压成窄条。
        form.ClientSize = new Size((int)(1072 * scale), (int)(724 * scale));
        SetField(form, "_s", scale);
        using (Bitmap bitmap = new Bitmap((int)(1072 * scale), (int)(724 * scale)))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            typeof(Dashboard).GetMethod("OnPaint", Private).Invoke(form,
                new object[] { new PaintEventArgs(graphics, new Rectangle(Point.Empty, bitmap.Size)) });
            bitmap.Save(Path.Combine(OutputDirectory(), name + ".png"), ImageFormat.Png);
        }
    }

    private static string OutputDirectory()
    {
        string output = Environment.GetEnvironmentVariable("CLICKHEAT_PREVIEW_DIR");
        if (string.IsNullOrEmpty(output)) output = "previews";
        Directory.CreateDirectory(output);
        return output;
    }
}
