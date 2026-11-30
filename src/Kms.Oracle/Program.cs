using System.Globalization;
using System.Text;
using Kms.Core.Model;
using Kms.Storage.Migration;
using Kms.Storage.Text;

namespace Kms.Oracle;

/// <summary>
/// 把 v4 的解析结果导出成与 v3 <c>OracleDump.exe</c> 完全相同的规范化文本，
/// 供逐行 diff。用法：Kms.Oracle text &lt;v13.txt&gt; &lt;out.dump&gt;
/// </summary>
public static class Program
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static int Main(string[] args)
    {
        if (args.Length == 3 && string.Equals(args[0], "migrate", StringComparison.OrdinalIgnoreCase))
        {
            MigrationOutcome outcome = V2Migrator.Run(args[1], args[2]);
            Console.WriteLine(outcome.Describe());
            return outcome.Failed ? 1 : 0;
        }

        if (args.Length == 3 && string.Equals(args[0], "save", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                StatsData data = TextStatsCodec.Load(File.ReadAllText(args[1], Encoding.UTF8));
                File.WriteAllText(args[2], TextStatsCodec.Save(data), new UTF8Encoding(false));
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        // 把 SQLite（v3 或 v4）读成 StatsData 后导出规范化文本，供同口径 diff。
        if (args.Length == 3 && string.Equals(args[0], "dbtext", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                StatsData data = Kms.Storage.Sqlite.SqliteStatsReader.Read(args[1]);
                File.WriteAllText(args[2], Dump(data), new UTF8Encoding(false));
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        if (args.Length == 4 && string.Equals(args[0], "snapshot-day", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                StatsData data = Kms.Storage.Sqlite.SqliteStatsReader.Read(args[1]);
                DateTime day = ParseDay(args[2]);
                WriteDaySnapshot(args[3], day, data.History.GetValueOrDefault(day.ToString("yyyy-MM-dd", Inv)));
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        if (args.Length == 6 && string.Equals(args[0], "compare-day", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                DaySnapshot v3Start = ReadDaySnapshot(args[1]);
                DaySnapshot v3End = ReadDaySnapshot(args[2]);
                DaySnapshot v4Start = ReadDaySnapshot(args[3]);
                DaySnapshot v4End = ReadDaySnapshot(args[4]);
                string report = CompareDay(v3Start, v3End, v4Start, v4End);
                File.WriteAllText(args[5], report, new UTF8Encoding(false));
                Console.Write(report);
                return report.Contains("status=PASS", StringComparison.Ordinal) ? 0 : 1;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        if (args.Length != 3 || !string.Equals(args[0], "text", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("用法: Kms.Oracle text <v13.txt> <out.dump> | Kms.Oracle save <v13.txt> <out.txt> | Kms.Oracle dbtext <kmstats.db> <out.dump> | Kms.Oracle snapshot-day <kmstats.db> <yyyy-MM-dd> <out.txt> | Kms.Oracle compare-day <v3-start> <v3-end> <v4-start> <v4-end> <out.txt> | Kms.Oracle migrate <sourceRoot> <dbRoot>");
            return 2;
        }

        try
        {
            string text = File.ReadAllText(args[1], Encoding.UTF8);
            StatsData data = TextStatsCodec.Load(text);
            File.WriteAllText(args[2], Dump(data), new UTF8Encoding(false));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    public static string Dump(StatsData data)
    {
        StringBuilder sb = new();
        sb.Append("format=").Append(data.FormatVersion).Append('\n');
        sb.Append("history=").Append(data.History.Count).Append('\n');
        sb.Append("rules=").Append(data.AppRules.Count).Append('\n');
        sb.Append("archives=").Append(data.Archives.Count).Append('\n');

        DumpTotals(sb, data.Totals);

        foreach ((string key, DayRecord day) in data.History.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            DumpDay(sb, key, day);
        }

        foreach ((string key, MonthArchive archive) in data.Archives.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            DumpArchive(sb, key, archive);
        }

        sb.Append("setting.idle_threshold=").Append(Setting(data, "idle_threshold", "60")).Append('\n');
        sb.Append("setting.keep_days=").Append(Setting(data, "keep_days", "365")).Append('\n');
        sb.Append("setting.theme=").Append(Setting(data, "art_theme", "0")).Append('\n');
        sb.Append("setting.keyboard_layout=").Append(Setting(data, "keyboard_layout", "0")).Append('\n');
        sb.Append("setting.mouse_dpi=").Append(R(ParseDouble(Setting(data, "mouse_dpi", "0")))).Append('\n');
        sb.Append("setting.all_time_peak_apm=").Append(Setting(data, "all_time_peak_apm", "0")).Append('\n');
        return sb.ToString();
    }

    private static DateTime ParseDay(string text) =>
        DateTime.ParseExact(text, "yyyy-MM-dd", Inv, DateTimeStyles.None).Date;

    private static void WriteDaySnapshot(string path, DateTime day, DayRecord? record)
    {
        DayMetrics metrics = DayMetrics.From(record);
        StringBuilder sb = new();
        sb.Append("format=1\n");
        sb.Append("day=").Append(day.ToString("yyyy-MM-dd", Inv)).Append('\n');
        foreach ((string key, string value) in metrics.ToLines())
        {
            sb.Append(key).Append('=').Append(value).Append('\n');
        }

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    private static DaySnapshot ReadDaySnapshot(string path)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(path, Encoding.UTF8))
        {
            int separator = line.IndexOf('=');
            if (separator > 0)
            {
                values[line[..separator]] = line[(separator + 1)..];
            }
        }

        if (!values.TryGetValue("day", out string? day) || string.IsNullOrWhiteSpace(day))
        {
            throw new InvalidDataException($"缺少 day: {path}");
        }

        return new DaySnapshot(day, DayMetrics.Parse(values));
    }

    private static string CompareDay(
        DaySnapshot v3Start,
        DaySnapshot v3End,
        DaySnapshot v4Start,
        DaySnapshot v4End)
    {
        if (v3Start.Day != v3End.Day || v4Start.Day != v4End.Day || v3Start.Day != v4Start.Day)
        {
            throw new InvalidDataException("四份快照的日期不一致");
        }

        DayMetrics v3 = v3End.Metrics - v3Start.Metrics;
        DayMetrics v4 = v4End.Metrics - v4Start.Metrics;
        bool countsEqual = v3.Keys == v4.Keys
            && v3.Clicks == v4.Clicks
            && v3.Left == v4.Left
            && v3.Right == v4.Right
            && v3.Middle == v4.Middle
            && v3.XButtons == v4.XButtons
            && v3.Wheel == v4.Wheel
            && v3.HWheel == v4.HWheel;
        double moveTolerance = Math.Max(1e-9, Math.Max(Math.Abs(v3.MovePx), Math.Abs(v4.MovePx)) * 0.001);
        bool moveClose = Math.Abs(v3.MovePx - v4.MovePx) <= moveTolerance;
        bool pass = countsEqual && moveClose;

        StringBuilder sb = new();
        sb.Append("status=").Append(pass ? "PASS" : "FAIL").Append('\n');
        sb.Append("day=").Append(v3Start.Day).Append('\n');
        sb.Append("tolerance.move_px=").Append(moveTolerance.ToString("R", Inv)).Append('\n');
        AppendComparison(sb, "keys", v3.Keys, v4.Keys);
        AppendComparison(sb, "clicks", v3.Clicks, v4.Clicks);
        AppendComparison(sb, "left", v3.Left, v4.Left);
        AppendComparison(sb, "right", v3.Right, v4.Right);
        AppendComparison(sb, "middle", v3.Middle, v4.Middle);
        AppendComparison(sb, "xbuttons", v3.XButtons, v4.XButtons);
        AppendComparison(sb, "wheel", v3.Wheel, v4.Wheel);
        AppendComparison(sb, "hwheel", v3.HWheel, v4.HWheel);
        AppendComparison(sb, "move_px", v3.MovePx, v4.MovePx);
        AppendComparison(sb, "move_m", v3.MoveMeters, v4.MoveMeters);
        AppendComparison(sb, "active_seconds", v3.ActiveSeconds, v4.ActiveSeconds);
        AppendComparison(sb, "hold_count", v3.HoldCount, v4.HoldCount);
        AppendComparison(sb, "hold_ms", v3.HoldMs, v4.HoldMs);
        return sb.ToString();
    }

    private static void AppendComparison(StringBuilder sb, string key, long v3, long v4)
    {
        sb.Append(key).Append(".v3=").Append(v3).Append('\n');
        sb.Append(key).Append(".v4=").Append(v4).Append('\n');
        sb.Append(key).Append(".delta=").Append(v4 - v3).Append('\n');
    }

    private static void AppendComparison(StringBuilder sb, string key, double v3, double v4)
    {
        sb.Append(key).Append(".v3=").Append(v3.ToString("R", Inv)).Append('\n');
        sb.Append(key).Append(".v4=").Append(v4.ToString("R", Inv)).Append('\n');
        sb.Append(key).Append(".delta=").Append((v4 - v3).ToString("R", Inv)).Append('\n');
    }

    private sealed record DaySnapshot(string Day, DayMetrics Metrics);

    private readonly record struct DayMetrics(
        long Keys,
        long Clicks,
        long Left,
        long Right,
        long Middle,
        long XButtons,
        long Wheel,
        long HWheel,
        double MovePx,
        double MoveMeters,
        double ActiveSeconds,
        long HoldCount,
        double HoldMs)
    {
        public static DayMetrics From(DayRecord? record) => record is null
            ? new()
            : new(
                record.Keys,
                record.Clicks,
                record.Left,
                record.Right,
                record.Middle,
                record.XButtons,
                record.Wheel,
                record.HWheel,
                record.MovePx,
                record.MoveMeters,
                record.ActiveSeconds,
                record.HoldCount,
                record.HoldTotalMs);

        public static DayMetrics Parse(IReadOnlyDictionary<string, string> values) => new(
            Long(values, "keys"),
            Long(values, "clicks"),
            Long(values, "left"),
            Long(values, "right"),
            Long(values, "middle"),
            Long(values, "xbuttons"),
            Long(values, "wheel"),
            Long(values, "hwheel"),
            Double(values, "move_px"),
            Double(values, "move_m"),
            Double(values, "active_seconds"),
            Long(values, "hold_count"),
            Double(values, "hold_ms"));

        public IEnumerable<(string Key, string Value)> ToLines()
        {
            yield return ("keys", Keys.ToString(Inv));
            yield return ("clicks", Clicks.ToString(Inv));
            yield return ("left", Left.ToString(Inv));
            yield return ("right", Right.ToString(Inv));
            yield return ("middle", Middle.ToString(Inv));
            yield return ("xbuttons", XButtons.ToString(Inv));
            yield return ("wheel", Wheel.ToString(Inv));
            yield return ("hwheel", HWheel.ToString(Inv));
            yield return ("move_px", MovePx.ToString("R", Inv));
            yield return ("move_m", MoveMeters.ToString("R", Inv));
            yield return ("active_seconds", ActiveSeconds.ToString("R", Inv));
            yield return ("hold_count", HoldCount.ToString(Inv));
            yield return ("hold_ms", HoldMs.ToString("R", Inv));
        }

        private static long Long(IReadOnlyDictionary<string, string> values, string key) =>
            values.TryGetValue(key, out string? value)
                && long.TryParse(value, NumberStyles.Integer, Inv, out long parsed)
                ? parsed
                : 0;

        private static double Double(IReadOnlyDictionary<string, string> values, string key) =>
            values.TryGetValue(key, out string? value)
                && double.TryParse(value, NumberStyles.Float, Inv, out double parsed)
                && double.IsFinite(parsed)
                ? parsed
                : 0;

        public static DayMetrics operator -(DayMetrics left, DayMetrics right) => new(
            left.Keys - right.Keys,
            left.Clicks - right.Clicks,
            left.Left - right.Left,
            left.Right - right.Right,
            left.Middle - right.Middle,
            left.XButtons - right.XButtons,
            left.Wheel - right.Wheel,
            left.HWheel - right.HWheel,
            left.MovePx - right.MovePx,
            left.MoveMeters - right.MoveMeters,
            left.ActiveSeconds - right.ActiveSeconds,
            left.HoldCount - right.HoldCount,
            left.HoldMs - right.HoldMs);
    }

    private static string Setting(StatsData data, string key, string fallback)
    {
        string value = fallback;
        foreach ((string lineKey, string lineValue) in data.GlobalLines)
        {
            if (string.Equals(lineKey, key, StringComparison.Ordinal))
            {
                value = lineValue;
            }
        }

        return value;
    }

    private static double ParseDouble(string value) =>
        double.TryParse(value, NumberStyles.Float, Inv, out double parsed) ? parsed : 0;

    private static void DumpTotals(StringBuilder sb, StatsTotals t)
    {
        sb.Append("total.keys=").Append(t.Keys).Append('\n');
        sb.Append("total.clicks=").Append(t.Clicks).Append('\n');
        sb.Append("total.left=").Append(t.Left).Append('\n');
        sb.Append("total.right=").Append(t.Right).Append('\n');
        sb.Append("total.middle=").Append(t.Middle).Append('\n');
        sb.Append("total.xbuttons=").Append(t.XButtons).Append('\n');
        sb.Append("total.wheel=").Append(t.Wheel).Append('\n');
        sb.Append("total.hwheel=").Append(t.HWheel).Append('\n');
        sb.Append("total.move=").Append(R(t.MovePx)).Append('\n');
        sb.Append("total.move_m=").Append(R(t.MoveMeters)).Append('\n');
        sb.Append("total.hold_count=").Append(t.HoldCount).Append('\n');
        sb.Append("total.hold_ms=").Append(R(t.HoldTotalMs)).Append('\n');
        sb.Append("total.hold_max=").Append(R(t.HoldMaxMs)).Append('\n');
        sb.Append("total.hold_active=").Append(R(t.HoldActiveSeconds)).Append('\n');
        sb.Append("total.hold_discarded=").Append(t.HoldDiscarded).Append('\n');
    }

    private static void DumpDay(StringBuilder sb, string day, DayRecord d)
    {
        sb.Append("day=").Append(day).Append('\n');
        sb.Append("  keys=").Append(d.Keys).Append('\n');
        sb.Append("  clicks=").Append(d.Clicks).Append('\n');
        sb.Append("  left=").Append(d.Left).Append('\n');
        sb.Append("  right=").Append(d.Right).Append('\n');
        sb.Append("  middle=").Append(d.Middle).Append('\n');
        sb.Append("  xbuttons=").Append(d.XButtons).Append('\n');
        sb.Append("  wheel=").Append(d.Wheel).Append('\n');
        sb.Append("  hwheel=").Append(d.HWheel).Append('\n');
        sb.Append("  move=").Append(R(d.MovePx)).Append('\n');
        sb.Append("  move_m=").Append(R(d.MoveMeters)).Append('\n');
        sb.Append("  active=").Append(R(d.ActiveSeconds)).Append('\n');
        sb.Append("  idle=").Append(R(d.IdleSeconds)).Append('\n');
        sb.Append("  app_observed=").Append(R(d.AppObservedSeconds)).Append('\n');
        sb.Append("  app_switches=").Append(d.AppSwitches).Append('\n');
        sb.Append("  peak_apm=").Append(d.PeakApm).Append('\n');
        sb.Append("  hold_count=").Append(d.HoldCount).Append('\n');
        sb.Append("  hold_ms=").Append(R(d.HoldTotalMs)).Append('\n');
        sb.Append("  hold_max=").Append(R(d.HoldMaxMs)).Append('\n');
        sb.Append("  hold_active=").Append(R(d.HoldActiveSeconds)).Append('\n');
        sb.Append("  hold_discarded=").Append(d.HoldDiscarded).Append('\n');
        sb.Append("  hold_buckets=").Append(JoinLongs(d.HoldBuckets)).Append('\n');

        sb.Append("  hk=").Append(JoinIndexed(d.HourKeys)).Append('\n');
        sb.Append("  hc=").Append(JoinIndexed(d.HourClicks)).Append('\n');
        sb.Append("  active_hours=").Append(JoinDoubles(d.ActiveHours)).Append('\n');
        sb.Append("  kk=").Append(JoinCounts(d.KeyCounts)).Append('\n');
        sb.Append("  physical_keys=").Append(JoinCounts(d.PhysicalKeys)).Append('\n');
        sb.Append("  physical_vks=").Append(JoinCounts(d.PhysicalVks)).Append('\n');
        sb.Append("  combo=").Append(JoinCombos(d.ComboCounts)).Append('\n');

        foreach ((int cell, long count) in d.ClickCells.OrderBy(pair => pair.Key))
        {
            sb.Append("  click=").Append(cell).Append(':').Append(count).Append('\n');
        }

        foreach ((long cell, long count) in d.ClickCellsV1.OrderBy(pair => pair.Key))
        {
            sb.Append("  clickv1=").Append(cell).Append(':').Append(count).Append('\n');
        }

        foreach ((string id, AppUsage app) in d.Apps.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            _ = id;
            sb.Append("  app=")
              .Append(B64(app.ProcessPath)).Append('|')
              .Append(B64(app.Title)).Append('|')
              .Append(app.Keys).Append('|')
              .Append(app.Clicks).Append('|')
              .Append(app.Wheel).Append('|')
              .Append(R(app.ActiveSeconds)).Append('|')
              .Append(app.HasKeyGroups ? "1" : "0").Append('|')
              .Append(string.Join(",", app.KeyGroups.Select(value => value.ToString(Inv))))
              .Append('\n');
        }

        foreach (ActiveSession session in d.Sessions)
        {
            DumpSession(sb, "  session", session);
        }

        foreach (ActiveSession session in d.IdlePeriods)
        {
            DumpSession(sb, "  idle_period", session);
        }

        sb.Append("  cross_hours=").Append(JoinDoubles(d.Cross.ObservedHours)).Append('\n');
        foreach ((string path, double[] hours) in d.Cross.AppHours.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            sb.Append("  app_hours=").Append(B64(path)).Append('|').Append(JoinDoubles(hours)).Append('\n');
        }

        sb.Append("  cross_scalar=")
          .Append(JoinDoubles(d.Cross.Direction)).Append('|')
          .Append(R(d.Cross.PathCounts)).Append('|')
          .Append(R(d.Cross.DragCounts)).Append('|')
          .Append(d.Cross.Packets).Append('|')
          .Append(d.Cross.CalibratedPackets).Append('|')
          .Append(d.Cross.Flicks).Append('|')
          .Append(d.Cross.Reversals).Append('|')
          .Append(d.Cross.Clicks).Append('|')
          .Append(d.Cross.MoveClicks).Append('\n');

        foreach ((int vk, KeyHold hold) in d.Holds.OrderBy(pair => pair.Key))
        {
            sb.Append("  hold=").Append(vk).Append(':')
              .Append(hold.Count).Append(':')
              .Append(R(hold.TotalMs)).Append(':')
              .Append(R(hold.MaxMs)).Append('\n');
        }
    }

    private static void DumpSession(StringBuilder sb, string prefix, ActiveSession session)
    {
        sb.Append(prefix).Append('=')
          .Append(session.Start.ToString("O", Inv)).Append('|')
          .Append(session.End.ToString("O", Inv)).Append('|')
          .Append(R(session.Seconds)).Append('|')
          .Append((int)session.StartReason).Append('|')
          .Append(session.RateMeasured ? "1" : "0").Append('|')
          .Append(session.PeakApm).Append('|')
          .Append(R(session.PeakOffsetSeconds)).Append('|')
          .Append(session.LastApm).Append('|')
          .Append(R(session.CrossObservedSeconds)).Append('\n');
    }

    private static void DumpArchive(StringBuilder sb, string key, MonthArchive archive)
    {
        sb.Append("archive=").Append(key).Append('|')
          .Append(archive.Days).Append('|').Append(archive.Keys).Append('|').Append(archive.Clicks).Append('|')
          .Append(archive.Wheel).Append('|').Append(archive.Combos).Append('|')
          .Append(R(archive.ActiveSeconds)).Append('|').Append(R(archive.MoveMeters)).Append('|')
          .Append(archive.Sessions).Append('|').Append(archive.HoldCount).Append('|')
          .Append(R(archive.HoldTotalMs)).Append('|').Append(R(archive.HoldMaxMs)).Append('|')
          .Append(R(archive.HoldActiveSeconds)).Append('|').Append(archive.HoldDiscarded).Append('|');
        foreach ((string path, long keys) in archive.AppKeys.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            sb.Append(B64(path)).Append(':').Append(keys).Append(',');
        }

        sb.Append('\n');
    }

    private static string JoinIndexed(long[] values)
    {
        List<string> parts = [];
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] != 0)
            {
                parts.Add(i.ToString(Inv) + ":" + values[i].ToString(Inv));
            }
        }

        return parts.Count == 0 ? "-" : string.Join(",", parts);
    }

    private static string JoinLongs(long[] values) =>
        string.Join(",", values.Select(value => value.ToString(Inv)));

    private static string JoinCounts(Dictionary<int, long> values) =>
        values.Count == 0
            ? "-"
            : string.Join(",", values.OrderBy(pair => pair.Key)
                .Select(pair => pair.Key.ToString(Inv) + ":" + pair.Value.ToString(Inv)));

    private static string JoinCombos(Dictionary<string, long> values) =>
        values.Count == 0
            ? "-"
            : string.Join(",", values.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Key + ":" + pair.Value.ToString(Inv)));

    private static string JoinDoubles(double[] values) =>
        string.Join(",", values.Select(R));

    private static string R(double value) => value.ToString("G17", Inv);

    private static string B64(string value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? ""));
}
