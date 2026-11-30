using Kms.Core.Model;
using Kms.Core.Stats;

namespace Kms.App.Widgets;

/// <summary>冻结后的展示数据；切换视图、翻页或重排只读缓存，不再排序或归并应用。</summary>
internal sealed record AppVisualItem(
    AppRow App,
    double DurationShare,
    double KeyShare,
    double ClickShare,
    double RankFraction,
    double AreaShare,
    bool IsOther = false,
    int AppCount = 1);

internal sealed class AppDisplaySet(IReadOnlyList<AppVisualItem> items)
{
    public IReadOnlyList<AppVisualItem> Items { get; } = items;

    // 几何划分读取前缀面积，不在 Render 中重算统计总量。
    public double[] PrefixArea { get; } = Prefix(items);

    private static double[] Prefix(IReadOnlyList<AppVisualItem> items)
    {
        double[] result = new double[items.Count + 1];
        for (int i = 0; i < items.Count; i++)
        {
            result[i + 1] = result[i] + items[i].AreaShare;
        }

        return result;
    }
}

internal sealed class AppRankingProjection
{
    public const int MaximumItems = 30;
    private readonly AppDisplaySet[] _displays = new AppDisplaySet[MaximumItems];

    public AppRankingProjection(IReadOnlyList<AppRow> apps, int sort, double seconds, long keys, long clicks)
    {
        bool interactionRanking = sort == 0 && seconds <= 0;
        AppRow[] ordered = (sort switch
        {
            1 => apps.OrderByDescending(static app => app.Keys),
            2 => apps.OrderByDescending(static app => app.Clicks),
            _ => apps.OrderByDescending(static app => app.Seconds)
                .ThenByDescending(app => interactionRanking ? app.Interactions : 0)
        }).ThenBy(static app => app.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static app => app.Name, StringComparer.Ordinal).ToArray();
        double max = ordered.Length == 0 ? 0 : RankValue(ordered[0]);
        double areaTotal = seconds > 0 ? seconds : (double)keys + clicks;
        Rows = ordered.Select(app => Project(app, false, 1)).ToArray();
        AreaMetric = seconds > 0 ? "活跃时长" : areaTotal > 0 ? "交互次数" : "活跃时长";
        for (int limit = 1; limit <= MaximumItems; limit++)
        {
            if (Rows.Count <= limit)
            {
                _displays[limit - 1] = new AppDisplaySet(Rows);
                continue;
            }

            int visible = limit - 1;
            AppRow other = new() { Name = "其他" };
            for (int index = visible; index < ordered.Length; index++)
            {
                AppRow app = ordered[index];
                other.Seconds += app.Seconds;
                other.Keys += app.Keys;
                other.Clicks += app.Clicks;
                other.Wheel += app.Wheel;
                for (int group = 0; group < 6; group++)
                {
                    other.Groups[group] += app.Groups[group];
                }
            }

            _displays[limit - 1] = new AppDisplaySet(
                [.. Rows.Take(visible), Project(other, true, ordered.Length - visible)]);
        }

        AppVisualItem Project(AppRow app, bool isOther, int count) => new(app,
            seconds > 0 ? app.Seconds / seconds : 0,
            keys > 0 ? app.Keys / (double)keys : 0,
            clicks > 0 ? app.Clicks / (double)clicks : 0,
            max > 0 ? RankValue(app) / max : 0,
            areaTotal > 0 ? (seconds > 0 ? app.Seconds : app.Interactions) / areaTotal : 0,
            isOther, count);

        double RankValue(AppRow app) => interactionRanking ? app.Interactions : Metric(app, sort);
    }

    public IReadOnlyList<AppVisualItem> Rows { get; }

    public string AreaMetric { get; }

    public AppDisplaySet Display(int limit) => _displays[Math.Clamp(limit, 1, MaximumItems) - 1];

    private static double Metric(AppRow app, int sort) => sort switch
    {
        1 => app.Keys,
        2 => app.Clicks,
        _ => app.Seconds
    };
}

internal readonly record struct AppKeyMatrixRow(string Name, string Path, long RecordedKeys, long TotalKeys);
internal readonly record struct AppKeyMatrixCell(long Count, double Share);

internal sealed class AppKeyMatrix
{
    public IReadOnlyList<AppKeyMatrixRow> Rows { get; private init; } = [];
    public AppKeyMatrixCell[,] Cells { get; private init; } = new AppKeyMatrixCell[0, 6];
    public long MaximumCount { get; private init; }

    public static AppKeyMatrix Build(StatsData data, DateTime start, DateTime end, IReadOnlyList<AppRow> apps)
    {
        // 应用页单应用模式按窗口排名，但 VK 桶只精确到进程；矩阵始终按进程合并，绝不摊给窗口。
        AppRow[] processes = apps.GroupBy(static app => app.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => new AppRow
            {
                Name = Kms.Core.IO.PathNames.FileName(group.Key),
                Path = group.Key,
                Seconds = group.Sum(static app => app.Seconds),
                Keys = group.Sum(static app => app.Keys)
            }).OrderByDescending(static app => app.Seconds)
            .ThenBy(static app => app.Path, StringComparer.OrdinalIgnoreCase).Take(9).ToArray();
        Dictionary<string, long[]> inputs = new(StringComparer.OrdinalIgnoreCase);
        for (DateTime date = start.Date; date <= end.Date; date = date.AddDays(1))
        {
            if (!data.History.TryGetValue(date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), out DayRecord? day))
            {
                continue;
            }

            foreach ((string path, long[] source) in day.AppInputGroups)
            {
                if (!inputs.TryGetValue(path, out long[]? target))
                {
                    target = new long[6];
                    inputs[path] = target;
                }

                for (int group = 0; group < Math.Min(InputKeyGroups.Count, source.Length); group++)
                {
                    target[group] += Math.Max(0, source[group]);
                }
            }
        }

        AppKeyMatrixCell[,] cells = new AppKeyMatrixCell[processes.Length, InputKeyGroups.Count];
        AppKeyMatrixRow[] rows = new AppKeyMatrixRow[processes.Length];
        long maximum = 0;
        for (int row = 0; row < processes.Length; row++)
        {
            AppRow app = processes[row];
            long[] groups = inputs.GetValueOrDefault(app.Path) ?? new long[6];
            long total = groups.Sum();
            rows[row] = new AppKeyMatrixRow(app.Name.Length > 0 ? app.Name : "未识别应用", app.Path, total, app.Keys);
            for (int group = 0; group < InputKeyGroups.Count; group++)
            {
                cells[row, group] = new AppKeyMatrixCell(groups[group], total > 0 ? groups[group] / (double)total : 0);
                maximum = Math.Max(maximum, groups[group]);
            }
        }

        return new AppKeyMatrix { Rows = rows, Cells = cells, MaximumCount = maximum };
    }
}
