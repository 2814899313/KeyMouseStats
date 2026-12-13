using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace KeyMouseStats
{
    /// <summary>空间占用的一段。五段之和 = 统计明细与底座的可见占用。</summary>
    internal sealed class StorageSegment
    {
        public string Name = "";
        public long Bytes;
        public int Days;
        public string Hint = "";
    }

    /// <summary>统计数据目录的五段空间快照。备份与日报单独列出，不计入五段。</summary>
    internal sealed class StorageBreakdown
    {
        internal const int DetailSegments = 4;
        public readonly StorageSegment[] Segments = new StorageSegment[5];
        public long BackupBytes, ReportBytes, CharacterBytes;
        public bool CharacterExists;
        public string CharacterPath = "";
        public DateTime MeasuredAt = DateTime.Today;

        public long DetailBytes
        {
            get
            {
                long total = 0;
                for (int i = 0; i < DetailSegments; i++) total += Segments[i].Bytes;
                return total;
            }
        }

        public long BaseBytes { get { return Segments[4].Bytes; } }

        public long TotalBytes
        {
            get
            {
                long total = 0;
                for (int i = 0; i < Segments.Length; i++) total += Segments[i].Bytes;
                return total;
            }
        }

        public StorageBreakdown()
        {
            Segments[0] = new StorageSegment { Name = "最近 7 天明细", Hint = "今天与之前 6 天" };
            Segments[1] = new StorageSegment { Name = "8–30 天明细", Hint = "第 8 至第 30 天" };
            Segments[2] = new StorageSegment { Name = "31–90 天明细", Hint = "第 31 至第 90 天" };
            Segments[3] = new StorageSegment { Name = "90 天前历史明细", Hint = "第 91 天以前" };
            Segments[4] = new StorageSegment { Name = "永久汇总及成就图鉴底座", Hint = "总累计、月归档、勋章台账与设置" };
        }

        public static StorageBreakdown Measure()
        {
            return Measure(DateTime.Today);
        }

        public static StorageBreakdown Measure(DateTime today)
        {
            today = today.Date;
            StorageBreakdown result = new StorageBreakdown();
            result.MeasuredAt = today;
            long[] estimate = new long[DetailSegments];
            int[] days = new int[DetailSegments];
            foreach (DayRecord day in Store.SnapshotHistory())
            {
                if (day == null || day.Date.Date > today) continue;
                int age = (int)(today - day.Date.Date).TotalDays;
                int bucket = age < 7 ? 0 : age < 30 ? 1 : age < 90 ? 2 : 3;
                estimate[bucket] += Store.MeasureDayBytes(day);
                days[bucket]++;
            }

            string directory = Store.DataDirectory;
            long statsFile = StorageUsage.FileBytes(Path.Combine(directory, "stats.txt"));
            long monthlyFiles = MonthlyDetailBytes(directory);
            long detailFiles = statsFile + monthlyFiles;
            long ledger = StorageUsage.FileBytes(Path.Combine(directory, "medal-ledger-v1.txt"));
            long history = StorageUsage.FileBytes(Path.Combine(directory, "storage-history-v2.txt"));
            long estimateTotal = 0;
            for (int i = 0; i < DetailSegments; i++) estimateTotal += estimate[i];

            double scale = 1.0;
            if (detailFiles > 0 && estimateTotal > detailFiles) scale = detailFiles / (double)estimateTotal;
            long scaledDetail = 0;
            for (int i = 0; i < DetailSegments; i++)
            {
                long bytes = (long)Math.Round(estimate[i] * scale);
                result.Segments[i].Bytes = Math.Max(0, bytes);
                result.Segments[i].Days = days[i];
                scaledDetail += result.Segments[i].Bytes;
            }
            long baseBytes = (detailFiles > 0 ? Math.Max(0, detailFiles - scaledDetail) : 0) + ledger + history
                + StorageUsage.FolderBytes(Path.Combine(directory, "battery"));
            result.Segments[4].Bytes = baseBytes;

            result.BackupBytes = StorageUsage.FileBytes(Path.Combine(directory, "stats.txt.bak"))
                + StorageUsage.FolderBytes(Path.Combine(directory, "backup"));
            result.ReportBytes = StorageUsage.FolderBytes(Path.Combine(directory, "日报"));
            result.CharacterPath = RimeTextStats.DefaultPath;
            result.CharacterBytes = StorageUsage.FileBytes(result.CharacterPath);
            result.CharacterExists = result.CharacterBytes > 0;
            return result;
        }

        /// <summary>本程序管理的月明细文件（yyyy/yyyy-MM.txt）。</summary>
        internal static long MonthlyDetailBytes(string directory)
        {
            long total = 0;
            try
            {
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return 0;
                foreach (string yearDir in Directory.GetDirectories(directory))
                {
                    string year = Path.GetFileName(yearDir);
                    int parsedYear;
                    if (year.Length != 4 || !int.TryParse(year, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedYear)) continue;
                    foreach (string file in Directory.GetFiles(yearDir, "*.txt"))
                    {
                        DateTime month;
                        if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file) + "-01", "yyyy-MM-dd",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out month))
                            total += StorageUsage.FileBytes(file);
                    }
                }
            }
            catch (Exception) { }
            return total;
        }

        /// <summary>分段图的百分比：不足 0.1% 也明确写出，不硬凑成 0%。</summary>
        public static string PercentText(long part, long total)
        {
            return StorageUsage.PercentText(part, total);
        }
    }

    /// <summary>清理前预览：会删掉多少天、涉及多少个月、预计释放多少字节。</summary>
    internal sealed class RetentionPreview
    {
        public int KeepDays;
        public int DaysToRemove;
        public int MonthsAffected;
        public long ReleasableBytes;
        public DateTime OldestRetained = DateTime.Today;
    }

    internal sealed class RetentionResult
    {
        public int KeepDays;
        public int RemovedDays;
        public int FoldedMonths;
        public long ReleasedBytes;
        public string BackupPath = "";
        public string Status = "";
        public bool Changed { get { return RemovedDays > 0; } }
    }

    /// <summary>
    /// 保留策略与安全清理。铁律：
    /// 1) 清理前先备份 stats.txt、全部月文件与勋章台账；
    /// 2) 超期逐日明细先折叠进月归档，再移除；
    /// 3) 总累计、汉字成就墙（Rime 全历史）和 24 枚勋章四阶日期永不清除。
    /// </summary>
    internal static class RetentionService
    {
        internal static readonly int[] PolicyDays = { 0, 365, 180, 90, 30 };
        internal static readonly string[] PolicyNames = { "永久保留", "保留 1 年", "保留 180 天", "保留 90 天", "保留 30 天" };

        internal static string PolicyName(int keepDays)
        {
            for (int i = 0; i < PolicyDays.Length; i++) if (PolicyDays[i] == keepDays) return PolicyNames[i];
            return "保留 " + keepDays + " 天";
        }

        internal static RetentionPreview Preview(int keepDays)
        {
            RetentionPreview preview = new RetentionPreview();
            preview.KeepDays = keepDays;
            if (keepDays <= 0) return preview;
            DateTime today = DateTime.Today;
            DateTime oldest = today.AddDays(-(keepDays - 1));
            preview.OldestRetained = oldest;
            HashSet<string> months = new HashSet<string>(StringComparer.Ordinal);
            foreach (DayRecord day in Store.SnapshotHistory())
            {
                if (day == null || day.Date.Date >= oldest) continue;
                preview.DaysToRemove++;
                preview.ReleasableBytes += Store.MeasureDayBytes(day);
                months.Add(day.Date.ToString("yyyy-MM", CultureInfo.InvariantCulture));
            }
            preview.MonthsAffected = months.Count;
            return preview;
        }

        internal static RetentionResult Run(int keepDays, bool manual)
        {
            return Run(keepDays, manual, true);
        }

        internal static RetentionResult Run(int keepDays, bool manual, bool externalEvidence)
        {
            RetentionResult result = new RetentionResult();
            result.KeepDays = keepDays;
            if (keepDays <= 0)
            {
                Store.KeepDays = 0;
                Store.AutoPrune = false;
                Store.Save();
                result.Status = "已切换为永久保留";
                return result;
            }
            RetentionPreview preview = Preview(keepDays);
            if (preview.DaysToRemove <= 0)
            {
                DateTime oldest = DateTime.Today.AddDays(-(keepDays - 1));
                // 历史版本可能只裁了内存/日记录，没有真正裁月文件；这里补一次。
                if (HasExpiredMonthlyDetail(oldest))
                {
                    string monthlyBackup = EnsureDailyBackup();
                    if (string.IsNullOrEmpty(monthlyBackup))
                    {
                        result.Status = "安全备份失败，已中止清理（未删除任何月文件）";
                        return result;
                    }
                    result.BackupPath = monthlyBackup;
                    Store.TrimMonthlyDetailFiles(oldest);
                }
                Store.KeepDays = keepDays;
                Store.Save();
                result.Status = "没有超期日记录需要清理；已同步月文件保留边界";
                return result;
            }

            // 先把当前能算出的勋章四阶日期写进永久台账，再动任何逐日数据。
            if (!PreserveMedalDates(externalEvidence))
            {
                result.Status = "勋章台账写入失败，已中止清理（未删除任何明细）";
                return result;
            }
            string backup = BackupDetailed(manual ? ""
                : "auto-" + DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
            if (string.IsNullOrEmpty(backup))
            {
                result.Status = "安全备份失败，已中止清理（未删除任何明细）";
                return result;
            }
            result.BackupPath = backup;

            int previousKeepDays = Store.KeepDays;
            Store.KeepDays = keepDays;
            PruneOutcome pruned = Store.PruneForMaintenance();
            if (pruned.RemovedDays <= 0 && preview.DaysToRemove > 0)
            {
                Store.KeepDays = previousKeepDays;
                result.Status = "清理未执行（安全备份或勋章台账保护触发中止）";
                return result;
            }
            Store.TrimMonthlyDetailFiles(preview.OldestRetained);
            Store.Save();

            result.RemovedDays = pruned.RemovedDays;
            result.FoldedMonths = pruned.FoldedMonths;
            result.ReleasedBytes = pruned.ReleasedBytes;
            result.Status = "已折叠 " + pruned.FoldedMonths + " 个月并清理 " + pruned.RemovedDays + " 天明细";
            return result;
        }

        /// <summary>月文件里是否还有早于 cutoff 的整月/跨月明细。用于补裁历史版本遗留。</summary>
        internal static bool HasExpiredMonthlyDetail(DateTime oldest)
        {
            try
            {
                string directory = Store.DataDirectory;
                if (!Directory.Exists(directory)) return false;
                foreach (string yearDir in Directory.GetDirectories(directory))
                {
                    string year = Path.GetFileName(yearDir);
                    int parsed;
                    if (year.Length != 4 || !int.TryParse(year, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)) continue;
                    foreach (string file in Directory.GetFiles(yearDir, "*.txt"))
                    {
                        DateTime month;
                        if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file) + "-01", "yyyy-MM-dd",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out month)) continue;
                        if (month.AddMonths(1).AddDays(-1) < oldest.Date || month < oldest.Date) return true;
                    }
                }
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>当天已有安全备份就复用；没有则创建一份。供保存时的隐式清理兜底。</summary>
        internal static string EnsureDailyBackup()
        {
            if (!Store.CanPersist) return "";
            string today = DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            try
            {
                string backup = Path.Combine(Store.DataDirectory, "backup");
                if (Directory.Exists(backup))
                    foreach (string folder in Directory.GetDirectories(backup, "cleanup-*"))
                        if (Path.GetFileName(folder).IndexOf(today, StringComparison.Ordinal) >= 0) return folder;
            }
            catch (Exception) { }
            return BackupDetailed("auto-" + today);
        }

        /// <summary>
        /// 备份 stats.txt、stats.txt.bak、全部月文件、勋章台账与存储历史。
        /// manual 为空时创建精确到秒的目录；自动维护使用当天目录，避免一天多份。
        /// </summary>
        internal static string BackupDetailed(string label)
        {
            if (!Store.CanPersist) return "";
            string directory = Store.DataDirectory;
            if (!Directory.Exists(directory)) return "";
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string name = "cleanup-" + (string.IsNullOrEmpty(label) ? stamp : label);
            string target = Path.Combine(directory, "backup", name);
            try
            {
                if (Directory.Exists(target) && string.IsNullOrEmpty(label))
                    target = Path.Combine(directory, "backup", name + "-" + stamp);
                Directory.CreateDirectory(target);
                bool complete = true;
                complete &= CopyIfExists(Path.Combine(directory, "stats.txt"), Path.Combine(target, "stats.txt"));
                complete &= CopyIfExists(Path.Combine(directory, "stats.txt.bak"), Path.Combine(target, "stats.txt.bak"));
                complete &= CopyIfExists(Path.Combine(directory, "medal-ledger-v1.txt"), Path.Combine(target, "medal-ledger-v1.txt"));
                complete &= CopyIfExists(Path.Combine(directory, "storage-history-v2.txt"), Path.Combine(target, "storage-history-v2.txt"));
                foreach (string yearDir in Directory.GetDirectories(directory))
                {
                    string year = Path.GetFileName(yearDir);
                    int parsed;
                    if (year.Length != 4 || !int.TryParse(year, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)) continue;
                    string targetYear = Path.Combine(target, year);
                    Directory.CreateDirectory(targetYear);
                    foreach (string file in Directory.GetFiles(yearDir, "*.txt"))
                        complete &= CopyIfExists(file, Path.Combine(targetYear, Path.GetFileName(file)));
                }
                if (!complete)
                {
                    try { Directory.Delete(target, true); } catch (Exception) { }
                    return "";
                }
                RotateCleanupBackups(3);
                return target;
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static bool CopyIfExists(string source, string target)
        {
            try
            {
                if (!File.Exists(source)) return true;
                File.Copy(source, target, true);
                return true;
            }
            catch (Exception) { return false; }
        }

        private static void RotateCleanupBackups(int keep)
        {
            try
            {
                string backup = Path.Combine(Store.DataDirectory, "backup");
                if (!Directory.Exists(backup)) return;
                List<string> folders = new List<string>(Directory.GetDirectories(backup, "cleanup-*"));
                folders.Sort(delegate(string a, string b)
                {
                    DateTime left = Directory.GetLastWriteTimeUtc(a);
                    DateTime right = Directory.GetLastWriteTimeUtc(b);
                    return right.CompareTo(left);
                });
                for (int i = keep; i < folders.Count; i++)
                {
                    try { Directory.Delete(folders[i], true); } catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        /// <summary>清理前把当前勋章四阶日期写进永久台账。返回台账是否成功落盘。</summary>
        internal static bool PreserveMedalDates()
        {
            return PreserveMedalDates(true);
        }

        internal static bool PreserveMedalDates(bool externalEvidence)
        {
            try
            {
                MedalEvaluationInput input = MedalEvaluationInput.Capture();
                HanziCollectionSnapshot hanzi = null;
                if (externalEvidence)
                {
                    try { hanzi = new HanziHistoryReader().Read(RimeTextStats.DefaultPath, DateTime.Today, false, null); }
                    catch (Exception) { }
                }
                MedalFlowHistory flow = new MedalFlowHistory();
                if (externalEvidence)
                {
                    try
                    {
                        if (FlowBoard.Available)
                            flow = new MedalFlowHistoryReader().Read(MedalFlowHistoryReader.CurrentPath, null);
                    }
                    catch (Exception) { }
                }
                MedalLedgerSnapshot ledger = MedalLedger.Load();
                MedalHallSnapshot snapshot = MedalEvaluationService.Evaluate(input, hanzi, flow, DateTime.Now, ledger);
                return MedalLedger.MergeAndSave(snapshot);
            }
            catch (Exception) { return false; }
        }

        /// <summary>启动时自动维护；没有超期明细时不产生任何文件。</summary>
        internal static void RunStartupMaintenance()
        {
            if (!Store.AutoPrune || Store.KeepDays <= 0) return;
            RetentionPreview preview = Preview(Store.KeepDays);
            DateTime oldest = DateTime.Today.AddDays(-(Store.KeepDays - 1));
            if (preview.DaysToRemove <= 0)
            {
                if (HasExpiredMonthlyDetail(oldest))
                {
                    if (!string.IsNullOrEmpty(EnsureDailyBackup()))
                        Store.TrimMonthlyDetailFiles(oldest);
                }
                return;
            }
            Run(Store.KeepDays, false, false);
        }
    }
}
