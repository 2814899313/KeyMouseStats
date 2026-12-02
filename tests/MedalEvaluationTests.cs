using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using KeyMouseStats;

internal static class MedalEvaluationTests
{
    private static int _checks;
    private static readonly DateTime Origin = new DateTime(2025, 1, 6);
    private static void Check(bool value, string label) { if (!value) throw new Exception(label); _checks++; }
    private static void Main() { Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("MedalEvaluationTests", Run); }
    private static MedalHallSnapshot Eval(MedalEvaluationInput input, HanziCollectionSnapshot hanzi, MedalFlowHistory flow)
    { return MedalEvaluationService.Evaluate(input, hanzi, flow, Origin.AddYears(2)); }
    private static void Run()
    {
        Check(MedalCatalog.All.Length == 48, "48 specs");
        Check(MedalCatalog.Cabinets.Length == 4, "four themed cabinets");
        int[] cabinets = new int[4]; HashSet<string> ids = new HashSet<string>();
        for (int i = 0; i < MedalCatalog.All.Length; i++)
        {
            ProceduralMedalSpec spec = MedalCatalog.All[i];
            Check(spec.Index == i, "catalog order is the stable ledger index");
            cabinets[spec.Cabinet]++; Check(ids.Add(spec.Id), "unique IDs");
            Check(spec.IsEgg ? spec.Thresholds.Length == 0 : spec.Thresholds.Length == 4, "eggs have no thresholds, tiers have four");
            if (!spec.IsEgg) for (int t = 1; t < 4; t++) Check(spec.Thresholds[t] > spec.Thresholds[t - 1], "thresholds strictly ascending " + spec.Id);
        }
        for (int i = 0; i < 4; i++) Check(cabinets[i] == 12, "each cabinet holds 12 medals");
        // 原 24 枚的 ID 与阈值是台账兼容的根基，逐一钉死。
        string[] legacy = { "key.crusher","key.telegraph","key.regret","key.copypasta","key.spacebar","key.ctrl_s","mouse.golden_hand","mouse.wheel_master",
            "mouse.marathon","mouse.sonic_apm","flow.time_chamber","flow.time_lord","flow.perpetual","flow.deep_diver","rhythm.cultivator","rhythm.early_bird",
            "rhythm.weekend","rime.collector","rime.rare_hunter","rime.one_shot","easter.new_year","easter.ambidextrous","easter.one_finger","easter.symmetry" };
        for (int i = 0; i < legacy.Length; i++) Check(MedalCatalog.All[i].Id == legacy[i], "legacy medal keeps index and ID " + legacy[i]);
        Check(MedalCatalog.All[0].Thresholds[3] == 1000000 && MedalCatalog.All[8].Thresholds[2] == 42195 && MedalCatalog.All[19].Thresholds[0] == 3, "legacy thresholds unchanged");
        Check(MedalCatalog.MaxStars == 44 * 4 + 4 + 3 + 3 + 4, "max stars counts eggs at their direct tier");
        Check(Eval(null, null, null).Unlocked == 0, "empty history remains locked");
        ScalarPromotions(); CountedDays(); HanziPromotions(); DeepPromotions(); EasterConditions(); MissingEvidence(); RimeStreaming();
        ExpansionSummed(); ExpansionPeaks(); ExpansionCountedDays(); ExpansionBoundaries(); HolidayCalendar();
        ExpansionRime(); ExpansionDeepDay(); ExpansionExploration(); ExpansionUndated(); ExpansionCapture(); LedgerCompatibility();
        Console.WriteLine("MedalEvaluationTests: " + _checks + " assertions passed");
    }
    private static void ScalarPromotions()
    {
        foreach (int metric in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 11 })
        {
            ProceduralMedalSpec spec = MedalCatalog.All[metric];
            MedalEvaluationInput history = new MedalEvaluationInput();
            double previous = 0;
            for (int t = 0; t < 4; t++)
            {
                double target = spec.Thresholds[t];
                MedalEvaluationInput below = new MedalEvaluationInput(); below.Days.Add(Fact(metric, target - .01, Origin));
                // Integer counters use an integer just below the boundary.
                if (metric != 8 && metric != 11) { below.Days.Clear(); below.Days.Add(Fact(metric, target - 1, Origin)); }
                Check((int)Eval(below, null, null).Entries[metric].Tier == t, spec.Id + " below threshold " + t);
                double amount = metric == 1 || metric == 9 ? target : target - previous;
                history.Days.Insert(0, Fact(metric, amount, Origin.AddDays(t))); // deliberately reverse the source order
                MedalAchievement earned = Eval(history, null, null).Entries[metric];
                Check((int)earned.Tier == t + 1, spec.Id + " exact promotion " + t);
                Check(earned.Dates[t] == Origin.AddDays(t), spec.Id + " earliest tier date " + t);
                for (int earlier = 0; earlier <= t; earlier++) Check(earned.Dates[earlier] == Origin.AddDays(earlier), "earlier dates never overwritten");
                previous = target;
            }
        }
        MedalEvaluationInput input = new MedalEvaluationInput(); input.Days.Add(Fact(0, 8000, Origin));
        MedalHallSnapshot near = Eval(input, null, null);
        Check(near.Entries[0].NearPromotion && near.Select(0, MedalFilter.NearPromotion).Length == 1, "80 percent near promotion");
        Check(near.Select(0, MedalFilter.All).Length == 12 && near.Select(1, MedalFilter.Locked).Length == 12, "cabinet and state intersection");
        input.Days.Add(Fact(0, 2000, Origin.AddDays(1)));
        Check(Eval(input, null, null).Recent[0].Spec.Index == 0, "recent awards use earned dates");
    }
    private static MedalDayFacts Fact(int metric, double value, DateTime day)
    {
        MedalDayFacts f = new MedalDayFacts(); f.Day = day;
        switch (metric)
        {
            case 0: case 1: f.Keys = (long)value; break;
            case 2: f.Backspace = (long)value; break;
            case 3: f.CopyPaste = (long)value; break;
            case 4: f.Space = (long)value; break;
            case 5: f.Saves = (long)value; break;
            case 6: f.Left = (long)value; break;
            case 7: f.Wheel = (long)value; break;
            case 8: f.Meters = value; break;
            case 9: f.PeakApm = (long)value; break;
            case 11: f.ActiveSeconds = value * 3600; break;
        }
        return f;
    }
    private static void CountedDays()
    {
        foreach (int metric in new[] { 12, 14, 15, 16, 19 })
        {
            MedalEvaluationInput input = new MedalEvaluationInput(); List<RimeCommit> commits = new List<RimeCommit>();
            for (int n = 1; n <= MedalCatalog.All[metric].Thresholds[3]; n++)
            {
                DateTime day = metric == 16 ? Origin.AddDays(5 + (n - 1) * 7) : Origin.AddDays(n - 1);
                MedalDayFacts f = new MedalDayFacts(); f.Day = day; f.Keys = 1;
                if (metric == 14) f.HourInputs[2] = 120;
                if (metric == 15) f.FirstHour = 6;
                if (metric == 16) f.ActiveSeconds = 21600;
                input.Days.Add(f);
                if (metric == 19) commits.Add(new RimeCommit { Time = day.AddHours(10), Text = new string('的', 500), CandidateKnown = true, CandidateIndex = 0, FormatComplete = true });
                for (int t = 0; t < 4; t++)
                    if (n == MedalCatalog.All[metric].Thresholds[t])
                    {
                        MedalAchievement entry = Eval(input, HanziCollectionSnapshot.Build(commits, Origin), null).Entries[metric];
                        Check((int)entry.Tier == t + 1 && entry.Dates[t] == day, "counted day promotion " + metric + "/" + t);
                    }
            }
        }
        MedalEvaluationInput broken = new MedalEvaluationInput();
        for (int n = 0; n < 8; n++) broken.Days.Add(new MedalDayFacts { Day = Origin.AddDays(n + (n >= 4 ? 1 : 0)), Keys = 1 });
        Check(Eval(broken, null, null).Entries[12].Value == 4, "missing date breaks streak");
        broken.Days.Clear();
        for (int n = 0; n < 6; n++)
        {
            MedalDayFacts f = new MedalDayFacts { Day = Origin.AddDays(n), FirstHour = 5, ActiveSeconds = 21599 };
            f.HourInputs[2] = 119; broken.Days.Add(f);
        }
        MedalHallSnapshot no = Eval(broken, null, null);
        Check(no.Entries[14].Value == 0 && no.Entries[15].Value == 0 && no.Entries[16].Value == 0, "rhythm boundary exclusions");
    }
    private static void HanziPromotions()
    {
        List<RimeCommit> commits = new List<RimeCommit>(); int previous = 0;
        for (int t = 0; t < 4; t++)
        {
            int target = (int)MedalCatalog.All[17].Thresholds[t]; StringBuilder text = new StringBuilder();
            for (int i = previous; i < target; i++) text.Append(RimeText.Display(HanziAchievementCatalog.CodePoints[i]));
            commits.Insert(0, new RimeCommit { Time = Origin.AddDays(t), Text = text.ToString() });
            MedalAchievement entry = Eval(null, HanziCollectionSnapshot.Build(commits, Origin), null).Entries[17];
            Check((int)entry.Tier == t + 1 && entry.Dates[t] == Origin.AddDays(t), "unique glyph tier/date " + t); previous = target;
        }
        commits.Clear(); previous = 0;
        for (int t = 0; t < 4; t++)
        {
            int target = (int)MedalCatalog.All[18].Thresholds[t]; StringBuilder text = new StringBuilder();
            for (int i = previous; i < target; i++) text.Append(char.ConvertFromUtf32(0x20000 + i));
            commits.Insert(0, new RimeCommit { Time = Origin.AddDays(t), Text = text.ToString() });
            MedalAchievement entry = Eval(null, HanziCollectionSnapshot.Build(commits, Origin), null).Entries[18];
            Check((int)entry.Tier == t + 1 && entry.Dates[t] == Origin.AddDays(t), "rare supplementary Unicode glyphs " + t); previous = target;
        }
        commits.Clear();
        for (int day = 0; day < 3; day++) for (int n = 0; n < 20; n++)
            commits.Add(new RimeCommit { Time = Origin.AddDays(day), Text = new string('的',25), FormatComplete = true, CandidateKnown = true, CandidateIndex = n == 19 ? 1 : 0 });
        Check(Eval(null, HanziCollectionSnapshot.Build(commits, Origin), null).Entries[19].Tier == MedalTier.Bronze, "95 percent inclusive boundary");
        commits.Add(new RimeCommit { Time = Origin, Text = "的", FormatComplete = true, CandidateKnown = true, CandidateIndex = 1 });
        Check(Eval(null, HanziCollectionSnapshot.Build(commits, Origin), null).Entries[19].Tier == MedalTier.Iron, "below 95 percent excluded");
    }
    private static void DeepPromotions()
    {
        MedalFlowHistory flow = new MedalFlowHistory();
        for (int t = 0; t < 4; t++)
        {
            DateTime start = Origin.AddDays(t).AddHours(9); flow.Deep.Add(new MedalDeepSpan(start, start.AddMinutes(MedalCatalog.All[10].Thresholds[t])));
            MedalAchievement entry = Eval(null, null, flow).Entries[10];
            Check((int)entry.Tier == t + 1 && entry.Dates[t] == start.Date, "deep duration tier/date " + t);
        }
        flow.Deep.Clear();
        for (int n = 1; n <= 300; n++)
        {
            DateTime start = Origin.AddDays(n).AddHours(9); flow.Deep.Add(new MedalDeepSpan(start, start.AddMinutes(45)));
            for (int t = 0; t < 4; t++) if (n == MedalCatalog.All[13].Thresholds[t])
                Check(Eval(null, null, flow).Entries[13].Dates[t] == start.Date, "deep segment count " + t);
        }
        flow.Deep.Clear(); DateTime midnight = Origin.AddDays(1);
        flow.Deep.Add(new MedalDeepSpan(midnight.AddMinutes(-60), midnight)); flow.Deep.Add(new MedalDeepSpan(midnight, midnight.AddMinutes(60)));
        MedalHallSnapshot across = Eval(null, null, flow);
        Check(across.Entries[10].Value == 120 && across.Entries[13].Value == 1, "midnight split merges once");
        Check(across.Entries[10].Dates[0] == Origin && across.Entries[10].Dates[1] == midnight, "threshold crossing date across midnight");
        flow.Deep.Clear(); flow.Deep.Add(new MedalDeepSpan(Origin, Origin.AddMinutes(44.99)));
        Check(Eval(null, null, flow).Entries[10].Tier == MedalTier.Iron && Eval(null, null, flow).Entries[13].Value == 0, "44.99 minutes excluded");
    }
    private static void EasterConditions()
    {
        DateTime before = new DateTime(2025,12,31,23,54,59), from = before.AddSeconds(1), until = new DateTime(2026,1,1,0,5,0);
        Check(!MedalEvaluationService.IsNewYearInput(before) && MedalEvaluationService.IsNewYearInput(from), "New Year opening boundary");
        Check(MedalEvaluationService.IsNewYearInput(until) && !MedalEvaluationService.IsNewYearInput(until.AddTicks(1)), "New Year closing boundary");
        Check(!MedalEvaluationService.IsNewYearInput(new DateTime(2025,6,1,0,1,0)), "other dates excluded");
        foreach (long n in new long[] { 1001, 1221, 10000, 20000, 123454321 }) Check(MedalEvaluationService.IsSymmetricCount(n), "symmetry positive");
        foreach (long n in new long[] { -10000, 0, 999, 1000, 10001 + 1 }) Check(!MedalEvaluationService.IsSymmetricCount(n), "symmetry exclusion");
        MedalEvaluationInput input = new MedalEvaluationInput();
        input.Days.Add(new MedalDayFacts { Day = Origin, Clicks = 499, Right = 300, Left = 199, Keys = 21 });
        Check(Eval(input,null,null).Entries[21].Tier == MedalTier.Iron, "499 clicks insufficient for ambidextrous");
        input.Days[0].Clicks = 500; input.Days[0].Right = input.Days[0].Left = 250;
        Check(Eval(input,null,null).Entries[21].Tier == MedalTier.Iron, "strict right greater than left");
        input.Days[0].Right = 251; input.Days[0].Left = 249;
        Check(Eval(input,null,null).Entries[21].Tier == MedalTier.Gold, "ambidextrous unlocks gold directly");
        input.Days[0].Clicks = 1000;
        Check(Eval(input,null,null).Entries[22].Tier == MedalTier.Iron, "21 keys excludes one finger");
        input.Days[0].Keys = 20;
        Check(Eval(input,null,null).Entries[22].Tier == MedalTier.Gold, "20 keys inclusive one finger");
        input.Days.Add(new MedalDayFacts { Day = Origin.AddDays(1), Keys = 1001 });
        MedalHallSnapshot eggs = Eval(input, null, new MedalFlowHistory { NewYearInput = from });
        Check(eggs.Entries[20].Tier == MedalTier.Diamond && eggs.Entries[20].Dates[3] == from.Date, "new year direct diamond provenance");
        Check(eggs.Entries[23].Tier == MedalTier.Diamond && eggs.Entries[23].Dates[3] == Origin.AddDays(1), "symmetry earliest date");
        Check(!eggs.Entries[20].Dates[0].HasValue && eggs.Entries[20].DateLabel(1) == "一次性勋章", "eggs do not fabricate intermediate tiers");
    }
    private static void MissingEvidence()
    {
        MedalEvaluationInput input = new MedalEvaluationInput(); input.TotalKeys = 1000000; input.Days.Add(Fact(0,10000,Origin));
        MedalAchievement entry = Eval(input,null,null).Entries[0];
        Check(entry.Tier == MedalTier.Diamond && !entry.Dates[0].HasValue && !entry.Dates[3].HasValue, "pruned totals unlock without false dates");
        Check(entry.DateLabel(4).Contains("日期缺失"), "unknown provenance disclosed");
        DayRecord day = new DayRecord(); day.Date = Origin; day.KeyCounts[8]=20;day.KeyCounts[46]=30;day.KeyCounts[32]=60;
        day.ComboCounts["ctrl_c"]=50;day.ComboCounts["ctrl_v"]=60;day.ComboCounts["ctrl_shift_c"]=900;day.ComboCounts["ctrl_s"]=10;
        MedalDayFacts captured=MedalDayFacts.Capture(day);day.KeyCounts[8]=1000;
        Check(captured.Backspace==50 && captured.CopyPaste==110 && captured.Space==60 && captured.Saves==10, "detached exact key and combo facts");
    }
    private static void RimeStreaming()
    {
        string dir=Path.Combine(Path.GetTempPath(),"MedalRime-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        string path=Path.Combine(dir,"commit_log.csv");
        try
        {
            StringBuilder csv=new StringBuilder();
            for(int i=0;i<3;i++)csv.Append(Origin.AddDays(i).ToString("yyyy-MM-dd HH:mm:ss")).Append(",500,").Append(new string('的',500)).Append(",editor.exe,rime,2,0\n");
            csv.Append("2025-12-31 23:55:00,1,龘,editor.exe,rime,2,0\n");File.WriteAllText(path,csv.ToString(),new UTF8Encoding(false));
            HanziHistoryReader reader=new HanziHistoryReader();HanziCollectionSnapshot snapshot=reader.Read(path,Origin,false,null);
            Check(snapshot.InputDays.Length==4 && Eval(null,snapshot,null).Entries[19].Tier==MedalTier.Bronze,"streaming Rime candidate evidence");
            Check(snapshot.NewYearInput==new DateTime(2025,12,31,23,55,0),"streaming precise New Year evidence");
            HanziCollectionSnapshot repeat=reader.Read(path,Origin,false,null);
            Check(object.ReferenceEquals(snapshot,repeat) && reader.LastBytesRead==0,"unchanged full history reused");
            File.AppendAllText(path,"2025-01-09 12:00:00,999,的\n",new UTF8Encoding(false));
            snapshot=reader.Read(path,Origin,false,null);
            Check(snapshot.InputDays.Length==4,"legacy unknown candidates cannot grant one shot");
            bool cancelled=false;try{reader.Read(path,Origin,true,delegate{return true;});}catch(OperationCanceledException){cancelled=true;}
            Check(cancelled,"full-history read supports window cancellation");
        }
        finally{File.Delete(path);Directory.Delete(dir);}
    }

    // ================================================================ v3.5 扩容：新增 24 枚
    private static MedalDayFacts Day(DateTime day) { return new MedalDayFacts { Day = day }; }
    /// <summary>四阶逐级晋升：低于阈值 1 个单位不升级；恰好达到即升级，且首次达成日期取最早达成日。</summary>
    private static void Tiered(int metric, Func<double, DateTime, MedalDayFacts> make, bool peak)
    {
        ProceduralMedalSpec spec = MedalCatalog.All[metric];
        MedalEvaluationInput history = new MedalEvaluationInput(); double previous = 0;
        for (int t = 0; t < 4; t++)
        {
            double target = spec.Thresholds[t];
            MedalEvaluationInput below = new MedalEvaluationInput(); below.Days.Add(make(target - 1, Origin));
            Check((int)Eval(below, null, null).Entries[metric].Tier == t, spec.Id + " below threshold " + t);
            history.Days.Insert(0, make(peak ? target : target - previous, Origin.AddDays(t)));   // reversed source order
            MedalAchievement earned = Eval(history, null, null).Entries[metric];
            Check((int)earned.Tier == t + 1 && earned.Dates[t] == Origin.AddDays(t), spec.Id + " exact promotion and first date " + t);
            for (int e = 0; e < t; e++) Check(earned.Dates[e] == Origin.AddDays(e), spec.Id + " earlier dates never overwritten");
            previous = target;
        }
    }
    private static void ExpansionSummed()
    {
        Tiered(24, (v, d) => { MedalDayFacts f = Day(d); f.HoldSeconds = v * 3600; return f; }, false);
        Tiered(25, (v, d) => { MedalDayFacts f = Day(d); f.Combos = (long)v; return f; }, false);
        Tiered(37, (v, d) => { MedalDayFacts f = Day(d); f.NoonSeconds = v * 3600; return f; }, false);
        Tiered(45, (v, d) => { MedalDayFacts f = Day(d); f.Side = (long)v; return f; }, false);
    }
    private static void ExpansionPeaks()
    {
        Tiered(27, (v, d) => { MedalDayFacts f = Day(d); f.Wheel = (long)v; return f; }, true);
        Tiered(35, (v, d) => { MedalDayFacts f = Day(d); f.HourInputs[10] = (long)v; return f; }, true);
        Tiered(39, (v, d) => { MedalDayFacts f = Day(d); for (int h = 0; h < v; h++) f.HourInputs[h] = 1; return f; }, true);
        Tiered(44, (v, d) => { MedalDayFacts f = Day(d); f.DistinctKeys = (long)v; return f; }, true);
        Tiered(46, (v, d) => { MedalDayFacts f = Day(d); f.Clicks = 300; f.Left = 100; f.Right = (long)v; return f; }, true);
        MedalEvaluationInput mirror = new MedalEvaluationInput(); MedalDayFacts m = Day(Origin); m.Clicks = 400; m.Left = 50; m.Right = 100; mirror.Days.Add(m);
        Check(Eval(mirror, null, null).Entries[46].Value == 50, "balance is symmetric: fewer / more button");
    }
    private static void Counted(int metric, Func<int, MedalDayFacts[]> make, Func<int, DateTime> earned)
    {
        MedalEvaluationInput input = new MedalEvaluationInput(); ProceduralMedalSpec spec = MedalCatalog.All[metric];
        for (int n = 1; n <= spec.Thresholds[3]; n++)
        {
            input.Days.AddRange(make(n));
            for (int t = 0; t < 4; t++)
                if (n == spec.Thresholds[t])
                {
                    MedalAchievement e = Eval(input, null, null).Entries[metric];
                    Check((int)e.Tier == t + 1 && e.Value == n && e.Dates[t] == earned(n), spec.Id + " counted promotion " + t);
                    for (int earlier = 0; earlier < t; earlier++)
                        Check(e.Dates[earlier] == earned((int)spec.Thresholds[earlier]), spec.Id + " earlier tier date backtracked");
                }
        }
    }
    private static MedalDayFacts[] One(MedalDayFacts f) { return new[] { f }; }
    private static void ExpansionCountedDays()
    {
        Counted(28, n => { MedalDayFacts f = Day(Origin.AddDays(n * 2)); f.Keys = 8000; f.Clicks = 2000; return One(f); }, n => Origin.AddDays(n * 2));
        Counted(29, n => { MedalDayFacts f = Day(Origin.AddDays(n * 3)); f.Wheel = 1; return One(f); }, n => Origin.AddDays(n * 3));
        Counted(32, n => { MedalDayFacts f = Day(Origin.AddDays(n - 1)); f.ActiveSeconds = 3600; f.Keys = 2400; return One(f); }, n => Origin.AddDays(n - 1));
        Counted(33, n => { MedalDayFacts f = Day(Origin.AddDays(n * 2)); f.ShortSessions = 6; f.ActiveSeconds = 8000; f.IdleSeconds = 2000; return One(f); }, n => Origin.AddDays(n * 2));
        Counted(36, n =>
        {
            MedalDayFacts evening = Day(Origin.AddDays(n * 3)), morning = Day(Origin.AddDays(n * 3 + 1));
            evening.LateSeconds = 1800; morning.EarlySeconds = 900; return new[] { evening, morning };
        }, n => Origin.AddDays(n * 3 + 1));
        Counted(38, n => { MedalDayFacts f = Day(Origin.AddDays(n * 2)); f.HourInputs[17] = 1000; f.HourInputs[18] = 1000; return One(f); }, n => Origin.AddDays(n * 2));
        Check(Origin.DayOfWeek == DayOfWeek.Monday, "fixture origin is a Monday");
        Counted(40, n => { MedalDayFacts f = Day(Origin.AddDays(7 * (n - 1))); f.ActiveSeconds = 3600; return One(f); }, n => Origin.AddDays(7 * (n - 1)));
        List<DateTime> holidays = new List<DateTime>();
        for (DateTime d = new DateTime(2001, 1, 1); holidays.Count < 40; d = d.AddDays(1)) if (MedalEvaluationService.IsStatutoryHoliday(d)) holidays.Add(d);
        Counted(41, n => { MedalDayFacts f = Day(holidays[n - 1]); f.ActiveSeconds = 1800; return One(f); }, n => holidays[n - 1]);
        Counted(42, n => { MedalDayFacts f = Day(Origin.AddDays(n * 2)); f.HourInputs[9] = 1500; return One(f); }, n => Origin.AddDays(n * 2));
    }
    private static double Value(int metric, params MedalDayFacts[] facts)
    {
        MedalEvaluationInput input = new MedalEvaluationInput(); input.Days.AddRange(facts);
        return Eval(input, null, null).Entries[metric].Value;
    }
    private static void ExpansionBoundaries()
    {
        MedalDayFacts a = Day(Origin); a.Keys = 8000; a.Clicks = 1999; MedalDayFacts b = Day(Origin); b.Keys = 7999; b.Clicks = 2000;
        Check(Value(28, a) == 0 && Value(28, b) == 0, "dual training needs both inclusive limits");
        MedalDayFacts five = Day(Origin); five.ShortSessions = 5; five.ActiveSeconds = 9000; five.IdleSeconds = 1000;
        MedalDayFacts idle = Day(Origin); idle.ShortSessions = 6; idle.ActiveSeconds = 6900; idle.IdleSeconds = 3100;
        Check(Value(33, five) == 0 && Value(33, idle) == 0, "fragments need six short sessions and at most 30 percent idle");
        MedalDayFacts evening = Day(Origin), morning = Day(Origin.AddDays(1)), far = Day(Origin.AddDays(2));
        evening.LateSeconds = 1800; morning.EarlySeconds = 899; far.EarlySeconds = 1800;
        Check(Value(36, evening, morning) == 0 && Value(36, evening, far) == 0, "midnight requires 45 adjacent minutes across 00:00");
        MedalDayFacts dusk = Day(Origin); dusk.HourInputs[17] = 1000; dusk.HourInputs[18] = 999; dusk.HourInputs[19] = 5000;
        Check(Value(38, dusk) == 0, "dusk window is 17:00-19:00 only");
        MedalDayFacts nine = Day(Origin); nine.HourInputs[9] = 1499; nine.HourInputs[8] = 5000;
        Check(Value(42, nine) == 0, "nine o'clock window is 09:00-10:00 only");
        List<MedalDayFacts> week = new List<MedalDayFacts>();
        // 前一周的周一只有 3000 秒（不足 1 小时，自身不计），其余六天各 4000 秒：日均 3857 秒。
        for (int i = 0; i < 7; i++) { MedalDayFacts w = Day(Origin.AddDays(i)); w.ActiveSeconds = i == 0 ? 3000 : 4000; week.Add(w); }
        MedalDayFacts monday = Day(Origin.AddDays(7)); monday.ActiveSeconds = 3800; week.Add(monday);
        Check(Value(40, week.ToArray()) == 0, "Monday must beat the previous seven-day average");
        week[week.Count - 1].ActiveSeconds = 3900;
        Check(Value(40, week.ToArray()) == 1, "Monday above previous seven-day average counts");
        MedalDayFacts tuesday = Day(Origin.AddDays(1)); tuesday.ActiveSeconds = 7200; MedalDayFacts shortMonday = Day(Origin); shortMonday.ActiveSeconds = 3599;
        Check(Value(40, tuesday) == 0 && Value(40, shortMonday) == 0, "only Mondays with at least one hour count");
        MedalDayFacts notHoliday = Day(new DateTime(2025, 5, 3)); notHoliday.ActiveSeconds = 7200;
        MedalDayFacts tooShort = Day(new DateTime(2025, 5, 1)); tooShort.ActiveSeconds = 1799;
        Check(Value(41, notHoliday) == 0 && Value(41, tooShort) == 0, "festival needs a statutory day and 30 minutes");
        MedalDayFacts few = Day(Origin); few.Clicks = 299; few.Left = 150; few.Right = 149;
        MedalDayFacts oneSided = Day(Origin); oneSided.Clicks = 900; oneSided.Left = 900;
        Check(Value(46, few) == 0 && Value(46, oneSided) == 0, "balance needs 300 clicks on both buttons");
        List<MedalDayFacts> steady = new List<MedalDayFacts>();
        foreach (int offset in new[] { 0, 1, 2, 4, 5 }) { MedalDayFacts s = Day(Origin.AddDays(offset)); s.ActiveSeconds = 3600; s.Keys = 2400; steady.Add(s); }
        Check(Value(32, steady.ToArray()) == 3, "a missing day breaks the steady streak");
        steady[1].Keys = 2399;
        Check(Value(32, steady.ToArray()) == 2, "below 40 inputs per minute breaks the steady streak");
    }
    private static void HolidayCalendar()
    {
        foreach (DateTime d in new[] { new DateTime(2025,1,1), new DateTime(2025,1,28), new DateTime(2025,1,29), new DateTime(2025,1,31),
            new DateTime(2025,4,4), new DateTime(2025,5,1), new DateTime(2025,5,2), new DateTime(2025,5,31), new DateTime(2025,10,1),
            new DateTime(2025,10,3), new DateTime(2025,10,6), new DateTime(2024,2,9), new DateTime(2023,4,5), new DateTime(2023,6,22),
            new DateTime(2023,9,29), new DateTime(2020,6,25), new DateTime(2020,10,1), new DateTime(2009,5,28) })
            Check(MedalEvaluationService.IsStatutoryHoliday(d), "statutory holiday " + d.ToString("yyyy-MM-dd"));
        foreach (DateTime d in new[] { new DateTime(2025,2,1), new DateTime(2025,5,3), new DateTime(2025,10,4), new DateTime(2025,6,1),
            new DateTime(2024,4,5), new DateTime(2009,6,27), new DateTime(2025,1,27) })
            Check(!MedalEvaluationService.IsStatutoryHoliday(d), "not a statutory holiday " + d.ToString("yyyy-MM-dd"));
        Check(MedalEvaluationService.QingMingDay(2023) == 5 && MedalEvaluationService.QingMingDay(2024) == 4
            && MedalEvaluationService.QingMingDay(2008) == 4 && MedalEvaluationService.QingMingDay(1990) == 5, "Qingming solar term");
        Check(!MedalEvaluationService.IsStatutoryHoliday(new DateTime(1800, 2, 1)) && MedalEvaluationService.QingMingDay(2200) == -1,
            "out-of-range years never throw");
    }
    private static RimeCommit Commit(DateTime at, int chars) { return new RimeCommit { Time = at, Text = new string('a', chars) }; }
    private static HanziCollectionSnapshot TextOnly(params HanziTextDay[] days)
    { return HanziCollectionSnapshot.FromEntries(new HanziAchievement[0], Origin, null, null, days); }
    private static void ExpansionRime()
    {
        // 流式累加器：60 秒窗口、连续段、22 点后字数与全部上屏字数（含无候选信息的旧三列行）。
        DateTime a = Origin.AddHours(10); List<RimeCommit> commits = new List<RimeCommit>();
        commits.Add(Commit(a, 30)); commits.Add(Commit(a.AddSeconds(30), 30)); commits.Add(Commit(a.AddSeconds(59), 30));
        commits.Add(Commit(a.AddSeconds(60), 10)); commits.Add(Commit(a.AddMinutes(3), 5));
        commits.Add(Commit(Origin.AddHours(22).AddMinutes(30), 300));
        HanziCollectionSnapshot snapshot = HanziCollectionSnapshot.Build(commits, Origin);
        Check(snapshot.TextDays.Length == 1, "one text day");
        HanziTextDay day = snapshot.TextDays[0];
        Check(day.Chars == 405 && day.PeakMinute == 300 && day.LongestRun == 300 && day.NightChars == 300, "text day aggregates");
        commits.RemoveAt(commits.Count - 1); day = HanziCollectionSnapshot.Build(commits, Origin).TextDays[0];
        Check(day.PeakMinute == 90 && day.LongestRun == 100, "sliding 60 second window excludes its left edge; gaps within 60 seconds continue a run");
        commits.Clear();
        commits.Add(Commit(a.AddSeconds(59), 40)); commits.Add(Commit(a.AddSeconds(30), 40)); commits.Add(Commit(a, 40));
        day = HanziCollectionSnapshot.Build(commits, Origin).TextDays[0];
        Check(day.PeakMinute == 40 && day.LongestRun == 40, "out-of-order history only underestimates");
        MedalHallSnapshot eval = Eval(null, snapshot, null);
        Check(eval.Entries[26].Value == 405 && eval.Entries[31].Tier == MedalTier.Diamond && eval.Entries[34].Tier == MedalTier.Bronze
            && eval.Entries[43].Value == 1, "Rime facts reach the four Rime-based medals");
        // 四阶阈值与首次达成日期。
        foreach (int metric in new[] { 26, 31, 34 })
        {
            List<HanziTextDay> days = new List<HanziTextDay>(); double previous = 0; ProceduralMedalSpec spec = MedalCatalog.All[metric];
            for (int t = 0; t < 4; t++)
            {
                long target = (long)spec.Thresholds[t], below = target - 1;
                Check((int)Eval(null, TextOnly(Text(metric, Origin, below)), null).Entries[metric].Tier == t, spec.Id + " below " + t);
                days.Insert(0, Text(metric, Origin.AddDays(t), metric == 26 ? target - (long)previous : target));
                MedalAchievement e = Eval(null, TextOnly(days.ToArray()), null).Entries[metric];
                Check((int)e.Tier == t + 1 && e.Dates[t] == Origin.AddDays(t), spec.Id + " Rime promotion " + t);
                previous = target;
            }
        }
        List<HanziTextDay> nights = new List<HanziTextDay>();
        for (int n = 1; n <= 240; n++)
        {
            nights.Add(new HanziTextDay(Origin.AddDays(n), 300, 0, 0, n % 2 == 0 ? 300 : 299));
            for (int t = 0; t < 4; t++)
                if (n % 2 == 0 && n / 2 == MedalCatalog.All[43].Thresholds[t])
                {
                    MedalAchievement e = Eval(null, TextOnly(nights.ToArray()), null).Entries[43];
                    Check((int)e.Tier == t + 1 && e.Dates[t] == Origin.AddDays(n), "night reader counts days with 300 chars after 22:00");
                }
        }
        Check(Eval(null, TextOnly(nights.ToArray()), null).Entries[43].Value == 120, "299 night chars excluded");
    }
    private static HanziTextDay Text(int metric, DateTime day, long value)
    {
        return metric == 26 ? new HanziTextDay(day, value, 0, 0, 0)
            : metric == 31 ? new HanziTextDay(day, 0, 0, value, 0) : new HanziTextDay(day, 0, value, 0, 0);
    }
    private static void ExpansionDeepDay()
    {
        MedalFlowHistory flow = new MedalFlowHistory();
        flow.Deep.Add(new MedalDeepSpan(Origin.AddHours(9), Origin.AddHours(9).AddMinutes(40)));
        flow.Deep.Add(new MedalDeepSpan(Origin.AddHours(14), Origin.AddHours(14).AddMinutes(30)));
        MedalAchievement deep = Eval(null, null, flow).Entries[30];
        Check(deep.Value == 70 && deep.Tier == MedalTier.Bronze && deep.Dates[0] == Origin, "separate deep segments add up within one day");
        flow.Deep.Clear(); DateTime midnight = Origin.AddDays(1);
        flow.Deep.Add(new MedalDeepSpan(midnight.AddMinutes(-90), midnight.AddMinutes(50)));
        Check(Eval(null, null, flow).Entries[30].Value == 90, "a segment across midnight is split by calendar day");
        flow.Deep.Clear();
        for (int t = 0; t < 4; t++)
        {
            DateTime start = Origin.AddDays(t).AddHours(6); flow.Deep.Add(new MedalDeepSpan(start, start.AddMinutes(MedalCatalog.All[30].Thresholds[t])));
            MedalAchievement e = Eval(null, null, flow).Entries[30];
            Check((int)e.Tier == t + 1 && e.Dates[t] == Origin.AddDays(t), "deep day promotion " + t);
        }
    }
    private static void ExpansionExploration()
    {
        MedalEvaluationInput input = new MedalEvaluationInput();
        for (int i = 0; i < MedalExploration.Features.Length; i++) input.Exploration[MedalExploration.Features[i]] = Origin.AddDays(i);
        input.Exploration["page.secret"] = Origin;   // 未知功能键不计数
        MedalAchievement e = Eval(input, null, null).Entries[47];
        Check(MedalExploration.Features.Length == 12 && MedalExploration.Names.Length == 12, "twelve explorable features");
        Check(e.Value == 12 && e.Tier == MedalTier.Diamond, "all twelve features explored");
        for (int t = 0; t < 4; t++) Check(e.Dates[t] == Origin.AddDays((t + 1) * 3 - 1), "exploration tier date is the n-th discovery " + t);
        string dir = Path.Combine(Path.GetTempPath(), "MedalExplore-" + Guid.NewGuid().ToString("N")), other = dir + "-other";
        Directory.CreateDirectory(dir); Directory.CreateDirectory(other);
        try
        {
            Store.DataDirectory = dir;
            Check(MedalExploration.Snapshot().Count == 0, "fresh data directory has no exploration");
            MedalExploration.Mark("page.trend", new DateTime(2025, 3, 1)); MedalExploration.Mark("page.trend", new DateTime(2025, 4, 1));
            MedalExploration.Mark("bogus.feature", new DateTime(2025, 3, 1));
            Check(MedalExploration.Snapshot().Count == 1 && MedalExploration.Snapshot()["page.trend"] == new DateTime(2025, 3, 1), "first use date kept");
            Check(MedalExploration.Flush() && File.Exists(MedalExploration.FilePath), "flush writes the exploration file");
            Store.DataDirectory = other; Check(MedalExploration.Snapshot().Count == 0, "exploration follows the data directory");
            Store.DataDirectory = dir; Check(MedalExploration.Snapshot()["page.trend"] == new DateTime(2025, 3, 1), "exploration reloads from disk");
            MedalExploration.Mark("page.trend", new DateTime(2025, 2, 1));
            Check(MedalExploration.Snapshot()["page.trend"] == new DateTime(2025, 2, 1), "an earlier proven date replaces a later one");
            Check(MedalEvaluationInput.Capture().Exploration.ContainsKey("page.trend"), "capture carries exploration into evaluation");
            MedalExploration.Clear();
            Check(MedalExploration.Snapshot().Count == 0 && !File.Exists(MedalExploration.FilePath), "reset clears exploration");
        }
        finally { Directory.Delete(dir, true); Directory.Delete(other, true); }
    }
    private static void ExpansionUndated()
    {
        MedalEvaluationInput input = new MedalEvaluationInput(); MedalDayFacts f = Day(Origin); f.HoldSeconds = 5 * 3600; f.Combos = 10; f.Side = 10; f.Keys = 1; input.Days.Add(f);
        input.TotalHoldHours = 5; input.TotalSide = 10;
        MedalHallSnapshot dated = Eval(input, null, null);
        Check(dated.Entries[24].Dates[0] == Origin && dated.Entries[45].Value == 10, "matching lifetime totals keep dated evidence");
        input.TotalHoldHours = 300; input.TotalSide = 60000; input.ArchivedCombos = 1000; input.ArchivedDays = 400; input.HasMonthlyArchives = true;
        MedalHallSnapshot undated = Eval(input, null, null);
        foreach (int i in new[] { 24, 25, 29, 45 })
        {
            MedalAchievement e = undated.Entries[i];
            Check(e.Tier > MedalTier.Iron && !e.Dates[0].HasValue && e.DateLabel(1).Contains("日期缺失"), MedalCatalog.All[i].Id + " archived totals unlock without false dates");
        }
        Check(undated.Entries[24].Tier == MedalTier.Diamond && undated.Entries[25].Value == 1010 && undated.Entries[29].Value == 401
            && undated.Entries[29].Tier == MedalTier.Gold && undated.Entries[45].Tier == MedalTier.Diamond, "archived values are added once");
        Check(undated.Entries[38].Evidence.Contains("旧月汇总"), "day-based medals disclose archived months");
    }
    private static ActiveSession Session(DateTime start, DateTime end, double seconds)
    { ActiveSession s = new ActiveSession(); s.Start = start; s.End = end; s.Seconds = seconds; return s; }
    private static void ExpansionCapture()
    {
        DayRecord day = new DayRecord(); day.Date = Origin; day.Middle = 7; day.XButtons = 5; day.HoldActiveSeconds = 7200; day.IdleSeconds = 50;
        day.ComboCounts["ctrl_c"] = 3; day.ComboCounts["alt_tab"] = 4; day.ComboCounts["broken"] = -9;
        day.PhysicalKeys[30] = 2; day.PhysicalKeys[31] = 0; day.PhysicalKeys[32] = 1; day.KeyCounts[65] = 1; day.KeyCounts[66] = 1; day.KeyCounts[67] = 1;
        day.Sessions.Add(Session(Origin.AddHours(11).AddMinutes(50), Origin.AddHours(12).AddMinutes(40), 3000));
        day.Sessions.Add(Session(Origin.AddHours(13), Origin.AddHours(14), 3600));
        day.Sessions.Add(Session(Origin.AddHours(23), Origin.AddDays(1), 1200));
        day.Sessions.Add(Session(Origin, Origin.AddMinutes(20), 1200));
        day.Sessions.Add(Session(Origin.AddHours(5), Origin.AddHours(4), 600));   // reversed interval ignored
        MedalDayFacts f = MedalDayFacts.Capture(day);
        Check(f.Side == 12 && f.HoldSeconds == 7200 && f.IdleSeconds == 50 && f.Combos == 7, "side buttons, hold time and all combos captured");
        Check(f.DistinctKeys == 2, "distinct physical keys ignore zero buckets");
        Check(f.NoonSeconds == 4200 && f.LateSeconds == 1800 && f.EarlySeconds == 1200 && f.ShortSessions == 2, "session window overlaps captured");
        day.PhysicalKeys.Clear();
        Check(MedalDayFacts.Capture(day).DistinctKeys == 3, "legacy days fall back to virtual keys");
    }
    private static void LedgerCompatibility()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MedalLedger48-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            Store.DataDirectory = dir;
            // v3.4 写出的 24 枚台账 + 一行更老的纯日期格式 + 一行越界索引。
            File.WriteAllText(MedalLedger.FilePath, "# KeyMouseStats medal ledger v2\nm=0|20000|1|2024-05-01|||\nm=23|1|4||||2024-06-01\nm=5|2024-07-01\nm=48|9|4|2024-01-01|||\n", new UTF8Encoding(false));
            MedalLedgerSnapshot ledger = MedalLedger.Load();
            Check(ledger.Values[0] == 20000 && ledger.Tiers[0] == 1 && ledger.Dates[0][0] == new DateTime(2024, 5, 1), "legacy ledger rows load unchanged");
            Check(ledger.Dates[23][3] == new DateTime(2024, 6, 1) && ledger.Dates[5][0] == new DateTime(2024, 7, 1), "legacy egg and date-only rows load");
            bool empty = true; for (int i = 24; i < MedalLedgerSnapshot.MedalCount; i++) empty &= ledger.Values[i] == 0 && ledger.Tiers[i] == 0 && !ledger.Dates[i][0].HasValue;
            Check(MedalLedgerSnapshot.MedalCount == MedalCatalog.All.Length && empty, "new medals start empty from an old ledger");
            MedalEvaluationInput input = new MedalEvaluationInput(); MedalDayFacts f = Day(Origin); f.Combos = 1000; f.Side = 500; input.Days.Add(f);
            MedalHallSnapshot snapshot = MedalEvaluationService.Evaluate(input, null, null, Origin, ledger);
            Check(snapshot.Entries[0].Tier == MedalTier.Bronze && snapshot.Entries[0].Dates[0] == new DateTime(2024, 5, 1), "ledger restores pruned legacy progress");
            Check(MedalLedger.MergeAndSave(snapshot), "merge writes the 48-medal ledger");
            string text = File.ReadAllText(MedalLedger.FilePath);
            Check(text.Contains("m=25|1000|1|" + Origin.ToString("yyyy-MM-dd")) && text.Contains("m=45|500|1|") && !text.Contains("m=48|"), "new medal rows persisted, out-of-range rows dropped");
            // 逐日明细被清理后，台账仍保留新勋章的档位与首次达成日期。
            MedalHallSnapshot pruned = MedalEvaluationService.Evaluate(null, null, null, Origin.AddYears(1), MedalLedger.Load());
            Check(pruned.Entries[25].Tier == MedalTier.Bronze && pruned.Entries[25].Dates[0] == Origin && pruned.Entries[45].Dates[0] == Origin,
                "new medal tiers and dates survive pruning");
            Check(pruned.Entries[0].Value == 20000 && pruned.Entries[23].Tier == MedalTier.Diamond, "legacy rows survive the rewrite");
        }
        finally { Directory.Delete(dir, true); }
    }
}
