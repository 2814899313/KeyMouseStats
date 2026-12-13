using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using KeyMouseStats;

internal static class RenderDashboard
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Array NavigationOrder = (Array)typeof(Dashboard)
        .GetField("NavOrder", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
    private static void Set(Dashboard form, string name, object value)
    {
        typeof(Dashboard).GetField(name, Private).SetValue(form, value);
    }
    // Async theme image loading is decoupled via ThemeImages.Get+
    // background decode; render checks must wait deterministically instead
    // of racing the worker thread (resource is embedded, so it must resolve).
    private static void WaitFor(string resource)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(20);
        while (ThemeImages.Get(resource) == null)
        {
            if (DateTime.UtcNow > deadline)
                throw new Exception("Theme " + Store.ThemeId + " image never loaded: " + resource);
            Application.DoEvents();
            System.Threading.Thread.Sleep(10);
        }
    }
    private static void WaitTheme(Dashboard form)
    {
        // Even a theme without artwork must release the previous theme's pending requests.
        ThemeImages.EnsureTheme();
        foreach (string resource in ThemeAssets.ForTheme(Store.ThemeId)) WaitFor(resource);
        if (ThemeImages.Loading) throw new Exception("Theme " + Store.ThemeId + " is still loading");
        Set(form, "_loaderVisible", false);
    }
    [STAThread]
    private static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "kms-dashboard-render-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Store.DataDirectory = root;
            Store.DailyReportDay = DateTime.Today;
            RimeTextStats.PathOverride = Path.Combine(root, "commit_log.csv");
            StringBuilder csv = new StringBuilder();
            for (int day = 29; day >= 0; day--)
                for (int entry = 0; entry < 12; entry++)
                    csv.Append(DateTime.Today.AddDays(-day).AddHours(9).AddMinutes(entry * 10)
                        .ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture))
                        .AppendLine(",4,键鼠统计,code.exe,rime_ice,12,0");
            File.WriteAllText(RimeTextStats.PathOverride, csv.ToString(), new UTF8Encoding(false));
            Run();
        }
        catch (Exception error)
        {
            // The CLR's own unhandled-exception printer fails on this console, so write the
            // detail to a file instead of losing it.
            try
            {
                File.WriteAllText(Path.Combine("tests", "render-failure.log"),
                    error.GetType().FullName + ": " + error.Message + Environment.NewLine + error.StackTrace,
                    new UTF8Encoding(false));
            }
            catch { }
            throw;
        }
        finally
        {
            RimeTextStats.PathOverride = null;
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    private static void Run()
    {
        DateTime boundaryDay = new DateTime(2026, 9, 7);
        if (Dashboard.DistributionStart(boundaryDay, 0) != boundaryDay
            || Dashboard.DistributionStart(boundaryDay, 1) != boundaryDay.AddDays(-6)
            || Dashboard.DistributionStart(boundaryDay, 2) != boundaryDay.AddDays(-29)
            || Dashboard.DistributionStart(boundaryDay, 3) != new DateTime(2026, 9, 7)
            || Dashboard.DistributionStart(boundaryDay, 4) != new DateTime(2026, 9, 1)) throw new Exception("Distribution unified range boundaries");
        RectangleF ringTest=new RectangleF(0,0,100,100);long[] slices={1,1,0,2};
        if(Dashboard.DistributionHit(new PointF(50,0),ringTest,10,slices)!=0 || Dashboard.DistributionHit(new PointF(100,50),ringTest,10,slices)!=1 || Dashboard.DistributionHit(new PointF(50,100),ringTest,10,slices)!=3 || Dashboard.DistributionHit(new PointF(50,50),ringTest,10,slices)!=-1 || Dashboard.DistributionHit(new PointF(200,200),ringTest,10,slices)!=-1 || Dashboard.DistributionHit(new PointF(50,0),ringTest,10,new long[4])!=-1)throw new Exception("Ring hit testing");
        // Isolated sample data. Do not call Store.Load/Save or install any input hooks.
        Store.History.Clear();
        Store.Total = new Counters();
        Store.MouseDpi = 1600;
        Store.IdleThresholdSeconds = 60;
        ActivityMonitor.Status = "活跃";
        AppActivity.Rules.Clear();
        for (int i = 29; i >= 0; i--)
        {
            DayRecord day = new DayRecord();
            day.Date = DateTime.Today.AddDays(-i);
            day.Keys = 4700 + (i * 1793 % 6100);
            day.Clicks = 820 + (i * 277 % 1200);
            day.Left = day.Clicks * 8 / 10;
            day.Right = day.Clicks - day.Left - 25;
            day.Middle = 20; day.XButtons = 5;
            day.Wheel = 215 + i * 7;
            day.MoveMeters = 8.3 + (i * 11 % 80) / 10.0;
            day.ActiveSeconds = 6300; day.IdleSeconds = 1200;
            day.ActiveHours[9] = 3000; day.ActiveHours[10] = 2400; day.ActiveHours[11] = 900;
            day.Sessions.Add(new ActiveSession { Start = day.Date.AddHours(9).AddMinutes(10), End = day.Date.AddHours(10).AddMinutes(5), Seconds = 3300 });
            day.Sessions.Add(new ActiveSession { Start = day.Date.AddHours(10).AddMinutes(25), End = day.Date.AddHours(11).AddMinutes(15), Seconds = 3000 });
            day.IdlePeriods.Add(new ActiveSession { Start = day.Date.AddHours(10).AddMinutes(5), End = day.Date.AddHours(10).AddMinutes(25), Seconds = 1200 });
            string[] processes = { @"C:\Apps\Code.exe", @"C:\Games\cs2.exe", @"C:\Apps\chrome.exe", @"C:\Apps\chrome.exe",
                @"C:\Apps\WeChat.exe", @"C:\Windows\explorer.exe", @"C:\Apps\wps.exe", @"C:\Apps\Code.exe" };
            string[] titles = { "Dashboard.cs — 键鼠统计 — Visual Studio Code", "Counter-Strike 2", "设计课程 第 03 集 — 视频播放",
                "Windows API 开发文档", "微信", "项目文件夹", "季度报告.docx — WPS", "README.md — 项目说明" };
            int[] weights = { 40, 25, 10, 8, 6, 5, 4, 2 };
            long remainingKeys = day.Keys, remainingClicks = day.Clicks, remainingWheel = day.Wheel;
            day.HoldCount = 900; day.HoldTotalMs = 900 * 124; day.HoldMaxMs = 664;
            day.HoldActiveSeconds = 78;   // 区间并集:小于逐键之和(111.6 s)
            day.HoldBuckets[0] = 120; day.HoldBuckets[1] = 260; day.HoldBuckets[2] = 300;
            day.HoldBuckets[3] = 160; day.HoldBuckets[4] = 60;
            int[] holdKeys = { 87, 65, 83, 68, 32, 69, 70, 16 };
            for (int k = 0; k < holdKeys.Length; k++)
            {
                int samples = 120 - k * 10;
                day.Holds[holdKeys[k]] = new KeyHold { Count = samples, TotalMs = samples * (90 + k * 22), MaxMs = 90 + k * 22 + 40 };
            }
            for (int a = 0; a < processes.Length; a++)
            {
                AppUsage usage = new AppUsage { ProcessPath = processes[a], Title = titles[a],
                    Keys = a == 7 ? remainingKeys : day.Keys * weights[a] / 100,
                    Clicks = a == 7 ? remainingClicks : day.Clicks * weights[a] / 100,
                    Wheel = a == 7 ? remainingWheel : day.Wheel * weights[a] / 100 };
                remainingKeys -= usage.Keys; remainingClicks -= usage.Clicks; remainingWheel -= usage.Wheel;
                usage.HasKeyGroups = true;
                usage.KeyGroups[0] = usage.Keys * 35 / 100;
                usage.KeyGroups[1] = usage.Keys * 20 / 100;
                usage.KeyGroups[2] = usage.Keys * 12 / 100;
                usage.KeyGroups[3] = usage.Keys * 18 / 100;
                usage.KeyGroups[4] = usage.Keys - usage.KeyGroups[0] - usage.KeyGroups[1] - usage.KeyGroups[2] - usage.KeyGroups[3];
                day.Apps[usage.Id] = usage;
                if (a == 2) AppActivity.Rules[AppActivity.WindowRuleKey(usage)] = 2;
                if (a == 3) AppActivity.Rules[AppActivity.WindowRuleKey(usage)] = 0;
                if (a == 4 || a == 5) AppActivity.Rules[AppActivity.AppRuleKey(usage.ProcessPath)] = 3;
            }
            for (int h = 0; h < 24; h++)
            {
                day.HourKeys[h] = h >= 8 && h <= 22 ? (h * 173 + i * 43) % 800 : 0;
                day.HourClicks[h] = day.HourKeys[h] / 5;
            }
            int[] keys = { 32, 69, 65, 83, 84, 13, 8, 160, 162, 9 };
            for (int k = 0; k < keys.Length; k++) day.KeyCounts[keys[k]] = day.Keys / (k + 3);
            string[] combos = { "ctrl_c", "ctrl_v", "alt_tab", "ctrl_s", "win_shift_s", "ctrl_shift_s", "ctrl_z", "ctrl_f", "ctrl_tab", "ctrl_alt_win_shift_vk7b" };
            for (int k = 0; k < combos.Length; k++) day.ComboCounts[combos[k]] = 200 - k * 18;
            Store.History[day.Date] = day;
            Store.Total.Keys += day.Keys; Store.Total.Clicks += day.Clicks;
            Store.Total.Left += day.Left; Store.Total.Right += day.Right;
            Store.Total.Middle += day.Middle; Store.Total.XButtons += day.XButtons;
            Store.Total.MoveMeters += day.MoveMeters;
        }
        Store.RollDay(DateTime.Today);
        Directory.CreateDirectory("previews");
        // These files belonged to this fixture's old enum loop. Do not leave duplicate
        // Insights-alias screenshots looking like current navigation coverage.
        File.Delete(Path.Combine("previews", "report-entry-5.png"));
        for (int theme = 0; theme < ArtTheme.All.Length; theme++)
        {
            File.Delete(Path.Combine("previews", "theme-" + theme + "-page-5.png"));
            File.Delete(Path.Combine("previews", "theme-" + theme + "-page-5-150.png"));
        }
        using (Dashboard form = new Dashboard())
        {
            typeof(Dashboard).GetMethod("OnLoad", Private).Invoke(form, new object[] { EventArgs.Empty });
            Set(form, "_dpiScale", 1f);
            form.ClientSize = new Size(1072, 724);
            string[] names = { "overview", "trend", "hours", "keys", "apps", null, "text", "day", "heat" };
            foreach (object page in NavigationOrder)
            {
                FieldInfo tab = typeof(Dashboard).GetField("_tab", Private);
                tab.SetValue(form, page);
                string name = names[Convert.ToInt32(page)];
                Render(form, name, 1f);
                Render(form, name + "-150", 1.5f);
            }
            // 界面随窗口放大后,标准渲染的 100% 与 150% 仍是同一个逻辑尺寸;
            // 真正的"卡片变高"只在窄高窗口与 2K 上出现,这两档必须单独覆盖。
            foreach (object page in NavigationOrder)
            {
                typeof(Dashboard).GetField("_tab", Private).SetValue(form, page);
                string name = names[Convert.ToInt32(page)];
                Render(form, name + "-tall", 1f, 1200, 1000);
                Render(form, name + "-2k", 1f, 2560, 1440);
            }
            // Exercise translated chip hit targets after multiple paints.
            FieldInfo tabField = typeof(Dashboard).GetField("_tab", Private);
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 3));
            Render(form, "keys", 1f);
            ClickChip(form, 73);
            if (((int)typeof(Dashboard).GetField("_keyView", Private).GetValue(form) != 1)) throw new Exception("Combo view hit target failed");
            Render(form, "combos", 1f); Render(form, "combos-150", 1.5f);
            Set(form, "_keyView", 2);
            for(int layout=1;layout<=5;layout++)
            {
                Store.KeyboardLayout=layout;
                Render(form,"keyboard-layout-"+layout,1f);
            }
            Store.KeyboardLayout=1;
            for(int theme=0;theme<ArtTheme.All.Length;theme++) { Store.ThemeId=theme; Render(form,"keyboard-theme-"+theme,1f); }
            Store.ThemeId=0;Render(form,"keyboard-150",1.5f);
            // 1.7.6:热力图口径切到「累计按住时长」,并验证按住时长的悬停明细。
            Set(form,"_keyMetric",1);
            Render(form,"keyboard-hold",1f);
            Set(form,"_mouse",new Point(350,428));
            Render(form,"keyboard-hold-hover",1f);
            Set(form,"_mouse",new Point(-100,-100));
            // 1.8.0:点击热力图上的一个键下钻(三格统计切成该键),再按 Esc 回到全部按键。
            Render(form,"keyboard-drill-base",1f);   // 先画一帧,填充命中矩形与扫描码表
            List<RectangleF> caps=(List<RectangleF>)typeof(Dashboard).GetField("_keyboardHoverRects",Private).GetValue(form);
            List<int> caps2=(List<int>)typeof(Dashboard).GetField("_keyboardScans",Private).GetValue(form);
            int keyIndex=-1;
            for(int i=0;i<caps2.Count;i++) if(caps2[i]==17) { keyIndex=i; break; }   // W 键
            if(keyIndex<0) throw new Exception("keyboard hit rectangles were not recorded");
            PointF cap=new PointF(caps[keyIndex].X+caps[keyIndex].Width/2,caps[keyIndex].Y+caps[keyIndex].Height/2);
            Point capClick=new Point((int)(cap.X+176),(int)(cap.Y+64));
            typeof(Dashboard).GetMethod("OnMouseClick",Private).Invoke(form,new object[]{new MouseEventArgs(MouseButtons.Left,1,capClick.X,capClick.Y,0)});
            if((int)typeof(Dashboard).GetField("_selectedKeyScan",Private).GetValue(form)!=17)
                throw new Exception("keyboard drill-down hit target failed");
            if(((string)typeof(Dashboard).GetField("_crumb",Private).GetValue(form)).Length==0)
                throw new Exception("keyboard drill-down did not set the breadcrumb");
            Render(form,"keyboard-drill",1f);
            typeof(Dashboard).GetMethod("OnKeyDown",Private).Invoke(form,new object[]{new KeyEventArgs(Keys.Escape)});
            if((int)typeof(Dashboard).GetField("_selectedKeyScan",Private).GetValue(form)!=-1)
                throw new Exception("escape did not leave the drilled key");
            Set(form,"_keyMetric",0);
            Set(form,"_keyView",0);
            // 1.8.0:键盘导航(Tab 选筛选项 / Enter 激活 / 方向键翻页)与 Ctrl+C 复制。
            typeof(Dashboard).GetMethod("OnKeyDown",Private).Invoke(form,new object[]{new KeyEventArgs(Keys.Tab)});
            int focus=(int)typeof(Dashboard).GetField("_chipFocus",Private).GetValue(form);
            if(focus<0) throw new Exception("tab did not focus a filter chip");
            List<int> chipIds=(List<int>)typeof(Dashboard).GetField("_chipIds",Private).GetValue(form);
            int heatIndex=-1;
            for(int i=0;i<chipIds.Count;i++) if(chipIds[i]==74) { heatIndex=i; break; }
            if(heatIndex<0) throw new Exception("the keyboard heatmap chip was not registered");
            typeof(Dashboard).GetField("_chipFocus",Private).SetValue(form,heatIndex);
            typeof(Dashboard).GetMethod("OnKeyDown",Private).Invoke(form,new object[]{new KeyEventArgs(Keys.Enter)});
            if(((int)typeof(Dashboard).GetField("_keyView", Private).GetValue(form) != 2))
                throw new Exception("enter did not activate the focused chip");
            Render(form,"keyboard-nav-focus",1f);
            Set(form,"_mouse",new Point(350,428));
            Render(form,"keys-hover-detail",1f);
            string copied=(string)typeof(Dashboard).GetMethod("CopyText",Private).Invoke(form,null);
            if(string.IsNullOrEmpty(copied)) throw new Exception("ctrl+c copied nothing");
            Set(form,"_mouse",new Point(-100,-100));
            Set(form,"_keyView",0);
            int before=(int)Enum.ToObject(tabField.FieldType,tabField.GetValue(form));
            typeof(Dashboard).GetMethod("OnKeyDown",Private).Invoke(form,new object[]{new KeyEventArgs(Keys.Right)});
            if((int)Enum.ToObject(tabField.FieldType,tabField.GetValue(form))==before)
                throw new Exception("the right arrow did not change page");
            // 3.0:换页直接纯矢量重绘,不再有整页快照。这里仍取 0% / 50% / 100% 三帧,
            // 用于确认换页过程中不会重新出现旧页残影。
            Motion.ResetForTests();
            Motion.UseFakeClock(100000);
            Motion.Live = true;
            FieldInfo paintedTab = typeof(Dashboard).GetField("_paintedTab", Private);
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 3));
            paintedTab.SetValue(form, Enum.ToObject(paintedTab.FieldType, 5));   // 伪造「上一帧在别的页」
            Motion.Start("page", 150, Ease.Linear);
            Render(form, "page-transition-0", 1f);
            Motion.AdvanceFakeClock(75);
            Render(form, "page-transition-50", 1f);
            Motion.AdvanceFakeClock(75);
            Render(form, "page-transition-100", 1f);
            Motion.ResetForTests();
            Motion.Live = true;
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 1));
            Render(form, "trend", 1f);
            Render(form, "trend", 1f);
            ClickChip(form, 103);
            if ((int)typeof(Dashboard).GetField("_trendMetric", Private).GetValue(form) != 3)
                throw new Exception("Translated distance filter hit test failed");
            Render(form, "distance", 1f);
            ClickChip(form, 301);
            if (!(bool)typeof(Dashboard).GetField("_trendHourly", Private).GetValue(form)) throw new Exception("Hourly trend switch hit target failed");
            Render(form, "trend-hourly", 1f); Render(form, "trend-hourly-150", 1.5f);
            // 1.8.0:图表入场生长的关键帧(时段分布的柱子从基线长出)。
            Motion.ResetForTests();
            Motion.UseFakeClock(200000);
            Motion.Live = true;
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 2));
            Motion.Start("enter", 280, Ease.Linear);
            Render(form, "hours-enter-0", 1f);
            Motion.AdvanceFakeClock(140);
            Render(form, "hours-enter-50", 1f);
            Motion.AdvanceFakeClock(140);
            Render(form, "hours-enter-100", 1f);
            Motion.ResetForTests();
            Motion.Live = true;
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 1));   // 回到趋势页,后续预览仍属于它
            Set(form, "_hourlyCompareDays", 7); Render(form, "trend-hourly-compare-week", 1f);
            Set(form, "_hourlyTrendMetric", 2); Render(form, "trend-hourly-active", 1f);
            Set(form, "_hourlyTrendDay", DateTime.Today.AddDays(-80)); Render(form, "trend-hourly-missing", 1f);
            Set(form, "_hourlyTrendDay", DateTime.Today); Set(form, "_trendHourly", false);
            DateTime sampleNow = DateTime.Today.AddHours(12).AddMinutes(30);
            double[] hourly = Dashboard.HourlyValues(Store.Today, DateTime.Today, 0, sampleNow);
            if (hourly.Length != 24 || double.IsNaN(hourly[12]) || !double.IsNaN(hourly[13])) throw new Exception("Current hour included; future must remain missing");
            if (!double.IsNaN(Dashboard.HourlyValues(null, DateTime.Today, 0, sampleNow)[0])) throw new Exception("Missing day must not become zero");
            if (!double.IsNaN(Dashboard.HourlyValues(new DayRecord { Keys = 3 }, DateTime.Today, 2, sampleNow)[0])) throw new Exception("Legacy count must not imply time coverage");
            if (Dashboard.HourlyValues(Store.Today, DateTime.Today.AddDays(-1), 2, sampleNow)[9] != 50) throw new Exception("Active seconds converted to hourly minutes");
            ICollection chips = (ICollection)typeof(Dashboard).GetField("_chips", Private).GetValue(form);
            ICollection ids = (ICollection)typeof(Dashboard).GetField("_chipIds", Private).GetValue(form);
            if (chips.Count != ids.Count) throw new Exception("Chip IDs must match each rendered frame");
            ClickTab(form, 4);
            if (Convert.ToInt32(tabField.GetValue(form)) != 4) throw new Exception("Fifth navigation target failed");
            Render(form, "apps", 1f);
            ClickChip(form, 51);
            if (!(bool)typeof(Dashboard).GetField("_appsByWindow", Private).GetValue(form)) throw new Exception("Window grouping hit target failed");
            Render(form, "app-windows", 1f);
            ClickChip(form, 41);
            if ((int)typeof(Dashboard).GetField("_appPage", Private).GetValue(form) != 1) throw new Exception("App pagination hit target failed");
            Render(form, "app-windows-page2", 1f);

            // 1.7.4: the apps page gains a key-composition view (stacked segments + hover detail).
            Set(form, "_appsByWindow", false);
            Set(form, "_appPage", 0);
            Set(form, "_appKeyGroups", false);
            Render(form, "apps", 1f);
            ClickChip(form, 65);
            if (!(bool)typeof(Dashboard).GetField("_appKeyGroups", Private).GetValue(form))
                throw new Exception("Key composition chip hit target failed");
            Render(form, "app-keygroups", 1f); Render(form, "app-keygroups-150", 1.5f);
            int contentX = Convert.ToInt32(typeof(Dashboard).GetField("ContentX", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null));
            int contentY = Convert.ToInt32(typeof(Dashboard).GetField("ContentY", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null));
            Set(form, "_mouse", new Point(500 + contentX, 295 + contentY));
            Render(form, "app-keygroups-hover", 1f);
            Set(form, "_mouse", new Point(0, 0));

            // 1.8.0:应用对比——点两个「对比」chip,页脚给出并排对比;再点「清除对比」恢复提示。
            Set(form, "_appKeyGroups", false);
            Render(form, "apps", 1f);
            IList compareRects = (IList)typeof(Dashboard).GetField("_appCompareRects", Private).GetValue(form);
            if (compareRects.Count < 2) throw new Exception("the apps page did not register compare hit targets");
            for (int i = 0; i < 2; i++)
            {
                RectangleF rect = (RectangleF)compareRects[i];
                ClickContent(form, rect);
            }
            string compareSummary = (string)typeof(Dashboard).GetMethod("CompareSummary", Private).Invoke(form, null);
            if (string.IsNullOrEmpty(compareSummary)) throw new Exception("comparing two apps produced no summary");
            if (compareSummary.IndexOf("击键") < 0 || compareSummary.IndexOf('×') < 0)
                throw new Exception("the comparison summary dropped the keystroke ratio: " + compareSummary);
            // 没有观测时长的数据不该显示「0 秒 / 0 秒」这种噪音。
            if (compareSummary.IndexOf("时长") >= 0 && compareSummary.IndexOf("0 秒 / 0 秒") >= 0)
                throw new Exception("the comparison summary shows two zero durations: " + compareSummary);
            Render(form, "apps-compare", 1f);
            IList picked = (IList)typeof(Dashboard).GetField("_comparePicked", Private).GetValue(form);
            if (picked.Count != 2) throw new Exception("two compared apps were not kept");
            // 最多保留两个:再点第三个「对比」时,最早选的那个被替换掉(而不是被拒绝)。
            if (compareRects.Count > 2)
            {
                IList seeded = (IList)typeof(Dashboard).GetField("_comparePicked", Private).GetValue(form);
                object first = seeded[0];
                ClickContent(form, (RectangleF)compareRects[2]);
                IList after = (IList)typeof(Dashboard).GetField("_comparePicked", Private).GetValue(form);
                if (after.Count != 2) throw new Exception("the comparison kept more than two apps");
                bool droppedFirst = true;
                foreach (object row in after) if (ReferenceEquals(row, first)) droppedFirst = false;
                if (!droppedFirst) throw new Exception("the oldest compared app was not replaced");
                ClickContent(form, (RectangleF)compareRects[2]);   // 取消第三个 → 只剩最初选的第二个
                ClickContent(form, (RectangleF)compareRects[0]);   // 再选回第一个
                if (((IList)typeof(Dashboard).GetField("_comparePicked", Private).GetValue(form)).Count != 2)
                    throw new Exception("could not restore the two-app comparison");
            }
            RectangleF clearRect = (RectangleF)typeof(Dashboard).GetField("_appCompareClearRect", Private).GetValue(form);
            if (clearRect.Width <= 0) throw new Exception("the comparison clear target was not registered");
            // chip 必须落在页脚范围内,不能压住上一页/下一页。
            if (clearRect.X + clearRect.Width > 24 + 832 - 96)
                throw new Exception("the clear-comparison chip collides with the pager buttons");
            ClickContent(form, clearRect);
            if (((IList)typeof(Dashboard).GetField("_comparePicked", Private).GetValue(form)).Count != 0)
                throw new Exception("clearing the comparison did not work");
            if ((string)typeof(Dashboard).GetMethod("CompareSummary", Private).Invoke(form, null) != null)
                throw new Exception("the summary survived clearing the comparison");

            // 1.7.4: the keys page gains a hold-duration mode reusing the report data.
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 3));
            Set(form, "_keyView", 0);
            Set(form, "_keyView", 0);
            Set(form, "_keyMetric", 0);
            Render(form, "keys", 1f);
            ClickChip(form, 79);
            if (((int)typeof(Dashboard).GetField("_keyMetric", Private).GetValue(form) != 1))
                throw new Exception("Hold duration chip hit target failed");
            Render(form, "keys-hold", 1f); Render(form, "keys-hold-150", 1.5f);

            // 1.7.4: each panel page hands the report its matching page and the panel's current range.
            MethodInfo reportTab = typeof(Dashboard).GetMethod("ReportTabForPage", Private);
            MethodInfo currentRange = typeof(Dashboard).GetMethod("CurrentRange", Private);
            object[] range = new object[] { null, null };
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 4));
            Set(form, "_appKeyGroups", true);
            if ((int)reportTab.Invoke(form, null) != 0) throw new Exception("Key-composition mode must open the habit report page");
            Set(form, "_appKeyGroups", false);
            if ((int)reportTab.Invoke(form, null) != 0) throw new Exception("Apps page must open the habit report page");
            Set(form, "_appDays", 90);
            currentRange.Invoke(form, range);
            if ((DateTime)range[1] != DateTime.Today || (DateTime)range[0] != DateTime.Today.AddDays(-89))
                throw new Exception("Apps page must hand over its 90-day filter");
            Set(form, "_appDays", 1);
            currentRange.Invoke(form, range);
            if ((DateTime)range[0] != DateTime.Today || (DateTime)range[1] != DateTime.Today)
                throw new Exception("A single-day filter must hand over a one-day range");
            Set(form, "_keyMetric", 1); Set(form, "_keyRange", 1);
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 3));
            if ((int)reportTab.Invoke(form, null) != 4) throw new Exception("Hold mode must open the hold report page");
            currentRange.Invoke(form, range);
            if ((DateTime)range[0] != DateTime.Today.AddDays(-6)) throw new Exception("Keys page must hand over its 7-day filter");
            Set(form, "_keyMetric", 0); Set(form, "_keyRange", 0);
            if ((int)reportTab.Invoke(form, null) != 4) throw new Exception("Keys page must open the hold report page");

            // Render every sidebar page; the old report-entry chip is no longer in the footer.
            foreach (object page in NavigationOrder)
            {
                tabField.SetValue(form, page);
                Set(form, "_keyMetric", 0);
                Set(form, "_appKeyGroups", false);
                Render(form, "report-entry-" + Convert.ToInt32(page), 1f);
                // 2.3.x 起页脚不再提供「在报告中查看」入口(id 45 只在点击分发里),这里只负责渲染页面。
            }
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 2));
            Set(form, "_hourMetric", 2);
            Render(form, "hours-active", 1f);
            Render(form, "hours-active-150", 1.5f);
            using (SessionDetails details = new SessionDetails()) RenderDialog(details, "sessions");
            using (ActivitySettings settings = new ActivitySettings()) RenderDialog(settings, "activity-settings");
            long[] categoryTotals;
            AppActivity.Row ruleRow = AppActivity.Aggregate(new DayRecord[] { Store.Today }, true, out categoryTotals)[0];
            using (AppCategoryDialog rules = new AppCategoryDialog(ruleRow)) RenderDialog(rules, "category-rules");
            using (StatisticsReport report = new StatisticsReport(DateTime.Today))
            {
                ReportDeck tabs = (ReportDeck)typeof(StatisticsReport).GetField("_tabs", Private).GetValue(report);
                for (int page = 0; page < tabs.TabPages.Count; page++) { tabs.SelectedIndex = page; RenderDialog(report, "statistics-report-" + page); }
            }
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 4));
            Set(form, "_onlyUnclassified", true); Set(form, "_appsByWindow", true);
            Render(form, "apps-pending-empty", 1f);
            // 把 Code.exe 的一个窗口标成未分类:同一进程跨用途时,按应用粒度的待标注应当只留下未分类那部分。
            AppUsage pendingWindow = new AppUsage { ProcessPath = @"C:\Apps\Code.exe", Title = "README.md — 项目说明" };
            AppActivity.Rules[AppActivity.WindowRuleKey(pendingWindow)] = 4;
            Render(form, "apps-pending-by-window", 1f);
            Set(form, "_appsByWindow", false);
            Render(form, "apps-pending-by-app", 1f);
            AppActivity.Rules.Remove(AppActivity.WindowRuleKey(pendingWindow));
            Set(form, "_onlyUnclassified", false); Set(form, "_appsByWindow", false);
            Set(form, "_dpiScale", 1f);
            ClickTab(form, 2);
            if (Convert.ToInt32(tabField.GetValue(form)) != 2) throw new Exception("Time insight navigation failed");
            typeof(Dashboard).GetMethod("ApplyChip", Private).Invoke(form, new object[] { Dashboard.RhythmViewChipBase + Dashboard.RhythmViewCalendar });
            if ((int)typeof(Dashboard).GetField("_hourView", Private).GetValue(form) != Dashboard.RhythmViewCalendar) throw new Exception("Calendar view chip failed");
            Render(form, "insights-calendar", 1f); Render(form, "insights-calendar-150", 1.5f);
            Set(form, "_calendarMetric", 1); Render(form, "insights-calendar-keys", 1f);
            Set(form, "_calendarMetric", 0);
            Render(form, "insights-calendar", 1f);
            DateTime calFirst = (DateTime)typeof(Dashboard).GetField("_insightCalendarFirst", Private).GetValue(form);
            DateTime calLast = (DateTime)typeof(Dashboard).GetField("_insightCalendarLast", Private).GetValue(form);
            int calDays = (int)(calLast - calFirst).TotalDays + 1;
            if (calDays < 91 || calDays > 371) throw new Exception("Calendar span out of range: " + calDays);
            DateTime calMonday = (DateTime)typeof(Dashboard).GetField("_insightCalendarMonday", Private).GetValue(form);
            float calX = (float)typeof(Dashboard).GetField("_insightCalendarX", Private).GetValue(form);
            float calY = (float)typeof(Dashboard).GetField("_insightCalendarY", Private).GetValue(form);
            float calPitch = (float)typeof(Dashboard).GetField("_insightCalendarCell", Private).GetValue(form)
                + (float)typeof(Dashboard).GetField("_insightCalendarGap", Private).GetValue(form);
            int todayOffset = (int)(DateTime.Today - calMonday).TotalDays;
            typeof(Dashboard).GetMethod("OnMouseClick", Private).Invoke(form,
                new object[] { new MouseEventArgs(MouseButtons.Left, 1, (int)(calX + todayOffset / 7 * calPitch + 176 + 3), (int)(calY + todayOffset % 7 * calPitch + 64 + 3), 0) });
            if ((int)typeof(Dashboard).GetField("_hourView", Private).GetValue(form) != Dashboard.RhythmViewTimeline) throw new Exception("Calendar drilldown failed");
            Render(form, "insights-timeline", 1f); Render(form, "insights-timeline-150", 1.5f);
            Set(form, "_hourView", Dashboard.RhythmViewMatrix); Set(form, "_matrixMode", 1);
            Render(form, "insights-week", 1f); Render(form, "insights-week-150", 1.5f);
            Set(form, "_matrixMode", 0);
            for (int theme = 0; theme < ArtTheme.All.Length; theme++)
            {
                Store.ThemeId = theme;
                WaitTheme(form);
                Set(form, "_hourView", Dashboard.RhythmViewHours);
                foreach (object page in NavigationOrder)
                {
                    tabField.SetValue(form, page);
                    string name = "theme-" + theme + "-page-" + Convert.ToInt32(page);
                    Render(form, name, 1f);
                    Render(form, name + "-150", 1.5f);
                }
                tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 2));
                Set(form, "_hourView", Dashboard.RhythmViewTimeline);
                Render(form, "theme-" + theme + "-timeline-150", 1.5f);
                Set(form, "_hourView", Dashboard.RhythmViewHours);
            }
            // Switching themes releases their artwork; reactivate and wait before asserting.
            Store.ThemeId = 5;
            WaitTheme(form);
            if(!NikkiArt.HasArtwork)throw new Exception("Embedded Nikki artwork missing");
            if(!NikkiArt.HasEmotes)throw new Exception("Embedded emote atlas missing");
            foreach(object page in NavigationOrder)if(!NikkiArt.HasPageArtwork(Convert.ToInt32(page)))throw new Exception("Missing page portrait "+page);
            tabField.SetValue(form,Enum.ToObject(tabField.FieldType,3));Set(form,"_keyView",2);Store.KeyboardLayout=1;
            Render(form,"nikki-heatmap",1f);
            object plate=typeof(Dashboard).GetField("_keyboardPlate",Private).GetValue(form);
            Render(form,"nikki-heatmap-cached",1f);
            if(!object.ReferenceEquals(plate,typeof(Dashboard).GetField("_keyboardPlate",Private).GetValue(form)))throw new Exception("Static keyboard surface should be reused");
            long originalE=Store.Today.KeyCounts[69];Store.Today.KeyCounts[69]=originalE+100000;
            Render(form,"nikki-champion-narrow",1f);
            if(object.ReferenceEquals(plate,typeof(Dashboard).GetField("_keyboardPlate",Private).GetValue(form)))throw new Exception("Changed key counts must rebuild the keyboard surface");
            plate=typeof(Dashboard).GetField("_keyboardPlate",Private).GetValue(form);
            Set(form,"_mouse",new Point(350,428));Render(form,"nikki-champion-hover",1f);
            if(!object.ReferenceEquals(plate,typeof(Dashboard).GetField("_keyboardPlate",Private).GetValue(form)))throw new Exception("Hover must reuse the keyboard surface");
            Render(form,"nikki-champion-150",1.5f);
            if(object.ReferenceEquals(plate,typeof(Dashboard).GetField("_keyboardPlate",Private).GetValue(form)))throw new Exception("DPI changes must rebuild the keyboard surface");
            Set(form,"_mouse",new Point(-100,-100));Store.Today.KeyCounts[69]=originalE;Set(form,"_keyView",0);

            using(NikkiNotice notice=new NikkiNotice("示例提示：主题资源已嵌入程序。", "操作完成", MessageBoxButtons.OK)) RenderDialog(notice,"nikki-notice");
            using(DistanceSettings themedDistance=new DistanceSettings(new RawMouseInput())) RenderDialog(themedDistance,"nikki-distance");
            using(SessionDetails themedSessions=new SessionDetails()) RenderDialog(themedSessions,"nikki-sessions");
            using(ActivitySettings themedActivity=new ActivitySettings()) RenderDialog(themedActivity,"nikki-activity-settings");
            using(AppCategoryDialog themedRules=new AppCategoryDialog(ruleRow)) RenderDialog(themedRules,"nikki-rules");
            using(StatisticsReport themedReport=new StatisticsReport(DateTime.Today)) RenderDialog(themedReport,"nikki-report");
            tabField.SetValue(form,Enum.ToObject(tabField.FieldType,2));Set(form,"_hourView",Dashboard.RhythmViewCalendar);Render(form,"nikki-calendar",1f);Set(form,"_hourView",Dashboard.RhythmViewHours);
            Store.ThemeId=6;
            WaitTheme(form);
            if(!HaloArt.HasIcons)throw new Exception("Missing Halo icons");
            // 1.8.0:换主题的交叉淡化关键帧(用假时钟钉住时间轴;离屏渲染本来不做动效,
            // 所以这里直接按生产代码在可见时的做法记下旧底色)。
            Motion.ResetForTests();
            Motion.UseFakeClock(300000);
            Motion.Live = true;
            Set(form,"_paintedTheme",0);
            typeof(Dashboard).GetField("_themeScrim",Private).SetValue(form,Color.FromArgb(255,12,18,24));
            Motion.Start("themefade",220,Ease.Linear);
            Render(form,"theme-fade-0",1f);
            if(((Color)typeof(Dashboard).GetField("_themeScrim",Private).GetValue(form))==Color.Empty)
                throw new Exception("theme fade did not keep the previous background");
            Motion.AdvanceFakeClock(110);
            Render(form,"theme-fade-50",1f);
            Motion.AdvanceFakeClock(110);
            Render(form,"theme-fade-100",1f);
            if(((Color)typeof(Dashboard).GetField("_themeScrim",Private).GetValue(form))!=Color.Empty)
                throw new Exception("theme fade should release the scrim once it finishes");
            Motion.ResetForTests();
            Motion.Live = true;
            foreach(object page in NavigationOrder)if(!HaloArt.HasScene(Convert.ToInt32(page)))throw new Exception("Missing Halo scene "+page);
            tabField.SetValue(form,Enum.ToObject(tabField.FieldType,3));Set(form,"_keyView",2);
            Render(form,"halo-heatmap",1f);
            object haloPlate=typeof(Dashboard).GetField("_keyboardPlate",Private).GetValue(form);
            Store.ThemeId=5;Render(form,"nikki-after-halo",1f);
            if(object.ReferenceEquals(haloPlate,typeof(Dashboard).GetField("_keyboardPlate",Private).GetValue(form)))throw new Exception("Theme switch must rebuild key colors and emblems");
            Store.ThemeId=6;Render(form,"halo-heatmap-150",1.5f);Set(form,"_keyView",0);
            using(StatisticsReport report=new StatisticsReport(DateTime.Today))RenderDialog(report,"halo-report");
            using(ActivitySettings settings=new ActivitySettings())RenderDialog(settings,"halo-settings");
            using(AppCategoryDialog rules=new AppCategoryDialog(ruleRow))RenderDialog(rules,"halo-rules");
            Store.ThemeId=7;
            WaitTheme(form);
            tabField.SetValue(form,Enum.ToObject(tabField.FieldType,0));Set(form,"_overviewKeyboard",true);Render(form,"overview-keyboard",1f);Render(form,"overview-keyboard-150",1.5f);Set(form,"_mouse",new Point(370,413));Render(form,"overview-keyboard-hover",1f);Set(form,"_mouse",new Point(-100,-100));Set(form,"_overviewKeyboard",false);
            if(!ResidentArt.HasIcons)throw new Exception("Missing Resident icons");
            foreach(object page in NavigationOrder)if(!ResidentArt.HasScene(Convert.ToInt32(page)))throw new Exception("Missing Resident scene "+page);
            tabField.SetValue(form,Enum.ToObject(tabField.FieldType,3));Set(form,"_keyView",2);
            Render(form,"resident-heatmap",1f);Render(form,"resident-heatmap-150",1.5f);
            Set(form,"_keyView",0);
            using(ActivitySettings settings=new ActivitySettings())RenderDialog(settings,"resident-settings");
            using(StatisticsReport report=new StatisticsReport(DateTime.Today))RenderDialog(report,"resident-report");
            tabField.SetValue(form,Enum.ToObject(tabField.FieldType,0));
            long[] apmHistory=(long[])typeof(LiveRate).GetField("_trend",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
            for(int i=0;i<300;i++)apmHistory[i]=(long)(80+60*Math.Sin(i/24.0));
            Render(form,"apm-five-minutes",1f);Render(form,"apm-five-minutes-150",1.5f);LiveRate.Reset();
            using(GameHud hud=new GameHud())
            {
                PropertyInfo styles=typeof(GameHud).GetProperty("CreateParams",Private);
                int normal=((CreateParams)styles.GetValue(hud,null)).ExStyle;
                if((normal&0x08080020)!=0x08080020)throw new Exception("HUD transparency/no-activation styles");
                RenderDialog(hud,"game-hud");hud.Editing=true;
                if((((CreateParams)styles.GetValue(hud,null)).ExStyle&0x20)!=0)throw new Exception("HUD editing must disable pass through");
                RenderDialog(hud,"game-hud-edit");hud.Editing=false;
                if((((CreateParams)styles.GetValue(hud,null)).ExStyle&0x20)==0)throw new Exception("HUD pass through restored");
            }
            Store.ThemeId=8;
            WaitTheme(form);
            if(!MinecraftArt.HasIcons)throw new Exception("Minecraft icons missing");
            foreach(object page in NavigationOrder)if(!MinecraftArt.HasScene(Convert.ToInt32(page)))throw new Exception("Minecraft scene missing "+page);
            tabField.SetValue(form,Enum.ToObject(tabField.FieldType,3));Set(form,"_keyView",2);
            Render(form,"minecraft-heatmap",1f);Render(form,"minecraft-heatmap-150",1.5f);Set(form,"_keyView",0);
            using(ActivitySettings settings=new ActivitySettings())RenderDialog(settings,"minecraft-settings");
            Store.ThemeId = 0;
            Store.History.Clear(); Store.Total = new Counters(); Store.MouseDpi = 0;
            Store.RollDay(DateTime.Today);
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 3));
            Render(form, "combos-empty", 1f);
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 4));
            Render(form, "apps-empty", 1f);
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 0));
            Render(form, "empty", 1f);
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 2));
            for (int v = 0; v < Dashboard.RhythmViewCount; v++) { Set(form, "_hourView", v); Render(form, "insights-empty-" + v, 1f); }
            Set(form, "_hourView", Dashboard.RhythmViewHours);
            // 读取失败横幅与胶囊按下态在正常渲染里永远不会出现,不加用例就没人看得见它们长什么样。
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 0));
            Store.LoadFailed = true;
            Render(form, "load-failed", 1f);
            Store.LoadFailed = false;
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 1));
            Render(form, "chip-pressed-base", 1f);   // 先画一帧,命中矩形才会登记
            PressChip(form, 90);
            Render(form, "chip-pressed", 1f);
            ReleasePress(form);
            Set(form, "_pressedTab", 2);
            Render(form, "tab-pressed", 1f);
            Set(form, "_pressedTab", -1);
            Store.ThemeId = 1;
            Render(form, "chip-pressed-light-base", 1f);
            PressChip(form, 90);
            Render(form, "chip-pressed-light", 1f);
            ReleasePress(form);
            tabField.SetValue(form, Enum.ToObject(tabField.FieldType, 0));
            Store.LoadFailed = true;
            Render(form, "load-failed-light", 1f);
            Store.LoadFailed = false;
            Store.ThemeId = 0;
            // Native smoke check against a hidden test window; no input hooks or persisted user data.
            ActivityMonitor.Register(form.Handle);
            ActivityMonitor.Tick();
            if (ActivityMonitor.Status == "会话检测不可用" || ActivityMonitor.Status == "无法读取空闲状态")
                throw new Exception("Native idle/session API smoke check failed");
            ActivityMonitor.Unregister(form.Handle);
            typeof(Dashboard).GetMethod("OnFormClosed", Private).Invoke(form,
                new object[] { new FormClosedEventArgs(CloseReason.None) });
        }
        Console.WriteLine("Rendered " + NavigationOrder.Length + " navigation pages across " + ArtTheme.All.Length
            + " themes at 100% and 150%, plus 1200x1000 and 2560x1440 at 100%; theme assets, settled footers, empty states and interaction checks passed.");
    }
    /// <summary>把某个 chip 置为按下态:坐标从当前帧的 _chips / _chipIds 反查,不硬编码像素。</summary>
    private static void PressChip(Dashboard form, int id)
    {
        IList chips = (IList)typeof(Dashboard).GetField("_chips", Private).GetValue(form);
        IList ids = (IList)typeof(Dashboard).GetField("_chipIds", Private).GetValue(form);
        for (int i = 0; i < ids.Count && i < chips.Count; i++)
        {
            if (Convert.ToInt32(ids[i]) != id) continue;
            RectangleF rect = (RectangleF)chips[i];
            Set(form, "_pressing", true);
            Set(form, "_pressId", id);
            Set(form, "_pressPoint", new PointF(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f));
            return;
        }
        throw new Exception("Chip " + id + " is not registered on the current page");
    }

    private static void ReleasePress(Dashboard form)
    {
        Set(form, "_pressing", false);
        Set(form, "_pressId", -1);
        Set(form, "_pressPoint", PointF.Empty);
    }

    /// <summary>点击当前帧注册的 chip:坐标从 _chips / _chipIds 反查,不硬编码像素。</summary>
    private static void ClickChip(Dashboard form, int id)
    {
        IList chips = (IList)typeof(Dashboard).GetField("_chips", Private).GetValue(form);
        IList ids = (IList)typeof(Dashboard).GetField("_chipIds", Private).GetValue(form);
        int contentX = Convert.ToInt32(typeof(Dashboard).GetField("ContentX", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null));
        int contentY = Convert.ToInt32(typeof(Dashboard).GetField("ContentY", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null));
        for (int i = 0; i < ids.Count && i < chips.Count; i++)
        {
            if (Convert.ToInt32(ids[i]) != id) continue;
            RectangleF rect = (RectangleF)chips[i];
            typeof(Dashboard).GetMethod("OnMouseClick", Private).Invoke(form, new object[] { new MouseEventArgs(MouseButtons.Left, 1,
                (int)(rect.X + rect.Width / 2) + contentX, (int)(rect.Y + rect.Height / 2) + contentY, 0) });
            return;
        }
        throw new Exception("Chip " + id + " is not registered on the current page");
    }

    /// <summary>点击内容坐标系里的矩形:按当前 _s 换算回窗口坐标,再走 OnMouseClick 的 ToBase。</summary>
    private static void ClickContent(Dashboard form, RectangleF content)
    {
        int contentX = Convert.ToInt32(typeof(Dashboard).GetField("ContentX", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null));
        int contentY = Convert.ToInt32(typeof(Dashboard).GetField("ContentY", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null));
        float s = Convert.ToSingle(typeof(Dashboard).GetField("_s", Private).GetValue(form));
        if (s <= 0) s = 1f;
        int x = (int)Math.Round((content.X + content.Width / 2 + contentX) * s);
        int y = (int)Math.Round((content.Y + content.Height / 2 + contentY) * s);
        typeof(Dashboard).GetMethod("OnMouseClick", Private).Invoke(form,
            new object[] { new MouseEventArgs(MouseButtons.Left, 1, x, y, 0) });
    }

    /// <summary>点击窗口坐标系里的矩形(左栏页面按钮不在内容坐标系里,不吃 ContentX/ContentY)。</summary>
    private static void ClickWindow(Dashboard form, RectangleF window)
    {
        float s = Convert.ToSingle(typeof(Dashboard).GetField("_s", Private).GetValue(form));
        if (s <= 0) s = 1f;
        int x = (int)Math.Round((window.X + window.Width / 2) * s);
        int y = (int)Math.Round((window.Y + window.Height / 2) * s);
        typeof(Dashboard).GetMethod("OnMouseClick", Private).Invoke(form,
            new object[] { new MouseEventArgs(MouseButtons.Left, 1, x, y, 0) });
    }

    /// <summary>
    /// 点左栏第 index 页。坐标取自本帧的 _tabRects,不写死像素:
    /// 2.0.4 把 6 页扩到 8 页、行距 54→42 之后,原来写死的 y=383/438 会点到隔壁页。
    /// </summary>
    private static void ClickTab(Dashboard form, int index)
    {
        RectangleF[] rects = (RectangleF[])typeof(Dashboard).GetField("_tabRects", Private).GetValue(form);
        ClickWindow(form, rects[index]);
    }

    private static void Render(Dashboard form, string name, float scale)
    {
        Render(form, name, scale, 1072, 724);
    }

    private static void Render(Dashboard form, string name, float scale, int logicalWidth, int logicalHeight)
    {
        WaitTheme(form);
        int page = Convert.ToInt32(typeof(Dashboard).GetField("_tab", Private).GetValue(form));
        if (page == 6) form.PrepareTextPage();
        else if (page == 7) form.PrepareDayPage();
        // Model the settled UI without sleeping 2.5 seconds after every status-producing action.
        Set(form, "_statusUntil", DateTime.MinValue);
        Size client = new Size((int)(logicalWidth * scale), (int)(logicalHeight * scale));
        form.ClientSize = client;
        client = form.ClientSize;
        // 缩放由产品自己从 DPI 比例与窗口尺寸推导,渲染器只给 DPI 输入。
        Set(form, "_dpiScale", scale);
        typeof(Dashboard).GetMethod("SyncScaleToWindow", Private).Invoke(form, null);
        using (Bitmap bitmap = new Bitmap(client.Width, client.Height))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            typeof(Dashboard).GetMethod("OnPaint", Private).Invoke(form,
                new object[] { new PaintEventArgs(graphics, new Rectangle(Point.Empty, bitmap.Size)) });
            if ((bool)typeof(Dashboard).GetField("_loaderVisible", Private).GetValue(form))
                throw new Exception(name + ": loading overlay hid the footer");
            if (bitmap.GetPixel(bitmap.Width - 1, bitmap.Height - 1).A != 255)
                throw new Exception(name + ": the scene did not fill the output bitmap");
            string hint = (string)typeof(Dashboard).GetMethod("FooterHint", Private).Invoke(form, null);
            string status = (string)typeof(Dashboard).GetMethod("StatusText", Private).Invoke(form, new object[] { hint });
            if (status != hint) throw new Exception(name + ": transient status hid the footer");
            bitmap.Save(Path.Combine("previews", name + ".png"), ImageFormat.Png);
        }
    }
    private static void RenderDialog(Form form, string name)
    {
        IntPtr formHandle = form.Handle;
        CreateChildHandles(form);
        form.PerformLayout();
        using (Bitmap bitmap = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
            bitmap.Save(Path.Combine("previews", name + ".png"), ImageFormat.Png);
        }
    }
    private static void CreateChildHandles(Control parent)
    {
        foreach (Control control in parent.Controls)
        {
            IntPtr childHandle = control.Handle;
            CreateChildHandles(control);
        }
    }
}
