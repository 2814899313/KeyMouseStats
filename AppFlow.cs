using System;
using System.Collections.Generic;

namespace KeyMouseStats
{
    /// <summary>
    /// 应用 × 输入效率(APM)与使用时长占比的纯计算。页面与测试共用:
    /// 口径只在这里定义一次,避免「同一个 APM 两个地方两种算法」。
    /// </summary>
    internal static class AppFlow
    {
        /// <summary>参与 APM 排名的最短前台活跃时长(秒)。样本太短会把 APM 放大到没有意义。</summary>
        public const double MinApmSeconds = 60;

        internal sealed class Item
        {
            public string Name, Detail, ProcessPath;
            public long Keys, Clicks, Wheel;
            public double Seconds;
            public int Category;
            public bool Legacy;
            /// <summary>APM 口径:每分钟的击键 + 点击,和应用无关的输入不参与。</summary>
            public double Inputs { get { return Keys + Clicks; } }
            public double Apm { get { return Seconds >= 1 ? Inputs * 60.0 / Seconds : 0; } }
        }

        internal sealed class Totals
        {
            public long Inputs;
            public double Seconds;
            public double Apm;
            /// <summary>有前台活跃观测的应用数。</summary>
            public int Apps;
        }

        internal sealed class Slice
        {
            public string Name;
            public double Seconds;
            public long Inputs;
            public double Apm;
            public double Share;
            public bool Other;
            public int Category = -1;
        }

        /// <summary>把应用统计行转成可计算条目;Legacy 行(启用应用统计前)保留但标记。</summary>
        public static List<Item> Build(IEnumerable<AppActivity.Row> rows)
        {
            List<Item> items = new List<Item>();
            if (rows == null) return items;
            foreach (AppActivity.Row row in rows)
            {
                if (row == null) continue;
                items.Add(new Item
                {
                    Name = row.Name ?? "",
                    Detail = row.Detail ?? "",
                    ProcessPath = row.ProcessPath ?? "",
                    Keys = row.Keys,
                    Clicks = row.Clicks,
                    Wheel = row.Wheel,
                    Seconds = row.ActiveSeconds,
                    Category = row.Category,
                    Legacy = row.Legacy
                });
            }
            return items;
        }

        /// <summary>全局 APM = 全部有观测应用的(击键+点击) ÷ 活跃时长 × 60。旧数据没有时长,不参与。</summary>
        public static Totals Sum(IEnumerable<Item> items)
        {
            Totals totals = new Totals();
            if (items == null) return totals;
            foreach (Item item in items)
            {
                if (item == null || item.Legacy || item.Seconds < 1) continue;
                totals.Inputs += (long)item.Inputs;
                totals.Seconds += item.Seconds;
                totals.Apps++;
            }
            totals.Apm = totals.Seconds >= 1 ? totals.Inputs * 60.0 / totals.Seconds : 0;
            return totals;
        }

        /// <summary>
        /// 按 APM 从高到低排名。活跃时长不足 minSeconds 的条目被排除并计入 excluded;
        /// APM 相同的按输入量、再按时长、最后按名字排序,保证页面顺序稳定。
        /// </summary>
        public static List<Item> RankByApm(IEnumerable<Item> items, double minSeconds, out int excluded)
        {
            List<Item> ranked = new List<Item>();
            excluded = 0;
            if (items == null) return ranked;
            foreach (Item item in items)
            {
                if (item == null || item.Legacy) continue;
                if (item.Seconds < minSeconds) { excluded++; continue; }
                ranked.Add(item);
            }
            ranked.Sort(delegate(Item a, Item b)
            {
                int order = b.Apm.CompareTo(a.Apm);
                if (order == 0) order = b.Inputs.CompareTo(a.Inputs);
                if (order == 0) order = b.Seconds.CompareTo(a.Seconds);
                if (order == 0) order = string.CompareOrdinal(a.Name, b.Name);
                return order;
            });
            return ranked;
        }

        /// <summary>
        /// 使用时长占比:前 top 个应用各自一片,其余合并成「其他 N 个」。
        /// 返回的 Share 是相对全部有观测时长的比例,四舍五入到绘制精度由调用方决定。
        /// </summary>
        public static List<Slice> Slices(IEnumerable<Item> items, int top, out double totalSeconds, out int merged)
        {
            List<Slice> slices = new List<Slice>();
            totalSeconds = 0;
            merged = 0;
            List<Item> list = new List<Item>();
            if (items != null)
            {
                foreach (Item item in items)
                {
                    if (item == null || item.Legacy || item.Seconds < 1) continue;
                    list.Add(item);
                    totalSeconds += item.Seconds;
                }
            }
            if (list.Count == 0) return slices;
            list.Sort(delegate(Item a, Item b)
            {
                int order = b.Seconds.CompareTo(a.Seconds);
                if (order == 0) order = b.Inputs.CompareTo(a.Inputs);
                if (order == 0) order = string.CompareOrdinal(a.Name, b.Name);
                return order;
            });
            int keep = Math.Max(1, Math.Min(top, list.Count));
            for (int i = 0; i < keep; i++)
            {
                Slice slice = new Slice
                {
                    Name = list[i].Name,
                    Seconds = list[i].Seconds,
                    Inputs = (long)list[i].Inputs,
                    Apm = list[i].Apm,
                    Category = list[i].Category,
                    Share = totalSeconds > 0 ? list[i].Seconds / totalSeconds : 0
                };
                slices.Add(slice);
            }
            if (list.Count > keep)
            {
                Slice other = new Slice { Name = "其他 " + (list.Count - keep) + " 个应用", Other = true, Apm = 0 };
                for (int i = keep; i < list.Count; i++)
                {
                    other.Seconds += list[i].Seconds;
                    other.Inputs += (long)list[i].Inputs;
                }
                other.Share = totalSeconds > 0 ? other.Seconds / totalSeconds : 0;
                other.Apm = other.Seconds >= 1 ? other.Inputs * 60.0 / other.Seconds : 0;
                slices.Add(other);
                merged = list.Count - keep;
            }
            return slices;
        }

        /// <summary>页面显示用的 APM 文本:整数为主,小于 10 保留一位小数。</summary>
        public static string ApmText(double apm)
        {
            if (apm <= 0) return "--";
            return apm < 10
                ? apm.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                : apm.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>单个应用统计行的 APM;没有前台时长时为 0。</summary>
        public static double ApmOf(AppActivity.Row row)
        {
            if (row == null || row.ActiveSeconds < 1) return 0;
            return (row.Keys + row.Clicks) * 60.0 / row.ActiveSeconds;
        }

        /// <summary>应用 × 时段矩阵的一行:某个进程在 24 小时里的前台停留秒数。</summary>
        internal sealed class HourRow
        {
            public string Path = "";
            public string Name = "";
            public readonly double[] Seconds = new double[24];
            public double Total;
            /// <summary>最集中的连续 3 小时窗口起点(0..21)与该窗口占本行总时长的比例。</summary>
            public int FocusFrom;
            public double FocusShare;
            /// <summary>当日应用数超过 128 时落入的汇总桶。</summary>
            public bool Other;
        }

        internal sealed class HourMatrix
        {
            public readonly List<HourRow> Rows = new List<HourRow>();
            /// <summary>每小时全部前台观测秒数(所有应用合计,含未归因)。</summary>
            public readonly double[] Observed = new double[24];
            public double TotalObserved;
            public double Attributed;
            /// <summary>有交叉观测的天数;0 表示这个范围完全没有时段维度。</summary>
            public int Days;
            /// <summary>有观测的应用数(含没进 Rows 的)。</summary>
            public int Apps;
            /// <summary>Rows 之外的应用合计秒数。</summary>
            public double RestSeconds;
            public int FocusFrom;
            public double FocusShare;
        }

        /// <summary>
        /// 应用 × 时段:把区间内每天的 Cross.AppHours(前台停留秒数)按进程累加,取前 top 个。
        /// 没有交叉观测的日子整日跳过 —— 拿旧数据当 0 参与平均会把曲线压平。
        /// </summary>
        public static HourMatrix BuildHourMatrix(IEnumerable<DayRecord> days, int top)
        {
            HourMatrix matrix = new HourMatrix();
            if (days == null) return matrix;
            Dictionary<string, double[]> byPath = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            foreach (DayRecord day in days)
            {
                if (day == null || day.Cross == null) continue;
                double observed = 0;
                for (int h = 0; h < 24; h++) observed += day.Cross.ObservedHours[h];
                if (observed <= 0) continue;
                matrix.Days++;
                for (int h = 0; h < 24; h++) matrix.Observed[h] += day.Cross.ObservedHours[h];
                foreach (KeyValuePair<string, double[]> app in day.Cross.AppHours)
                {
                    if (string.IsNullOrEmpty(app.Key) || app.Value == null) continue;
                    double[] hours;
                    if (!byPath.TryGetValue(app.Key, out hours)) { hours = new double[24]; byPath[app.Key] = hours; }
                    for (int h = 0; h < 24 && h < app.Value.Length; h++) hours[h] += app.Value[h];
                }
            }
            for (int h = 0; h < 24; h++) matrix.TotalObserved += matrix.Observed[h];
            List<HourRow> all = new List<HourRow>();
            foreach (KeyValuePair<string, double[]> pair in byPath)
            {
                HourRow row = new HourRow();
                row.Path = pair.Key;
                row.Other = string.Equals(pair.Key, CrossTelemetry.Other, StringComparison.OrdinalIgnoreCase);
                row.Name = row.Other ? "其他应用汇总" : AppActivity.FriendlyName(pair.Key);
                for (int h = 0; h < 24; h++) { row.Seconds[h] = pair.Value[h]; row.Total += pair.Value[h]; }
                if (row.Total <= 0) continue;
                FocusWindow(row.Seconds, row.Total, out row.FocusFrom, out row.FocusShare);
                matrix.Attributed += row.Total;
                all.Add(row);
            }
            all.Sort(delegate(HourRow a, HourRow b)
            {
                int order = b.Total.CompareTo(a.Total);
                return order != 0 ? order : string.CompareOrdinal(a.Path, b.Path);
            });
            matrix.Apps = all.Count;
            int keep = Math.Max(0, Math.Min(top, all.Count));
            for (int i = 0; i < keep; i++) matrix.Rows.Add(all[i]);
            for (int i = keep; i < all.Count; i++) matrix.RestSeconds += all[i].Total;
            FocusWindow(matrix.Observed, matrix.TotalObserved, out matrix.FocusFrom, out matrix.FocusShare);
            return matrix;
        }

        /// <summary>最集中的连续 3 小时窗口;total 为 0 时返回 0 起点与 0 占比。</summary>
        private static void FocusWindow(double[] hours, double total, out int from, out double share)
        {
            from = 0;
            share = 0;
            if (hours == null || total <= 0) return;
            double best = -1;
            for (int start = 0; start + 3 <= 24; start++)
            {
                double sum = hours[start] + hours[start + 1] + hours[start + 2];
                // 合计相同时优先起点有数据的那一窗,免得报出「08–11 时」这种把空白算进来的窗口。
                if (sum > best || (sum == best && hours[start] > 0 && hours[from] <= 0))
                {
                    best = sum;
                    from = start;
                }
            }
            share = best > 0 ? best / total : 0;
        }
    }
}
