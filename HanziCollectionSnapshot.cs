using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace KeyMouseStats
{
    internal enum HanziForgeLevel { Locked, Silver, Bronze, Gold, Diamond }
    internal enum HanziCollectionFilter { All, Unlocked, Locked, NewToday, GoldPlus }
    internal enum HanziCollectionSort { Frequency, Count, FirstLit }

    /// <summary>Immutable projection. UI and hover only consume these preformatted values.</summary>
    internal sealed class HanziAchievement
    {
        internal readonly int CodePoint, Rank, Volume;
        internal readonly long Count, TodayCount, PhraseCount;
        internal readonly DateTime? FirstLit, SilverDate, BronzeDate, GoldDate, DiamondDate;
        internal readonly string Glyph, Phrase, CountLabel, FirstLabel, Detail;
        internal readonly string SilverLabel, BronzeLabel, GoldLabel, DiamondLabel;
        internal readonly HanziForgeLevel Level;

        internal HanziAchievement(int codePoint, int rank, long count, long todayCount,
            DateTime? silverDate, DateTime? bronzeDate, DateTime? goldDate, DateTime? diamondDate,
            string phrase, long phraseCount)
        {
            CodePoint = codePoint; Rank = rank;
            Volume = HanziAchievementCatalog.VolumeOf(codePoint);
            Count = count; TodayCount = todayCount; FirstLit = SilverDate = silverDate;
            BronzeDate = bronzeDate; GoldDate = goldDate; DiamondDate = diamondDate;
            Glyph = RimeText.Display(codePoint); Phrase = phrase ?? ""; PhraseCount = phraseCount;
            Level = HanziAchievementCatalog.ForgeLevel(count);
            CountLabel = count >= 10000 ? (count / 10000.0).ToString("0.#", CultureInfo.InvariantCulture) + "万"
                : count >= 1000 ? (count / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k"
                : count.ToString(CultureInfo.InvariantCulture);
            FirstLabel = silverDate.HasValue ? DateLabel(silverDate) : "尚未解锁";
            SilverLabel = "素银 " + (silverDate.HasValue ? DateLabel(silverDate) : "--");
            BronzeLabel = "青铜 " + (bronzeDate.HasValue ? DateLabel(bronzeDate) : "--");
            GoldLabel = "鎏金 " + (goldDate.HasValue ? DateLabel(goldDate) : "--");
            DiamondLabel = "晶钻 " + (diamondDate.HasValue ? DateLabel(diamondDate) : "--");
            Detail = Glyph + " · " + HanziAchievementCatalog.LevelNames[(int)Level]
                + "\n累计输入 " + count.ToString("N0", CultureInfo.InvariantCulture) + " 次 · 今日 +"
                + todayCount.ToString("N0", CultureInfo.InvariantCulture)
                + "\n锻造晋升历程\n" + SilverLabel + "    " + BronzeLabel
                + "\n" + GoldLabel + "    " + DiamondLabel + "\n最高频搭配 "
                + (Phrase.Length == 0 ? "暂无词组记录" : Phrase + " · " + phraseCount.ToString("N0", CultureInfo.InvariantCulture) + " 次");
        }

        internal static string DateLabel(DateTime? date)
        {
            return date.HasValue ? date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        }
    }

    internal sealed class HanziVolumeProgress
    {
        internal readonly int Volume, Unlocked, Total;
        internal readonly string Label;
        internal double Ratio { get { return Total > 0 ? Unlocked / (double)Total : 0; } }
        internal HanziVolumeProgress(int volume, int unlocked, int total)
        {
            Volume = volume; Unlocked = unlocked; Total = total;
            Label = unlocked.ToString(CultureInfo.InvariantCulture) + " / " + total.ToString(CultureInfo.InvariantCulture)
                + " · " + (total > 0 ? (unlocked * 100.0 / total).ToString("0.#", CultureInfo.InvariantCulture) : "0") + "%";
        }
    }

    internal sealed class HanziInputDay
    {
        internal readonly DateTime Day;
        internal readonly long Chars, Candidates, FirstCandidates;
        internal HanziInputDay(DateTime day, long chars, long candidates, long first)
        { Day = day; Chars = chars; Candidates = candidates; FirstCandidates = first; }
    }

    /// <summary>全部上屏（含旧三列格式）的逐日字数画像：总字数、最长连续段、60 秒峰值与 22 点后字数。</summary>
    internal sealed class HanziTextDay
    {
        internal readonly DateTime Day;
        internal readonly long Chars, LongestRun, PeakMinute, NightChars;
        internal HanziTextDay(DateTime day, long chars, long longestRun, long peakMinute, long nightChars)
        { Day = day; Chars = chars; LongestRun = longestRun; PeakMinute = peakMinute; NightChars = nightChars; }
    }

    internal sealed class HanziCollectionSnapshot
    {
        internal readonly HanziAchievement[] Entries, NewToday;
        internal readonly HanziVolumeProgress[] Volumes;
        internal readonly HanziAchievement Favorite;
        internal readonly DateTime Today;
        internal readonly int Unlocked, CommonUnlocked;
        internal readonly string Title, NewTodayLabel, Summary;
        internal readonly HanziInputDay[] InputDays;
        internal readonly HanziTextDay[] TextDays;
        internal readonly DateTime? NewYearInput;

        private HanziCollectionSnapshot(HanziAchievement[] entries, DateTime today, HanziInputDay[] inputDays, DateTime? newYearInput,
            HanziTextDay[] textDays)
        {
            InputDays = inputDays ?? new HanziInputDay[0]; NewYearInput = newYearInput;
            TextDays = textDays ?? new HanziTextDay[0];
            Entries = entries; Today = today.Date;
            int[] unlocked = new int[4], totals = new int[4];
            List<HanziAchievement> fresh = new List<HanziAchievement>();
            foreach (HanziAchievement entry in entries)
            {
                totals[entry.Volume - 1]++;
                if (entry.Count <= 0) continue;
                Unlocked++;
                if (entry.Volume < 4) CommonUnlocked++;
                unlocked[entry.Volume - 1]++;
                if (entry.FirstLit == Today) fresh.Add(entry);
                if (Favorite == null || entry.Count > Favorite.Count
                    || (entry.Count == Favorite.Count && entry.Rank < Favorite.Rank)) Favorite = entry;
            }
            NewToday = fresh.ToArray();
            Volumes = new HanziVolumeProgress[4];
            for (int i = 0; i < 4; i++) Volumes[i] = new HanziVolumeProgress(i + 1, unlocked[i], totals[i]);
            Title = CollectorTitle(Unlocked);
            StringBuilder label = new StringBuilder("+" + fresh.Count.ToString(CultureInfo.InvariantCulture) + " 字");
            for (int i = 0; i < Math.Min(3, fresh.Count); i++) label.Append(i == 0 ? "：" : "、").Append(fresh[i].Glyph);
            if (fresh.Count > 3) label.Append("…");
            NewTodayLabel = label.ToString();
            Summary = "汉字成就墙 · 点亮 " + Unlocked.ToString(CultureInfo.InvariantCulture) + " 字 · " + Title
                + " · 常用 " + CommonUnlocked.ToString(CultureInfo.InvariantCulture) + " / 3500 · 今日新亮 " + NewTodayLabel;
        }

        internal static string CollectorTitle(int count)
        {
            return count >= 3500 ? "仓颉传人" : count >= 1500 ? "文心雕龙"
                : count >= 500 ? "妙笔生花" : count >= 100 ? "字海行舟" : "初窥门径";
        }

        internal static HanziCollectionSnapshot Build(IEnumerable<RimeCommit> commits, DateTime today)
        {
            HanziHistoryAccumulator accumulator = new HanziHistoryAccumulator(today);
            if (commits != null) foreach (RimeCommit commit in commits) accumulator.Add(commit);
            return accumulator.Snapshot();
        }

        internal static HanziCollectionSnapshot FromEntries(HanziAchievement[] entries, DateTime today)
        {
            return new HanziCollectionSnapshot(entries, today, null, null, null);
        }

        internal static HanziCollectionSnapshot FromEntries(HanziAchievement[] entries, DateTime today, HanziInputDay[] days, DateTime? newYear)
        {
            return new HanziCollectionSnapshot(entries, today, days, newYear, null);
        }

        internal static HanziCollectionSnapshot FromEntries(HanziAchievement[] entries, DateTime today, HanziInputDay[] days, DateTime? newYear,
            HanziTextDay[] textDays)
        {
            return new HanziCollectionSnapshot(entries, today, days, newYear, textDays);
        }
    }

    /// <summary>Worker-owned, exact all-history aggregates; never retains the individual commits.</summary>
    internal sealed class HanziHistoryAccumulator
    {
        private sealed class Counts
        {
            internal long Total, Today;
            internal DateTime? SilverDate, BronzeDate, GoldDate, DiamondDate;
            private DateTime _lastDay;
            private bool _datesDirty;
            private readonly SortedDictionary<DateTime, long> _days = new SortedDictionary<DateTime, long>();

            internal void Add(DateTime day, bool today)
            {
                Total++;
                if (today) Today++;
                long daily; _days.TryGetValue(day, out daily); _days[day] = daily + 1;
                if (day < _lastDay) _datesDirty = true;
                else _lastDay = day;
                // Normal append-only reads continue from Total and never overwrite earned dates.
                if (!_datesDirty) RecordDates(Total, day);
            }

            private void RecordDates(long cumulative, DateTime day)
            {
                if (!SilverDate.HasValue && cumulative >= 1) SilverDate = day;
                if (!BronzeDate.HasValue && cumulative >= 10) BronzeDate = day;
                if (!GoldDate.HasValue && cumulative >= 100) GoldDate = day;
                if (!DiamondDate.HasValue && cumulative >= 500) DiamondDate = day;
            }

            internal void RefreshDates()
            {
                if (!_datesDirty) return;
                SilverDate = BronzeDate = GoldDate = DiamondDate = null;
                long cumulative = 0;
                // Imported/legacy logs can be out of order. Keep daily counts, never commit copies.
                foreach (KeyValuePair<DateTime, long> day in _days)
                {
                    cumulative += day.Value; RecordDates(cumulative, day.Key);
                    if (cumulative >= 500) break;
                }
                _datesDirty = false;
            }
        }
        private readonly DateTime _today;
        private readonly Dictionary<int, Counts> _characters = new Dictionary<int, Counts>();
        private readonly Dictionary<string, long> _phrases = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly SortedDictionary<DateTime, long[]> _inputDays = new SortedDictionary<DateTime, long[]>();
        // 逐日文字画像：[0] 总字数 [1] 最长连续段 [2] 60 秒峰值 [3] 22:00 后字数。只保留聚合，不保留文本。
        private readonly SortedDictionary<DateTime, long[]> _textDays = new SortedDictionary<DateTime, long[]>();
        private readonly Queue<KeyValuePair<DateTime, long>> _minute = new Queue<KeyValuePair<DateTime, long>>();
        private long _minuteChars, _runChars;
        private DateTime? _lastCommit;
        /// <summary>相邻两次上屏间隔不超过它，就算同一段「连续上屏」。</summary>
        internal static readonly TimeSpan RunGap = TimeSpan.FromSeconds(60);
        private DateTime? _newYearInput;
        internal HanziHistoryAccumulator(DateTime today) { _today = today.Date; }

        internal void Add(RimeCommit commit)
        {
            if (commit == null || string.IsNullOrEmpty(commit.Text)) return;
            DateTime day = commit.Time.Date;
            if (((commit.Time.Month == 12 && commit.Time.Day == 31 && commit.Time.TimeOfDay >= new TimeSpan(23, 55, 0))
                || (commit.Time.Month == 1 && commit.Time.Day == 1 && commit.Time.TimeOfDay <= new TimeSpan(0, 5, 0)))
                && (!_newYearInput.HasValue || commit.Time < _newYearInput.Value)) _newYearInput = commit.Time;
            List<int> points = RimeText.CodePoints(commit.Text);
            AddText(commit.Time, points.Count);
            if (commit.FormatComplete && commit.CandidateKnown && commit.CandidateIndex >= 0)
            {
                long[] counts;
                if (!_inputDays.TryGetValue(day, out counts)) { counts = new long[3]; _inputDays.Add(day, counts); }
                // Actual Unicode code points, never the untrusted declared CSV character count.
                counts[0] += points.Count; counts[1]++;
                if (commit.CandidateIndex == 0) counts[2]++;
            }
            foreach (int cp in points)
            {
                if (!RimeText.IsCjk(cp)) continue;
                Counts counts;
                if (!_characters.TryGetValue(cp, out counts))
                {
                    counts = new Counts();
                    _characters.Add(cp, counts);
                }
                counts.Add(day, day == _today);
            }
            RimeSlice.AddPhrases(commit.Text, _phrases);
        }

        /// <summary>
        /// 连续段与 60 秒窗口都依赖时间顺序。日志倒序或被导入打乱时从当前条重新开始计，
        /// 只会低估，绝不会把不相邻的两段拼成一段。
        /// </summary>
        private void AddText(DateTime at, long chars)
        {
            if (chars <= 0) return;
            if (!_lastCommit.HasValue || at < _lastCommit.Value) { _minute.Clear(); _minuteChars = 0; _runChars = 0; }
            _runChars = _lastCommit.HasValue && at >= _lastCommit.Value && at - _lastCommit.Value <= RunGap ? _runChars + chars : chars;
            _minute.Enqueue(new KeyValuePair<DateTime, long>(at, chars)); _minuteChars += chars;
            while (_minute.Count > 0 && (at - _minute.Peek().Key).TotalSeconds >= 60) _minuteChars -= _minute.Dequeue().Value;
            _lastCommit = at;
            long[] day;
            if (!_textDays.TryGetValue(at.Date, out day)) { day = new long[4]; _textDays.Add(at.Date, day); }
            day[0] += chars;
            day[1] = Math.Max(day[1], _runChars);
            day[2] = Math.Max(day[2], _minuteChars);
            if (at.Hour >= 22) day[3] += chars;
        }

        internal HanziCollectionSnapshot Snapshot()
        {
            // One pass over all phrases, rather than sorting/searching the corpus per glyph or hover.
            Dictionary<int, KeyValuePair<string, long>> best = new Dictionary<int, KeyValuePair<string, long>>();
            foreach (KeyValuePair<string, long> phrase in _phrases)
            {
                foreach (int cp in RimeText.CodePoints(phrase.Key))
                {
                    KeyValuePair<string, long> previous;
                    if (!best.TryGetValue(cp, out previous) || phrase.Value > previous.Value
                        || (phrase.Value == previous.Value && (phrase.Key.Length > previous.Key.Length
                            || (phrase.Key.Length == previous.Key.Length && string.CompareOrdinal(phrase.Key, previous.Key) < 0))))
                        best[cp] = phrase;
                }
            }
            List<int> points = new List<int>(HanziAchievementCatalog.CodePoints);
            List<int> rare = new List<int>();
            foreach (int cp in _characters.Keys)
                if (HanziAchievementCatalog.VolumeOf(cp) == 4) rare.Add(cp);
            rare.Sort(); points.AddRange(rare);
            HanziAchievement[] entries = new HanziAchievement[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                Counts counts; _characters.TryGetValue(points[i], out counts);
                if (counts != null) counts.RefreshDates();
                KeyValuePair<string, long> phrase; best.TryGetValue(points[i], out phrase);
                entries[i] = new HanziAchievement(points[i], i + 1, counts == null ? 0 : counts.Total,
                    counts == null ? 0 : counts.Today, counts == null ? null : counts.SilverDate,
                    counts == null ? null : counts.BronzeDate, counts == null ? null : counts.GoldDate,
                    counts == null ? null : counts.DiamondDate,
                    phrase.Key, phrase.Value);
            }
            HanziInputDay[] days = new HanziInputDay[_inputDays.Count]; int n = 0;
            foreach (KeyValuePair<DateTime, long[]> day in _inputDays)
                days[n++] = new HanziInputDay(day.Key, day.Value[0], day.Value[1], day.Value[2]);
            HanziTextDay[] text = new HanziTextDay[_textDays.Count]; n = 0;
            foreach (KeyValuePair<DateTime, long[]> day in _textDays)
                text[n++] = new HanziTextDay(day.Key, day.Value[0], day.Value[1], day.Value[2], day.Value[3]);
            return HanziCollectionSnapshot.FromEntries(entries, _today, days, _newYearInput, text);
        }
    }

    /// <summary>
    /// Full-history streaming UTF-8 reader, subsequently reads only append bytes. The worker owns it.
    /// Old three-column logs are intentionally included for first-lit provenance. No tail cap and no writes.
    /// Incomplete final CSV records stay pending until their terminating newline arrives.
    /// </summary>
    internal sealed class HanziHistoryReader
    {
        private string _path = "";
        private long _offset;
        private DateTime _today, _creation, _stamp;
        private byte[] _prefix = new byte[0], _checkpoint = new byte[0];
        private Decoder _decoder = Encoding.UTF8.GetDecoder();
        private readonly StringBuilder _record = new StringBuilder();
        private bool _quoted, _oversized;
        private HanziHistoryAccumulator _accumulator;
        private HanziCollectionSnapshot _snapshot;
        internal long LastBytesRead { get; private set; }

        internal HanziCollectionSnapshot Read(string path, DateTime today, bool force, Func<bool> cancelled)
        {
            LastBytesRead = 0;
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                DateTime creation = File.GetCreationTimeUtc(path), stamp = File.GetLastWriteTimeUtc(path);
                long length = stream.Length;
                bool reset = force || _accumulator == null || !string.Equals(_path, path, StringComparison.OrdinalIgnoreCase)
                    || _today != today.Date || creation != _creation || length < _offset
                    || (length == _offset && stamp != _stamp)
                    || !Matches(stream, 0, _prefix) || !Matches(stream, Math.Max(0, _offset - _checkpoint.Length), _checkpoint);
                if (reset)
                {
                    _path = path; _today = today.Date; _creation = creation; _offset = 0;
                    _accumulator = new HanziHistoryAccumulator(today);
                    _snapshot = null;
                    _decoder = Encoding.UTF8.GetDecoder(); _record.Length = 0; _quoted = false; _oversized = false;
                }
                stream.Position = _offset;
                byte[] bytes = new byte[32768]; char[] chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
                // Bound the read to the length captured at open; continuously appended logs cannot starve publication.
                while (_offset < length)
                {
                    if (cancelled != null && cancelled()) throw new OperationCanceledException();
                    int read = stream.Read(bytes, 0, (int)Math.Min(bytes.Length, length - _offset));
                    if (read <= 0) break;
                    _offset += read; LastBytesRead += read;
                    int count = _decoder.GetChars(bytes, 0, read, chars, 0, false);
                    for (int i = 0; i < count; i++)
                    {
                        char c = chars[i];
                        if (c == '\ufeff' && _record.Length == 0) continue;
                        if (c == '"') _quoted = !_quoted;
                        if (c == '\n' && !_quoted)
                        {
                            if (!_oversized) _accumulator.Add(RimeTextStats.ParseLine(_record.ToString().TrimEnd('\r')));
                            _record.Length = 0; _oversized = false;
                        }
                        else if (!_oversized)
                        {
                            if (_record.Length < 65536) _record.Append(c);
                            else { _oversized = true; _record.Length = 0; }
                        }
                    }
                }
                _prefix = ReadBytes(stream, 0, (int)Math.Min(128, _offset));
                _checkpoint = ReadBytes(stream, Math.Max(0, _offset - 128), (int)Math.Min(128, _offset));
                _stamp = stamp;
            }
            if (cancelled != null && cancelled()) throw new OperationCanceledException();
            if (_snapshot == null || LastBytesRead > 0 || force || _snapshot.Today != today.Date)
                _snapshot = _accumulator.Snapshot();
            return _snapshot;
        }

        private static bool Matches(FileStream stream, long offset, byte[] expected)
        {
            if (expected.Length == 0) return true;
            byte[] actual = ReadBytes(stream, offset, expected.Length);
            if (actual.Length != expected.Length) return false;
            for (int i = 0; i < actual.Length; i++) if (actual[i] != expected[i]) return false;
            return true;
        }

        private static byte[] ReadBytes(FileStream stream, long offset, int count)
        {
            byte[] result = new byte[count]; stream.Position = offset;
            int read = 0, next;
            while (read < count && (next = stream.Read(result, read, count - read)) > 0) read += next;
            if (read != count) Array.Resize(ref result, read);
            return result;
        }
    }

    internal sealed class HanziCollectionSection
    {
        internal readonly int Volume;
        internal readonly HanziAchievement[] Entries;
        internal HanziCollectionSection(int volume, HanziAchievement[] entries) { Volume = volume; Entries = entries; }
    }

    internal sealed class HanziCollectionView
    {
        internal readonly HanziCollectionSection[] Sections;
        internal readonly int Count;
        internal string ExportCsv()
        {
            StringBuilder text = new StringBuilder("字频排名,收藏卷,汉字,锻造等级,累计次数,今日次数,首次点亮,最高频搭配,搭配次数,素银日期,青铜日期,鎏金日期,晶钻日期\r\n");
            foreach (HanziCollectionSection section in Sections)
                foreach (HanziAchievement entry in section.Entries)
                {
                    text.Append(entry.Volume < 4 ? entry.Rank.ToString(CultureInfo.InvariantCulture) : "").Append(',')
                        .Append(entry.Volume).Append(',').Append(entry.Glyph).Append(',')
                        .Append(HanziAchievementCatalog.LevelNames[(int)entry.Level]).Append(',')
                        .Append(entry.Count.ToString(CultureInfo.InvariantCulture)).Append(',')
                        .Append(entry.TodayCount.ToString(CultureInfo.InvariantCulture)).Append(',')
                        .Append(entry.FirstLit.HasValue ? entry.FirstLabel : "").Append(',')
                        .Append(entry.Phrase).Append(',').Append(entry.PhraseCount.ToString(CultureInfo.InvariantCulture)).Append(',')
                        .Append(HanziAchievement.DateLabel(entry.SilverDate)).Append(',')
                        .Append(HanziAchievement.DateLabel(entry.BronzeDate)).Append(',')
                        .Append(HanziAchievement.DateLabel(entry.GoldDate)).Append(',')
                        .Append(HanziAchievement.DateLabel(entry.DiamondDate)).Append("\r\n");
                }
            return text.ToString();
        }

        internal HanziCollectionView(HanziCollectionSnapshot snapshot, int volume, HanziCollectionFilter filter,
            HanziCollectionSort sort, string query)
        {
            List<HanziCollectionSection> sections = new List<HanziCollectionSection>();
            for (int v = 1; v <= 4; v++)
            {
                if (volume > 0 && volume != v) continue;
                List<HanziAchievement> entries = new List<HanziAchievement>();
                foreach (HanziAchievement entry in snapshot.Entries)
                {
                    if (entry.Volume != v || (!string.IsNullOrEmpty(query) && query.IndexOf(entry.Glyph, StringComparison.Ordinal) < 0)) continue;
                    if (filter == HanziCollectionFilter.Unlocked && entry.Count == 0) continue;
                    if (filter == HanziCollectionFilter.Locked && entry.Count > 0) continue;
                    if (filter == HanziCollectionFilter.NewToday && entry.FirstLit != snapshot.Today) continue;
                    if (filter == HanziCollectionFilter.GoldPlus && entry.Level < HanziForgeLevel.Gold) continue;
                    entries.Add(entry);
                }
                entries.Sort(delegate(HanziAchievement a, HanziAchievement b)
                {
                    int compare = sort == HanziCollectionSort.Count ? b.Count.CompareTo(a.Count)
                        : sort == HanziCollectionSort.FirstLit ? (a.FirstLit ?? DateTime.MaxValue).CompareTo(b.FirstLit ?? DateTime.MaxValue) : 0;
                    return compare != 0 ? compare : a.Rank.CompareTo(b.Rank);
                });
                if (entries.Count > 0) sections.Add(new HanziCollectionSection(v, entries.ToArray()));
                Count += entries.Count;
            }
            Sections = sections.ToArray();
        }
    }
}
