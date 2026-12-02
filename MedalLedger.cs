using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace KeyMouseStats
{
    /// <summary>永久荣誉台账快照：48 枚勋章的历史最高值、最高档位与四阶首次达成日期。</summary>
    internal sealed class MedalLedgerSnapshot
    {
        /// <summary>v3.5 起 48 枚。旧台账只有 m=0..23，读入后 24..47 从零开始；索引永不重排。</summary>
        internal const int MedalCount = 48;
        internal const int TierCount = 4;
        internal readonly double[] Values = new double[MedalCount];
        internal readonly int[] Tiers = new int[MedalCount];
        internal readonly DateTime?[][] Dates = new DateTime?[MedalCount][];

        internal MedalLedgerSnapshot()
        {
            for (int i = 0; i < MedalCount; i++) Dates[i] = new DateTime?[TierCount];
        }
    }

    /// <summary>
    /// 永久荣誉台账。清理逐日明细前先写入；之后即使按天证据被折叠，
    /// 全部勋章的进度、档位与四阶获得日期仍然完整。
    /// 格式：m=索引|历史最高值|最高档位|日期1|日期2|日期3|日期4
    /// </summary>
    internal static class MedalLedger
    {
        private const string Header = "# KeyMouseStats medal ledger v2";

        internal static string FilePath
        {
            get { return Path.Combine(Store.DataDirectory, "medal-ledger-v1.txt"); }
        }

        internal static MedalLedgerSnapshot Load()
        {
            MedalLedgerSnapshot ledger = new MedalLedgerSnapshot();
            try
            {
                string path = FilePath;
                if (!File.Exists(path)) return ledger;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string text = line.Trim();
                    if (text.Length == 0 || text[0] == '#') continue;
                    if (!text.StartsWith("m=", StringComparison.Ordinal)) continue;
                    string[] fields = text.Substring(2).Split('|');
                    int index;
                    if (!int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out index)) continue;
                    if (index < 0 || index >= MedalLedgerSnapshot.MedalCount) continue;

                    int dateStart = 1;
                    double value;
                    if (fields.Length >= 4 && double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                    {
                        int tier;
                        if (int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out tier))
                            ledger.Tiers[index] = Math.Max(0, Math.Min(MedalLedgerSnapshot.TierCount, tier));
                        ledger.Values[index] = Math.Max(0, value);
                        dateStart = 3;
                    }
                    for (int t = 0; t < MedalLedgerSnapshot.TierCount && dateStart + t < fields.Length; t++)
                    {
                        DateTime date;
                        if (DateTime.TryParseExact(fields[dateStart + t].Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out date)) ledger.Dates[index][t] = date.Date;
                    }
                }
            }
            catch (Exception) { }
            return ledger;
        }

        /// <summary>把一次评估并入台账；进度只增不减，日期只取更早值。返回是否写盘。</summary>
        internal static bool MergeAndSave(MedalHallSnapshot snapshot)
        {
            if (snapshot == null || snapshot.Entries == null) return false;
            MedalLedgerSnapshot ledger = Load();
            bool changed = false;
            for (int i = 0; i < snapshot.Entries.Length && i < MedalLedgerSnapshot.MedalCount; i++)
            {
                MedalAchievement entry = snapshot.Entries[i];
                if (entry == null) continue;
                if (entry.Value > ledger.Values[i] + .000001)
                {
                    ledger.Values[i] = entry.Value;
                    changed = true;
                }
                int tier = (int)entry.Tier;
                if (tier > ledger.Tiers[i])
                {
                    ledger.Tiers[i] = tier;
                    changed = true;
                }
                if (entry.Dates != null)
                    for (int t = 0; t < MedalLedgerSnapshot.TierCount && t < entry.Dates.Length; t++)
                    {
                        DateTime? date = entry.Dates[t];
                        if (!date.HasValue) continue;
                        if (!ledger.Dates[i][t].HasValue || date.Value < ledger.Dates[i][t].Value)
                        {
                            ledger.Dates[i][t] = date.Value;
                            changed = true;
                        }
                    }
            }
            if (changed && Store.CanPersist) return Save(ledger);
            return true;
        }

        internal static bool Save(MedalLedgerSnapshot ledger)
        {
            if (ledger == null) return true;
            try
            {
                StringBuilder text = new StringBuilder();
                text.AppendLine(Header);
                for (int i = 0; i < MedalLedgerSnapshot.MedalCount; i++)
                {
                    bool any = ledger.Values[i] > 0 || ledger.Tiers[i] > 0;
                    for (int t = 0; t < MedalLedgerSnapshot.TierCount; t++) if (ledger.Dates[i][t].HasValue) any = true;
                    if (!any) continue;
                    text.Append("m=").Append(i.ToString(CultureInfo.InvariantCulture));
                    text.Append('|').Append(ledger.Values[i].ToString("R", CultureInfo.InvariantCulture));
                    text.Append('|').Append(ledger.Tiers[i].ToString(CultureInfo.InvariantCulture));
                    for (int t = 0; t < MedalLedgerSnapshot.TierCount; t++)
                        text.Append('|').Append(ledger.Dates[i][t].HasValue
                            ? ledger.Dates[i][t].Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "");
                    text.AppendLine();
                }
                Directory.CreateDirectory(Store.DataDirectory);
                File.WriteAllText(FilePath, text.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>把台账并入本次评估：进度取最大，日期只应用到已达到的档位。</summary>
        internal static void ApplyTo(MedalLedgerSnapshot ledger, DateTime?[][] dates,
            double[] metrics, ProceduralMedalSpec[] specs)
        {
            if (ledger == null || dates == null || metrics == null || specs == null) return;
            for (int i = 0; i < MedalLedgerSnapshot.MedalCount && i < dates.Length && i < metrics.Length && i < specs.Length; i++)
            {
                ProceduralMedalSpec spec = specs[i];
                if (ledger.Values[i] > metrics[i]) metrics[i] = ledger.Values[i];
                int tier = ledger.Tiers[i];
                int computed = 0;
                if (spec.IsEgg)
                {
                    if (metrics[i] > 0) computed = (int)spec.EggTier;
                }
                else
                {
                    for (int t = 0; t < MedalLedgerSnapshot.TierCount; t++)
                        if (metrics[i] >= spec.Thresholds[t]) computed = t + 1;
                }
                if (computed > tier) tier = computed;
                if (tier > MedalLedgerSnapshot.TierCount) tier = MedalLedgerSnapshot.TierCount;
                for (int t = 0; t < tier; t++)
                {
                    DateTime? saved = ledger.Dates[i][t];
                    if (!saved.HasValue) continue;
                    if (!dates[i][t].HasValue || saved.Value < dates[i][t].Value)
                        dates[i][t] = saved.Value;
                }
            }
        }

        /// <summary>用户主动「重置全部统计」时一并清空台账；保留策略清理绝不会调用这里。</summary>
        internal static void Clear()
        {
            try { if (File.Exists(FilePath)) File.Delete(FilePath); }
            catch (Exception) { }
            MedalExploration.Clear();
        }
    }
}
