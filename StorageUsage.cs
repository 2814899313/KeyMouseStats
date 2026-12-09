using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace KeyMouseStats
{
    /// <summary>
    /// 每日占用快照。旧格式只记总量,分项不可考,HasSplit=false。
    /// </summary>
    internal struct StorageSample
    {
        public DateTime Date;
        public bool HasSplit;
        public long Core, Report, Backup, Theme;
        public long LegacyTotal;

        public static StorageSample Legacy(DateTime date, long total)
        {
            StorageSample sample = new StorageSample();
            sample.Date = date.Date;
            sample.LegacyTotal = total;
            return sample;
        }

        /// <summary>数据区总量;旧格式行只有这个值。</summary>
        public long Data
        {
            get { return HasSplit ? Core + Report + Backup + Theme : LegacyTotal; }
        }
    }

    /// <summary>
    /// 小组件「存储」页的只读占用快照。
    ///
    /// 口径刻意分成五块,且只统计本程序自己管理的文件:
    ///   程序本体 = 当前 exe;
    ///   历史备份 = stats.txt.bak + backup\ 每日备份 + backup_v2\ 迁移现场;
    ///   核心统计 = stats.txt + 年目录月文件 + 勋章台账 + 存储历史 + 诊断日志;
    ///   日报归档 = 日报\ 下的 Markdown;
    ///   主题图标 = themes\ 下的主题与图标包。
    /// Rime 的 commit_log.csv 是外部只读文件,单独列出,不计入本程序占用。
    /// </summary>
    internal sealed class StorageUsage
    {
        public long ProgramBytes;
        public long BackupBytes;
        public long CoreBytes;
        public long ReportBytes;
        public long ThemeBytes;
        /// <summary>外部 Rime 日志;不存在时为 false、字节为 0。</summary>
        public bool CharacterExists;
        public long CharacterBytes;
        public string CharacterPath = "";
        /// <summary>相对昨天快照的今日增量；首次记录没有昨天快照时 HasTodayGrowth=false。</summary>
        public bool HasTodayGrowth, HasYesterdayGrowth;
        public long TodayGrowthBytes, YesterdayGrowthBytes;
        /// <summary>按日期升序、只含分项快照的每日记录,最多 90 天;绘制路径只读这份缓存。</summary>
        public List<StorageSample> History = new List<StorageSample>();

        private static readonly object HistoryLock = new object();

        /// <summary>勋章台账、存储历史与诊断日志:本程序自己的小文件,归入核心统计。</summary>
        private static readonly string[] BookkeepingFiles = {
            "medal-ledger-v1.txt", "medal-explore-v1.txt",
            "storage-history-v2.txt", "storage-history.txt",
            "diagnostics.log", "db-diagnostics.log"
        };

        public long ProgramTotal
        {
            get { return ProgramBytes + DataBytes; }
        }

        /// <summary>数据区占用，不含程序本体；日增量用这个口径，避免换 exe 把增长算进数据。</summary>
        public long DataBytes
        {
            get { return BackupBytes + CoreBytes + ReportBytes + ThemeBytes; }
        }

        public static StorageUsage Measure()
        {
            return Measure(Application.ExecutablePath, Store.DataDirectory, RimeTextStats.DefaultPath);
        }

        /// <summary>可注入路径,便于测试与预览;不读写文件内容,只取长度。</summary>
        public static StorageUsage Measure(string exePath, string dataDirectory, string characterPath)
        {
            StorageUsage usage = new StorageUsage();
            usage.ProgramBytes = FileBytes(exePath);
            usage.CoreBytes = FileBytes(Path.Combine(dataDirectory, "stats.txt"))
                + MonthlyBytes(dataDirectory)
                + BookkeepingBytes(dataDirectory)
                + FolderBytes(Path.Combine(dataDirectory, "battery"));
            usage.BackupBytes = FileBytes(Path.Combine(dataDirectory, "stats.txt.bak"))
                + FolderBytes(Path.Combine(dataDirectory, "backup"))
                + FolderBytes(Path.Combine(dataDirectory, "backup_v2"));
            usage.ReportBytes = FolderBytes(Path.Combine(dataDirectory, "日报"));
            usage.ThemeBytes = FolderBytes(Path.Combine(dataDirectory, "themes"));
            usage.CharacterPath = characterPath ?? "";
            usage.CharacterBytes = FileBytes(usage.CharacterPath);
            usage.CharacterExists = usage.CharacterBytes > 0;
            TrackDaily(usage, dataDirectory);
            return usage;
        }

        /// <summary>
        /// 记录每日总占用，并计算今天/昨天相对前一天的增量。
        /// 只写本程序数据目录下的一行一天快照；从首次使用该版本开始积累，缺失的前一天显示 —。
        /// 历史文件始终可读（测试/预览进程也要画曲线），只有落盘才要求 CanPersist。
        /// </summary>
        public static void TrackDaily(StorageUsage usage, string dataDirectory)
        {
            if (usage == null || string.IsNullOrEmpty(dataDirectory)) return;
            lock (HistoryLock)
            {
                try
                {
                    string path = Path.Combine(dataDirectory, "storage-history-v2.txt");
                    SortedDictionary<DateTime, StorageSample> history = ReadHistory(path);
                    DateTime today = DateTime.Today;

                    StorageSample current = new StorageSample();
                    current.Date = today;
                    current.HasSplit = true;
                    current.Core = usage.CoreBytes;
                    current.Report = usage.ReportBytes;
                    current.Backup = usage.BackupBytes;
                    current.Theme = usage.ThemeBytes;
                    history[today] = current;

                    // 日增量只在相邻两天都有分项快照时才直接可比：旧格式行是旧口径（不含迁移
                    // 现场与主题包），改用按文件日期回填的估算值，硬减会凭空多出几十 MB。
                    StorageSample previous, older;
                    long estimated;
                    bool hasPrevious = history.TryGetValue(today.AddDays(-1), out previous);
                    bool hasOlder = history.TryGetValue(today.AddDays(-2), out older);

                    long yesterdayValue = -1, dayBeforeValue = -1;
                    if (hasPrevious && previous.HasSplit) yesterdayValue = previous.Data;
                    else if (EstimateAt(dataDirectory, today, out estimated)) yesterdayValue = estimated;
                    if (hasOlder && older.HasSplit) dayBeforeValue = older.Data;
                    else if (EstimateAt(dataDirectory, today.AddDays(-1), out estimated)) dayBeforeValue = estimated;

                    if (yesterdayValue >= 0)
                    {
                        usage.HasTodayGrowth = true;
                        usage.TodayGrowthBytes = current.Data - yesterdayValue;
                    }
                    if (yesterdayValue >= 0 && dayBeforeValue >= 0)
                    {
                        usage.HasYesterdayGrowth = true;
                        usage.YesterdayGrowthBytes = yesterdayValue - dayBeforeValue;
                    }

                    DateTime oldest = today.AddDays(-89);
                    StringBuilder text = new StringBuilder();
                    usage.History.Clear();
                    foreach (KeyValuePair<DateTime, StorageSample> pair in history)
                    {
                        if (pair.Key < oldest) continue;
                        StorageSample sample = pair.Value;
                        if (sample.HasSplit) usage.History.Add(sample);
                        text.Append(sample.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                        if (sample.HasSplit)
                            text.Append('|').Append(sample.Core.ToString(System.Globalization.CultureInfo.InvariantCulture))
                                .Append('|').Append(sample.Report.ToString(System.Globalization.CultureInfo.InvariantCulture))
                                .Append('|').Append(sample.Backup.ToString(System.Globalization.CultureInfo.InvariantCulture))
                                .Append('|').Append(sample.Theme.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        else
                            text.Append('|').Append(sample.LegacyTotal.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        text.AppendLine();
                    }
                    if (!Store.CanPersist) return;   // 测试/预览进程不写用户的存储历史
                    Directory.CreateDirectory(dataDirectory);
                    File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
                }
                catch (Exception) { }
            }
        }

        /// <summary>新格式 date|core|report|backup|theme,旧格式 date|total 只留总量。</summary>
        private static SortedDictionary<DateTime, StorageSample> ReadHistory(string path)
        {
            SortedDictionary<DateTime, StorageSample> history = new SortedDictionary<DateTime, StorageSample>();
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return history;
            foreach (string line in File.ReadAllLines(path))
            {
                string[] parts = line.Split('|');
                if (parts.Length < 2) continue;
                DateTime date;
                if (!DateTime.TryParseExact(parts[0], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out date)) continue;
                long core, report, backup, theme;
                if (parts.Length >= 5
                    && TryLong(parts[1], out core) && TryLong(parts[2], out report)
                    && TryLong(parts[3], out backup) && TryLong(parts[4], out theme)
                    && core >= 0 && report >= 0 && backup >= 0 && theme >= 0)
                {
                    StorageSample sample = new StorageSample();
                    sample.Date = date.Date;
                    sample.HasSplit = true;
                    sample.Core = core;
                    sample.Report = report;
                    sample.Backup = backup;
                    sample.Theme = theme;
                    history[date.Date] = sample;
                    continue;
                }
                long total;
                if (TryLong(parts[1], out total) && total >= 0)
                    history[date.Date] = StorageSample.Legacy(date.Date, total);
            }
            return history;
        }

        private static bool TryLong(string text, out long value)
        {
            return long.TryParse(text, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }

        public static long FileBytes(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return 0;
                return new FileInfo(path).Length;
            }
            catch (Exception) { return 0; }
        }

        public static long FolderBytes(string path)
        {
            long total = 0;
            try
            {
                if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return 0;
                foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                    total += FileBytes(file);
            }
            catch (Exception) { }
            return total;
        }

        /// <summary>只统计截止日之前写过的文件,用于回填历史快照。</summary>
        private static long FolderBytesBefore(string path, DateTime cutoff)
        {
            long total = 0;
            try
            {
                if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return 0;
                foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    try { if (File.GetLastWriteTime(file).Date < cutoff) total += FileBytes(file); }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return total;
        }

        private static long BookkeepingBytes(string dataDirectory)
        {
            if (string.IsNullOrEmpty(dataDirectory)) return 0;
            long total = 0;
            foreach (string name in BookkeepingFiles)
                total += FileBytes(Path.Combine(dataDirectory, name));
            return total;
        }

        /// <summary>年目录下的月度数据文件；只认 yyyy 目录和 yyyy-MM.txt。</summary>
        private static long MonthlyBytes(string dataDirectory)
        {
            return MonthlyBytes(dataDirectory, DateTime.MaxValue);
        }

        private static long MonthlyBytes(string dataDirectory, DateTime cutoff)
        {
            long total = 0;
            try
            {
                if (string.IsNullOrEmpty(dataDirectory) || !Directory.Exists(dataDirectory)) return 0;
                foreach (string yearDir in Directory.GetDirectories(dataDirectory))
                {
                    string year = Path.GetFileName(yearDir);
                    int parsedYear;
                    if (year.Length != 4 || !int.TryParse(year, out parsedYear)) continue;
                    foreach (string file in Directory.GetFiles(yearDir, "*.txt"))
                    {
                        DateTime month;
                        if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file) + "-01", "yyyy-MM-dd",
                            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out month))
                            continue;
                        if (File.GetLastWriteTime(file).Date >= cutoff) continue;
                        total += FileBytes(file);
                    }
                }
            }
            catch (Exception) { }
            return total;
        }

        /// <summary>
        /// 没有历史快照时的回填估算：核心统计取截止日前最后一份 stats 备份，历史备份、
        /// 月文件、迁移现场、主题包与日报按文件日期累加。各项必须和 DataBytes 同口径，
        /// 否则升级后第一天的「今日增量」会凭空多出几 MB。只用于首日展示，之后以真实快照为准。
        /// </summary>
        private static bool EstimateAt(string dataDirectory, DateTime cutoff, out long total)
        {
            total = 0;
            long backups = 0, core = 0;
            DateTime coreDate = DateTime.MinValue;
            bool hasBackup = false;
            try
            {
                string backupDir = Path.Combine(dataDirectory, "backup");
                if (Directory.Exists(backupDir))
                {
                    foreach (string file in Directory.EnumerateFiles(backupDir, "*", SearchOption.AllDirectories))
                    {
                        DateTime date = BackupDate(file);
                        if (date >= cutoff) continue;
                        long bytes = FileBytes(file);
                        backups += bytes;
                        hasBackup = true;
                        if (date >= coreDate) { coreDate = date; core = bytes; }
                    }
                }
                if (!hasBackup) return false;
                // stats.txt 与 stats.txt.bak 是一对镜像,都用最近一份备份的大小近似。
                total = core * 2
                    + backups
                    + MonthlyBytes(dataDirectory, cutoff)
                    + FolderBytesBefore(Path.Combine(dataDirectory, "backup_v2"), cutoff)
                    + FolderBytesBefore(Path.Combine(dataDirectory, "themes"), cutoff)
                    + FolderBytesBefore(Path.Combine(dataDirectory, "日报"), cutoff)
                    + FolderBytesBefore(Path.Combine(dataDirectory, "battery"), cutoff);
                return true;
            }
            catch (Exception) { return false; }
        }

        private static DateTime BackupDate(string path)
        {
            try
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (name.StartsWith("stats-", StringComparison.OrdinalIgnoreCase) && name.Length >= 14)
                {
                    DateTime parsed;
                    if (DateTime.TryParseExact(name.Substring(6, 8), "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out parsed)) return parsed.Date;
                }
                return File.GetLastWriteTime(path).Date;
            }
            catch (Exception) { return DateTime.MaxValue; }
        }

        /// <summary>紧凑的人类可读大小;0 显示 0 MB,极小值显示 &lt; 0.1 MB。</summary>
        public static string FormatSize(long bytes)
        {
            if (bytes <= 0) return "0 MB";
            if (bytes < 100L * 1024) return "< 0.1 MB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024.0)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
            return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " GB";
        }

        /// <summary>存储增量文案;小于 0.1 MB 也明确显示，而不是四舍五入成 0。</summary>
        public static string FormatDelta(long bytes)
        {
            if (bytes == 0) return "0 MB";
            long magnitude = Math.Abs(bytes);
            string sign = bytes > 0 ? "+" : "-";
            if (magnitude < 100L * 1024) return sign + "< 0.1 MB";
            return sign + FormatSize(magnitude);
        }

        /// <summary>占比文案;低于 0.1% 时明确写 &lt; 0.1%,不硬凑成 0.0%。</summary>
        public static string PercentText(long part, long total)
        {
            if (part <= 0 || total <= 0) return "0%";
            double percent = part * 100.0 / total;
            if (percent < 0.05) return "< 0.1%";
            if (percent >= 100) return "100%";
            return percent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>脚注需要保留两位小数:0.17 MB 不该被四舍五入成 0.2 MB。</summary>
        public static string FormatSizePrecise(long bytes)
        {
            if (bytes <= 0) return "0 MB";
            if (bytes < 1024) return bytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + " B";
            if (bytes < 100L * 1024) return (bytes / 1024.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024.0)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " MB";
            return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " GB";
        }
    }
}
