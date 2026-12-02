using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace KeyMouseStats
{
    /// <summary>
    /// 「秘境探索者」的面板功能首次使用日期。只记 12 个固定功能键与日期，不记录任何输入内容。
    /// Mark 只改内存（可在绘制路径调用）；Flush 才写盘，且遵守 Store.CanPersist。
    /// 格式：feature=yyyy-MM-dd，每行一项。
    /// </summary>
    internal static class MedalExploration
    {
        /// <summary>前 8 项与 Dashboard.NavOrder 一一对应，顺序不得改动。</summary>
        internal static readonly string[] Features = {
            "page.overview", "page.trend", "page.hours", "page.keys", "page.apps", "page.text", "page.day", "page.heat",
            "medal.hall", "hanzi.wall", "theme.switch", "report.export" };
        internal static readonly string[] Names = {
            "总览", "趋势", "时间洞察", "按键排行", "应用统计", "字符内容", "日报", "点击热区",
            "荣誉勋章馆", "汉字成就墙", "切换主题", "导出报告" };
        private const string Header = "# KeyMouseStats medal exploration v1";
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, DateTime> Seen = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        private static string _loadedFrom;
        private static bool _dirty;

        internal static string FilePath { get { return Path.Combine(Store.DataDirectory, "medal-explore-v1.txt"); } }
        internal static bool IsKnown(string feature) { return feature != null && Array.IndexOf(Features, feature) >= 0; }

        internal static void Mark(string feature) { Mark(feature, DateTime.Today); }
        internal static void Mark(string feature, DateTime day)
        {
            if (!IsKnown(feature)) return;
            lock (Gate)
            {
                EnsureLoaded();
                DateTime existing;
                if (Seen.TryGetValue(feature, out existing) && existing <= day.Date) return;
                Seen[feature] = day.Date; _dirty = true;
            }
        }

        internal static Dictionary<string, DateTime> Snapshot()
        {
            lock (Gate) { EnsureLoaded(); return new Dictionary<string, DateTime>(Seen, StringComparer.Ordinal); }
        }

        /// <summary>有新发现时写盘。测试 / 预览进程未重定向数据目录时不落盘。</summary>
        internal static bool Flush()
        {
            lock (Gate)
            {
                if (!_dirty) return true;
                if (!Store.CanPersist) return false;
                try
                {
                    StringBuilder text = new StringBuilder(Header + "\r\n");
                    foreach (string feature in Features)
                    {
                        DateTime day;
                        if (Seen.TryGetValue(feature, out day))
                            text.Append(feature).Append('=').Append(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("\r\n");
                    }
                    Directory.CreateDirectory(Store.DataDirectory);
                    File.WriteAllText(FilePath, text.ToString(), new UTF8Encoding(false));
                    _dirty = false;
                    return true;
                }
                catch (Exception) { return false; }
            }
        }

        /// <summary>用户主动「重置全部统计」时一并清空。</summary>
        internal static void Clear()
        {
            lock (Gate)
            {
                Seen.Clear(); _dirty = false; _loadedFrom = Store.DataDirectory;
                try { if (File.Exists(FilePath)) File.Delete(FilePath); }
                catch (Exception) { }
            }
        }

        private static void EnsureLoaded()
        {
            string directory = Store.DataDirectory ?? "";
            if (_loadedFrom != null && string.Equals(_loadedFrom, directory, StringComparison.OrdinalIgnoreCase)) return;
            Seen.Clear(); _dirty = false; _loadedFrom = directory;
            try
            {
                string path = FilePath;
                if (!File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int split = line.IndexOf('=');
                    if (line.StartsWith("#", StringComparison.Ordinal) || split <= 0) continue;
                    string feature = line.Substring(0, split).Trim();
                    DateTime day;
                    if (IsKnown(feature) && DateTime.TryParseExact(line.Substring(split + 1).Trim(), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) Seen[feature] = day.Date;
                }
            }
            catch (Exception) { }
        }
    }
}
