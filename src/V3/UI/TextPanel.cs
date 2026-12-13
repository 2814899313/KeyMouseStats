using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace KeyMouseStats
{
    // ============================================================================
    //  字符内容页(第 7 页)—— 键鼠统计的「上屏了什么」视角
    //
    //  数据源只有一个:Rime 输入法自己的 commit_log.csv(后处理,不挂钩子、不读剪贴板)。
    //  本页只读不写,和键鼠数据完全隔离;文件不存在时页面自己说明,不报错、不弹窗。
    // ============================================================================
    internal sealed partial class Dashboard
    {
        /// <summary>本页区间的六个选项，与全站主分析页同一顺序：今日 / 近7天 / 近30天 / 本周 / 本月 / 全部。</summary>
        private static readonly string[] TextRangeNames = BuildTextRangeNames();
        private static string[] BuildTextRangeNames()
        {
            StatsTimeRange[] order = StatsTimeRangeResolver.PrimaryOrder;
            string[] names = new string[order.Length];
            for (int i = 0; i < order.Length; i++) names[i] = StatsTimeRangeResolver.Label(order[i]);
            return names;
        }
        private static StatsTimeRange TextRangeAt(int index)
        {
            StatsTimeRange[] order = StatsTimeRangeResolver.PrimaryOrder;
            if (index < 0) return order[0];
            if (index >= order.Length) return order[order.Length - 1];
            return order[index];
        }
        /// <summary>
        /// 顶部区间筛选的托盘宽度。4 段 + 2×3 内边距 + 3×3 段间距 = 248,
        /// 每段 58.25 —— 与「时段分布」页的分段托盘同一套几何(托盘 32 高 / r10,段 26 高 / r7)。
        /// </summary>
        private int _textRange = 1;
        /// <summary>卡片内 ToggleChip 的宽度(高度统一取 ToggleChipHeight=30)。</summary>
        private const float TextModeChipWidth = 46;
        private const float TextChartChipWidth = 46;
        /// <summary>0 = 每日柱状图 / 1 = 24 小时时段分布。</summary>
        private int _textChart;
        /// <summary>右卡模式:0 词长 / 1 字符构成 / 2 输入节奏。</summary>
        private int _textWordMode;
        /// <summary>高频字符卡:0 单字 / 1 词组;0 仅汉字 / 1 含标点;最近上屏是否模糊。</summary>
        private int _textWordTab, _textCharFilter;
        private bool _textBlurRecent;
        private readonly List<string> _textTopLabels = new List<string>();
        private readonly List<long> _textTopValues = new List<long>();
        /// <summary>上一个等长区间的聚合,用于「较上期 ±%」。</summary>
        private RimeSlice _textPrev;
        /// <summary>当前帧登记的可悬停矩形与它们的编码(类别高位 + 可见项低位)。</summary>
        private const int TextHoverKeyStride = 65536;
        private readonly List<RectangleF> _textBars = new List<RectangleF>();
        private readonly List<int> _textBarKeys = new List<int>();
        private readonly TextHoverSpatialIndex _textHoverSpatialIndex = new TextHoverSpatialIndex();
        private bool _textHoverGeometryDirty = true;
        private bool _textHoverGeometryBuilding;
        /// <summary>最近一次实际绘制的文字提示框,内容坐标系;供 Dashboard 计算旧/新提示脏区。</summary>
        private RectangleF _textTooltipRect = RectangleF.Empty;
        private int _textHoverKind = -1, _textHoverIndex = -1;
        private string _textHoverText = "";
        private readonly Dictionary<int, string> _textHoverTooltipCache = new Dictionary<int, string>();
        private RimeSlice _textHoverCacheSlice;
        private RimeTextStats _textHoverCacheStats;
        private int _textHoverCacheRange = -1, _textHoverCacheChart = -1, _textHoverCacheMode = -1;
        private int _textHoverCacheWordTab = -1, _textHoverCacheCharFilter = -1;
        private int _textHoverCacheTopVersion = -1, _textHoverCacheRefreshSeconds = int.MinValue;
        private bool _textHoverCacheBlurRecent;
        private List<RimeDay> _textHoverDaySeries;
        private string[] _textHoverAppTooltips;
        private string[] _textHoverTopSnapshotLabels = new string[0];
        private long[] _textHoverTopSnapshotValues = new long[0];
        private int _textHoverTopDataVersion;
        private RimeTextStats _rimeStats;
        private RimeSlice _rimeSlice;
        private DateTime _rimeLoadedAt = DateTime.MinValue;
        private DateTime _rimeFileStamp = DateTime.MinValue;
        private long _rimeFileSize = -1;
        private int _rimeSliceRange = -1;
        /// <summary>「刷新 N 秒」chip 的命中矩形(内容坐标)。</summary>
        private RectangleF _textRefreshRect;
        private ContextMenuStrip _textRefreshMenu;

        /// <summary>
        /// 只用于字符页上一帧已经完成的命中矩形。格子桶保存原始插入序号,
        /// Hit 仍按绘制顺序取第一个命中,因此重叠时与旧线性扫描一致。
        /// </summary>
        private sealed class TextHoverSpatialIndex
        {
            private const float CellSize = 64f;
            private RectangleF[] _bounds = new RectangleF[0];
            private Dictionary<long, List<int>> _buckets = new Dictionary<long, List<int>>();

            internal void Build(IList<RectangleF> rectangles)
            {
                int count = rectangles == null ? 0 : rectangles.Count;
                _bounds = new RectangleF[count];
                _buckets = new Dictionary<long, List<int>>();
                for (int i = 0; i < count; i++)
                {
                    RectangleF rect = rectangles[i];
                    _bounds[i] = rect;
                    if (rect.Width <= 0f || rect.Height <= 0f
                        || float.IsNaN(rect.X) || float.IsNaN(rect.Y)
                        || float.IsNaN(rect.Width) || float.IsNaN(rect.Height)
                        || float.IsInfinity(rect.X) || float.IsInfinity(rect.Y)
                        || float.IsInfinity(rect.Width) || float.IsInfinity(rect.Height)
                        || float.IsNaN(rect.Right) || float.IsNaN(rect.Bottom)
                        || float.IsInfinity(rect.Right) || float.IsInfinity(rect.Bottom)) continue;

                    int left = Cell(rect.Left), right = Cell(rect.Right);
                    int top = Cell(rect.Top), bottom = Cell(rect.Bottom);
                    for (int cy = top; cy <= bottom; cy++)
                    {
                        for (int cx = left; cx <= right; cx++)
                        {
                            long key = CellKey(cx, cy);
                            List<int> candidates;
                            if (!_buckets.TryGetValue(key, out candidates))
                            {
                                candidates = new List<int>();
                                _buckets.Add(key, candidates);
                            }
                            candidates.Add(i);
                        }
                    }
                }
            }

            internal int Hit(PointF point, bool lastWins)
            {
                if (float.IsNaN(point.X) || float.IsNaN(point.Y)
                    || float.IsInfinity(point.X) || float.IsInfinity(point.Y)) return -1;
                List<int> candidates;
                if (!_buckets.TryGetValue(CellKey(Cell(point.X), Cell(point.Y)), out candidates)) return -1;
                if (lastWins)
                {
                    for (int i = candidates.Count - 1; i >= 0; i--)
                    {
                        int index = candidates[i];
                        if (_bounds[index].Contains(point)) return index;
                    }
                }
                else
                {
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        int index = candidates[i];
                        if (_bounds[index].Contains(point)) return index;
                    }
                }
                return -1;
            }

            private static int Cell(float value)
            {
                double cell = Math.Floor(value / CellSize);
                if (cell < int.MinValue) return int.MinValue;
                if (cell > int.MaxValue) return int.MaxValue;
                return (int)cell;
            }

            private static long CellKey(int x, int y)
            {
                return ((long)x << 32) | (uint)y;
            }
        }

        private void BeginTextHoverGeometry()
        {
            _textHoverGeometryBuilding = true;
            _textHoverGeometryDirty = true;
            _textBars.Clear();
            _textBarKeys.Clear();
            _textTooltipRect = RectangleF.Empty;
        }

        private void CompleteTextHoverGeometry()
        {
            _textHoverSpatialIndex.Build(_textBars);
            _textHoverGeometryDirty = false;
            _textHoverGeometryBuilding = false;
        }

        private void EnsureTextHoverGeometry()
        {
            // PaintText registers all targets before it publishes the index. Never expose
            // a half-built list to a nested hover update during painting.
            if (_textHoverGeometryBuilding) return;
            if (!_textHoverGeometryDirty) return;
            _textHoverSpatialIndex.Build(_textBars);
            _textHoverGeometryDirty = false;
        }

        private void CommitTextTopSnapshot()
        {
            bool changed = _textHoverTopSnapshotLabels.Length != _textTopLabels.Count
                || _textHoverTopSnapshotValues.Length != _textTopValues.Count;
            if (!changed)
            {
                for (int i = 0; i < _textTopLabels.Count; i++)
                {
                    if (!string.Equals(_textHoverTopSnapshotLabels[i], _textTopLabels[i], StringComparison.Ordinal)
                        || _textHoverTopSnapshotValues[i] != _textTopValues[i])
                    {
                        changed = true;
                        break;
                    }
                }
            }
            if (!changed) return;

            _textHoverTopSnapshotLabels = _textTopLabels.ToArray();
            _textHoverTopSnapshotValues = _textTopValues.ToArray();
            unchecked { _textHoverTopDataVersion++; }
            _textHoverTooltipCache.Clear();
            _textHoverAppTooltips = null;
            _textHoverDaySeries = null;
        }

        private void PrepareTextHoverTooltipCache()
        {
            int refreshSeconds = Store.TextRefreshSeconds;
            if (object.ReferenceEquals(_textHoverCacheSlice, _rimeSlice)
                && object.ReferenceEquals(_textHoverCacheStats, _rimeStats)
                && _textHoverCacheRange == _textRange
                && _textHoverCacheChart == _textChart
                && _textHoverCacheMode == _textWordMode
                && _textHoverCacheWordTab == _textWordTab
                && _textHoverCacheCharFilter == _textCharFilter
                && _textHoverCacheBlurRecent == _textBlurRecent
                && _textHoverCacheTopVersion == _textHoverTopDataVersion
                && _textHoverCacheRefreshSeconds == refreshSeconds) return;

            _textHoverCacheSlice = _rimeSlice;
            _textHoverCacheStats = _rimeStats;
            _textHoverCacheRange = _textRange;
            _textHoverCacheChart = _textChart;
            _textHoverCacheMode = _textWordMode;
            _textHoverCacheWordTab = _textWordTab;
            _textHoverCacheCharFilter = _textCharFilter;
            _textHoverCacheBlurRecent = _textBlurRecent;
            _textHoverCacheTopVersion = _textHoverTopDataVersion;
            _textHoverCacheRefreshSeconds = refreshSeconds;
            _textHoverTooltipCache.Clear();
            _textHoverDaySeries = null;
            _textHoverAppTooltips = null;
        }

        // ---------------------------------------------------------------- 数据

        /// <summary>
        /// 按需读取 + 按区间切片。缓存在三类情况下失效:第一次、超过设定的间隔
        /// (Store.TextRefreshSeconds,0 = 手动)、以及文件被改写(比较 mtime)。
        /// </summary>
        private void EnsureTextData()
        {
            DateTime now = DateTime.Now;
            string path = RimeTextStats.DefaultPath;
            DateTime stamp = DateTime.MinValue;
            long size = -1;
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    FileInfo info = new FileInfo(path);
                    stamp = info.LastWriteTime;
                    size = info.Length;
                }
            }
            catch (Exception) { }

            // 自动重读的间隔由设置决定。文件改动永远优先:一有新的上屏就重算,
            // 间隔只是「文件没变时也强制再读一次」的兜底。
            // 体积与时间戳一起比:文件系统可能缓存 mtime,而写入一定会改变长度。
            int interval = Store.TextRefreshSeconds;
            bool reload = _rimeStats == null
                || stamp != _rimeFileStamp
                || size != _rimeFileSize
                || (interval > 0 && (now - _rimeLoadedAt).TotalSeconds >= interval);
            if (reload)
            {
                _rimeStats = RimeTextStats.Load(path, true);
                _rimeLoadedAt = now;
                _rimeFileStamp = stamp;
                _rimeFileSize = size;
                _rimeSlice = null;
            }
            if (_rimeSlice != null && _rimeSliceRange == _textRange) return;

            DateTime from, to;
            TextRangeBounds(out from, out to);
            _rimeSlice = _rimeStats == null ? new RimeSlice() : _rimeStats.Slice(from, to);
            _rimeSliceRange = _textRange;
            // 环比区间在数据层算一次就够了,别放进每帧的重绘里。
            _textPrev = PreviousSlice();
        }

        /// <summary>在切页、切区间、定时刷新时调用;绘制路径只消费这里准备好的内存切片。</summary>
        internal void PrepareTextPage()
        {
            if (_textPageMode == 1) { RequestHanziData(false); return; }
            EnsureTextData();
        }

        private void TextRangeBounds(out DateTime from, out DateTime to)
        {
            StatsDateRange bounds = StatsTimeRangeResolver.Resolve(TextRangeAt(_textRange), DateTime.Today);
            from = bounds.StartInclusive;
            to = bounds.LastInclusive;
            if (_textRange == 5 && _rimeStats != null)
            {
                if (_rimeStats.FirstDay != null && _rimeStats.FirstDay.Value < from) from = _rimeStats.FirstDay.Value;
                if (_rimeStats.LastDay != null && _rimeStats.LastDay.Value > to) to = _rimeStats.LastDay.Value;
            }
        }

        /// <summary>当前区间覆盖的日历天数，用于日均分母兜底。</summary>
        private int TextCalendarDays()
        {
            DateTime from, to;
            TextRangeBounds(out from, out to);
            return Math.Max(1, (int)(to.Date - from.Date).TotalDays + 1);
        }

        private void ApplyTextChip(int id)
        {
            if (ApplyHanziChip(id)) return;
            if (id >= 400 && id <= 403)
            {
                // 旧四档别名：400/401/402 = 今日/近7天/近30天,403 = 全部。
                ApplyTextRangeChip(id == 403 ? 5 : id - 400);
                return;
            }
            if (id == 404)   // 重新读取
            {
                if (_textPageMode == 1) { RequestHanziData(true); return; }
                _rimeStats = null;
                _rimeSlice = null;
                _rimeSliceRange = -1;
                PrepareTextPage();
                return;
            }
            if (id == 405)   // 刷新频率
            {
                ShowTextRefreshMenu(RefreshChipAnchor());
                return;
            }
            if (id == 406 || id == 407)   // 每日 / 时段
            {
                _textChart = id - 406;
                Motion.Start(EnterMotionKey, 280, Ease.OutCubic);
                return;
            }
            if (id >= 410 && id <= 412)   // 词长 / 构成 / 节奏
            {
                _textWordMode = id - 410;
                Motion.Start(EnterMotionKey, 280, Ease.OutCubic);
                return;
            }
            if (id == 417) { _textWordMode = 3; Motion.Start(EnterMotionKey, 280, Ease.OutCubic); return; }
            if (id == 408) { _textBlurRecent = !_textBlurRecent; return; }
            if (id == 413 || id == 414) { _textCharFilter = id - 413; return; }
            if (id == 415 || id == 416) { _textWordTab = id - 415; return; }
            if (id == 418) { _textWordTab = 2; return; }
        }

        /// <summary>刷新频率菜单:dirty 后就地重读,不需要重启面板。</summary>
        private void ShowTextRefreshMenu(Point screen)
        {
            ContextMenuStrip menu = PreparePopup(ref _textRefreshMenu);
            int selected = Store.TextRefreshSeconds;

            ToolStripMenuItem reloadNow = new ToolStripMenuItem("立即重新读取");
            reloadNow.Click += delegate
            {
                _rimeStats = null;
                _rimeSlice = null;
                _rimeSliceRange = -1;
                PrepareTextPage();
                SetStatus("已重新读取 Rime 上屏日志");
                Invalidate();
            };
            menu.Items.Add(reloadNow);
            menu.Items.Add(new ToolStripSeparator());

            foreach (int option in RimeTextStats.RefreshOptions)
            {
                int value = option;
                ToolStripMenuItem item = new ToolStripMenuItem(
                    value <= 0 ? "手动（仅文件改动时重读）" : "每 " + value.ToString(CultureInfo.InvariantCulture) + " 秒");
                item.Checked = value == selected;
                item.Click += delegate
                {
                    Store.TextRefreshSeconds = value;
                    Store.Save();
                    _rimeStats = null;
                    _rimeSlice = null;
                    _rimeSliceRange = -1;
                    PrepareTextPage();
                    SetStatus("刷新间隔：" + RimeTextStats.RefreshLabel(value));
                    Invalidate();
                };
                menu.Items.Add(item);
            }
            menu.Show(this, screen);
        }

        /// <summary>菜单弹出位置:chip 的左下角(窗口坐标)。键盘激活时也走这里。</summary>
        private Point RefreshChipAnchor()
        {
            RectangleF r = _textRefreshRect;
            return PointToScreen(new Point(
                (int)((r.X + ContentX) * _s),
                (int)((r.Y + ContentY + r.Height) * _s)));
        }

        private void ExportText()
        {
            if (_textPageMode == 1 && _hanziView == null) { SetStatus("图鉴仍在准备，请稍后导出"); return; }
            DateTime from, to;
            TextRangeBounds(out from, out to);
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                string path = Path.Combine(desktop,
                    string.Format((_textPageMode == 1 ? "汉字图鉴_" : "字符内容_") + "{0:yyyyMMdd_HHmmss}.csv", DateTime.Now));
                File.WriteAllText(path, _textPageMode == 1 ? _hanziView.ExportCsv() : RimeTextStats.Export(_rimeStats, from, to), new UTF8Encoding(true));
                ThemeMessage.Show(this, "已导出：\n" + path, "导出成功",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                ThemeMessage.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ---------------------------------------------------------------- 绘制

        private void PaintText(Graphics g)
        {
            RimeSlice slice = _rimeSlice != null && _rimeSliceRange == _textRange
                ? _rimeSlice : new RimeSlice();

            BeginTextHoverGeometry();
            PaintTextPageModes(g);
            if (_textPageMode == 1)
            {
                PaintHanziWall(g);
                CompleteTextHoverGeometry();
                UpdateTextHover(false);
                _hoverDetail = _textHoverText.Length > 0 ? _textHoverText : _hanziSnapshot == null ? _hanziStatus : _hanziSnapshot.Summary;
                PaintHanziTooltip(g);
                return;
            }
            if (_rimeStats != null && _rimeStats.Missing)
            {
                _textTopLabels.Clear();
                _textTopValues.Clear();
                CommitTextTopSnapshot();
                PaintTextMissing(g);
                CompleteTextHoverGeometry();
                _textHoverKind = -1;
                _textHoverIndex = -1;
                _textHoverText = "";
                _hoverDetail = "";
                return;
            }

            // 日期筛选作用于全页,独立放在指标上方。
            // 标签与分段托盘共用同一条 32 高的基线:旧版标签画在 Cy-28(70~94)、胶囊画在
            // Cy-37(61~85),两者中心差 9px,肉眼可见地不齐。
            float filterY = Cy - 44;                     // 托盘/标签同顶边,中心 = Cy-28
            AppText(g, "统计区间", _fSmall, FilterInkColor(), new RectangleF(Cx + 266, filterY, 70, 32), false);
            PaintTextRangeChips(g, Cx, filterY, Cw);
            // ---- 第一行:五张数字卡 ----
            float gap = 12;
            float tileW = (Cw - 4 * gap) / 5f;
            DateTime todayFrom, todayTo;
            TextRangeBounds(out todayFrom, out todayTo);
            long todayChars = 0;
            if (_rimeStats != null)
            {
                long value;
                _rimeStats.DayChars.TryGetValue(DateTime.Today, out value);
                todayChars = value;
            }
            PaintTextMetric(g, Cx, Cy + 8, tileW, "区间上屏字数", Analysis.FmtCount(slice.Chars), Cblue,
                DeltaText(_textPrev, slice.Chars, false));
            PaintTextMetric(g, Cx + (tileW + gap), Cy + 8, tileW, "上屏次数", Analysis.FmtCount(slice.Commits), Cgreen,
                DeltaText(_textPrev, slice.Commits, true));
            PaintTextMetric(g, Cx + 2 * (tileW + gap), Cy + 8, tileW, "平均每次字数",
                slice.TextCommits > 0 ? slice.AverageTextChars.ToString("0.00", CultureInfo.InvariantCulture) : "--", Cblue,
                "字 / 次 · 不含标点");
            // 第 4 张卡跟随区间:今日看「每分钟上屏」,多日看「日均上屏」,不再重复展示今日字数。
            string fourthLabel, fourthValue, fourthNote;
            if (_textRange == 0)
            {
                fourthLabel = "每分钟上屏";
                fourthValue = slice.HasData ? slice.CharsPerActiveMinute.ToString("0.#", CultureInfo.InvariantCulture) : "--";
                fourthNote = "字 / 活跃分钟 · 今日";
            }
            else
            {
                int calendarDays = TextCalendarDays();
                int denom = slice.ActiveDays > 0 ? slice.ActiveDays : Math.Max(1, calendarDays);
                fourthLabel = "日均上屏字数";
                fourthValue = slice.HasData ? Analysis.FmtCount((long)Math.Round(slice.Chars / (double)denom)) : "--";
                fourthNote = "按有上屏 " + denom + " 天";
            }
            PaintTextMetric(g, Cx + 3 * (tileW + gap), Cy + 8, tileW, fourthLabel, fourthValue, Cblue, fourthNote);
            PaintTextMetric(g, Cx + 4 * (tileW + gap), Cy + 8, tileW, "不同字符",
                Analysis.FmtCount(slice.DistinctChars), Cpurple,
                slice.DistinctChars > 0 ? "汉字 " + Analysis.FmtCount(slice.DistinctHan) + " 种" : "没有上屏");

            // ---- 3.0 纵向分配:把 ElasticH 拆给第二排图表与第三排列表 ----
            // 第三排底边严格收口在页脚分割线上方(PageBottom),第二排吃掉多出来空间中的 35%;
            // 基准 1072×724 时 layout 与旧版一致(row2 = 192、row3 ≈ 170),2K 下两排同步长高。
            float contentBottom = PageBottom;
            float row2Y = Cy + 112;                              // 210
            float leftW = Cw * 0.625f;                           // 基准 520
            float rightX = Cx + leftW + 17f;                     // 基准 561
            float rightW = Cw - leftW - 17f;                     // 基准 295
            // 3.0:直接用 ElasticH 驱动第二排。它低于设计最小(175% 1080p)时为负,
            // 第二排跟着压缩,第三排底边依旧收口在 PageBottom —— 旧的 max(0, …) 会让
            // 第二排保持 192 高,第三排被顶到页脚线以下,和侧栏快捷键图例撞在一起。
            float row2H = Math.Max(110f, 192f + ElasticH * 0.35f);
            float row3Y = row2Y + row2H + 16f;
            float row3H = Math.Max(80f, contentBottom - row3Y);
            float textBodyW = leftW - 36f, textBodyH = row3H - 50f;
            float textChipY = row3Y + 4f;

            // ---- 左大卡:每日字数 / 时段分布 ----
            float dayY = row2Y;
            PaintCard(g, Cx, dayY, leftW, row2H, _textChart == 1 ? "时段分布 · 区间累计" : "每日上屏字数");
            PaintTextChartChips(g, Cx, dayY, leftW);
            if (_textChart == 1) PaintTextHourChart(g, Cx + 18, dayY + 52, leftW - 36, row2H - 70, slice);
            else PaintTextDayChart(g, Cx + 18, dayY + 52, leftW - 36, row2H - 70);

            // ---- 右卡:词长 / 字符构成 / 输入节奏 ----
            PaintCard(g, rightX, dayY, rightW, row2H, _textWordMode == 0 ? "词长分布" : _textWordMode == 1 ? "字符构成" : _textWordMode == 2 ? "输入节奏" : "输入效率");
            PaintTextModeChips(g, rightX, dayY, rightW, new[] { 410, 411, 412, 417 }, _textWordMode, WordModeNames);
            float bx = rightX + 18, by = dayY + 52, bw = rightW - 36, bh = row2H - 70;
            if (_textWordMode == 1) PaintTextComposition(g, bx, by, bw, bh, slice);
            else if (_textWordMode == 2) PaintTextRhythm(g, bx, by, bw, bh, slice);
            else if (_textWordMode == 3) PaintTextEfficiency(g, bx, by, bw, bh, slice);
            else PaintTextWordLength(g, bx, by, bw, bh, slice);

            // ---- 左下:高频字符 / 高频词组 / 输出应用 ----
            // 标题里的 TOP N 跟着格子容量走:基准 20,2K 自动扩到 40+。
            int charColumns = TextGridColumns(textBodyW);
            int charCapacity = charColumns * TextGridRows(textBodyH);
            string topTitle = _textWordTab == 0 ? "高频字符" : _textWordTab == 1 ? "高频词组" : "输出应用";
            string topNote = _textWordTab == 2 ? "按字数" : "TOP " + charCapacity;
            PaintCard(g, Cx, row3Y, leftW, row3H, topTitle, topNote);
            if (_textWordTab == 2)
            {
                float used = g.MeasureString(topTitle, _fH2).Width + 12f + g.MeasureString(topNote, _fAxis).Width;
                RectangleF info = new RectangleF(Cx + 18 + used + 6, row3Y + 9, 18, 22);
                AppText(g, "ⓘ", _fAxis, Csub, info, false);
                AddTextHit(info, 6, 0);
            }
            // 卡片内所有切换器统一成标准 ToggleChip(h30 / r8 / Ccard + Cline),
            // 定位在标题行垂直居中,并整组右对齐到卡片右边缘(2K 下不再聚在左半张卡里)。
            if (_textWordTab == 0)
            {
                PaintTextToggleChip(g, new RectangleF(Cx + leftW - 294f, textChipY, 48, ToggleChipHeight), "汉字", _textCharFilter == 0, 413);
                PaintTextToggleChip(g, new RectangleF(Cx + leftW - 242f, textChipY, 48, ToggleChipHeight), "标点", _textCharFilter == 1, 414);
            }
            PaintTextToggleChip(g, new RectangleF(Cx + leftW - 186f, textChipY, 46, ToggleChipHeight), "单字", _textWordTab == 0, 415);
            PaintTextToggleChip(g, new RectangleF(Cx + leftW - 136f, textChipY, 46, ToggleChipHeight), "词组", _textWordTab == 1, 416);
            PaintTextToggleChip(g, new RectangleF(Cx + leftW - 86f, textChipY, 46, ToggleChipHeight), "应用", _textWordTab == 2, 418);
            PaintTextTopChars(g, Cx + 18, row3Y + 40, textBodyW, textBodyH, slice);
            CommitTextTopSnapshot();

            // ---- 右下:最近上屏 ----
            PaintCard(g, rightX, row3Y, rightW, row3H, "最近上屏");
            PaintTextToggleChip(g, new RectangleF(Cx + Cw - 16 - 172, textChipY, 56, ToggleChipHeight),
                _textBlurRecent ? "明文" : "模糊", _textBlurRecent, 408);
            _textRefreshRect = new RectangleF(Cx + Cw - 16 - 108, textChipY, 108, ToggleChipHeight);
            PaintTextToggleChip(g, _textRefreshRect, "刷新 " + RimeTextStats.RefreshLabel(Store.TextRefreshSeconds) + " ▾", false, 405);
            AddTextHit(_textRefreshRect, 7, 0);
            PaintTextRecent(g, rightX + 18, row3Y + 40, rightW - 36, row3H - 50, slice);

            // ---- 悬停:高亮 + 浮层,同时把明细交给 Ctrl+C ----
            // 每帧按当前鼠标位置重算一次:换页、换筛选之后不会残留旧元素的提示。
            CompleteTextHoverGeometry();
            UpdateTextHover(false);
            _hoverDetail = _textHoverKind >= 0 && _textHoverText.Length > 0
                ? _textHoverText
                : BuildTextDetail(slice);
            if (_textHoverKind >= 0 && _textHoverText.Length > 0) PaintTextTooltip(g);
        }

        private static readonly string[] WordModeNames = { "词长", "构成", "节奏", "效率" };

        private void PaintTextMetric(Graphics g, float x, float y, float w, string label, string value, Color accent, string note)
        {
            PaintCardBase(g, x, y, w, 88);
            using (SolidBrush dot = new SolidBrush(accent)) g.FillEllipse(dot, x + w - 24, y + 18, 5, 5);
            AppText(g, label, _fSmall, Csub, new RectangleF(x + 18, y + 10, w - 50, 20), false);
            AppText(g, value, _fNum, Ctext, new RectangleF(x + 16, y + 29, w - 32, 35), false);
            AppText(g, note, _fAxis, Csub, new RectangleF(x + 18, y + 66, w - 36, 16), false);
        }

        /// <summary>
        /// 卡片内切换器:标准 ToggleChip(h30 / r8 / Ccard 底板 + Cline 描边)。
        /// 旧实现是 h24 / r7 / 无描边的私有小方块,字色还直接取 Cblue —— 在大侠主题下
        /// 是暗红字压深棕底(实测 2.58:1)。现在统一走 PaintToggleChip:
        /// 选中用 ChipSelectedInk() 按真实底色择优,未选中用 FilterInkColor()。
        /// </summary>
        private void PaintTextToggleChip(Graphics g, RectangleF r, string label, bool selected, int id)
        {
            PaintToggleChip(g, r, label, selected, id);
        }

        /// <summary>卡片右上角的一组模式 chip。ids 按顺序对应 names。</summary>
        private void PaintTextModeChips(Graphics g, float x, float y, float w, int[] ids, int selected, string[] names)
        {
            float chipW = TextModeChipWidth, chipH = ToggleChipHeight, chipGap = 6;
            float groupWidth = chipW * names.Length + chipGap * (names.Length - 1);
            float left = x + w - 8 - groupWidth;
            for (int i = 0; i < names.Length; i++)
            {
                RectangleF rect = new RectangleF(left + i * (chipW + chipGap), y + 9, chipW, chipH);
                PaintTextToggleChip(g, rect, names[i], selected == i, ids[Math.Min(i, ids.Length - 1)]);
            }
        }

        /// <summary>与「上一个等长区间」的差异文案。没有可比区间时明确写「--」,而不是悄悄不显示。</summary>
        private static string DeltaText(RimeSlice previous, long current, bool byCommits)
        {
            if (previous == null) return "暂无上期数据";
            long prev = byCommits ? previous.Commits : previous.Chars;
            if (prev <= 0) return "暂无上期数据";
            double change = (current - prev) / (double)prev;
            if (Math.Abs(change) < 0.005) return "较上期 持平";
            string sign = change > 0 ? "+" : "−";
            return "较上期 " + sign + Math.Abs(change * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>上一个等长区间。区间是「全部」或没有更早数据时返回 null。</summary>
        private RimeSlice PreviousSlice()
        {
            if (_rimeStats == null) return null;
            if (_textRange == 5) return null;
            DateTime from, to;
            TextRangeBounds(out from, out to);
            int days = Math.Max(1, (int)(to.Date - from.Date).TotalDays + 1);
            DateTime prevTo = from.AddDays(-1);
            DateTime prevFrom = prevTo.AddDays(-(days - 1));
            if (_rimeStats.FirstDay == null || prevTo < _rimeStats.FirstDay.Value) return null;
            RimeSlice previous = _rimeStats.Slice(prevFrom, prevTo);
            return previous.HasData ? previous : null;
        }

        /// <summary>
        /// 顶部时间区间筛选(今日 / 近7天 / 近30天 / 本周 / 本月 / 全部)。
        /// 与全站统一时间胶囊同一套几何、同一套标签与解析器。
        /// </summary>
        private void PaintTextRangeChips(Graphics g, float x, float y, float w)
        {
            PaintStatsRangeChips(g, x, y, StatsTimeRangeResolver.PrimaryOrder,
                TextRangeAt(_textRange), TextRangeChipBase, x + w, false);
        }

        /// <summary>图表切换 chip:每日 / 时段。放在区间筛选左边。</summary>
        private void PaintTextChartChips(Graphics g, float x, float y, float w)
        {
            float chipGap = 6;
            // 区间托盘占右侧 248 宽。图表切换排在它们左边,留 16 px 间隔。
            float left = x + w - 16 - (TextChartChipWidth * 2 + chipGap);
            for (int i = 0; i < 2; i++)
            {
                RectangleF rect = new RectangleF(left + i * (TextChartChipWidth + chipGap), y + 9, TextChartChipWidth, ToggleChipHeight);
                PaintTextToggleChip(g, rect, i == 0 ? "每日" : "时段", _textChart == i, 406 + i);
            }
        }

        /// <summary>
        /// 24 小时字数分布(跨整个区间累计)。横轴是「一天里的第几个小时」,
        /// 所以它回答的是「我一般几点写得多」,不随日期变化。
        /// </summary>
        private void PaintTextHourChart(Graphics g, float x, float y, float w, float h, RimeSlice slice)
        {
            long max = 0;
            for (int i = 0; i < 24; i++) if (slice.HourChars[i] > max) max = slice.HourChars[i];
            if (max <= 0)
            {
                AppText(g, "本区间没有上屏记录", _fSmall, Csub, new RectangleF(x, y + h / 2 - 10, w, 20), false);
                return;
            }

            // 顶部留一行画「最活跃 N 时」,否则它会把横轴刻度盖掉。
            float left = x + 42, right = x + w, top = y + 14, bottom = y + h - 16;
            float plotWidth = right - left, plotHeight = bottom - top;

            for (int i = 0; i <= 2; i++)
            {
                float gy = bottom - plotHeight * i / 2f;
                using (Pen pen = new Pen(Color.FromArgb(i == 0 ? 34 : 14, Ctext)))
                {
                    if (i != 0) pen.DashStyle = DashStyle.Dash;
                    g.DrawLine(pen, left, gy, right, gy);
                }
                using (SolidBrush brush = new SolidBrush(Csub))
                {
                    string label = Analysis.FmtAxis(max * i / 2.0);
                    SizeF size = g.MeasureString(label, _fAxis);
                    g.DrawString(label, _fAxis, brush, left - size.Width - 6, gy - size.Height / 2);
                }
            }

            int busiest = slice.BusiestHour();
            float slot = plotWidth / 24f;
            float barWidth = Math.Max(3f, Math.Min(18f, slot * 0.62f));
            double entrance = Entrance();
            for (int hour = 0; hour < 24; hour++)
            {
                long value = slice.HourChars[hour];
                AddTextHit(new RectangleF(left + slot * hour, top, slot, plotHeight), 1, hour);
                float barHeight = (float)(value / (double)max) * plotHeight * (float)entrance;
                float bx = left + slot * hour + (slot - barWidth) / 2;
                if (value <= 0)
                {
                    using (SolidBrush empty = new SolidBrush(Color.FromArgb(26, Csub)))
                        g.FillRectangle(empty, bx, bottom - 2, barWidth, 2);
                }
                else
                {
                    if (barHeight < 2f) barHeight = 2f;
                    Color fill = hour == busiest ? Cblue : Color.FromArgb(150, Cblue);
                    using (GraphicsPath path = RoundedRect(bx, bottom - barHeight, barWidth, barHeight, 3))
                    using (SolidBrush brush = new SolidBrush(fill)) g.FillPath(brush, path);
                }
                // 每 3 小时标一个刻度,避免 24 个数字挤成一排
                if (hour % 3 == 0)
                {
                    using (SolidBrush brush = new SolidBrush(hour == busiest ? Ctext : Csub))
                    {
                        string label = hour.ToString(CultureInfo.InvariantCulture);
                        SizeF size = g.MeasureString(label, _fAxis);
                        g.DrawString(label, _fAxis, brush, bx + (barWidth - size.Width) / 2, bottom + 3);
                    }
                }
            }

            using (SolidBrush brush = new SolidBrush(Csub))
            {
                string peak = busiest >= 0
                    ? "最活跃 " + busiest + " 时 · " + Analysis.FmtCount(slice.HourChars[busiest]) + " 字"
                    : "没有数据";
                SizeF size = g.MeasureString(peak, _fSmall);
                // 放在绘图区上方的空白里:横轴那行要留给整点刻度,挤在一起会互相盖住。
                g.DrawString(peak, _fSmall, brush, right - size.Width, y);
            }
        }

        /// <summary>每日字数柱状图。区间超过 31 天时只画最后 31 天,免得柱子细成一条线。</summary>
        private void PaintTextDayChart(Graphics g, float x, float y, float w, float h)
        {
            DateTime from, to;
            TextRangeBounds(out from, out to);
            List<RimeDay> series = _rimeStats == null
                ? new List<RimeDay>()
                : _rimeStats.DaySeries(from, to);
            if (series.Count > 31) series.RemoveRange(0, series.Count - 31);

            if (series.Count == 0)
            {
                AppText(g, "还没有可显示的日期", _fSmall, Csub, new RectangleF(x, y + h / 2 - 10, w, 20), false);
                return;
            }

            long max = 0;
            for (int i = 0; i < series.Count; i++) if (series[i].Chars > max) max = series[i].Chars;
            if (max <= 0) max = 1;

            float left = x + 42, right = x + w, top = y, bottom = y + h - 16;
            float plotWidth = right - left, plotHeight = bottom - top;

            // 三条网格线,刻度取整到「好看的数」
            for (int i = 0; i <= 2; i++)
            {
                float gy = bottom - plotHeight * i / 2f;
                using (Pen pen = new Pen(Color.FromArgb(i == 0 ? 34 : 14, Ctext)))
                {
                    if (i != 0) pen.DashStyle = DashStyle.Dash;
                    g.DrawLine(pen, left, gy, right, gy);
                }
                double value = max * i / 2.0;
                using (SolidBrush brush = new SolidBrush(Csub))
                {
                    string label = Analysis.FmtAxis(value);
                    SizeF size = g.MeasureString(label, _fAxis);
                    g.DrawString(label, _fAxis, brush, left - size.Width - 6, gy - size.Height / 2);
                }
            }

            float slot = plotWidth / series.Count;
            float barWidth = Math.Max(3f, Math.Min(26f, slot * 0.62f));
            double entrance = Entrance();
            for (int i = 0; i < series.Count; i++)
            {
                AddTextHit(new RectangleF(left + slot * i, top, slot, plotHeight), 0, i);
                float barHeight = (float)(series[i].Chars / (double)max) * plotHeight * (float)entrance;
                if (series[i].Chars > 0 && barHeight < 2f) barHeight = 2f;
                float bx = left + slot * i + (slot - barWidth) / 2;
                bool today = series[i].Day == DateTime.Today;
                Color fill = today ? Cblue : Color.FromArgb(190, Cblue);
                if (series[i].Chars == 0)
                {
                    using (SolidBrush empty = new SolidBrush(Color.FromArgb(28, Csub)))
                        g.FillRectangle(empty, bx, bottom - 2, barWidth, 2);
                    continue;
                }
                using (GraphicsPath path = RoundedRect(bx, bottom - barHeight, barWidth, barHeight, 3))
                using (SolidBrush brush = new SolidBrush(fill)) g.FillPath(brush, path);
            }

            // 横轴:首尾日期各标一个
            using (SolidBrush brush = new SolidBrush(Csub))
            {
                string first = series[0].Day.ToString("M/d", CultureInfo.InvariantCulture);
                string last = series[series.Count - 1].Day.ToString("M/d", CultureInfo.InvariantCulture);
                g.DrawString(first, _fAxis, brush, left, bottom + 3);
                SizeF size = g.MeasureString(last, _fAxis);
                g.DrawString(last, _fAxis, brush, right - size.Width, bottom + 3);
                if (series.Count > 1)
                {
                    // 峰值放进横轴中段:顶上那块留给卡片标题与区间 chip,挤在那里会和网格标注重叠。
                    string peak = "峰值 " + Analysis.FmtCount(max) + " 字";
                    SizeF peakSize = g.MeasureString(peak, _fSmall);
                    g.DrawString(peak, _fSmall, brush, (left + right - peakSize.Width) / 2, bottom + 3);
                }
            }
        }

        /// <summary>词长分布:1..7 与「8+」八根竖条。</summary>
        private void PaintTextWordLength(Graphics g, float x, float y, float w, float h, RimeSlice slice)
        {
            long total = 0;
            for (int i = 1; i <= 8; i++) total += slice.WordLen[i];
            if (total <= 0)
            {
                AppText(g, "本区间没有上屏记录", _fSmall, Csub, new RectangleF(x, y + h / 2 - 10, w, 20), false);
                return;
            }

            long max = 1;
            for (int i = 1; i <= 8; i++) if (slice.WordLen[i] > max) max = slice.WordLen[i];

            float slot = w / 8f;
            float bottom = y + h - 18, top = y + 4;
            float plotHeight = bottom - top;
            for (int i = 1; i <= 8; i++)
            {
                long count = slice.WordLen[i];
                AddTextHit(new RectangleF(x + slot * (i - 1), top, slot, plotHeight), 2, i);
                float barHeight = (float)(count / (double)max) * plotHeight * (float)Entrance();
                if (count > 0 && barHeight < 2f) barHeight = 2f;
                float bx = x + slot * (i - 1) + slot * 0.18f;
                float barWidth = slot * 0.64f;
                using (GraphicsPath path = RoundedRect(bx, bottom - barHeight, barWidth, barHeight, 4))
                using (SolidBrush brush = new SolidBrush(i >= 6 ? Corange : Cgreen)) g.FillPath(brush, path);
                using (SolidBrush label = new SolidBrush(Csub))
                {
                    string caption = i == 8 ? "8+" : i.ToString(CultureInfo.InvariantCulture);
                    SizeF size = g.MeasureString(caption, _fAxis);
                    g.DrawString(caption, _fAxis, label, bx + (barWidth - size.Width) / 2, bottom + 3);
                }
                if (count > 0)
                {
                    using (SolidBrush num = new SolidBrush(Ctext))
                    {
                        string text = count >= 10000
                            ? (count / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k"
                            : count.ToString(CultureInfo.InvariantCulture);
                        SizeF size = g.MeasureString(text, _fAxis);
                        g.DrawString(text, _fAxis, num, bx + (barWidth - size.Width) / 2, bottom - barHeight - 15);
                    }
                }
            }
        }

        /// <summary>字符网格的列数:按可用宽度反推。基准 520 宽 = 10 列,2K 自动扩到 20+ 列。</summary>
        private static int TextGridColumns(float w)
        {
            return LayoutFrame.ClampInt((int)((w + 6f) / 49f), 10, 30);
        }

        /// <summary>字符格里的频次紧凑格式:四位数在 1072 的窄格里会压出省略号。</summary>
        private static string CompactCount(long value)
        {
            if (value >= 10000) return (value / 10000.0).ToString("0.#", CultureInfo.InvariantCulture) + "万";
            if (value >= 1000) return (value / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k";
            return value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 字符网格的行数:按可用高度反推。基准 118 高 = 2 行,2K 自动扩到 8~10 行。
        /// 高度不足 76px 时退到 1 行 —— 低于设计最小的逻辑画布(175% 1080p)上,
        /// 强行保留 2 行会把字形压到 5px 并互相叠字。
        /// </summary>
        private static int TextGridRows(float h)
        {
            int rows = (int)((h - 14f) / 58f);
            if (rows < 1) rows = 1;
            if (rows > 10) rows = 10;
            return rows;
        }

        /// <summary>
        /// 高频字符网格:列数 × 行数由卡片可用宽高反推,按频次从左向右排列。
        /// 字符、次数和相对频次分层展示,整张卡片可悬停查看明细。
        /// </summary>
        private void PaintTextTopChars(Graphics g, float x, float y, float w, float h, RimeSlice slice)
        {
            _textTopLabels.Clear();
            _textTopValues.Clear();
            if (_textWordTab == 2)
            {
                PaintTextApps(g, x, y, w, h, slice);
                return;
            }
            // 3.0 内容密度:容量由可用宽高反推(基准 10 列 × 2 行 = Top 20,2K 自动扩到 40+),
            // 取满容量就停,不会把 240 个候选字符一股脑塞进格子。
            int gridColumns = TextGridColumns(w);
            int capacity = gridColumns * TextGridRows(h);
            if (_textWordTab == 1)
            {
                foreach (KeyValuePair<string, long> row in slice.TopPhrases(capacity))
                {
                    _textTopLabels.Add(row.Key);
                    _textTopValues.Add(row.Value);
                }
            }
            else
            {
                List<KeyValuePair<int, long>> chars = slice.TopChars(240);
                foreach (KeyValuePair<int, long> row in chars)
                {
                    if (_textCharFilter == 0 && !RimeText.IsCjk(row.Key)) continue;
                    _textTopLabels.Add(RimeText.DisplayName(row.Key));
                    _textTopValues.Add(row.Value);
                    if (_textTopLabels.Count >= capacity) break;
                }
            }
            if (_textTopLabels.Count == 0)
            {
                AppText(g, _textWordTab == 1 ? "本区间没有可切分的词组" : "本区间没有符合筛选的字符", _fSmall, Csub, new RectangleF(x, y + h / 2 - 10, w, 20), false);
                return;
            }

            long sum = 0;
            foreach (long value in _textTopValues) sum += value;

            Font glyphFont = TextCharFont();
            const float gap = 6;
            int columns = gridColumns;
            // 实际用到的行数按数据收敛,容量大于数据时不会在底部留一整排空格子。
            int gridRows = (_textTopLabels.Count + columns - 1) / columns;
            if (gridRows < 1) gridRows = 1;
            float cellW = (w - (columns - 1) * gap) / columns;
            float cellH = (h - 20f - (gridRows - 1) * gap) / gridRows;
            long highest = Math.Max(1, _textTopValues[0]);
            PointF mouse = MouseContent();

            for (int i = 0; i < _textTopLabels.Count; i++)
            {
                float cx = x + (i % columns) * (cellW + gap);
                float cy = y + (i / columns) * (cellH + gap);
                RectangleF cell = new RectangleF(cx, cy, cellW, cellH);
                AddTextHit(cell, 4, i);
                bool hover = cell.Contains(mouse);
                float fraction = _textTopValues[i] / (float)highest;
                // 平滑热力:低频深蓝、中频蓝紫、高频亮紫,不再只有前三名有颜色。
                Color tint = ArtTheme.Mix(Ccard, Cblue, 0.04f + 0.16f * fraction + (hover ? 0.12f : 0f));
                Color ink = ArtTheme.Mix(Csub, Cblue, 0.45f + 0.5f * fraction);
                if (fraction > 0.75f) ink = ArtTheme.Mix(Cblue, Cpurple, (fraction - 0.75f) / 0.25f);
                using (GraphicsPath card = RoundedRect(cx, cy, cellW, cellH, 6))
                {
                    using (SolidBrush fill = new SolidBrush(tint)) g.FillPath(fill, card);
                    if (hover)
                        using (Pen outline = new Pen(Color.FromArgb(140, Cblue))) g.DrawPath(outline, card);
                }
                using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                {
                    bool single = _textWordTab == 0 && RimeText.CountCodePoints(_textTopLabels[i]) == 1;
                    using (SolidBrush glyph = new SolidBrush(ink))
                        g.DrawString(_textTopLabels[i], single ? glyphFont : _fSmall, glyph, new RectangleF(cx + 2, cy + 2, cellW - 4, 24), center);
                    using (SolidBrush count = new SolidBrush(Csub))
                        g.DrawString(CompactCount(_textTopValues[i]) + " 次", _fAxis, count,
                            new RectangleF(cx + 2, cy + 25, cellW - 4, 14), center);
                }
                float trackW = cellW - 14;
                using (SolidBrush track = new SolidBrush(Color.FromArgb(18, Csub)))
                    g.FillRectangle(track, cx + 7, cy + cellH - 4, trackW, 2);
                using (SolidBrush frequency = new SolidBrush(Color.FromArgb(90 + (int)(140 * fraction), Cblue)))
                    g.FillRectangle(frequency, cx + 7, cy + cellH - 4,
                        Math.Max(1f, trackW * _textTopValues[i] / highest), 2);
            }

            string footer;
            if (_textWordTab == 1)
                footer = "按出现次数排序 · 前 " + _textTopLabels.Count + " 个词组共出现 " + Analysis.FmtCount(sum) + " 次";
            else
                footer = "按频次排序 · 前 " + _textTopLabels.Count + " 个字符占总字数 "
                    + (sum > 0 && slice.Chars > 0 ? (sum * 100.0 / slice.Chars).ToString("0", CultureInfo.InvariantCulture) : "0") + "%";
            // 卡片内页脚只在高度够用时画:低于设计最小的画布上(h≈37)它会压在字形行上。
            if (h >= 64f) AppText(g, footer, _fAxis, Csub, new RectangleF(x, y + h - 12, w, 12), false);
        }

        /// <summary>按前台程序聚合的文字产出；只显示程序名，不显示窗口标题或内容上下文。</summary>
        private void PaintTextApps(Graphics g, float x, float y, float w, float h, RimeSlice slice)
        {
            // 3.0:条数与行高由第三排卡片的实际高度反推 —— 基准 5 条 × 21,2K 扩到 10~12 条
            // 并在 [21,44] 区间内均分行高,不再「5 条贴着顶部、下半张卡空框」。
            int maxRows = LayoutFrame.CalcVisibleRows(h, 0f, 0f, 21f, 44f, 12);
            if (maxRows < 1) maxRows = 1;
            List<RimeAppSummary> apps = slice.TopApps(maxRows);
            if (apps.Count == 0)
            {
                AppText(g, "本区间没有带程序列的上屏记录", _fSmall, Csub, new RectangleF(x, y + h / 2 - 10, w, 20), false);
                return;
            }

            long total = Math.Max(1, slice.Chars);
            float rowH = LayoutFrame.CalcRowHeight(h, 0f, 0f, 21f, 44f, apps.Count);
            float nameW = 140, charsW = 110;
            // 特征词优先展示 2–4 字词组,不足时用实词单字兜底;胶囊宽度按实际字数测量,
            // 数量再按卡片剩余宽度动态收敛 —— 1072 与 2560 下都不会压到字数/占比两列。
            const int tagSlots = 5;
            const float minBarW = 48f;
            for (int i = 0; i < apps.Count; i++)
            {
                RimeAppSummary app = apps[i];
                float ry = y + i * rowH;
                string appName = AppActivity.FriendlyName(app.Path);
                AddTextHit(new RectangleF(x, ry, w, rowH), 5, i);
                Bitmap icon = AppIcon(app.Path);
                if (icon != null) g.DrawImage(icon, x, ry + Math.Max(0, (rowH - 16) / 2), 16, 16);
                else
                {
                    using (GraphicsPath iconPath = RoundedRect(x, ry + Math.Max(0, (rowH - 16) / 2), 16, 16, 4))
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(i == 0 ? 55 : 28, Cblue)))
                        g.FillPath(fill, iconPath);
                    string initial = appName.Length > 0 ? appName.Substring(0, 1) : "?";
                    AppText(g, initial, _fAxis, i == 0 ? Ctext : Cblue,
                        new RectangleF(x, ry + Math.Max(0, (rowH - 16) / 2), 16, 16), true);
                }
                AppText(g, appName, _fSmall, i == 0 ? Ctext : Csub,
                    new RectangleF(x + 22, ry, nameW - 24, rowH), false);

                // 先算出真正能放下的胶囊数量与总宽,再把剩余宽度全部留给频次条。
                List<KeyValuePair<string, long>> words = app.FeatureWords(tagSlots);
                float maxTagsW = Math.Max(84f, w - nameW - charsW - minBarW - 24f);
                float[] widths = new float[words.Count];
                int shown = 0;
                float used = 0;
                for (int k = 0; k < words.Count; k++)
                {
                    string label = words[k].Key;
                    float cw = Math.Min(64f, Math.Max(22f, g.MeasureString(label, _fAxis).Width + 12f));
                    float next = used + (shown > 0 ? 3f : 0f) + cw;
                    if (shown >= 2 && next > maxTagsW) break;
                    if (shown == 0 && next > maxTagsW) { cw = Math.Max(18f, maxTagsW); }
                    widths[k] = cw;
                    used = shown == 0 ? cw : used + 3f + cw;
                    shown++;
                    if (used >= maxTagsW) break;
                }
                float tagsW = used;
                float barX = x + nameW + 8;
                float barW = Math.Max(24f, w - nameW - charsW - tagsW - 24);
                using (GraphicsPath track = RoundedRect(barX, ry + rowH / 2 - 3, barW, 6, 3))
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(22, Csub))) g.FillPath(fill, track);
                float share = (float)(app.Chars / (double)total);
                float length = Math.Max(2f, (float)(barW * share));
                using (GraphicsPath bar = RoundedRect(barX, ry + rowH / 2 - 3, length, 6, 3))
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(i == 0 ? 215 : 125, Cblue))) g.FillPath(fill, bar);

                AppText(g, Analysis.FmtCount(app.Chars) + " 字", _fBody, i == 0 ? Ctext : Csub,
                    new RectangleF(x + w - tagsW - charsW - 8, ry, 58, rowH), true);
                AppText(g, (share * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%", _fAxis, Csub,
                    new RectangleF(x + w - tagsW - 46, ry, 42, rowH), true);

                float tagX = x + w - tagsW;
                for (int k = 0; k < shown; k++)
                {
                    float tagW = widths[k];
                    using (GraphicsPath tag = RoundedRect(tagX, ry + rowH / 2 - 8, tagW, 16, 8))
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(26, Cblue))) g.FillPath(fill, tag);
                    AppText(g, words[k].Key, _fAxis, Ctext, new RectangleF(tagX, ry + rowH / 2 - 8, tagW, 16), true);
                    tagX += tagW + 3f;
                }
            }
        }

        /// <summary>最近上屏:时间 + 文本 + 字数;可切换隐私模糊,悬停显示明文。</summary>
        private void PaintTextRecent(Graphics g, float x, float y, float w, float h, RimeSlice slice)
        {
            if (slice.Recent.Count == 0)
            {
                AppText(g, "本区间没有上屏记录", _fSmall, Csub, new RectangleF(x, y + h / 2 - 10, w, 20), false);
                return;
            }
            int rows = LayoutFrame.CalcVisibleRows(h, 0f, 0f, 22f, 30f, slice.Recent.Count);
            float rowHeight = LayoutFrame.CalcRowHeight(h, 0f, 0f, 22f, 30f, rows);
            PointF mouse = MouseContent();
            for (int i = 0; i < rows; i++)
            {
                RimeCommit commit = slice.Recent[i];
                float ry = y + i * rowHeight;
                AddTextHit(new RectangleF(x, ry, w, rowHeight), 6, i);
                bool hover = new RectangleF(x, ry, w, rowHeight).Contains(mouse);
                if (i % 2 == 0)
                    using (SolidBrush rowFill = new SolidBrush(Color.FromArgb(9, Csub)))
                        g.FillRectangle(rowFill, x - 5, ry, w + 10, rowHeight);
                AppText(g, commit.Time.ToString(commit.Time.Date == DateTime.Today ? "HH:mm" : "MM/dd HH:mm", CultureInfo.InvariantCulture), _fAxis, Csub,
                    new RectangleF(x, ry, 74, rowHeight), false);
                if (_textBlurRecent && !hover)
                {
                    // 隐私模糊:按字符数铺等比小方块,只在悬停该行时显示明文。
                    int blocks = Math.Max(3, Math.Min(9, commit.Chars));
                    float blockW = Math.Min(18, (w - 80 - 48) / (float)blocks - 2);
                    for (int b = 0; b < blocks; b++)
                    {
                        RectangleF block = new RectangleF(x + 80 + b * (blockW + 3), ry + 5, blockW, rowHeight - 10);
                        using (GraphicsPath path = RoundedRect(block.X, block.Y, block.Width, block.Height, 3))
                        using (SolidBrush ink = new SolidBrush(Color.FromArgb(110, Csub))) g.FillPath(ink, path);
                    }
                }
                else
                {
                    AppText(g, commit.Text, _fBody, Ctext,
                        new RectangleF(x + 80, ry, w - 80 - 48, rowHeight), false);
                }
                RectangleF pill = new RectangleF(x + w - 44, ry + 3, 44, 16);
                using (GraphicsPath path = RoundedRect(pill.X, pill.Y, pill.Width, pill.Height, 8))
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(24, Ctext))) g.FillPath(fill, path);
                AppText(g, commit.Chars.ToString(CultureInfo.InvariantCulture) + " 字", _fAxis, Csub,
                    new RectangleF(pill.X + 4, pill.Y, pill.Width - 8, pill.Height), true);
            }
        }

        /// <summary>找不到 commit_log.csv 时的整页说明。这不是错误状态,只是没开这个功能。</summary>
        private void PaintTextMissing(Graphics g)
        {
            _textBars.Clear();
            _textBarKeys.Clear();
            PaintCard(g, Cx, Cy, Cw, 288, "字符内容：还没有数据源");
            float x = Cx + 24, y = Cy + 52, w = Cw - 48;

            AppText(g, "本页只读一个文件——Rime 输入法自己写的上屏日志。程序不挂钩子、不读剪贴板、不记录任何输入文字。",
                _fBody, Ctext, new RectangleF(x, y, w, 22), false);
            string path = RimeTextStats.DefaultPath;
            AppText(g, "期望位置：" + (string.IsNullOrEmpty(path) ? "(无法解析 %APPDATA%)" : path),
                _fSmall, Csub, new RectangleF(x, y + 28, w, 20), false);
            // 3.0:给出一条能照着做的路径,而不是只描述文件格式。三个入口都可点。
            AppText(g, "需要三件套：小狼毫(Weasel) + 雾凇拼音(rime-ice) + 上屏记录插件。",
                _fSmall, Ctext, new RectangleF(x, y + 52, w, 20), false);
            AppText(g, "装好后每次上屏自动追加一行，本页立即出现统计，不用重启面板。",
                _fSmall, Csub, new RectangleF(x, y + 74, w, 20), false);

            float chipY = y + 102, chipH = 26f;
            RectangleF weasel = new RectangleF(x, chipY, 118, chipH);
            RectangleF ice = new RectangleF(x + 126, chipY, 118, chipH);
            RectangleF plugin = new RectangleF(x + 252, chipY, 118, chipH);
            _chipLedger.Add(430, weasel);
            _chipLedger.Add(431, ice);
            _chipLedger.Add(432, plugin);
            PaintChip(g, weasel, "下载小狼毫", false, null);
            PaintChip(g, ice, "雾凇拼音", false, null);
            PaintChip(g, plugin, "记录插件", false, null);
            AppText(g, "插件是开源的，装法见项目里的 rime/commit_logger/README.md",
                _fAxis, Csub, new RectangleF(x + 378, chipY + 4, w - 378, 18), false);

            using (Pen pen = new Pen(Cline)) g.DrawLine(pen, x, y + 142, x + w, y + 142);

            AppText(g, "为什么单独做一页", _fH2, Ctext, new RectangleF(x, y + 156, w, 22), false);
            AppText(g, "键鼠数据回答「按了多少次」，字符数据回答「写了什么」。两者同机同时产生，但性质不同：",
                _fSmall, Csub, new RectangleF(x, y + 184, w, 20), false);
            AppText(g, "字符内容更敏感，所以它不进入 stats.txt、不参与导出合并、也不与应用或窗口关联。",
                _fSmall, Csub, new RectangleF(x, y + 206, w, 20), false);

            RectangleF refresh = new RectangleF(Cx + Cw - 132, Cy + 12, 108, ToggleChipHeight);
            _chipLedger.Add(404, refresh);
            AddTextHit(refresh, 7, 0);
            PaintChip(g, refresh, "重新读取", false, null);
        }

        // ---------------------------------------------------------------- 构成 / 节奏 / 词组

        /// <summary>构成分类的配色。顺序与 RimeSlice.CompositionNames 一致。</summary>
        private Color CompositionColor(int index)
        {
            switch (index)
            {
                case 0: return Cblue;
                case 1: return Corange;
                case 2: return Cgreen;
                case 3: return Ccyan;
                default: return Cpurple;
            }
        }

        /// <summary>输入效率:首选/翻页分段条与全拼基准码长标尺。分母只取完整样本。</summary>
        private void PaintTextEfficiency(Graphics g, float x, float y, float w, float h, RimeSlice slice)
        {
            if (slice.Commits <= 0)
            {
                AppText(g, "本区间没有上屏记录", _fSmall, Csub, new RectangleF(x, y + h / 2 - 10, w, 20), false);
                return;
            }

            float half = w / 2f;
            float leftW = half - 10;
            float rightX = x + half + 2;
            bool hasCandidates = slice.CandidateKnown > 0;
            double firstShare = hasCandidates ? slice.FirstChoiceRate : 0;
            double pagedShare = hasCandidates ? slice.PagedCandidateRate : 0;

            // ---- 左栏:首选 / 翻页 ----
            AppText(g, "首选率", _fSmall, Csub, new RectangleF(x, y, leftW, 16), false);
            AppText(g, hasCandidates ? (firstShare * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "—",
                _fNum2, Ctext, new RectangleF(x, y + 18, leftW, 28), false);

            float barW = leftW;
            float barY = y + 52;
            using (GraphicsPath track = RoundedRect(x, barY, barW, 6, 3))
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(24, Csub))) g.FillPath(fill, track);
            if (hasCandidates)
            {
                float used = (float)(barW * firstShare);
                if (used > barW - 2f) used = barW;
                if (used > 0)
                    using (GraphicsPath first = RoundedRect(x, barY, Math.Max(2f, used - 2f), 6, 3))
                    using (SolidBrush fill = new SolidBrush(Cgreen)) g.FillPath(fill, first);
                float paged = (float)(barW * pagedShare);
                if (paged > 0)
                    using (GraphicsPath rest = RoundedRect(x + used, barY, Math.Max(2f, paged), 6, 3))
                    using (SolidBrush fill = new SolidBrush(Corange)) g.FillPath(fill, rest);
            }
            float lineY = y + 66;
            using (SolidBrush dot = new SolidBrush(Cgreen)) g.FillEllipse(dot, x, lineY + 5, 5, 5);
            AppText(g, "首选", _fAxis, Csub, new RectangleF(x + 10, lineY, leftW - 50, 14), false);
            AppText(g, hasCandidates ? slice.CandidateFirst.ToString(CultureInfo.InvariantCulture) : "—", _fAxis, Ctext,
                new RectangleF(x + leftW - 48, lineY, 48, 14), true);
            lineY += 15;
            using (SolidBrush dot = new SolidBrush(Corange)) g.FillEllipse(dot, x, lineY + 5, 5, 5);
            AppText(g, "翻页", _fAxis, Csub, new RectangleF(x + 10, lineY, leftW - 50, 14), false);
            AppText(g, hasCandidates ? slice.CandidatePaged.ToString(CultureInfo.InvariantCulture) : "—", _fAxis, Ctext,
                new RectangleF(x + leftW - 48, lineY, 48, 14), true);

            // ---- 右栏:平均码长与 3.1 全拼基准 ----
            bool hasCode = !double.IsNaN(slice.AverageCodeLength);
            double code = hasCode ? slice.AverageCodeLength : 0;
            AppText(g, "平均码长", _fSmall, Csub, new RectangleF(rightX, y, leftW, 16), false);
            AppText(g, hasCode ? code.ToString("0.00", CultureInfo.InvariantCulture) + " 键/字" : "—",
                _fNum2, Ctext, new RectangleF(rightX, y + 18, leftW, 28), false);

            float scaleX = rightX;
            float scaleW = leftW;
            const double floor = 1.5, ceiling = 4.0, benchmark = 3.1;
            float scaleY = y + 54;
            using (Pen rail = new Pen(Color.FromArgb(45, Csub), 2f)) g.DrawLine(rail, scaleX, scaleY, scaleX + scaleW, scaleY);
            float mark = scaleX + (float)((benchmark - floor) / (ceiling - floor)) * scaleW;
            using (Pen dash = new Pen(Color.FromArgb(90, Csub), 1f) { DashStyle = DashStyle.Dash })
                g.DrawLine(dash, mark, scaleY - 5, mark, scaleY + 5);
            AppText(g, "全拼均值 3.1", _fAxis, Csub, new RectangleF(mark - 42, scaleY + 6, 84, 12), true);
            if (hasCode)
            {
                float dotX = scaleX + (float)((Math.Max(floor, Math.Min(ceiling, code)) - floor) / (ceiling - floor)) * scaleW;
                using (SolidBrush glow = new SolidBrush(Color.FromArgb(40, Cblue))) g.FillEllipse(glow, dotX - 6, scaleY - 6, 12, 12);
                using (SolidBrush dot = new SolidBrush(Cblue)) g.FillEllipse(dot, dotX - 3, scaleY - 3, 6, 6);
            }
            AppText(g, hasCode ? slice.CodeSamples + " 条拼音样本" : "没有可统计码长",
                _fAxis, Csub, new RectangleF(rightX, y + 78, leftW, 14), false);
            AppText(g, "仅计拼音上屏", _fAxis, Csub, new RectangleF(rightX, y + 92, leftW, 14), false);
        }

        /// <summary>字符构成:只展示有上屏记录的分类,保留原分类下标供配色与悬停使用。</summary>
        private void PaintTextComposition(Graphics g, float x, float y, float w, float h, RimeSlice slice)
        {
            float bodyHeight = Math.Max(0f, h - 18f);
            AppText(g, "仅统计 Rime 上屏文本", _fAxis, Csub,
                new RectangleF(x, y + h - 12f, w, 12f), false);

            long total = slice.CompositionTotal;
            if (total <= 0)
            {
                AppText(g, "本区间没有上屏记录", _fSmall, Csub, new RectangleF(x, y + bodyHeight / 2 - 10, w, 20), false);
                return;
            }

            long max = 0;
            int visibleCount = 0;
            for (int i = 0; i < RimeSlice.CompositionNames.Length; i++)
            {
                if (slice.Composition[i] <= 0) continue;
                visibleCount++;
                if (slice.Composition[i] > max) max = slice.Composition[i];
            }

            float rowHeight = Math.Min(24f, bodyHeight / visibleCount);
            int row = 0;
            for (int i = 0; i < RimeSlice.CompositionNames.Length; i++)
            {
                long value = slice.Composition[i];
                if (value <= 0) continue;
                float ry = y + row++ * rowHeight;
                AddTextHit(new RectangleF(x, ry, w, rowHeight), 3, i);

                AppText(g, RimeSlice.CompositionNames[i], _fSmall, Csub, new RectangleF(x, ry, 62, rowHeight), false);

                float barLeft = x + 60, barMax = w - 60 - 108;
                float length = max > 0 ? (float)(value / (double)max) * barMax : 0f;
                if (length < 2f) length = 2f;
                float barTop = ry + rowHeight / 2 - 4;
                using (GraphicsPath track = RoundedRect(barLeft, barTop, barMax, 8, 4))
                using (SolidBrush trackBrush = new SolidBrush(Color.FromArgb(20, Ctext))) g.FillPath(trackBrush, track);
                using (GraphicsPath path = RoundedRect(barLeft, barTop, length, 8, 4))
                using (SolidBrush brush = new SolidBrush(CompositionColor(i))) g.FillPath(brush, path);

                string share = (slice.CompositionShare(i) * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";
                AppText(g, share, _fAxis, Ctext, new RectangleF(x + w - 104, ry, 50, rowHeight), true);
                AppText(g, Analysis.FmtCount(value), _fAxis, Csub, new RectangleF(x + w - 48, ry, 48, rowHeight), true);
            }
        }

        /// <summary>输入节奏:把「写了多久、写多快、能连多久」摊成四个数。</summary>
        private void PaintTextRhythm(Graphics g, float x, float y, float w, float h, RimeSlice slice)
        {
            if (slice.Commits <= 0)
            {
                AppText(g, "本区间没有上屏记录", _fSmall, Csub, new RectangleF(x, y + h / 2 - 10, w, 20), false);
                return;
            }

            string[] labels = { "平均每分钟", "最快一分钟", "有上屏的分钟", "最长连续输入" };
            string[] values =
            {
                slice.CharsPerActiveMinute.ToString("0.0", CultureInfo.InvariantCulture) + " 字",
                Analysis.FmtCount((long)Math.Round(slice.PeakPerMinute)) + " 字",
                slice.ActiveMinutes.ToString("N0", CultureInfo.InvariantCulture) + " 分钟",
                slice.LongestBurstMinutes.ToString(CultureInfo.InvariantCulture) + " 分钟 · "
                    + Analysis.FmtCount(slice.LongestBurstChars) + " 字"
            };

            float rowHeight = Math.Min(30f, (h - 18) / 4f);
            for (int i = 0; i < labels.Length; i++)
            {
                float ry = y + i * rowHeight;
                AppText(g, labels[i], _fSmall, Csub, new RectangleF(x, ry, 96, rowHeight), false);
                AppText(g, values[i], _fBody, i == 0 ? Cblue : Ctext, new RectangleF(x + 92, ry, w - 92, rowHeight), true);
            }
            AppText(g, "按有上屏的分钟算 · 间隔 >2 分钟断开", _fAxis, Csub,
                new RectangleF(x, y + h - 12, w, 12), false);
        }
        // ---------------------------------------------------------------- 悬停

        private void AddTextHit(RectangleF rect, int kind, int index)
        {
            _textBars.Add(rect);
            _textBarKeys.Add(kind * TextHoverKeyStride + index);
            _textHoverGeometryDirty = true;
        }

        /// <summary>
        /// 按当前鼠标位置重算悬停元素。命中区是上一帧画出来的,和视觉完全同源。
        /// 绘制期间调用时必须 invalidate=false,否则会自己触发重绘死循环。
        /// </summary>
        internal void UpdateTextHover(bool invalidate)
        {
            if (_textHoverGeometryBuilding) return;
            EnsureTextHoverGeometry();
            PointF point = MouseContent();
            int kind = -1, index = -1;
            int hit = _textHoverSpatialIndex.Hit(point, false);
            if (hit >= 0 && hit < _textBarKeys.Count)
            {
                int key = _textBarKeys[hit];
                kind = key / TextHoverKeyStride;
                index = key % TextHoverKeyStride;
            }
            string text = kind < 0 ? "" : TextHoverText(kind, index);
            bool changed = kind != _textHoverKind || index != _textHoverIndex
                || !string.Equals(text, _textHoverText, StringComparison.Ordinal);
            _textHoverKind = kind;
            _textHoverIndex = index;
            _textHoverText = text;
            if (changed && invalidate) Invalidate();
        }

        /// <summary>悬停到某个元素时显示的一行明细。</summary>
        private string TextHoverText(int kind, int index)
        {
            if (kind == 8) return index >= 0 && index < _hanziVisible.Count ? _hanziVisible[index].Detail : "";
            RimeSlice slice = _rimeSlice;
            if (slice == null || index < 0) return "";
            PrepareTextHoverTooltipCache();
            int key = kind * TextHoverKeyStride + index;
            string cached;
            if (_textHoverTooltipCache.TryGetValue(key, out cached)) return cached;
            string result = BuildTextHoverText(kind, index, slice);
            _textHoverTooltipCache[key] = result;
            return result;
        }

        private string BuildTextHoverText(int kind, int index, RimeSlice slice)
        {
            switch (kind)
            {
                case 0:
                {
                    if (_textHoverDaySeries == null)
                    {
                        DateTime from, to;
                        TextRangeBounds(out from, out to);
                        _textHoverDaySeries = _rimeStats == null
                            ? new List<RimeDay>() : _rimeStats.DaySeries(from, to);
                        if (_textHoverDaySeries.Count > 31)
                            _textHoverDaySeries.RemoveRange(0, _textHoverDaySeries.Count - 31);
                    }
                    if (index >= _textHoverDaySeries.Count) return "";
                    RimeDay day = _textHoverDaySeries[index];
                    return day.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " · "
                        + Analysis.FmtCount(day.Chars) + " 字 / " + day.Commits.ToString("N0", CultureInfo.InvariantCulture) + " 次";
                }
                case 1:
                    return index.ToString(CultureInfo.InvariantCulture) + " 时 · "
                        + Analysis.FmtCount(slice.HourChars[index]) + " 字 / "
                        + slice.HourCommits[index].ToString("N0", CultureInfo.InvariantCulture) + " 次";
                case 2:
                    return (index >= 8 ? "8 字以上" : index.ToString(CultureInfo.InvariantCulture) + " 字词") + " · "
                        + Analysis.FmtCount(slice.WordLen[index]) + " 次";
                case 3:
                    return RimeSlice.CompositionNames[index] + " · " + Analysis.FmtCount(slice.Composition[index])
                        + " (" + (slice.CompositionShare(index) * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%)";
                case 4:
                {
                    if (index >= _textTopLabels.Count) return "";
                    double share = slice.Chars > 0 ? _textTopValues[index] * 100.0 / slice.Chars : 0;
                    return _textTopLabels[index] + " · " + Analysis.FmtCount(_textTopValues[index])
                        + " 次" + (_textWordTab == 0 ? " (" + share.ToString("0.#", CultureInfo.InvariantCulture) + "%)" : "");
                }
                case 5:
                {
                    if (_textHoverAppTooltips == null)
                        _textHoverAppTooltips = BuildTextAppHoverTooltips(slice);
                    return index < _textHoverAppTooltips.Length ? _textHoverAppTooltips[index] : "";
                }
                case 6:
                    return "应用来自 Rime 的前台进程名 · 不记录窗口标题或应用内容";
                case 7:
                {
                    if (_rimeStats == null) return "正在读取 Rime 日志";
                    return "文件 " + _rimeStats.RecordLines.ToString("N0", CultureInfo.InvariantCulture) + " 行 · "
                        + FormatBytes(_rimeStats.FileBytes)
                        + (_rimeStats.IncompleteRows > 0 ? " · 已跳过 " + _rimeStats.IncompleteRows.ToString("N0", CultureInfo.InvariantCulture) + " 条旧格式" : "")
                        + " · 刷新 " + RimeTextStats.RefreshLabel(Store.TextRefreshSeconds);
                }
                default:
                {
                    if (index >= slice.Recent.Count) return "";
                    RimeCommit commit = slice.Recent[index];
                    string text = commit.Text == null ? "" : commit.Text;
                    if (text.Length > 18) text = text.Substring(0, 18) + "…";
                    return commit.Time.ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                        + " · " + commit.Chars.ToString(CultureInfo.InvariantCulture) + " 字 · " + text;
                }
            }
        }

        /// <summary>
        /// 排名与每个应用的特征词只准备一次/切片版本。MouseMove 不再反复 TopApps、
        /// PickPhrases 或 TopChars 排序;各行提示随后直接按稳定行号复用。
        /// </summary>
        private string[] BuildTextAppHoverTooltips(RimeSlice slice)
        {
            List<RimeAppSummary> apps = slice.TopApps(5);
            string[] result = new string[apps.Count];
            for (int appIndex = 0; appIndex < apps.Count; appIndex++)
            {
                RimeAppSummary app = apps[appIndex];
                StringBuilder text = new StringBuilder();
                text.Append(AppActivity.FriendlyName(app.Path)).Append(" · ")
                    .Append(Analysis.FmtCount(app.Chars)).Append(" 字 / ")
                    .Append(app.Commits).Append(" 次 · 汉字 ").Append(Analysis.FmtCount(app.Hanzi));
                List<KeyValuePair<string, long>> phrases = RimePhraseFilter.PickPhrases(app.PhraseCounts, 5);
                if (phrases.Count > 0)
                {
                    text.AppendLine();
                    text.Append("词组 Top ").Append(phrases.Count);
                    for (int i = 0; i < phrases.Count; i++)
                    {
                        text.AppendLine();
                        text.Append("· ").Append(phrases[i].Key).Append("  ")
                            .Append(Analysis.FmtCount(phrases[i].Value)).Append(" 次");
                    }
                }
                else
                {
                    text.AppendLine();
                    text.Append("词组：暂无（已用实词单字兜底）");
                }
                List<KeyValuePair<string, long>> singles = app.ContentChars(5);
                if (singles.Count > 0)
                {
                    text.AppendLine();
                    text.Append("单字 Top ").Append(singles.Count);
                    for (int i = 0; i < singles.Count; i++)
                    {
                        text.AppendLine();
                        text.Append("· ").Append(singles[i].Key).Append("  ")
                            .Append(Analysis.FmtCount(singles[i].Value)).Append(" 次");
                    }
                }
                result[appIndex] = text.ToString();
            }
            return result;
        }

        /// <summary>悬停浮层:跟着鼠标走,贴边时向内收。</summary>
        private void PaintTextTooltip(Graphics g)
        {
            _textTooltipRect = RectangleF.Empty;
            if (_textHoverText.Length == 0) return;
            PointF mouse = MouseContent();
            float x = mouse.X + 16;
            float y = mouse.Y + 18;
            SizeF size = g.MeasureString(_textHoverText, _fSmall);
            float w = size.Width + 16, h = size.Height + 10;
            x = Math.Max(Cx, Math.Min(x, Cx + Cw - w));
            float maxY = Cy + 488 - h;
            if (maxY < Cy + 8) maxY = Cy + 8;
            y = Math.Max(Cy + 8, Math.Min(y, maxY));
            _textTooltipRect = new RectangleF(x, y, w, h);

            using (GraphicsPath path = RoundedRect(x, y, w, h, 6))
            {
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(238, Ccard2))) g.FillPath(fill, path);
                using (Pen pen = new Pen(Cline)) g.DrawPath(pen, path);
            }
            using (SolidBrush ink = new SolidBrush(Ctext)) g.DrawString(_textHoverText, _fSmall, ink, x + 8, y + 5);
        }

        /// <summary>
        /// 字符列专用字体:12 px 的正文对汉字太小,会糊成一团。按需创建、随窗口释放,
        /// 不在每帧 new(那会在打字时制造一堆 GDI 句柄)。
        /// </summary>
        private Font _fChar;
        private Font TextCharFont()
        {
            if (_fChar == null) _fChar = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold, GraphicsUnit.Pixel);
            return _fChar;
        }

        /// <summary>页脚一句话:这页在看什么区间、数据从哪来、有没有被截断。</summary>
        private string TextFooterHint()
        {
            if (_textPageMode == 1) return _hanziStatus;
            string range = TextRangeNames[Math.Max(0, Math.Min(_textRange, TextRangeNames.Length - 1))];
            if (_rimeStats == null) return "正在读取 Rime 上屏日志";
            if (_rimeStats.Missing) return "未找到 commit_log.csv · 本页只读该文件，程序不记录任何输入文字";
            if (_rimeStats.Error.Length > 0) return "读取失败：" + _rimeStats.Error;

            // 页脚只保留一眼可读的同步状态；行数、体积与跳过条数放到刷新按钮的悬停提示。
            string hint = range + " · ● Rime 日志已同步";
            if (_rimeStats.LastCommit != null)
                hint += " · 最新 " + _rimeStats.LastCommit.Value.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            if (_textRange == 5)
                hint += " · 全部仅读日志尾部 " + (RimeTextStats.TailBytes / (1024 * 1024)) + " MiB、最多 "
                    + RimeTextStats.MaxCommits.ToString(CultureInfo.InvariantCulture) + " 条；汉字墙另走全文件读取";
            return hint;
        }

        /// <summary>字节数只用来对比「文件有没有变」,不需要精确到字节。</summary>
        private static string FormatBytes(long bytes)
        {
            if (bytes < 0) return "--";
            if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }

        /// <summary>Ctrl+C 复制的明细:一句话说清这页现在在看什么。</summary>
        private string BuildTextDetail(RimeSlice slice)
        {
            if (slice == null || !slice.HasData) return "字符内容：" + TextRangeNames[Math.Max(0, Math.Min(_textRange, TextRangeNames.Length - 1))] + " 没有上屏记录";
            List<KeyValuePair<int, long>> chars = slice.TopChars(3);
            StringBuilder text = new StringBuilder();
            text.Append("字符内容 ").Append(TextRangeNames[Math.Max(0, Math.Min(_textRange, TextRangeNames.Length - 1))]);
            text.Append("：").Append(Analysis.FmtCount(slice.Chars)).Append(" 字 / ")
                .Append(Analysis.FmtCount(slice.Commits)).Append(" 次上屏");
            if (slice.ActiveDays > 0)
                text.Append("，活跃 ").Append(slice.ActiveDays).Append(" 天，日均 ")
                    .Append(slice.AverageCharsPerActiveDay.ToString("N0", CultureInfo.InvariantCulture)).Append(" 字");
            if (chars.Count > 0)
            {
                text.Append("；最高频 ");
                for (int i = 0; i < chars.Count; i++)
                {
                    if (i > 0) text.Append("、");
                    text.Append(RimeText.DisplayName(chars[i].Key)).Append(' ').Append(chars[i].Value);
                }
            }
            int busiest = slice.BusiestHour();
            if (busiest >= 0) text.Append("；最活跃 ").Append(busiest).Append(" 时");
            text.Append("；来源 ").Append(_rimeStats == null ? "" : _rimeStats.Source);
            return text.ToString();
        }
    }
}
