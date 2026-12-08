using System;
using System.IO;
using System.Text;
using KeyMouseStats;

/// <summary>存储页口径:五个本程序数据块 + 外部字符日志,大小/占比文案,以及新旧两种历史格式。</summary>
internal static class StorageUsageTests
{
    private static int checks;

    private static void Check(bool ok, string what)
    {
        checks++;
        if (!ok) throw new Exception(what);
    }

    private static void WriteSized(string path, long bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            stream.SetLength(bytes);
    }

    private static string Day(int offset)
    {
        return DateTime.Today.AddDays(offset).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>五块口径:备份要含 backup_v2,主题包独立成块,勋章台账并入核心统计。</summary>
    private static void CheckBlocks(string root)
    {
        string data = Path.Combine(root, "blocks");
        Store.DataDirectory = data;
        string exe = Path.Combine(root, "app.exe");
        WriteSized(exe, 1000);
        WriteSized(Path.Combine(data, "stats.txt"), 2000);
        WriteSized(Path.Combine(data, "stats.txt.bak"), 3000);
        WriteSized(Path.Combine(data, "backup", "a.txt"), 4000);
        WriteSized(Path.Combine(data, "backup", "nested", "b.txt"), 5000);
        WriteSized(Path.Combine(data, "backup_v2", "20261117-133354", "stats.txt"), 7000);
        WriteSized(Path.Combine(data, "日报", "2026-11-05.md"), 600);
        WriteSized(Path.Combine(data, "themes", "icons", "pack.png"), 8000);
        WriteSized(Path.Combine(data, "medal-ledger-v1.txt"), 500);
        string rime = Path.Combine(root, "commit_log.csv");
        WriteSized(rime, 700);

        StorageUsage usage = StorageUsage.Measure(exe, data, rime);
        Check(usage.ProgramBytes == 1000, "program size is the exe length");
        Check(usage.CoreBytes == 2500, "core size is stats.txt plus the medal ledger");
        Check(usage.BackupBytes == 19000, "backup is .bak plus backup and backup_v2, recursively");
        Check(usage.ReportBytes == 600, "report size is the 日报 folder");
        Check(usage.ThemeBytes == 8000, "themes folder is its own block");
        Check(usage.DataBytes == 30100, "data area excludes the exe");
        Check(usage.ProgramTotal == 31100, "total sums the five local blocks");
        Check(usage.CharacterExists && usage.CharacterBytes == 700, "external character log is measured separately");
        Check(usage.CharacterBytes < usage.ProgramTotal, "character log is not added to the app total");

        string missing = Path.Combine(root, "nope.csv");
        StorageUsage absent = StorageUsage.Measure(exe, data, missing);
        Check(!absent.CharacterExists && absent.CharacterBytes == 0, "missing character log is marked disabled");
        Check(StorageUsage.FolderBytes(Path.Combine(root, "no-folder")) == 0, "missing folder is zero");
    }

    /// <summary>历史快照:新格式带分项,旧格式只有总量;只有分项行参与增量与曲线。</summary>
    private static void CheckHistory(string root)
    {
        string data = Path.Combine(root, "history");
        Directory.CreateDirectory(data);
        Store.DataDirectory = data;
        string exe = Path.Combine(root, "app.exe");
        string rime = Path.Combine(root, "commit_log.csv");
        string seed = Day(-4) + "|123456\n"
            + Day(-3) + "|2000|600|9000|8000\n"
            + Day(-2) + "|2500|700|9500|8000\n"
            + Day(-1) + "|3000|800|10000|8000\n";
        File.WriteAllText(Path.Combine(data, "storage-history-v2.txt"), seed, new UTF8Encoding(false));

        StorageUsage usage = StorageUsage.Measure(exe, data, rime);
        Check(usage.History.Count == 4, "legacy row is kept out of the chart series");
        Check(usage.History[0].Date == DateTime.Today.AddDays(-3), "chart starts at the first split row");
        Check(usage.History[0].HasSplit && usage.History[0].Core == 2000, "new row keeps core");
        Check(usage.History[0].Data == 19600, "new row totals its four parts");
        Check(usage.History[3].Date == DateTime.Today, "today is the last sample");
        Check(usage.History[3].HasSplit, "today is written with a split");

        Check(usage.HasTodayGrowth, "yesterday has a split so today has a delta");
        Check(usage.TodayGrowthBytes == usage.DataBytes - 21800, "today delta is data area minus yesterday");
        Check(usage.HasYesterdayGrowth, "both prior days have splits so yesterday has a delta");
        Check(usage.YesterdayGrowthBytes == 21800 - 20700, "yesterday delta is yesterday minus the day before");

        string[] written = File.ReadAllLines(Path.Combine(data, "storage-history-v2.txt"));
        Check(written.Length == 5, "history file keeps every retained day");
        Check(written[0].Split('|').Length == 2, "legacy row stays total-only on disk");
        Check(written[4].Split('|').Length == 5, "today is written with four parts");
        Check(written[4].StartsWith(Day(0) + "|"), "today is the last line");
    }

    /// <summary>旧口径行不能和新口径相减;没有分项快照时改用按文件日期回填的估算值。</summary>
    private static void CheckLegacyFallsBackToEstimate(string root)
    {
        string data = Path.Combine(root, "legacy");
        Directory.CreateDirectory(data);
        Store.DataDirectory = data;
        string exe = Path.Combine(root, "app.exe");
        string rime = Path.Combine(root, "commit_log.csv");
        string seed = Day(-2) + "|5000000\n" + Day(-1) + "|6000000\n";
        File.WriteAllText(Path.Combine(data, "storage-history-v2.txt"), seed, new UTF8Encoding(false));

        // 没有 backup\ 目录时回填估算无从下手:增量必须留空,而不是拿旧口径硬减。
        StorageUsage bare = StorageUsage.Measure(exe, data, rime);
        Check(!bare.HasTodayGrowth, "no backup folder means no estimate and no today delta");
        Check(!bare.HasYesterdayGrowth, "no backup folder means no yesterday delta");
        Check(bare.History.Count == 1, "only today reaches the chart series");

        // 有了 backup\ 就能按文件日期估算,增量改按新口径给出。
        WriteSized(Path.Combine(data, "backup", "stats-20260101-000000.txt"), 2000000);
        StorageUsage estimated = StorageUsage.Measure(exe, data, rime);
        Check(estimated.HasTodayGrowth, "legacy yesterday falls back to the file-date estimate");
        Check(estimated.HasYesterdayGrowth, "legacy day before also falls back to an estimate");
        Check(estimated.History.Count == 1, "estimates never enter the chart series");
    }

    private static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "StorageUsage-" + Guid.NewGuid().ToString("N"));
        try
        {
            CheckBlocks(root);
            CheckHistory(root);
            CheckLegacyFallsBackToEstimate(root);

            Check(StorageUsage.FormatSize(0) == "0 MB", "zero size");
            Check(StorageUsage.FormatSize(50 * 1024) == "< 0.1 MB", "small size");
            Check(StorageUsage.FormatSize(1024 * 1024) == "1.0 MB", "megabyte size");
            Check(StorageUsage.FormatSize(1536L * 1024 * 1024) == "1.50 GB", "gigabyte size");
            Check(StorageUsage.FormatSizePrecise(178000) == "0.17 MB", "precise footnote size");

            Check(StorageUsage.PercentText(0, 100) == "0%", "zero percent");
            Check(StorageUsage.PercentText(1, 100000) == "< 0.1%", "tiny percent");
            Check(StorageUsage.PercentText(50, 100) == "50.0%", "half percent");
            Check(StorageUsage.PercentText(100, 100) == "100%", "full percent");

            Console.WriteLine("Storage usage: " + checks + " checks passed");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("StorageUsageTests", Run);
    }
}
