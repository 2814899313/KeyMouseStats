using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using KeyMouseStats;

/// <summary>
/// 按键排行「节奏」视图的离屏渲染验收。视图读的是 events_input_burst,
/// 所以这里把阴影双写真的起起来(原生库释放根重定向到临时目录),再手工灌入合成爆发段。
/// </summary>
internal static class KeysRhythmRender
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static void SetField(object target, string name, object value)
    {
        target.GetType().GetField(name, Private).SetValue(target, value);
    }

    private static void Main()
    {
        string bootRoot = Path.Combine(Path.GetTempPath(), "KeysRhythmBoot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(bootRoot);
        NativeBoot.RootOverride = bootRoot;
        try { Run(); }
        catch (Exception error)
        {
            string path = Path.Combine(Path.GetTempPath(), "keys-rhythm-render-error.txt");
            try { File.WriteAllText(path, error.ToString()); } catch { }
            Console.WriteLine("Keys rhythm render failed, see " + path);
            Environment.ExitCode = 1;
        }
        finally
        {
            try { ShadowPipeline.Stop(); } catch { }
            try { NativeBoot.ReleaseForTest(); } catch { }
            try { Directory.Delete(bootRoot, true); } catch { }
        }
    }

    private static void Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "KeysRhythm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Store.DataDirectory = dir;
        try
        {
            Store.History.Clear();
            Store.Total = new Counters();
            for (int back = 6; back >= 0; back--)
            {
                DayRecord day = new DayRecord();
                day.Date = DateTime.Today.AddDays(-back);
                day.ActiveSeconds = 3600;
                day.Keys = 24000;
                Store.History[day.Date] = day;
            }
            Store.RollDay(DateTime.Today);

            if (!ShadowPipeline.Start(NativeBoot.DataRoot()))
                throw new Exception("阴影双写没能启动,节奏视图拿不到数据: " + ShadowPipeline.Diagnosis);

            SeedBursts();

            using (Dashboard form = new Dashboard())
            {
                typeof(Dashboard).GetMethod("OnLoad", Private).Invoke(form, new object[] { EventArgs.Empty });
                SetField(form, "_s", 1f);
                form.ClientSize = new Size(1072, 724);
                SetField(form, "_tab", Enum.ToObject(typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 3));
                SetField(form, "_keyRange", 1);
                SetField(form, "_keyView", 3);
                Render(form, "keys-rhythm", 1f);
                Render(form, "keys-rhythm-150", 1.5f);
                typeof(Dashboard).GetMethod("OnFormClosed", Private).Invoke(form, new object[] { new FormClosedEventArgs(CloseReason.None) });
            }

            // 区间里一条爆发段都没有时必须走空态,而不是画一片空坐标系。
            // 爆发段在 SQLite 里,清 Store.History 动不了它;区间读还带 30 秒缓存,必须一起失效。
            using (KmsDb db = KmsDb.OpenWriter(FlowBoard.DatabasePath))
                db.Execute("DELETE FROM events_input_burst;", null);
            FlowBoard.Invalidate();
            Store.History.Clear();
            Store.Total = new Counters();
            Store.RollDay(DateTime.Today);
            using (Dashboard form = new Dashboard())
            {
                typeof(Dashboard).GetMethod("OnLoad", Private).Invoke(form, new object[] { EventArgs.Empty });
                SetField(form, "_s", 1f);
                form.ClientSize = new Size(1072, 724);
                SetField(form, "_tab", Enum.ToObject(typeof(Dashboard).GetNestedType("TabId", BindingFlags.NonPublic), 3));
                SetField(form, "_keyRange", 1);
                SetField(form, "_keyView", 3);
                Render(form, "keys-rhythm-empty", 1f);
                typeof(Dashboard).GetMethod("OnFormClosed", Private).Invoke(form, new object[] { new FormClosedEventArgs(CloseReason.None) });
            }
            Console.WriteLine("Keys rhythm render: previews/keys-rhythm*.png written");
        }
        finally
        {
            try { foreach (string file in Directory.GetFiles(dir)) File.Delete(file); Directory.Delete(dir); } catch { }
        }
    }

    /// <summary>每天 90 段,段均间隔跨满六个桶,退格率随日期缓慢爬升。</summary>
    private static void SeedBursts()
    {
        Random random = new Random(11);
        using (KmsDb db = KmsDb.OpenWriter(FlowBoard.DatabasePath))
        {
            for (int back = 6; back >= 0; back--)
            {
                DateTime day = DateTime.Today.AddDays(-back);
                string dayKey = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                long dayStart = FlowBoardData.DayStartMs(day);
                for (int i = 0; i < 90; i++)
                {
                    long start = dayStart + 3600000L + i * 900000L;
                    long keys = 6 + random.Next(0, 70);
                    double iki = 40 + random.Next(0, 900);
                    double backspace = Math.Min(0.4, 0.02 + (6 - back) * 0.025 + random.NextDouble() * 0.05);
                    db.Execute(
                        "INSERT INTO events_input_burst (start_ts_ms, end_ts_ms, day, key_count, iki_avg_ms, iki_var, " +
                        "backspace_rate, switch_count, process_path, category_id) VALUES (?,?,?,?,?,?,?,?,?,?);",
                        new object[] { start, start + keys * (long)iki, dayKey, keys, iki, iki * 3.1, backspace, 0, @"C:\Apps\Code.exe", -1 });
                }
            }
        }
    }

    private static void Render(Dashboard form, string name, float scale)
    {
        // 客户区必须跟着缩放一起放大,否则 Cw = ClientSize/_s 会把整页压成窄条。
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
