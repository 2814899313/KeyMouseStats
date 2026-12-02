using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using KeyMouseStats;

internal static class HanziCollectionTests
{
    private static int _checks;
    private static void Check(bool value, string name) { if (!value) throw new Exception(name); _checks++; }
    private static void Main() { Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("HanziCollectionTests", Run); }
    private static RimeCommit Commit(string date, string text)
    {
        return new RimeCommit { Time = DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture), Text = text };
    }
    private static HanziAchievement Find(HanziCollectionSnapshot snapshot, int cp)
    {
        foreach (HanziAchievement entry in snapshot.Entries) if (entry.CodePoint == cp) return entry;
        throw new Exception("Missing glyph " + cp);
    }
    private static void Run()
    {
        CatalogAndLevels(); Projection(); ForgeDates(); Views(); ForgeCsv(); ViewportBoundaries(); StreamingHistory(); StreamingForgeDates();
        Console.WriteLine("HanziCollectionTests: " + _checks + " assertions passed");
    }

    private static void CatalogAndLevels()
    {
        Check(HanziAchievementCatalog.CodePoints.Length == 3500, "exactly 3500 normative characters");
        HashSet<int> unique = new HashSet<int>(); int[] counts = new int[4];
        for (int i = 0; i < 3500; i++)
        {
            int cp = HanziAchievementCatalog.CodePoints[i];
            Check(unique.Add(cp) && RimeText.IsCjk(cp), "catalog unique Hanzi");
            Check(HanziAchievementCatalog.RankOf(cp) == i + 1, "stable frequency rank");
            counts[HanziAchievementCatalog.VolumeOf(cp) - 1]++;
        }
        Check(counts[0] == 500 && counts[1] == 1000 && counts[2] == 2000 && counts[3] == 0, "500/1000/2000 volume boundaries");
        Check(HanziAchievementCatalog.VolumeOf(HanziAchievementCatalog.CodePoints[499]) == 1, "rank 500");
        Check(HanziAchievementCatalog.VolumeOf(HanziAchievementCatalog.CodePoints[500]) == 2, "rank 501");
        Check(HanziAchievementCatalog.VolumeOf(HanziAchievementCatalog.CodePoints[1499]) == 2, "rank 1500");
        Check(HanziAchievementCatalog.VolumeOf(HanziAchievementCatalog.CodePoints[1500]) == 3, "rank 1501");
        Check(HanziAchievementCatalog.RankOf('龘') == 0 && HanziAchievementCatalog.VolumeOf(0x20BB7) == 4, "unlisted and supplementary rare glyphs");
        Check(HanziAchievementCatalog.FrequencyOrder.StartsWith("的一是不了", StringComparison.Ordinal), "modern frequency order, not stroke or classical order");
        // 镕 is NOT TGHZ level one; 啰 and 瞭 are. Prevent silently substituting the old 1988/GB2312 sets.
        Check(HanziAchievementCatalog.RankOf('啰') > 0 && HanziAchievementCatalog.RankOf('瞭') > 0
            && HanziAchievementCatalog.RankOf('镕') == 0, "normative 2013 level-one membership");
        using (SHA256 sha = SHA256.Create())
        {
            string hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(HanziAchievementCatalog.FrequencyOrder))).Replace("-", "").ToLowerInvariant();
            Check(hash == "f20146dd992f05b81a92c8b46a1293a3cbb37631a1f7ac183e45cbe1d398fbb8", "embedded source fingerprint");
        }
        long[] inputs = { -1, 0, 1, 9, 10, 99, 100, 499, 500, long.MaxValue };
        HanziForgeLevel[] expected = { HanziForgeLevel.Locked, HanziForgeLevel.Locked, HanziForgeLevel.Silver, HanziForgeLevel.Silver,
            HanziForgeLevel.Bronze, HanziForgeLevel.Bronze, HanziForgeLevel.Gold, HanziForgeLevel.Gold, HanziForgeLevel.Diamond, HanziForgeLevel.Diamond };
        for (int i = 0; i < inputs.Length; i++) Check(HanziAchievementCatalog.ForgeLevel(inputs[i]) == expected[i], "five forge thresholds " + inputs[i]);
        Check(!RimeText.IsCjk(0x1F600) && RimeText.IsCjk(0x3007) && RimeText.IsCjk(0x30000) && RimeText.IsCjk(0x323B0), "rare CJK extensions; emoji excluded");
        Check(HanziCollectionSnapshot.CollectorTitle(0) == "初窥门径" && HanziCollectionSnapshot.CollectorTitle(100) == "字海行舟"
            && HanziCollectionSnapshot.CollectorTitle(500) == "妙笔生花" && HanziCollectionSnapshot.CollectorTitle(1500) == "文心雕龙"
            && HanziCollectionSnapshot.CollectorTitle(3500) == "仓颉传人", "collector title thresholds");
    }

    private static void Projection()
    {
        DateTime today = new DateTime(2026, 12, 1);
        List<RimeCommit> commits = new List<RimeCommit>();
        commits.Add(Commit("2026-12-01 09:00:00", "汉字龘𠮷😀，A1"));
        commits.Add(Commit("2020-04-03 22:00:00", "汉字汉字")); // deliberately out of order
        commits.Add(Commit("2026-11-30 10:00:00", "汉字"));
        commits.Add(Commit("2026-12-01 12:00:00", "淬淬"));
        HanziCollectionSnapshot snapshot = HanziCollectionSnapshot.Build(commits, today);
        Check(Find(snapshot, '汉').Count == 4 && Find(snapshot, '汉').TodayCount == 1, "historical/today per-occurrence counts");
        Check(Find(snapshot, '汉').FirstLit == new DateTime(2020, 4, 3), "first lit is earliest LOG date, not traversal order or file timestamp");
        Check(Find(snapshot, '汉').Phrase == "汉字" && Find(snapshot, '汉').PhraseCount == 4, "highest-frequency phrase from all history");
        Check(Find(snapshot, '龘').Volume == 4 && Find(snapshot, 0x20BB7).Count == 1, "rare + supplementary input collected automatically");
        Check(Find(snapshot, '的').Count == 0 && !Find(snapshot, '的').FirstLit.HasValue, "locked common glyph projected");
        Check(snapshot.Volumes[3].Unlocked == snapshot.Volumes[3].Total && snapshot.Volumes[3].Total >= 3, "rare volume contains ONLY unlocked glyphs");
        foreach (HanziAchievement entry in snapshot.Entries)
            Check((entry.Volume < 4 || entry.Count > 0) && entry.CodePoint != 0x1F600 && entry.CodePoint != 'A', "no rare locked fillers or non-Hanzi");
        Check(snapshot.NewToday.Length == 3, "new today excludes historically seen characters");
        Check(Find(snapshot, '淬').TodayCount == 2 && Find(snapshot, '淬').FirstLit == today, "today count and first lit are distinct metrics");
        Check(snapshot.Favorite.Glyph == "字" || snapshot.Favorite.Glyph == "汉", "favorite by all-history count");
        Check(snapshot.Summary.IndexOf(snapshot.Title, StringComparison.Ordinal) >= 0, "copy summary contains collector title");
        Check(snapshot.NewTodayLabel.IndexOf("+3", StringComparison.Ordinal) >= 0, "new-unlock badge");
        Check(HanziCollectionSnapshot.Build(null, today).Entries.Length == 3500, "no-log state keeps all common slots");
    }

    private static void Views()
    {
        DateTime today = new DateTime(2026, 12, 1);
        HanziCollectionSnapshot snapshot = HanziCollectionSnapshot.Build(new[]
        {
            Commit("2020-01-01", new string('我', 120)), Commit("2026-12-01", "汉𠮷"), Commit("2021-01-01", "的")
        }, today);
        HanziCollectionView all = new HanziCollectionView(snapshot, 0, HanziCollectionFilter.All, HanziCollectionSort.Frequency, "");
        Check(all.Count == 3501 && all.Sections.Length == 4, "all volumes");
        Check(new HanziCollectionView(snapshot, 1, HanziCollectionFilter.All, HanziCollectionSort.Frequency, "").Count == 500, "volume quick filter");
        Check(new HanziCollectionView(snapshot, 0, HanziCollectionFilter.Unlocked, HanziCollectionSort.Count, "").Count == 4, "unlocked filter");
        Check(new HanziCollectionView(snapshot, 0, HanziCollectionFilter.Locked, HanziCollectionSort.Count, "").Count == 3497, "locked filter excludes rare slots");
        Check(new HanziCollectionView(snapshot, 0, HanziCollectionFilter.NewToday, HanziCollectionSort.Frequency, "").Count == 2, "today filter");
        Check(new HanziCollectionView(snapshot, 0, HanziCollectionFilter.GoldPlus, HanziCollectionSort.Count, "").Count == 1, "gold+ filter");
        Check(new HanziCollectionView(snapshot, 0, HanziCollectionFilter.All, HanziCollectionSort.Count, "汉𠮷汉").Count == 2, "Unicode search, no duplicate result");
        Check(new HanziCollectionView(snapshot, 0, HanziCollectionFilter.All, HanziCollectionSort.Count, "ABC").Count == 0, "nonmatching search");
        string csv = new HanziCollectionView(snapshot, 0, HanziCollectionFilter.All, HanziCollectionSort.Count, "𠮷").ExportCsv();
        Check(csv.IndexOf("𠮷", StringComparison.Ordinal) >= 0 && csv.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries).Length == 2,
            "wall export follows collection filter, not the chart tail slice");
        HanziCollectionView byCount = new HanziCollectionView(snapshot, 1, HanziCollectionFilter.All, HanziCollectionSort.Count, "");
        Check(byCount.Sections[0].Entries[0].Glyph == "我", "sort count descending within volume");
        HanziCollectionView byFirst = new HanziCollectionView(snapshot, 1, HanziCollectionFilter.All, HanziCollectionSort.FirstLit, "");
        Check(byFirst.Sections[0].Entries[0].Glyph == "我" && !byFirst.Sections[0].Entries[499].FirstLit.HasValue, "first-lit ascending; locked last");
    }

    private static void CheckDates(HanziAchievement entry, DateTime? silver, DateTime? bronze,
        DateTime? gold, DateTime? diamond, string name)
    {
        Check(entry.SilverDate == silver && entry.FirstLit == silver, name + " silver / first-lit");
        Check(entry.BronzeDate == bronze, name + " bronze");
        Check(entry.GoldDate == gold, name + " gold");
        Check(entry.DiamondDate == diamond, name + " diamond");
    }

    private static void ForgeDates()
    {
        DateTime silver = new DateTime(2026, 10, 28), bronze = new DateTime(2026, 10, 29);
        DateTime gold = new DateTime(2026, 11, 4), diamond = new DateTime(2026, 11, 18);
        RimeCommit[] commits = {
            Commit("2026-10-28 09:00:00", "汉"), Commit("2026-10-29 09:00:00", new string('汉', 8)),
            Commit("2026-10-29 10:00:00", "汉"), Commit("2026-11-04 09:00:00", new string('汉', 89)),
            Commit("2026-11-04 10:00:00", "汉"), Commit("2026-11-18 09:00:00", new string('汉', 399)),
            Commit("2026-11-18 10:00:00", "汉")
        };
        long[] totals = { 1, 9, 10, 99, 100, 499, 500 };
        HanziHistoryAccumulator accumulator = new HanziHistoryAccumulator(diamond);
        HanziAchievement first = null;
        for (int i = 0; i < commits.Length; i++)
        {
            accumulator.Add(commits[i]);
            HanziAchievement entry = Find(accumulator.Snapshot(), '汉');
            if (i == 0) first = entry;
            Check(entry.Count == totals[i], "progressive count " + totals[i]);
            CheckDates(entry, silver, i >= 2 ? (DateTime?)bronze : null,
                i >= 4 ? (DateTime?)gold : null, i >= 6 ? (DateTime?)diamond : null, "progressive " + totals[i]);
        }
        CheckDates(first, silver, null, null, null, "previous snapshot remains immutable");
        accumulator.Add(Commit("2026-12-01", new string('汉', 500)));
        HanziAchievement earned = Find(accumulator.Snapshot(), '汉');
        CheckDates(earned, silver, bronze, gold, diamond, "later input cannot overwrite earned dates");
        Check(earned.Detail.IndexOf("锻造晋升历程\n素银 2026-10-28    青铜 2026-10-29\n鎏金 2026-11-04    晶钻 2026-11-18", StringComparison.Ordinal) >= 0,
            "preformatted detail contains both forge-history rows");
        Array.Reverse(commits);
        CheckDates(Find(HanziCollectionSnapshot.Build(commits, diamond), '汉'), silver, bronze, gold, diamond,
            "out-of-order history is accumulated by chronological log day");
        HanziCollectionSnapshot sameDay = HanziCollectionSnapshot.Build(new[] {
            Commit("2026-11-18 08:00:00", new string('汉', 501)), Commit("2026-11-18 09:00:00", "银")
        }, diamond);
        CheckDates(Find(sameDay, '汉'), diamond, diamond, diamond, diamond, "single commit crosses every threshold");
        CheckDates(Find(sameDay, '银'), diamond, null, null, null, "unearned tiers stay null");
        Check(Find(sameDay, '银').BronzeLabel == "青铜 --" && Find(sameDay, '银').GoldLabel == "鎏金 --"
            && Find(sameDay, '银').DiamondLabel == "晶钻 --", "unearned tier labels use dashes");
        CheckDates(Find(sameDay, '的'), null, null, null, null, "locked glyph has no invented dates");
    }

    private static void ForgeCsv()
    {
        DateTime today = new DateTime(2026, 11, 18);
        HanziCollectionSnapshot snapshot = HanziCollectionSnapshot.Build(new[] {
            Commit("2026-10-28", "汉"), Commit("2026-10-29", new string('汉', 9)),
            Commit("2026-11-04", new string('汉', 90)), Commit("2026-11-18", new string('汉', 400)),
            Commit("2026-11-18", "银")
        }, today);
        string[] rows = new HanziCollectionView(snapshot, 0, HanziCollectionFilter.All,
            HanziCollectionSort.Count, "汉银的").ExportCsv().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        Check(rows.Length == 4 && rows[0] == "字频排名,收藏卷,汉字,锻造等级,累计次数,今日次数,首次点亮,最高频搭配,搭配次数,素银日期,青铜日期,鎏金日期,晶钻日期",
            "CSV appends four date columns after all existing fields");
        foreach (string row in rows)
        {
            string[] fields = row.Split(','); Check(fields.Length == 13, "CSV keeps a field for every unearned date");
            if (fields[2] == "汉")
                Check(fields[6] == "2026-10-28" && fields[9] == "2026-10-28" && fields[10] == "2026-10-29"
                    && fields[11] == "2026-11-04" && fields[12] == "2026-11-18", "CSV exports each chronological tier date");
            if (fields[2] == "银")
                Check(fields[9] == "2026-11-18" && fields[10] == "" && fields[11] == "" && fields[12] == "", "CSV silver-only dates");
            if (fields[2] == "的")
                Check(fields[6] == "" && fields[9] == "" && fields[10] == "" && fields[11] == "" && fields[12] == "", "CSV locked dates are empty");
        }
    }

    private static void ViewportBoundaries()
    {
        HanziCollectionView view = new HanziCollectionView(HanziCollectionSnapshot.Build(null, DateTime.Today), 0,
            HanziCollectionFilter.All, HanziCollectionSort.Frequency, "");
        RectangleF viewport = new RectangleF(15, 30, 800, 320);
        Random random = new Random(7103);
        for (int step = 0; step < 160; step++)
        {
            float scroll = step == 0 ? -500 : step == 1 ? float.PositiveInfinity : (float)random.NextDouble() * 11000;
            HanziWallLayout layout = new HanziWallLayout(view, viewport, scroll);
            Check(layout.Scroll >= 0 && layout.Scroll <= layout.MaxScroll, "scroll clamps at either end");
            int total = 0;
            for (int section = 0; section < view.Sections.Length; section++)
            {
                int first, end; layout.VisibleRange(section, out first, out end);
                Check(first >= 0 && first <= end && end <= view.Sections[section].Entries.Length, "visible index range");
                total += end - first;
                for (int i = 0; i < view.Sections[section].Entries.Length; i++)
                {
                    bool visible = layout.CellRect(section, i).IntersectsWith(viewport);
                    Check(visible == (i >= first && i < end), "analytic clipping matches brute force including partial rows/gaps");
                }
            }
            Check(total <= layout.Columns * ((int)Math.Ceiling(viewport.Height / 46) + 1), "work bounded by viewport, not 3500 entries");
        }
        HanziWallLayout one = new HanziWallLayout(view, new RectangleF(0, 0, 38, 42), 28);
        int a, b; one.VisibleRange(0, out a, out b); Check(a == 0 && b == 1, "single exact row");
        one = new HanziWallLayout(view, new RectangleF(0, 0, 38, 4), 70);
        one.VisibleRange(0, out a, out b); Check(a == b, "viewport entirely in row gap draws no cell");
        one = new HanziWallLayout(view, new RectangleF(0, 0, 800, 0), 0);
        one.VisibleRange(0, out a, out b); Check(a == b, "empty viewport");
    }

    private static void StreamingHistory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "HanziHistory-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir); string path = Path.Combine(dir, "commit_log.csv");
        DateTime today = new DateTime(2026, 12, 1); UTF8Encoding utf8 = new UTF8Encoding(false);
        try
        {
            using (StreamWriter writer = new StreamWriter(path, false, utf8))
            {
                writer.WriteLine("2020-01-02 10:00:00,1,𠮷");
                string filler = new string('x', 255);
                for (int i = 0; i < 34000; i++) writer.WriteLine(filler);
                writer.WriteLine("2026-12-01 10:00:00,2,汉字,code.exe,rime,4,0");
            }
            Check(new FileInfo(path).Length > RimeTextStats.TailBytes, "fixture exceeds legacy tail cap");
            HanziHistoryReader reader = new HanziHistoryReader();
            HanziCollectionSnapshot first = reader.Read(path, today, false, null);
            Check(Find(first, 0x20BB7).FirstLit == new DateTime(2020, 1, 2), "earliest record survives beyond 8 MiB tail");
            HanziCollectionSnapshot unchanged = reader.Read(path, today, false, null);
            Check(reader.LastBytesRead == 0 && object.ReferenceEquals(first, unchanged), "unchanged file reuses immutable snapshot");
            File.AppendAllText(path, "2026-12-01 11:00:00,3,\"汉,字\"\n", utf8);
            HanziCollectionSnapshot appended = reader.Read(path, today, false, null);
            Check(reader.LastBytesRead < 100 && Find(appended, '汉').Count == 2 && Find(first, '汉').Count == 1,
                "append-only read, escaped CSV, previous snapshot stays immutable");
            byte[] split = utf8.GetBytes("2026-12-01 12:00:00,1,龘\n");
            using (FileStream stream = new FileStream(path, FileMode.Append)) stream.Write(split, 0, split.Length - 2);
            HanziCollectionSnapshot partial = reader.Read(path, today, false, null);
            Check(partial.Entries.Length == appended.Entries.Length, "incomplete UTF-8 / final record does not unlock early");
            using (FileStream stream = new FileStream(path, FileMode.Append)) stream.Write(split, split.Length - 2, 2);
            HanziCollectionSnapshot finished = reader.Read(path, today, false, null);
            Check(Find(finished, '龘').Count == 1 && Find(finished, '龘').TodayCount == 1, "UTF-8 decoder survives append boundaries");
            File.AppendAllText(path, "2021-02-03 10:00:00,3,\"古\n籍\"\n", utf8);
            HanziCollectionSnapshot multiline = reader.Read(path, today, false, null);
            Check(Find(multiline, '古').FirstLit == new DateTime(2021, 2, 3), "quoted multiline CSV retains source date");
            HanziCollectionSnapshot tomorrow = reader.Read(path, today.AddDays(1), false, null);
            Check(Find(tomorrow, '龘').TodayCount == 0 && tomorrow.NewToday.Length == 0, "midnight rebuild resets today metrics");
            bool cancelled = false;
            try { reader.Read(path, today, true, delegate { return true; }); } catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "closing the window can cancel a background history scan");
            File.WriteAllText(path, "\ufeff2026-12-01 09:00:00,1,新\n", utf8);
            HanziCollectionSnapshot replaced = reader.Read(path, today, false, null);
            Check(replaced.Unlocked == 1 && Find(replaced, '新').Count == 1 && Find(replaced, '汉').Count == 0, "rotation/truncation rebuild; UTF-8 BOM accepted");
        }
        finally { File.Delete(path); Directory.Delete(dir); }
    }

    private static void StreamingForgeDates()
    {
        string dir = Path.Combine(Path.GetTempPath(), "HanziForge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir); string path = Path.Combine(dir, "commit_log.csv");
        DateTime silver = new DateTime(2026, 10, 28), bronze = new DateTime(2026, 10, 29);
        DateTime gold = new DateTime(2026, 11, 4), today = new DateTime(2026, 11, 18);
        UTF8Encoding utf8 = new UTF8Encoding(false);
        try
        {
            // Keep each parsed text within the production parser's 512 UTF-16-unit limit.
            File.WriteAllText(path, "2026-10-28 09:00:00,3,甲乙丙\n2026-10-29 09:00:00,26,"
                + new string('甲', 8) + new string('乙', 9) + new string('丙', 9) + "\n2026-11-04 09:00:00,89,"
                + new string('乙', 89) + "\n2026-11-04 10:00:00,489," + new string('丙', 489) + "\n", utf8);
            HanziHistoryReader reader = new HanziHistoryReader();
            HanziCollectionSnapshot first = reader.Read(path, today, false, null);
            Check(Find(first, '甲').Count == 9 && Find(first, '乙').Count == 99 && Find(first, '丙').Count == 499,
                "stream starts one occurrence below bronze, gold and diamond");
            CheckDates(Find(first, '甲'), silver, null, null, null, "before appended bronze");
            CheckDates(Find(first, '乙'), silver, bronze, null, null, "before appended gold");
            CheckDates(Find(first, '丙'), silver, bronze, gold, null, "before appended diamond");
            string append = "2026-11-18 09:00:00,504,甲乙丙" + new string('丁', 501);
            File.AppendAllText(path, append, utf8);
            HanziCollectionSnapshot partial = reader.Read(path, today, false, null);
            Check(Find(partial, '甲').Count == 9 && !Find(partial, '丁').SilverDate.HasValue,
                "incomplete append awards no premature dates");
            File.AppendAllText(path, "\n", utf8);
            HanziCollectionSnapshot appended = reader.Read(path, today, false, null);
            Check(reader.LastBytesRead == 1, "threshold update consumes only the appended newline");
            CheckDates(Find(appended, '甲'), silver, today, null, null, "append earns bronze");
            CheckDates(Find(appended, '乙'), silver, bronze, today, null, "append earns gold");
            CheckDates(Find(appended, '丙'), silver, bronze, gold, today, "append earns diamond");
            CheckDates(Find(appended, '丁'), today, today, today, today, "append crosses multiple tiers on one day");
            CheckDates(Find(first, '丙'), silver, bronze, gold, null, "published pre-append snapshot stays immutable");
            File.AppendAllText(path, "2026-11-18 10:00:00,3,甲乙丙\n", utf8);
            HanziCollectionSnapshot again = reader.Read(path, today, false, null);
            CheckDates(Find(again, '甲'), silver, today, null, null, "repeated append locks bronze date");
            CheckDates(Find(again, '乙'), silver, bronze, today, null, "repeated append locks gold date");
            CheckDates(Find(again, '丙'), silver, bronze, gold, today, "repeated append locks diamond date");
            HanziCollectionSnapshot rebuilt = reader.Read(path, today, true, null);
            CheckDates(Find(rebuilt, '丙'), silver, bronze, gold, today, "full rebuild agrees with incremental dates");
            HanziCollectionSnapshot tomorrow = reader.Read(path, today.AddDays(1), false, null);
            CheckDates(Find(tomorrow, '丁'), today, today, today, today, "midnight preserves historical promotion dates");
            Check(Find(tomorrow, '丁').TodayCount == 0, "midnight clears only today's counts");
        }
        finally { File.Delete(path); Directory.Delete(dir); }
    }
}
