using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace KeyMouseStats
{
    internal static class TimeInsights
    {
        public static bool HasTime(DayRecord day)
        { return day != null && (day.ActiveSeconds > 0 || day.IdleSeconds > 0 || day.Sessions.Count > 0); }

        public static double MeanSession(DayRecord day)
        {
            if (day == null) return 0;
            double sum = 0; int count = 0;
            foreach (ActiveSession s in day.Sessions) if (s.Seconds > 0) { sum += s.Seconds; count++; }
            return count == 0 ? 0 : sum / count;
        }

        public static List<ActiveSession> LongGaps(DayRecord day, double threshold)
        {
            List<ActiveSession> result = new List<ActiveSession>();
            if (day != null) foreach (ActiveSession s in day.IdlePeriods)
                if (s.Seconds >= threshold) result.Add(s);
            result.Sort(delegate(ActiveSession a, ActiveSession b) { return b.Seconds.CompareTo(a.Seconds); });
            return result;
        }

        public static string Export(DayRecord day)
        {
            StringBuilder text = new StringBuilder("类型,开始,结束,秒数\r\n");
            if (day == null) return text.ToString();
            for (int kind = 0; kind < 2; kind++)
                foreach (ActiveSession s in kind == 0 ? day.Sessions : day.IdlePeriods)
                    text.Append(kind == 0 ? "活跃" : "观测空闲").Append(',')
                        .Append(s.Start.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append(',')
                        .Append(s.End.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append(',')
                        .AppendLine(s.Seconds.ToString("0.###", CultureInfo.InvariantCulture));
            return text.ToString();
        }
    }

    // 「使用洞察」的视图已并入「时间洞察」(Rhythm.cs);这里只保留单日时间区间导出。
    internal sealed partial class Dashboard
    {
        private void ExportInsights()
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "时间区间_" + _insightDay.ToString("yyyyMMdd") + "_" + DateTime.Now.ToString("HHmmss_fff") + ".csv");
                File.WriteAllText(path, TimeInsights.Export(Analysis.GetDay(_insightDay)), new UTF8Encoding(true));
                ThemeMessage.Show(this, "已导出：\n" + path, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { ThemeMessage.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }
}
