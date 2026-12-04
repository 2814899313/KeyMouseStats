using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>
/// 「时间洞察」页(原时段分布 + 使用洞察)的离屏验收:
///   · 24h 分布柱、作息矩阵(按星期平均 / 按具体日期)、150% 与空状态;
///   · 四枚视图胶囊与矩阵二级胶囊走 Rhythm 独立 id 空间(1000..1099);
///   · 2K 高度下柱子与矩阵的悬停命中覆盖实际绘制区域(不再写死 Cx,188,Cw,312);
///   · 矩阵悬停说明跟随当前时间范围,不再写死「近 90 天」。
/// 数据为 90 天合成作息(工作日白天高、周末中午高),不碰用户数据。
/// </summary>
internal static class HoursRender
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int _checks;

    private static void SetField(object target, string name, object value)
    {
        target.GetType().GetField(name, Private).SetValue(target, value);
    }

    private static object GetField(object target, string name)
    {
        return target.GetType().GetField(name, Private).GetValue(target);
    }

    private static object Call(object target, string name, params object[] args)
    {
        return target.GetType().GetMethod(name, Private).Invoke(target, args);
    }

    private static float Prop(object target, string name)
    {
        return (float)target.GetType().GetProperty(name, Private).GetValue(target, null);
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _checks++;
    }

    private static void Main()
    {
        try { Run(); }
        catch (Exception error)
        {
            string path = Path.Combine(Path.GetTempPath(), "hours-render-error.txt");
            try { File.WriteAllText(path, error.ToString()); } catch { }
            Console.WriteLine("Hours render failed, see " + path);
            Console.WriteLine(error.GetBaseException().Message);
            Environment.ExitCode = 1;
        }
    }

    private static void Seed()
    {
        Store.History.Clear();
        Store.Total = new Counters();
        DateTime now = DateTime.Now;
        for (int back = 89; back >= 0; back--)
        {
            DateTime date = DateTime.Today.AddDays(-back);
            // 每隔十几天缺一天记录,矩阵分母只算有记录日。
            if (back > 0 && back % 13 == 0) continue;
            DayRecord day = new DayRecord();
            day.Date = date;
            int weekday = ((int)date.DayOfWeek + 6) % 7;
            int lastHour = back == 0 ? Math.Max(1, now.Hour) : 23;
            for (int h = 0; h < 24; h++)
            {
                if (h > lastHour) break;
                int value;
                if (weekday >= 5) value = h >= 11 && h < 15 ? 260 : h >= 9 && h < 23 ? 60 : 10;
                else value = h >= 9 && h < 18 ? 420 : h >= 19 && h < 23 ? 180 : 15;
                if (back == 0 && h == now.Hour) value /= 4;
                day.HourKeys[h] = value;
                day.HourClicks[h] = value / 6;
                day.Keys += value;
                day.Clicks += value / 6;
                day.Wheel += value / 20;
                day.MoveMeters += value * 0.001;
                double minutes = Math.Min(60, 12 + value / 12.0);
                day.ActiveHours[h] = minutes * 60;
                day.ActiveSeconds += minutes * 60;
            }
            Store.History[day.Date] = day;
            Store.Total.Keys += day.Keys;
            Store.Total.Clicks += day.Clicks;
        }
        Store.RollDay(DateTime.Today);
    }

    private static void Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "HoursRender-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Store.DataDirectory = dir;
        try
        {
            Seed();
            Check(Dashboard.MatrixSampleNote(StatsTimeRange.Rolling7Days, 0, 1).Contains("近7天"), "矩阵说明跟随近7天");
            Check(Dashboard.MatrixSampleNote(StatsTimeRange.Rolling30Days, 6, 4) == "近30天内有 4 个周日有记录", "矩阵说明跟随近30天");
            Check(!Dashboard.MatrixSampleNote(StatsTimeRange.CalendarMonthToDate, 2, 3).Contains("90"), "矩阵说明不再写死近 90 天");
            Check(Dashboard.MatrixSampleNote(StatsTimeRange.Today, 3, 1).StartsWith("今日"), "今日范围使用今日文案");

            using (Dashboard form = new Dashboard())
            {
                typeof(Dashboard).GetMethod("OnLoad", Private).Invoke(form, new object[] { EventArgs.Empty });
                SetField(form, "_s", 1f);
                form.ClientSize = new Size(1072, 724);
                object hours = Enum.ToObject(typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 2);
                SetField(form, "_tab", hours);
                SetField(form, "_hourMetric", 0);

                // ---- 视图胶囊:独立 id 1000..1003,与旧 30..35 / 200..205 无关 ----
                for (int view = 0; view < Dashboard.RhythmViewCount; view++)
                {
                    Call(form, "ApplyChip", Dashboard.RhythmViewChipBase + view);
                    Check((int)GetField(form, "_hourView") == view, "视图胶囊 " + view + " 切换子视图");
                    Check(Convert.ToInt32(GetField(form, "_tab")) == 2, "视图胶囊不离开时间洞察");
                }
                Call(form, "ApplyChip", Dashboard.RhythmViewChipBase);
                Call(form, "ApplyChip", Dashboard.RhythmRangeChipBase + 1);
                Check((int)GetField(form, "_hourRange") == 1, "统一范围胶囊写入 _hourRange");
                Call(form, "ApplyChip", Dashboard.RhythmMetricChipBase + 2);
                Check((int)GetField(form, "_hourMetric") == 2, "指标胶囊写入 _hourMetric");
                Call(form, "ApplyChip", Dashboard.RhythmMetricChipBase);
                Call(form, "ApplyChip", 30);
                Call(form, "ApplyChip", 200);
                Check((int)GetField(form, "_hourView") == 0 && (int)GetField(form, "_hourRange") == 1, "旧 30 / 200 id 不再改动时间洞察");

                SetField(form, "_hourView", 0);
                SetField(form, "_hourRange", 5);
                Render(form, "hours-bars", 1f);
                SetField(form, "_hover", 10);
                Render(form, "hours-bars-hover", 1f);
                SetField(form, "_hover", -1);
                SetField(form, "_hourRange", 0);
                Render(form, "hours-bars-today", 1f);
                SetField(form, "_hourRange", 1);
                Render(form, "hours-bars-week", 1f);
                SetField(form, "_hourRange", 5);
                Render(form, "hours-bars-150", 1.5f);

                SetField(form, "_hourView", 1);
                Call(form, "ApplyChip", Dashboard.RhythmMatrixModeChipBase);
                Check((int)GetField(form, "_matrixMode") == 0, "矩阵二级胶囊:按星期平均");
                Render(form, "hours-matrix", 1f);
                SetField(form, "_mouse", new Point(586, 372));
                Render(form, "hours-matrix-hover", 1f);
                Check(((string)GetField(form, "_hoverDetail")).Contains("全部内有"), "按星期矩阵悬停说明使用当前范围(全部)");
                SetField(form, "_hourRange", 1);
                Render(form, "hours-matrix-hover-week", 1f);
                Check(((string)GetField(form, "_hoverDetail")).Contains("近7天内有"), "按星期矩阵悬停说明切到近7天");
                SetField(form, "_mouse", new Point(-100, -100));
                Render(form, "hours-matrix-week", 1f);
                SetField(form, "_hourRange", 0);
                Render(form, "hours-matrix-today", 1f);
                SetField(form, "_hourRange", 5);
                Render(form, "hours-matrix-150", 1.5f);

                Call(form, "ApplyChip", Dashboard.RhythmMatrixModeChipBase + 1);
                Check((int)GetField(form, "_matrixMode") == 1, "矩阵二级胶囊:按具体日期");
                Render(form, "hours-matrix-dates", 1f);
                SetField(form, "_mouse", new Point(586, 372));
                Render(form, "hours-matrix-dates-hover", 1f);
                SetField(form, "_mouse", new Point(-100, -100));
                Call(form, "ApplyChip", Dashboard.RhythmMatrixModeChipBase);

                VerifyTallHover(form, new Size(2560, 1380), 1f);
                VerifyTallHover(form, new Size(2560, 1380), 1.25f);
                VerifyTallHover(form, new Size(2560, 1392), 1.5f);
                VerifyTallHover(form, new Size(1072, 724), 1f);
                form.ClientSize = new Size(1072, 724);
                SetField(form, "_s", 1f);

                // 空状态:矩阵不能画成一块死色。
                Store.History.Clear();
                Store.Total = new Counters();
                Store.RollDay(DateTime.Today);
                SetField(form, "_hourView", 1);
                Render(form, "hours-matrix-empty", 1f);

                typeof(Dashboard).GetMethod("OnFormClosed", Private).Invoke(form, new object[] { new FormClosedEventArgs(CloseReason.None) });
            }
            Console.WriteLine("Hours render: " + _checks + " checks, previews/hours-*.png written");
        }
        finally
        {
            try { foreach (string file in Directory.GetFiles(dir)) File.Delete(file); Directory.Delete(dir); } catch { }
        }
    }

    /// <summary>
    /// 高窗口下柱子与矩阵格的下半部分必须能悬停:命中区与 HourChartRect(随 ElasticH 拉伸)同源。
    /// 同时走一遍真实 ComputeHover / 绘制,确认 _mouse → 内容坐标的链路也命中。
    /// </summary>
    private static void VerifyTallHover(Dashboard form, Size client, float scale)
    {
        form.ClientSize = client;
        client = form.ClientSize;
        SetField(form, "_s", scale);
        string tag = client.Width + "x" + client.Height + "@" + scale;
        float cw = Prop(form, "Cw");
        SetField(form, "_hourView", 0);
        RectangleF card = (RectangleF)Call(form, "HourChartRect");
        Check(card.Height >= 120f && card.Height <= RhythmSubviewLayout.ChartMaxHeight + 0.01f,
            "主卡片高度随视口自适应且在合理上限内: " + tag);
        bool tall = client.Height / scale > 900f;
        if (tall) Check(card.Bottom > 600f, "2K 高度下主卡片保持足够高度: " + tag);

        // ---- 24h 柱 ----
        float left = card.X + 50, right = card.Right - 16, slot = (right - left) / 24f;
        float[] ys = { card.Y + 40, card.Y + card.Height / 2, card.Bottom - 32, card.Bottom - 2 };
        foreach (int hour in new[] { 0, 10, 23 })
            foreach (float y in ys)
            {
                PointF p = new PointF(left + slot * (hour + 0.5f), y);
                Check((int)Call(form, "HourBarHoverAt", p) == hour, "24h 柱命中 " + hour + " 点 y=" + y + " " + tag);
            }
        Check((int)Call(form, "HourBarHoverAt", new PointF(left + slot * 5.5f, card.Bottom + 4)) == -1, "卡片外不命中: " + tag);
        Point bottomBar = Client(new PointF(left + slot * 18.5f, card.Bottom - 20), scale);
        SetField(form, "_mouse", bottomBar);
        Check((int)Call(form, "ComputeHover") == 18, "ComputeHover 在卡片底部命中 18 点: " + tag);
        SetField(form, "_hover", 18);
        Render(form, "hours-tall-bars-" + tag.Replace('@', '-'), client, scale);
        Check(((string)GetField(form, "_hoverDetail")).StartsWith("18:00"), "底部悬停写入明细: " + tag);
        SetField(form, "_hover", -1);

        // ---- 作息矩阵两种模式:最后一行(周日 / 今天)右下格 ----
        SetField(form, "_hourView", 1);
        card = (RectangleF)Call(form, "HourChartRect");
        for (int mode = 0; mode < 2; mode++)
        {
            SetField(form, "_matrixMode", mode);
            float gl = card.X + (mode == 1 ? 96f : 52f), gr = card.Right - (mode == 1 ? 116f : 16f);
            float maxGridWidth = 24f * (mode == 1 ? 52f : 56f);
            if (gr - gl > maxGridWidth)
            {
                float center = (gl + gr) / 2f;
                gl = center - maxGridWidth / 2f;
                gr = center + maxGridWidth / 2f;
            }
            float gt = card.Y + 70f, gb = card.Bottom - 30f;
            float cellW = (gr - gl) / 24f, cellH = (gb - gt) / 7f;
            foreach (int row in new[] { 0, 3, 6 })
                foreach (int col in new[] { 0, 12, 23 })
                {
                    PointF p = new PointF(gl + cellW * (col + 0.5f), gt + cellH * (row + 0.5f));
                    Check((int)Call(form, "HourMatrixHoverAt", p) == row * 24 + col,
                        "矩阵(模式 " + mode + ")命中 行" + row + "列" + col + " " + tag);
                }
            PointF last = new PointF(gl + cellW * 23.5f, gt + cellH * 6.5f);
            if (tall) Check(last.Y > 500f, "最后一行位于旧写死命中区之外: " + tag);
            SetField(form, "_mouse", Client(last, scale));
            Render(form, "hours-tall-matrix-" + mode + "-" + tag.Replace('@', '-'), client, scale);
            string detail = (string)GetField(form, "_hoverDetail");
            Check(detail.Length > 0, "矩阵最后一行悬停写入明细(模式 " + mode + "): " + tag);
            if (mode == 0) Check(detail.StartsWith("周日 23:00"), "按星期矩阵右下格是周日 23 点: " + tag + " → " + detail);
            else Check(detail.StartsWith(DateTime.Today.ToString("MM.dd ddd")), "按日期矩阵最后一行是今天: " + tag + " → " + detail);
            object[] args = { last, null, null };
            bool drill = (bool)Call(form, "InsightDateAt", args);
            Check(drill == (mode == 1), "只有按日期矩阵可下钻: " + tag);
            if (drill) Check((DateTime)args[1] == DateTime.Today, "按日期矩阵最后一行下钻到今天: " + tag);
        }
        SetField(form, "_matrixMode", 0);
        SetField(form, "_mouse", new Point(-100, -100));
        Check(cw > 0, "内容宽有效: " + tag);
    }

    private static Point Client(PointF content, float scale)
    {
        return new Point((int)Math.Round((content.X + 176) * scale), (int)Math.Round((content.Y + 64) * scale));
    }

    private static void Render(Dashboard form, string name, float scale)
    {
        Render(form, name, new Size((int)(1072 * scale), (int)(724 * scale)), scale);
    }

    private static void Render(Dashboard form, string name, Size size, float scale)
    {
        SetField(form, "_s", scale);
        using (Bitmap bitmap = new Bitmap(size.Width, size.Height))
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
