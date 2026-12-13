// ============================================================================
//  键鼠统计 - 详细数据分析面板  Dashboard.cs
//  六个页面:总览 / 趋势 / 时段分布 / 按键排行 / 应用统计 / 使用洞察,全部 GDI+ 自绘。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace KeyMouseStats
{
    /// <summary>面板每秒刷新决策。纯函数,便于回归测试。</summary>
    internal enum DashboardRefreshMode
    {
        /// <summary>无变化:本秒不产生任何重绘。</summary>
        None = 0,
        /// <summary>数据版本变化:场景缓存失效并整窗重绘。</summary>
        Full = 1,
        /// <summary>实时详情卡:只刷新详情区域。</summary>
        DetailOnly = 2,
        /// <summary>头部时钟:只刷新右上角时钟区域。</summary>
        ClockOnly = 3,
        /// <summary>总览实时指标行(APM/速率/有效时长):只刷新该行。</summary>
        OverviewLive = 4,
        /// <summary>总览页脚实时状态(本段时长/峰值 APM/实时键):只刷新页脚。</summary>
        FooterLive = 5
    }

    /// <summary>
    /// 1 秒定时器的脏标记策略。
    ///
    /// 旧行为:只要面板可见,每秒 ClearHoverCache() + 整窗 Invalidate(),
    /// 静置时也持续销毁场景缓存并全量重绘。
    /// 新行为:
    ///  · 数据版本(StatsRevision.Value)变化 → Full,场景缓存失效;
    ///  · 同一秒内没有变化 → None,完全不请求重绘;
    ///  · 秒变化 → 只在时钟/实时指标/实时页脚之间轮换一个局部区域。
    /// 静态页(按键热力、应用排行、时段分布)在静置时不会被整窗刷新。
    /// </summary>
    internal static class DashboardRefreshPlanner
    {
        internal static DashboardRefreshMode Decide(
            long revision, long seenRevision,
            int second, int seenSecond,
            bool overview, bool detailOpen, bool detailLive,
            int phase)
        {
            if (revision != seenRevision)
            {
                // 详情卡打开时页面正文不可见:非实时详情无需重绘;实时详情只刷卡片。
                if (detailOpen) return detailLive ? DashboardRefreshMode.DetailOnly : DashboardRefreshMode.None;
                return DashboardRefreshMode.Full;
            }
            if (second == seenSecond) return DashboardRefreshMode.None;
            if (detailOpen) return detailLive ? DashboardRefreshMode.DetailOnly : DashboardRefreshMode.None;

            // 每 6 秒一轮:4 秒时钟、1 秒总览实时指标、1 秒总览实时页脚。
            // 任何一秒最多只失效一个区域,避免多个不相交矩形合并成整窗重绘。
            int slot = phase % 6;
            if (slot < 0) slot += 6;
            if (overview && slot == 4) return DashboardRefreshMode.OverviewLive;
            if (overview && slot == 5) return DashboardRefreshMode.FooterLive;
            return DashboardRefreshMode.ClockOnly;
        }

        /// <summary>只有 Full 需要销毁场景缓存;局部刷新必须保留底板。</summary>
        internal static bool InvalidatesSceneCache(DashboardRefreshMode mode)
        {
            return mode == DashboardRefreshMode.Full;
        }
    }

    /// <summary>
    /// 局部刷新区域的像素几何。与绘制代码共用 LayoutFrame 口径,
    /// 保证 DPI / 窗口尺寸变化时不会刷到错误位置。
    /// </summary>
    internal static class DashboardLiveRegions
    {
        /// <summary>右上角日期时钟(局部刷新,不含任何页面正文)。</summary>
        internal static Rectangle Clock(int clientWidth, int clientHeight, float scale, bool residentArt)
        {
            float s = LayoutFrame.Sanitize(scale);
            float right = LayoutFrame.FrameRight(clientWidth, s);
            // Resident 主题的时钟整体平移(-398,-52),区域必须跟着走,否则局部刷新刷错位置。
            float dx = residentArt ? -398f : 0f;
            float dy = residentArt ? -52f : 0f;
            return ToPixels(new RectangleF(right - 212f + dx, 66f + dy, 226f, 52f), s);
        }

        /// <summary>页脚状态行(总览页含「本段 / 峰值 APM / 实时键」)。</summary>
        internal static Rectangle Footer(int clientWidth, int clientHeight, float scale)
        {
            float s = LayoutFrame.Sanitize(scale);
            float right = LayoutFrame.FrameRight(clientWidth, s);
            float frameH = LayoutFrame.Height(clientHeight, s);
            float width = Math.Max(240f, right - 640f) + 20f;
            if (width > right - 190f) width = right - 190f;
            if (width < 1f) width = 1f;
            return ToPixels(new RectangleF(190f, frameH - 48f, width, 38f), s);
        }

        /// <summary>总览第二行四张实时数字卡(有效时长 / 连续段 / 速率 / APM)。</summary>
        internal static Rectangle OverviewLive(int clientWidth, int clientHeight, float scale)
        {
            float s = LayoutFrame.Sanitize(scale);
            float cw = LayoutFrame.Cw(clientWidth, s);
            // 总览卡片在内容坐标系(TranslateTransform(ContentX, ContentY))里绘制,
            // 失效矩形必须换回窗口像素,否则会刷到页眉/侧栏的错误位置。
            return ToPixels(new RectangleF(
                LayoutFrame.ContentX + 24f - 6f,
                LayoutFrame.ContentY + 98f + 104f - 4f,
                cw + 12f, 88f + 8f), s);
        }

        /// <summary>实时详情卡(仅当 _detailLive 为真时使用)。</summary>
        internal static Rectangle DetailCard(int clientWidth, int clientHeight, float scale)
        {
            float s = LayoutFrame.Sanitize(scale);
            float cw = LayoutFrame.Cw(clientWidth, s);
            return ToPixels(new RectangleF(
                LayoutFrame.ContentX + 24f - 8f,
                LayoutFrame.ContentY + 94f - 6f,
                cw + 16f, 558f + 12f), s);
        }

        private static Rectangle ToPixels(RectangleF rect, float scale)
        {
            Rectangle result = Rectangle.Round(new RectangleF(
                rect.X * scale, rect.Y * scale, rect.Width * scale, rect.Height * scale));
            if (result.Width < 1) result.Width = 1;
            if (result.Height < 1) result.Height = 1;
            return result;
        }
    }

    /// <summary>悬停位置帧门控:首个位置立即放行,帧间只保留最新位置并在 16ms 到期时补发。</summary>
    internal sealed class HoverMoveFrameGate
    {
        internal const int FrameIntervalMilliseconds = 16;
        private readonly long _frequency;
        private readonly long _intervalTicks;
        private long _lastDispatchTicks;
        private bool _hasDispatched;
        private bool _hasPending;
        private Point _latest;

        internal HoverMoveFrameGate() : this(System.Diagnostics.Stopwatch.Frequency) { }

        internal HoverMoveFrameGate(long frequency)
        {
            _frequency = Math.Max(1, frequency);
            _intervalTicks = Math.Max(1, (_frequency * FrameIntervalMilliseconds + 999) / 1000);
        }

        internal bool HasPending { get { return _hasPending; } }

        internal bool Offer(Point point, long nowTicks, out Point ready)
        {
            if (Due(nowTicks))
            {
                _hasPending = false;
                _latest = point;
                MarkDispatched(nowTicks);
                ready = point;
                return true;
            }
            _latest = point;
            _hasPending = true;
            ready = Point.Empty;
            return false;
        }

        internal bool TryFlush(long nowTicks, out Point ready)
        {
            if (!_hasPending || !Due(nowTicks))
            {
                ready = Point.Empty;
                return false;
            }
            ready = _latest;
            _hasPending = false;
            MarkDispatched(nowTicks);
            return true;
        }

        internal int RemainingMilliseconds(long nowTicks)
        {
            if (!_hasDispatched) return 0;
            long elapsed = Math.Max(0, nowTicks - _lastDispatchTicks);
            long remaining = _intervalTicks - elapsed;
            if (remaining <= 0) return 0;
            long milliseconds = (remaining * 1000 + _frequency - 1) / _frequency;
            return (int)Math.Max(1, Math.Min(int.MaxValue, milliseconds));
        }

        internal void Cancel()
        {
            _hasPending = false;
            _hasDispatched = false;
            _lastDispatchTicks = 0;
            _latest = Point.Empty;
        }

        private bool Due(long nowTicks)
        {
            return !_hasDispatched || nowTicks - _lastDispatchTicks >= _intervalTicks;
        }

        private void MarkDispatched(long nowTicks)
        {
            _lastDispatchTicks = nowTicks;
            _hasDispatched = true;
        }
    }

    /// <summary>格式化与分析查询辅助。</summary>
    internal static class Analysis
    {
        public static string FmtCount(long n)
        {
            if (n < 10000) return n.ToString("N0", CultureInfo.InvariantCulture);
            double v = n;
            if (v < 1e8) return (v / 1e4).ToString("0.#", CultureInfo.InvariantCulture) + "万";
            return (v / 1e8).ToString("0.##", CultureInfo.InvariantCulture) + "亿";
        }

        public static string FmtDistance(double meters)
        {
            if (!MouseDistance.ValidDpi(Store.MouseDpi)) return "未设置 DPI";
            return FmtMeters(meters);
        }

        /// <summary>存储值为米，显示自动选择厘米、米、公里。</summary>
        public static string FmtMeters(double m)
        {
            if (m > 0 && m < 1) return (m * 100).ToString("0.##", CultureInfo.InvariantCulture) + " cm";
            if (m < 1000) return m.ToString("0.#", CultureInfo.InvariantCulture) + " m";
            if (m < 100000) return (m / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " km";
            return (m / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " km";
        }

        /// <summary>坐标轴用短数字:1234 → 1.2k</summary>
        public static string FmtAxis(double v)
        {
            if (v >= 1e6) return (v / 1e6).ToString("0.##", CultureInfo.InvariantCulture) + "M";
            if (v >= 1000) return (v / 1000).ToString("0.##", CultureInfo.InvariantCulture) + "k";
            return v.ToString("0", CultureInfo.InvariantCulture);
        }

        public static string FmtHours(double h)
        {
            if (h < 1) return (h * 60).ToString("0", CultureInfo.InvariantCulture) + " 分钟";
            return h.ToString("0.#", CultureInfo.InvariantCulture) + " 小时";
        }

        public static DayRecord GetDay(DateTime d)
        {
            DayRecord r;
            Store.History.TryGetValue(d.Date, out r);
            return r;
        }

        /// <summary>
        /// 趋势页的「有效数据日」判据:当天有条目,且不是全 0 的空壳。
        /// 灰带、主折线断线、区间日均与 7 日移动均值必需共用这一处 —— 以前灰带/折线只看
        /// ContainsKey、7 日均值只看 IsEmpty,于是"内存里有键但全 0"的日子会同时得到
        /// 「实线砸到 0」和「虚线说没数据」两种矛盾结论。
        /// ActivityTime 会按需给任意日期建档,所以空壳日在内存里是真实存在的。
        /// </summary>
        public static bool HasRecord(DateTime d)
        {
            DayRecord r = GetDay(d);
            return r != null && !r.IsEmpty;
        }

        /// <summary>最近 n 天(含今天,缺失的天补零)。</summary>
        public static List<DayRecord> RangeDays(int n)
        {
            List<DayRecord> list = new List<DayRecord>(n);
            for (int i = n - 1; i >= 0; i--)
            {
                DateTime d = DateTime.Today.AddDays(-i);
                DayRecord r = GetDay(d);
                if (r == null)
                {
                    r = new DayRecord();
                    r.Date = d;
                }
                list.Add(r);
            }
            return list;
        }

        /// <summary>半开区间 [startInclusive, endExclusive) 的逐日记录,缺失的天补零。</summary>
        public static List<DayRecord> RangeDays(DateTime startInclusive, DateTime endExclusive)
        {
            DateTime start = startInclusive.Date;
            DateTime end = endExclusive.Date;
            if (end < start) end = start;
            int count = Math.Max(0, (int)(end - start).TotalDays);
            List<DayRecord> list = new List<DayRecord>(count);
            for (DateTime d = start; d < end; d = d.AddDays(1))
            {
                DayRecord r = GetDay(d);
                if (r == null)
                {
                    r = new DayRecord();
                    r.Date = d;
                }
                list.Add(r);
            }
            return list;
        }

        public static long SumKeys(IEnumerable<DayRecord> rs)
        {
            long s = 0; foreach (DayRecord r in rs) s += r.Keys; return s;
        }
        public static long SumClicks(IEnumerable<DayRecord> rs)
        {
            long s = 0; foreach (DayRecord r in rs) s += r.Clicks; return s;
        }
        public static long SumWheel(IEnumerable<DayRecord> rs)
        {
            long s = 0; foreach (DayRecord r in rs) s += r.Wheel; return s;
        }
        public static long SumHWheel(IEnumerable<DayRecord> rs)
        {
            long s = 0; foreach (DayRecord r in rs) s += r.HWheel; return s;
        }
        public static double SumMove(IEnumerable<DayRecord> rs)
        {
            double s = 0; foreach (DayRecord r in rs) s += r.MoveMeters; return s;
        }

        public static long[] SumHourKeys(IEnumerable<DayRecord> rs)
        {
            long[] a = new long[24];
            foreach (DayRecord r in rs) for (int i = 0; i < 24; i++) a[i] += r.HourKeys[i];
            return a;
        }

        public static long[] SumHourClicks(IEnumerable<DayRecord> rs)
        {
            long[] a = new long[24];
            foreach (DayRecord r in rs) for (int i = 0; i < 24; i++) a[i] += r.HourClicks[i];
            return a;
        }

        /// <summary>按显示名聚合的按键统计(左右 Shift/Ctrl/Alt 合并)。</summary>
        public static List<KeyValuePair<string, long>> KeyRanking(IEnumerable<DayRecord> rs)
        {
            Dictionary<string, long> byName = new Dictionary<string, long>();
            foreach (DayRecord r in rs)
            {
                foreach (KeyValuePair<int, long> kv in r.KeyCounts)
                {
                    string name = KeyName(kv.Key);
                    long old;
                    byName.TryGetValue(name, out old);
                    byName[name] = old + kv.Value;
                }
            }
            List<KeyValuePair<string, long>> list = new List<KeyValuePair<string, long>>(byName);
            list.Sort(ByValueDescending);
            return list;
        }

        /// <summary>降序比较器。提成静态字段,避免每次 KeyRanking 都 new 一个 Comparison 闭包。</summary>
        private static readonly Comparison<KeyValuePair<string, long>> ByValueDescending =
            delegate (KeyValuePair<string, long> a, KeyValuePair<string, long> b) { return b.Value.CompareTo(a.Value); };

        public static long KeyTotal(IEnumerable<DayRecord> rs)
        {
            long total = 0;
            foreach (DayRecord r in rs)
                foreach (KeyValuePair<int, long> kv in r.KeyCounts)
                    total += kv.Value;
            return total;
        }

        public static string KeyName(int vk)
        {
            switch (vk)
            {
                case 0x08: return "退格";
                case 0x09: return "Tab";
                case 0x0D: return "回车";
                case 0x13: return "Pause";
                case 0x14: return "大写锁定";
                case 0x1B: return "Esc";
                case 0x20: return "空格";
                case 0x21: return "PgUp";
                case 0x22: return "PgDn";
                case 0x23: return "End";
                case 0x24: return "Home";
                case 0x25: return "←";
                case 0x26: return "↑";
                case 0x27: return "→";
                case 0x28: return "↓";
                case 0x2C: return "PrtSc";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0x5B: return "Win";
                case 0x5C: return "Win";
                case 0x5D: return "菜单键";
                case 0x6A: return "小键盘*";
                case 0x6B: return "小键盘+";
                case 0x6D: return "小键盘-";
                case 0x6E: return "小键盘.";
                case 0x6F: return "小键盘/";
                case 0x90: return "NumLock";
                case 0x91: return "ScrollLock";
                case 0xA0: case 0x10: return "Shift";
                case 0xA1: return "Shift";
                case 0xA2: case 0x11: return "Ctrl";
                case 0xA3: return "Ctrl";
                case 0xA4: case 0x12: return "Alt";
                case 0xA5: return "Alt";
                case 0xBA: return ";";
                case 0xBB: return "=";
                case 0xBC: return ",";
                case 0xBD: return "-";
                case 0xBE: return ".";
                case 0xBF: return "/";
                case 0xC0: return "";
                case 0xDB: return "[";
                case 0xDC: return "\\";
                case 0xDD: return "]";
                case 0xDE: return "'";
            }
            if (vk >= 0x30 && vk <= 0x39) return ((char)('0' + vk - 0x30)).ToString();
            if (vk >= 0x41 && vk <= 0x5A) return ((char)('A' + vk - 0x41)).ToString();
            if (vk >= 0x60 && vk <= 0x69) return "小键盘" + (vk - 0x60).ToString();
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F).ToString();
            return "0x" + vk.ToString("X2");
        }
    }

    internal sealed partial class Dashboard : Form
    {
        // ---- 配色 ----
        private static Color Cbg { get { return ArtTheme.Current.Background; } }
        private static Color Ccard { get { return ArtTheme.Current.Card; } }
        private static Color Ccard2 { get { return ArtTheme.Current.Raised; } }
        private static Color Cline { get { return ArtTheme.Current.Line; } }
        private static Color Ctext { get { return ArtTheme.Current.Text; } }
        private static Color Csub { get { return ArtTheme.Current.Muted; } }
        private static Color Cblue { get { return ArtTheme.Current.Accent; } }
        private static Color Cgreen { get { return ArtTheme.Current.Green; } }
        private static Color Corange { get { return ArtTheme.Current.Orange; } }
        private static Color Cpurple { get { return ArtTheme.Current.Purple; } }
        private static Color Cred { get { return InsightSemanticColors.Current.StatusDanger; } }
        private static Color Ccyan { get { return ArtTheme.Current.Cyan; } }

        // ---- 布局(96dpi 基准) ----
        private const int BW = 1072, BH = 724;
        private const int ContentX = 176, ContentY = 64;
        private const int TabY = 52, TabH = 40;
        private const int Cx = 24, Cy = 98;
        // ---- 弹性布局(Milestone 2 / 3.1):Cw / Cb 由 ClientSize 与 _s 实时推导 ----
        // 1072×724、_s=1 时分别等于旧的 832 / 586,旧布局逐像素不变。
        /// <summary>内容区可用宽(画布单位)。</summary>
        private float Cw { get { return LayoutFrame.Cw(ClientSize.Width, _s); } }
        /// <summary>内容区可用高(画布单位)。</summary>
        private float Cb { get { return LayoutFrame.Cb(ClientSize.Height, _s); } }
        /// <summary>内容坐标下的右边界。</summary>
        private float ContentRight { get { return Cx + Cw; } }
        /// <summary>窗口坐标下的右边界。</summary>
        private float FrameRight { get { return LayoutFrame.FrameRight(ClientSize.Width, _s); } }
        /// <summary>客户区宽(画布单位)。</summary>
        private float FrameW { get { return LayoutFrame.Width(ClientSize.Width, _s); } }
        /// <summary>客户区高(画布单位)。</summary>
        private float FrameH { get { return LayoutFrame.Height(ClientSize.Height, _s); } }
        /// <summary>
        /// 相对 1072×724 基准多出来的纵向空间。3.0 起以 PageBottom 为唯一基准:
        /// 只要窗口不矮于设计最小(724 逻辑高),它恒等于旧的 Cb-586,基准与 2K 逐像素不变;
        /// 而低于设计最小(例如 175% 缩放下的 1080p,逻辑高只有 594)时它会变成负数,
        /// 各页的「基准高度 + ElasticH」随之收缩,卡片不会再越过页脚分割线。
        /// </summary>
        private float ElasticH { get { return PageBottom - 590f; } }
        /// <summary>
        /// 页面内容的真实底边(内容坐标)。各页的「收口」一律用它,不要用 Cy + Cb:
        /// 后者没扣掉页眉 ContentY 与页脚块,基准窗口下会越出窗口 82px。
        /// </summary>
        private float PageBottom { get { return LayoutFrame.ContentBottom(ClientSize.Height, _s); } }

        /// <summary>
        /// 底层页面编号。数值是主题插画、图标包与分页面壁纸 PageKeys 的索引,不得重排。
        /// Hours(2) 承载合并后的「时间洞察」;Insights(5) 只保留为历史别名,进入时归一到 Hours。
        /// </summary>
        private enum TabId { Overview = 0, Trend = 1, Hours = 2, Keys = 3, Apps = 4, Insights = 5, Text = 6, Day = 7, Heat = 8 }
        /// <summary>按 TabId 下标的页面标题;Insights 别名与 Hours 同名。</summary>
        private readonly string[] _tabNames = { "总览", "趋势", "时间洞察", "按键排行", "应用统计", "时间洞察", "字符内容", "日报", "点击热区" };
        /// <summary>侧栏 8 项的显示顺序,同时驱动左右方向键循环与勋章馆返回。</summary>
        private static readonly TabId[] NavOrder =
            { TabId.Overview, TabId.Trend, TabId.Hours, TabId.Keys, TabId.Apps, TabId.Text, TabId.Day, TabId.Heat };

        private TabId _tab = TabId.Overview;
        private int _trendMetric = 0;     // 0击键 1点击 2滚轮 3移动
        private int _trendRange = 2;      // 0今日 1近7天 2近30天 3本周 4本月 5全部
        private bool _trendCompare;
        private int _hourMetric = 0;      // 时间洞察指标:0 击键 1 点击 2 活跃时长(24h 分布 / 作息矩阵共用)
        private int _hourView;             // 时间洞察子视图:0 24h 分布 1 作息矩阵 2 单日时间轴 3 活跃日历
        private int _hourRange = 2;        // 0今日 1近7天 2近30天 3本周 4本月 5全部
        private RectangleF _activityRect, _sessionsRect;
        /// <summary>Rime 日志探测结果:-1 未探测 / 0 缺失 / 1 存在。只探一次。</summary>
        private int _rimeProbe = -1;
        /// <summary>1.8.0:总览页八张数字卡的位置,用于点击下钻到对应报告页。</summary>
        private readonly List<RectangleF> _overviewTiles = new List<RectangleF>();
        /// <summary>1.8.0:总览卡片 → 报告页(0 输入习惯 / 3 使用节奏 / 8 鼠标动作 / 11 区间回顾)。</summary>
        private static readonly int[] OverviewTileReport = { 0, 0, 0, 2, 0, -1, 0, 1 };
        private ContextMenuStrip _keyboardMenu, _categoryMenu, _distributionMenu;
        private ContextMenuStrip PreparePopup(ref ContextMenuStrip slot)
        {
            if(slot==null || slot.IsDisposed){slot=new ContextMenuStrip();NikkiArt.Menu(slot);}
            while(slot.Items.Count>0){ToolStripItem item=slot.Items[0];slot.Items.RemoveAt(0);item.Dispose();}
            return slot;
        }
        private bool _overviewKeyboard;
        private int _distributionPeriod;   // 0今日 1近7天 2近30天 3本周 4本月 5全部
        private int _distributionTop=10;
        /// <summary>总览「按键分布」卡上的 7 个胶囊。以前靠 OnMouseClick 里手写的 if 链分发、
        /// 不进 _chips,键盘 Tab 永远摸不到;现在统一走 chip id。</summary>
        private const int DistributionMouseChipId = 303;
        private const int DistributionKeyboardChipId = 304;
        private const int DistributionTopChipId = 305;
        private const int DistributionPeriodChipId = 306;   // 306..311 = 今日/近7天/近30天/本周/本月/全部
        /// <summary>按键排行统一时间胶囊：640..646（不占用旧的 70/71/76/77 别名）。</summary>
        internal const int KeyRangeChipBase = 640;
        /// <summary>应用统计统一时间胶囊：54..59。</summary>
        internal const int AppRangeChipBase = 54;
        /// <summary>字符内容统一时间胶囊：440..445（400..403 保留为旧别名）。</summary>
        internal const int TextRangeChipBase = 440;
        /// <summary>点击热区统一时间胶囊：660..665（避开 510..517 的视图/屏幕/平滑开关）。</summary>
        internal const int ClickRangeChipBase = 660;
        /// <summary>趋势按天统一时间胶囊：90..95；对比上期移到 96。</summary>
        internal const int TrendRangeChipBase = 90;
        /// <summary>图例行 / 扇区的下钻 chip id 基数:350+i,i = 扇区下标(最后一个是「其他」)。</summary>
        private const int DistributionSliceChipId = 350;
        /// <summary>Milestone 2 / 3.4:冷启动引导与示例预览的 chip id。</summary>
        private const int SampleStartChipId = 600;
        private const int SampleExitChipId = 601;
        /// <summary>读取失败横幅上的「打开数据目录」。</summary>
        private const int LoadFailedOpenFolderChipId = 602;
        /// <summary>页脚「导出 CSV」的 chip id(47 在取值表里是空档,44/45/46 已被报告类入口占用)。</summary>
        internal const int ExportChipId = 47;
        /// <summary>v3.4.1:按键排行标题行子视图切换。</summary>
        internal const int KeySubviewStatsChipId = 540;
        internal const int KeySubviewHealthChipId = 541;
        internal const int HealthDeviceChipBase = 550;
        internal const int HealthMoreChipId = 580;
        internal const int HealthMergeLegacyChipId = 581;
        internal const int MouseHealthChipBase = 700;
        internal const int MouseHealthMoreChipId = 730;
        internal const int MouseHealthMergeChipId = 731;
        internal const int HealthKeyboardEditChipId = 740;
        internal const int HealthKeyboardMenuChipId = 741;
        internal const int HealthMouseEditChipId = 742;
        internal const int HealthMouseMenuChipId = 743;
        internal const int HealthResetCancelChipId = 750;
        internal const int HealthResetConfirmChipId = 751;
        /// <summary>步进/翻页类按钮的统一高度与圆角,与 ToggleChip 对齐(收敛方案 §8.2)。</summary>
        internal const float StepChipHeight = UiPrimitives.Metrics.ChipHeight;
        internal const float StepChipRadius = UiPrimitives.Metrics.ChipRadius;
        /// <summary>独立 ToggleChip 的统一高度与圆角。全站不再出现 24/25/27/28 高的小方块。</summary>
        internal const float ToggleChipHeight = UiPrimitives.Metrics.ChipHeight;
        internal const float ToggleChipRadius = UiPrimitives.Metrics.ChipRadius;

        // ---- 分布卡的悬停 / 下钻状态 -------------------------------------------
        /// <summary>当前悬停的扇区下标(-1 = 没有)。鼠标模式是 0..3,键盘模式是 0..N(含「其他」)。</summary>
        private int _distributionHoverSlice = -1;
        /// <summary>上一帧画出来的环几何与数据,供 OnMouseMove 做命中判断(避免在移动时重算排行)。</summary>
        private RectangleF _distributionRing;
        private float _distributionRingStroke;
        private long[] _distributionRingValues;
        private string[] _distributionRingNames;
        /// <summary>图例行的可点击矩形,按扇区下标对齐;同时登记进 _chips 供键盘 Tab 使用。</summary>
        private readonly List<int> _distributionLegendSlices = new List<int>();
        private readonly List<RectangleF> _distributionLegendRects = new List<RectangleF>();
        /// <summary>从分布卡下钻到「按键排行」时要高亮的按键显示名(空 = 不高亮)。</summary>
        private string _selectedKeyName = "";

        // ---- 按键排行的分帧缓存 -------------------------------------------------
        private sealed class RankCache
        {
            public DateTime From = DateTime.MaxValue;
            public int Days = -1;
            public long Live = -1;
            public List<KeyValuePair<string, long>> List;
        }
        private readonly RankCache[] _rankCaches = { new RankCache(), new RankCache() };
        private RectangleF _distributionCountRect;
        private readonly RectangleF[] _distributionPeriods=new RectangleF[6];
        private RectangleF _distributionMouseRect, _distributionKeyboardRect;
        private int _keyRange = 0;        // 0今日 1近7天 2近30天 3本周 4本月 5全部 6近90天
        private int _keyView;             // 0 按键排行 1 组合键排行 2 全键热力图
        private int _keyMetric;           // 0 击键次数 1 按住时长(列表与热力图共用)
        // v3.4.1:按键排行子视图 0 按键统计 / 1 外设健康
        private int _keySubview;
        private string _healthKeyboardId = "";
        private string _healthMouseId = "";
        private List<KeyboardProfile> _healthDevices = new List<KeyboardProfile>();
        private List<MouseProfile> _healthMice = new List<MouseProfile>();
        private WearSnapshot _healthKeyboardSnapshot;
        private MouseWearSnapshot _healthMouseSnapshot;
        private HealthEditHost _healthEditHost;
        private HealthInfoHost _healthInfoHost;
        private ContextMenuStrip _healthDeviceMenu;
        private ContextMenuStrip _healthActionMenu;
        private bool _healthEditMouse;
        private bool _healthInfoMouse;
        private int _healthResetTarget;      // 0 无 / 1 键盘 / 2 鼠标
        private bool _healthInitialized;
        private int _hover = -1;          // 图表悬停索引
        /// <summary>连续段柱块的可命中矩形(内容坐标,按段下标排列),供 ComputeHover 定位到具体某一段。</summary>
        private readonly List<RectangleF> _segmentBars = new List<RectangleF>();

        private readonly RectangleF[] _tabRects = new RectangleF[NavOrder.Length];
        private readonly List<RectangleF> _chips = new List<RectangleF>();
        private readonly List<int> _chipIds = new List<int>();
        private readonly ChipLedger _chipLedger;
        private bool _appKeyGroups;
        private RectangleF _closeRect, _exportRect;

        private float _s = 1f;
        private float _dpiScale = 1f;
        /// <summary>窗口比基准版式大时把界面一起放大的上限,防止 4K 低 DPI 屏变成"老年机"。</summary>
        private const float WindowScaleCap = 1.5f;
        /// <summary>上一次「已请求重绘」的悬停签名(3.0 鼠标去抖)。</summary>
        private int _hoverSignature = -1;
        private bool _fittingScreen;
        private Screen _lastScreen;
        // Windows 在拖动无边框窗体时会连续发送移动、缩放与 DPI 消息。拖动锁
        // 期间暂停后台刷新和自动纠偏，把句柄交给 DWM 的拖动合成器。
        private bool _inSizeMove;
        private bool _handlingDpiChange;
        private bool _dpiChangedDuringSizeMove;
        private bool _timerWasRunningBeforeSizeMove;
        private bool _hoverTimerWasRunningBeforeSizeMove;
        private bool _loadingTimerWasRunningBeforeSizeMove;
        private bool _warmTimerWasRunningBeforeSizeMove;
        private bool _mouseTimerWasRunningBeforeSizeMove;
        // 只在窗口尺寸 / DPI 真的变化时更新 Region。最大化始终使用整矩形。
        private bool _regionKnown;
        private Size _regionClientSize;
        private float _regionScale;
        private bool _regionWasRectangular;
        private bool _preparingShow;
        private bool _showPrepared;
        private bool _hasWindowPlacement;
        private bool _dashboardLoaded;
        private bool _presentPreparedScene;
        // ---- Milestone 2 / 3.1:自由缩放与最大化 ----
        private bool _maximized;
        private Rectangle _restoreBounds;
        private RectangleF _maxRect;
        private Font _fTitle, _fTab, _fH2, _fBody, _fSmall, _fAxis, _fNum, _fNum2, _fChip, _fKey, _fKeySmall, _fKeyTiny;
        private Font _fHero, _fDevice, _fHealthLabel, _fHealthCount, _fHealthPill;
        private Font _fHeroNum, _fTileNum;
        // 时间洞察专用字体：不改变全局 _fH2/_fNum2，避免波及其他页面。
        private Font _fInsightMetric, _fInsightMetricCompact, _fInsightUnit, _fInsightHeading, _fInsightBody, _fInsightSmall, _fInsightTime, _fInsightAxis;
        private System.Windows.Forms.Timer _timer;
        private readonly System.Windows.Forms.Timer _hoverPaintTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _mouseMoveTimer = new System.Windows.Forms.Timer();
        private readonly HoverMoveFrameGate _hoverMoveGate = new HoverMoveFrameGate();
        private Point _mouse;
        /// <summary>左键按下的内容坐标;Empty 表示没有按下。胶囊的按下态由此判定,不必把 id 一路传进绘制函数。</summary>
        private PointF _pressPoint = PointF.Empty;
        private int _pressId = -1;
        private bool _pressing;
        /// <summary>左键按下的侧栏页下标(-1 = 没有)。侧栏走 _tabRects 而不是 _chipLedger,所以单独记。</summary>
        private int _pressedTab = -1;
        private RectangleF _trendHoverRect = RectangleF.Empty;
        private float _trendHoverLeft, _trendHoverRight;
        private int _trendHoverCount;
        private RectangleF _hourlyTrendHoverRect = RectangleF.Empty;
        private float _hourlyTrendHoverLeft, _hourlyTrendHoverRight;
        private readonly TextHoverSpatialIndex _keyboardHoverIndex = new TextHoverSpatialIndex();
        private readonly TextHoverSpatialIndex _segmentHoverIndex = new TextHoverSpatialIndex();
        // 1.8.0:动效状态。_paintedTab 用来发现换页,_lastFrameMs 用来给下一帧定间隔。
        private TabId _paintedTab;
        private double _lastFrameMs;
        /// <summary>1.8.0:下钻面包屑(非空时显示在标题行,并按 Esc / Backspace 返回上一层)。</summary>
        private string _crumb = "";
        /// <summary>1.8.0:键盘导航——当前用 Tab 选中的 chip(在 _chips 里的下标,-1 表示没有)。</summary>
        private int _chipFocus = -1;
        /// <summary>最后一次获得焦点的 chip id；重排/隐藏模块后按 id 迁移，避免下标指向别的控件。</summary>
        private int _chipFocusId = -1;
        /// <summary>1.8.0:页脚短暂状态提示与它的过期时间。</summary>
        private string _status = "";
        private string _dailyReportPath = "";
        private Control _detailVisual;
        private string _detailTitle = "";
        private Bitmap _detailCache;
        private DateTime _detailCacheAt;
        private bool _detailLive;
        private int _detailContentHeight;
        private DateTime _statusUntil;
        // P1-1:稳态悬停的场景底板。只覆盖静态画面;悬停/状态/加载等局部帧在底板上增量更新。
        private Bitmap _sceneCache;
        private Graphics _sceneCacheGraphics;
        private Bitmap _sceneBackBuffer;
        private Graphics _sceneBackBufferGraphics;
        private bool _sceneCacheValid;
        // _sceneCacheValid 表示位图与当前客户区尺寸及当前场景一致。
        // _sceneCacheFrameValid 表示位图本身已经完整绘制，可在尺寸切换期间拉伸兜底。
        private bool _sceneCacheFrameValid;
        private bool _sceneCacheRebuilding;
        private bool _hoverCacheFrame;
        private Rectangle _hoverCacheDirty;
        private string _paintedCustomTheme;
        /// <summary>1.8.0:最近一次绘制时悬停元素的明细文字,Ctrl+C 优先复制它。</summary>
        internal string _hoverDetail = "";

        // ---- 脏标记刷新(性能加固) ----------------------------------------------
        // 定时器不再无条件整窗重绘:只有数据版本变化才失效场景缓存;
        // 秒变化只轮换一个局部区域(时钟/总览实时指标/总览页脚)。
        private long _seenDataRevision;
        private int _seenRefreshSecond;
        private int _refreshPhase;
        private long _fullRefreshCount, _localRefreshCount;
        private long _fullPaintCount, _partialPaintCount;
        internal long FullRefreshCount { get { return System.Threading.Interlocked.Read(ref _fullRefreshCount); } }
        internal long LocalRefreshCount { get { return System.Threading.Interlocked.Read(ref _localRefreshCount); } }
        internal long FullPaintCount { get { return System.Threading.Interlocked.Read(ref _fullPaintCount); } }
        internal long PartialPaintCount { get { return System.Threading.Interlocked.Read(ref _partialPaintCount); } }

        /// <summary>进入下一层:记录面包屑文案。</summary>
        private void PushCrumb(string label)
        {
            _crumb = label == null ? "" : label;
            Invalidate();
        }
        /// <summary>返回上一层;返回 true 表示吃掉这次按键。</summary>
        private bool PopCrumb()
        {
            if (_selectedKeyScan >= 0 && ClearSelectedKey()) { _crumb = ""; return true; }
            bool hadKey = _selectedKeyName.Length > 0;
            _selectedKeyName = "";
            if (_crumb.Length == 0 && !hadKey) return false;
            _crumb = "";
            Invalidate();
            return true;
        }

        /// <summary>1.8.0:最近一次绘制时的主题,用来发现换主题并触发交叉淡化。</summary>
        private int _paintedTheme = -1;
        private Color _themeScrim = Color.Empty;

        /// <summary>内容区(不含页脚)的客户区像素矩形。尺寸必须跟真实 ClientSize 走,
        /// 不能再用基准画布 BW/680,否则 2K 下只覆盖左上 63%×75%。</summary>
        private Rectangle ContentRegionPx()
        {
            int x = (int)(ContentX * _s), y = (int)(ContentY * _s);
            int w = Math.Max(1, ClientSize.Width - x - (int)(40 * _s));
            int h = Math.Max(1, ClientSize.Height - y - (int)(70 * _s));
            return new Rectangle(x, y, w, h);
        }

        private void ClearHoverCache()
        {
            _hoverCacheFrame = false;
            _hoverCacheDirty = Rectangle.Empty;
        }

        /// <summary>动效的硬停规则:最小化、锁屏/断开/休眠、以及正按着键时都不推进。</summary>
        private void HeartbeatMotion()
        {
            Motion.Paused = WindowState == FormWindowState.Minimized
                || ActivityMonitor.Busy
                || HoldTracker.PendingCount > 0;
        }

        /// <summary>1.8.0:图表入场生长。换页与换筛选都会重开一次;无动效时 Entrance() 恒为 1。</summary>
        private const string EnterMotionKey = "enter";
        private double Entrance()
        {
            return Motion.Progress(EnterMotionKey);
        }
        private void RestartEntrance()
        {
            if (Visible) Motion.Start(EnterMotionKey, 280, Ease.OutCubic);
        }
        /// <summary>轻量换页/换筛选的柔和淡入:只是一层纯色薄幕,绝不截图叠画。</summary>
        private const string SoftFadeMotionKey = "softfade";
        private void StartSoftTransition()
        {
            if (Visible) Motion.Start(SoftFadeMotionKey, 160, Ease.InOutQuad);
        }
        private void PaintSoftTransition(Graphics g)
        {
            if (!Visible) return;
            double progress = Motion.Progress(SoftFadeMotionKey);
            if (progress >= 1) return;
            int alpha = (int)Math.Round(70 * (1 - progress));
            if (alpha <= 0) return;
            // 整窗统一薄幕:不做内容区矩形,避免在侧栏/页脚交界处出现可见色差边。
            using (SolidBrush scrim = new SolidBrush(Color.FromArgb(alpha, Cbg)))
                g.FillRectangle(scrim, 0, 0, ClientSize.Width / _s, ClientSize.Height / _s);
        }

        /// <summary>请求下一帧:间隔按上一帧实测耗时决定(夹在 8–30 ms,见 Motion.FrameInterval)。</summary>
        private void ScheduleFrame()
        {
            if (_inSizeMove || !Visible || WindowState == FormWindowState.Minimized || !IsHandleCreated) return;
            if (_hoverPaintTimer.Enabled) return;   // 正在跑的帧时钟不要重置,否则周期 = 绘制 + Interval
            _hoverPaintTimer.Interval = Motion.FrameInterval(_lastFrameMs);
            _hoverPaintTimer.Start();
        }

        public Dashboard()
        {
            _chipLedger = new ChipLedger(_chips, _chipIds);
            CustomThemeStore.CompositeReady += OnCustomCompositeReady;
            Text = BuildFlavor.ProductName + " " + BuildInfo.Version + " - 数据分析";
            // 所有几何和字体共用 _s;禁止 WinForms 在 Load/Show 时再自动缩放一次。
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
            BackColor = Cbg;
            KeyPreview = true;
            Icon = StatsWidget.MakeIcon();

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 1000;
            _timer.Tick += delegate { RefreshFromTimer(); };
            _seenDataRevision = StatsRevision.Value;
            _seenRefreshSecond = DateTime.Now.Second;

            _hoverPaintTimer.Interval=40;
            // 1.8.0:同一个定时器兼顾悬停重绘与动效帧;动效结束后完全停表(见 Motion.cs)。
            _hoverPaintTimer.Tick+=delegate
            {
                _hoverPaintTimer.Stop();
                if(_inSizeMove || !Visible)return;
                HeartbeatMotion();
                if(Motion.Active || Motion.AnyChaseMoving(0.4, "ov-"))
                {
                    // 动画帧必须整窗失效:双缓冲下 OnPaint 的 clip 就是失效区,
                    // 只失效图表局部会让上一帧的折线留在缓冲区,形成两条错位折线。
                    Invalidate();
                    _hoverPaintTimer.Interval=Motion.FrameInterval(_lastFrameMs);
                    _hoverPaintTimer.Start();
                }
                else
                {
                    if (!Motion.Paused) Motion.SettleChases("ov-");   // 收尾对齐,避免 42.70 m 停在 42.3 m
                    Motion.Sweep();
                    Invalidate();
                }
            };
            _loadingTimer.Tick+=delegate
            {
                if(_inSizeMove || !Visible || WindowState==FormWindowState.Minimized)return;
                int revision=System.Threading.Volatile.Read(ref ThemeImages.Revision);
                if(revision!=_imageRevision){_imageRevision=revision;ClearHoverCache();Invalidate();}
                else if(_loaderVisible)
                {
                    if(!ThemeImages.Loading){_loaderVisible=false;ClearHoverCache();Invalidate();}
                    else if(Motion.Enabled){_loadingFrame++;Invalidate(Rectangle.Round(new RectangleF((200)*_s,(BH-42)*_s,270*_s,32*_s)));}
                }
            };
            // Trailing-edge one-shot: merge high-rate messages to the latest point, without delaying the leading edge.
            _mouseMoveTimer.Interval = HoverMoveFrameGate.FrameIntervalMilliseconds;
            _mouseMoveTimer.Tick += delegate
            {
                _mouseMoveTimer.Stop();
                if (_inSizeMove || IsDisposed) return;
                Point latest;
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (!_hoverMoveGate.TryFlush(now, out latest))
                {
                    if (_hoverMoveGate.HasPending)
                    {
                        _mouseMoveTimer.Interval = _hoverMoveGate.RemainingMilliseconds(now);
                        _mouseMoveTimer.Start();
                    }
                    return;
                }
                ProcessMouseMove(_mouse, latest);
            };

        }

        /// <summary>
        /// 1 秒刷新入口。只做三件事:采样心跳、读一次数据版本、按脏标记决定是否重绘。
        /// 没有任何「无条件 ClearHoverCache + Invalidate」路径。
        /// </summary>
        private void RefreshFromTimer()
        {
            if (_inSizeMove || !Visible || WindowState == FormWindowState.Minimized) return;
            HeartbeatMotion();          // 释键/恢复窗口后 1 s 内解除全局暂停,从原进度续接
            if (_medalHall)
            {
                RequestMedalData(false);
                Invalidate(DashboardLiveRegions.Clock(ClientSize.Width, ClientSize.Height, _s, ResidentArt.Active));
                return;
            }
            if (_tab == TabId.Text && _textPageMode == 1) RequestHanziData(false);
            if (_tab == TabId.Keys && _keySubview == 1 && _batterySeen != PeripheralBattery.Revision)
            {
                RefreshBatterySnapshot();
                Invalidate();
            }

            DateTime now = DateTime.Now;
            long revision = StatsRevision.Value;
            int second = now.Second;
            DashboardRefreshMode mode = DashboardRefreshPlanner.Decide(
                revision, _seenDataRevision, second, _seenRefreshSecond,
                _tab == TabId.Overview, _detailVisual != null, _detailLive, _refreshPhase);
            _seenDataRevision = revision;
            _seenRefreshSecond = second;
            _refreshPhase++;
            ApplyRefreshMode(mode);
            if (IsTimelineView && mode != DashboardRefreshMode.None
                && mode != DashboardRefreshMode.Full)
                InvalidateInsightLiveRegions();
        }

        /// <summary>执行刷新决策。局部模式保留场景缓存,只有 Full 才销毁底板。</summary>
        private void ApplyRefreshMode(DashboardRefreshMode mode)
        {
            if (mode == DashboardRefreshMode.None) return;
            if (mode == DashboardRefreshMode.Full)
            {
                PrepareActivePage(false);
                ClearHoverCache();
                _sceneCacheValid = false;
                System.Threading.Interlocked.Increment(ref _fullRefreshCount);
                Invalidate();
                return;
            }

            Rectangle region;
            switch (mode)
            {
                case DashboardRefreshMode.DetailOnly:
                    if (_detailVisual == null) return;
                    _detailCacheAt = DateTime.MinValue;
                    region = DashboardLiveRegions.DetailCard(ClientSize.Width, ClientSize.Height, _s);
                    break;
                case DashboardRefreshMode.OverviewLive:
                    region = DashboardLiveRegions.OverviewLive(ClientSize.Width, ClientSize.Height, _s);
                    break;
                case DashboardRefreshMode.FooterLive:
                    region = DashboardLiveRegions.Footer(ClientSize.Width, ClientSize.Height, _s);
                    break;
                default:
                    region = DashboardLiveRegions.Clock(ClientSize.Width, ClientSize.Height, _s, ResidentArt.Active);
                    break;
            }
            System.Threading.Interlocked.Increment(ref _localRefreshCount);
            // 局部 Invalidate:绝不触碰 _sceneCacheValid,也不清悬停缓存。
            Invalidate(region);
        }

        private float S(float v) { return v * _s; }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // 正常入口在 Show 前已准备完毕;同时兼容直接 Show/Visible=true 和离屏预览。
            if (!_showPrepared) PrepareForShow(Screen.FromPoint(Cursor.Position));
            else if (!_sceneCacheValid) PrepareSceneForShow();
        }

        private void EnsureDashboardLoaded()
        {
            if (_dashboardLoaded) return;
            _dashboardLoaded = true;
            _timer.Start();
            // 「每日首次打开面板」:把昨天的日报生成并落盘。一天只做一次,记在数据文件里。
            TryGenerateDailyReport();
            CustomThemeStore.EnsureLoaded();
            IconPack.EnsureLoaded();
            IconPack.Changed += OnIconPackChanged;
            RequestCustomComposite();
        }

        /// <summary>
        /// MinimumSize 一律按「当前显示器工作区」封顶。
        /// 150%/175% 的 1080p 笔记本上,基准画布的物理最小高(1086/1267)超过工作区(约 1040),
        /// 不夹紧就会把窗口顶出屏幕底边,ClientSize 反而永远小于最小高。
        /// </summary>
        private void UpdateMinSize()
        {
            Size work = Size.Empty;
            try
            {
                Screen screen = Screen.FromControl(this);
                if (screen != null) work = screen.WorkingArea.Size;
            }
            catch { }
            try { MinimumSize = LayoutFrame.MinClientSize(_dpiScale, work); } catch { }
        }

        /// <summary>
        /// 有效绘制倍率 = max(DPI 比例, min(窗口宽/1072, 窗口高/724, 上限))。
        /// 取宽高较小者,画布就永远不会小于基准版式;窗口尺寸只参与放大,最小尺寸仍按
        /// DPI 比例算,否则窗口越大最小尺寸越大,用户再也缩不回去。
        /// </summary>
        private float WindowScale()
        {
            float dpi = LayoutFrame.Sanitize(_dpiScale);
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return dpi;
            float bySize = Math.Min(ClientSize.Width / (float)LayoutFrame.BaseW,
                ClientSize.Height / (float)LayoutFrame.BaseH);
            return LayoutFrame.Clamp(Math.Max(dpi, Math.Min(bySize, WindowScaleCap)), 1f, 4f);
        }

        /// <summary>窗口尺寸变化后重新推导有效倍率;缓存失效与重绘仍由调用方负责。</summary>
        private void SyncScaleToWindow()
        {
            float next = WindowScale();
            if (Math.Abs(next - _s) <= 0.001f) return;
            _s = next;
            if (_keyboardPlate != null) { _keyboardPlate.Dispose(); _keyboardPlate = null; }
            _keyboardPlateStamp = null;
            _sceneCacheValid = false;
        }

        /// <summary>
        /// 统一接管缩放倍率变化:_s、最小尺寸、字体、窗口区域与重绘一次到位。
        /// rescaleBounds 为真时按新旧倍率之比缩放客户区,保持「逻辑尺寸不变」——
        /// 效果等同于系统在 WM_DPICHANGED 里给出的建议矩形。
        /// </summary>
        private void ApplyScale(float next, bool rescaleBounds)
        {
            float clamped = LayoutFrame.Clamp(next, 1f, 4f);
            float previous = LayoutFrame.Sanitize(_dpiScale);
            bool changed = Math.Abs(clamped - previous) > 0.001f;
            _dpiScale = clamped;
            UpdateMinSize();
            if (changed)
            {
                RebuildFonts();
                if (rescaleBounds)
                {
                    try
                    {
                        if (ClientSize.Width > 0 && ClientSize.Height > 0)
                        {
                            Size work = Size.Empty;
                            Screen screen = Screen.FromControl(this);
                            if (screen != null) work = screen.WorkingArea.Size;
                            Size min = LayoutFrame.MinClientSize(clamped, work);
                            int w = (int)Math.Round(ClientSize.Width * clamped / previous);
                            int h = (int)Math.Round(ClientSize.Height * clamped / previous);
                            if (w < min.Width) w = min.Width;
                            if (h < min.Height) h = min.Height;
                            if (work.Width > 0 && w > work.Width) w = work.Width;
                            if (work.Height > 0 && h > work.Height) h = work.Height;
                            _fittingScreen = true;
                            try { ClientSize = new Size(Math.Max(1, w), Math.Max(1, h)); }
                            catch { }
                            finally { _fittingScreen = false; }
                        }
                    }
                    catch { }
                }
            }
            SyncScaleToWindow();
            ApplyWindowRegion();
            RequestCustomComposite();
            _sceneCacheValid = false;
            LayoutHealthHosts();
            RebuildSceneCacheSynchronously();
            Invalidate();
        }

        /// <summary>
        /// 按窗口「现在真正所在的显示器」采样 DPI;与 _dpiScale 不一致时立刻同步。
        /// 覆盖系统不补发 WM_DPICHANGED 的路径:程序自己跨屏摆位、拖动结束、首次显示。
        /// </summary>
        private void SyncDpiToCurrentScreen(bool rescaleBounds)
        {
            float next = _dpiScale;
            try
            {
                uint dpi = GetDpiForWindow(Handle);
                if (dpi > 0) next = Math.Max(1f, dpi / 96f);
            }
            catch (EntryPointNotFoundException)
            {
                Screen screen = Screen.FromControl(this);
                if (screen != null) next = ReadScreenScale(screen.WorkingArea);
            }
            if (next <= 0f || float.IsNaN(next)) next = _dpiScale;
            // A drag with no DPI change should not rebuild fonts, Region or the scene.
            if (Math.Abs(next - _dpiScale) > 0.001f) ApplyScale(next, rescaleBounds);
            try { _lastScreen = Screen.FromControl(this); } catch { }
        }

        /// <summary>上屏后只做非几何预热;边界、DPI 与首帧均已在隐藏状态确定。</summary>
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ScheduleIdleWarmup();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _showPrepared = false;
            _sceneCacheValid = false;
        }

        protected override void SetVisibleCore(bool value)
        {
            if (value && !Visible && !_preparingShow)
            {
                if (!_showPrepared) PrepareForShow(Screen.FromPoint(Cursor.Position));
                else if (!_sceneCacheValid) PrepareSceneForShow();
            }
            if (!value)
            {
                _showPrepared = false;
                _presentPreparedScene = false;
            }
            base.SetVisibleCore(value);
        }

        // ---------------------------------------------------------------- 空闲预热(3.0 性能)
        private Timer _warmTimer;
        private int _warmStep;

        /// <summary>
        /// 首次显示 400ms 后,按 60ms 一步静默预热四个高成本快照:Rime 文本解析、
        /// 按键排行区间快照、总览分布排行、应用图标提取 —— 切页时就不会再撞上 60–73ms 的首次尖峰。
        ///
        /// 这里刻意走「UI 线程分步预热」而不是 ThreadPool 后台线程:这些计算都要遍历
        /// Store.History(Dictionary),而写入发生在钩子线程,跨线程并发读写 Dictionary
        /// 可能抛异常甚至损坏内部结构。分步预热的代价只是 4 个 60ms 间隔的空闲帧,
        /// 换来的是零线程安全风险。
        /// </summary>
        private void ScheduleIdleWarmup()
        {
            if (_inSizeMove || _warmTimer != null) return;
            _warmTimer = new Timer();
            _warmTimer.Interval = 400;
            _warmTimer.Tick += delegate
            {
                if (!Visible) { _warmTimer.Stop(); return; }
                if (_inSizeMove) return;
                _warmTimer.Interval = 60;
                try
                {
                    switch (_warmStep)
                    {
                        case 0:
                            if (_tab == TabId.Text && _textPageMode == 1) { RequestHanziData(false); break; }
                            EnsureTextData();
                            _rimeProbe = _rimeStats != null && !_rimeStats.Missing ? 1 : 0;
                            break;                                                               // 字符内容:Rime 日志解析
                        case 1: CachedRangeRanking(KeyRangeDays(), false); break;               // 按键排行
                        case 2: CachedKeyRanking(0, DateTime.MinValue); break;                  // 总览分布
                        case 3: WarmAppIcons(); break;                                          // 应用统计:图标
                        default: _warmTimer.Stop(); return;
                    }
                }
                catch { }
                _warmStep++;
            };
            _warmTimer.Start();
        }

        /// <summary>把历史里出现过的进程图标提前抽到内存字典,绘制路径上不再读盘。</summary>
        private void WarmAppIcons()
        {
            System.Collections.Generic.HashSet<string> seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DayRecord day in Store.SnapshotHistory())
            {
                if (day == null || day.Apps == null) continue;
                foreach (AppUsage usage in day.Apps.Values)
                {
                    if (usage == null || string.IsNullOrEmpty(usage.ProcessPath)) continue;
                    if (!seen.Add(usage.ProcessPath)) continue;
                    AppIcon(usage.ProcessPath);
                    if (seen.Count >= 40) return;
                }
            }
        }

        /// <summary>
        /// 3.1:只把窗口位置夹回当前显示器的工作区,**不再改写尺寸** ——
        /// 尺寸由用户拖动与最大化决定,布局自己会按 ClientSize 重算。
        /// </summary>
        private void FitToCurrentScreen()
        {
            if (_inSizeMove || _fittingScreen || !IsHandleCreated) return;
            Screen screen = Screen.FromControl(this);
            if (screen == null) return;
            Rectangle work = screen.WorkingArea;
            if (work.Width < 200 || work.Height < 200) return;
            _lastScreen = screen;
            Size min = LayoutFrame.MinClientSize(_dpiScale, work.Size);
            if (MinimumSize != min) MinimumSize = min;
            if (_maximized) { SyncScaleToWindow(); return; }
            if (Width < min.Width || Height < min.Height)
            {
                _fittingScreen = true;
                try { ClientSize = min; } catch { } finally { _fittingScreen = false; }
                SyncScaleToWindow();
                return;
            }
            // 从 4K/2K 屏换到小屏后,窗口可能比新工作区还大;先夹尺寸,再夹位置。
            if (Width > work.Width || Height > work.Height)
            {
                _fittingScreen = true;
                try
                {
                    ClientSize = new Size(
                        Math.Max(min.Width, Math.Min(ClientSize.Width, work.Width)),
                        Math.Max(min.Height, Math.Min(ClientSize.Height, work.Height)));
                }
                catch { }
                finally { _fittingScreen = false; }
            }
            if (Right > work.Right || Bottom > work.Bottom || Left < work.Left || Top < work.Top)
            {
                _fittingScreen = true;
                try
                {
                    int x = Math.Max(work.Left, Math.Min(Location.X, work.Right - Width));
                    int y = Math.Max(work.Top, Math.Min(Location.Y, work.Bottom - Height));
                    if (x != Location.X || y != Location.Y) Location = new Point(x, y);
                }
                catch { }
                finally { _fittingScreen = false; }
                ApplyWindowRegion();
            }
            SyncScaleToWindow();
        }

        private void ApplyWindowRegion()
        {
            try
            {
                // 自绘最大化、原生 Aero 最大化及整屏窗口都使用矩形裁剪。
                Screen screen = Screen.FromControl(this);
                bool rectangular = _maximized || WindowState == FormWindowState.Maximized
                    || (screen != null && Bounds == screen.Bounds);
                if (rectangular)
                {
                    if (Region != null) Region = null;
                    _regionKnown = true;
                    _regionClientSize = ClientSize;
                    _regionScale = _s;
                    _regionWasRectangular = true;
                    return;
                }
                if (_regionKnown && !_regionWasRectangular && Region != null && _regionClientSize == ClientSize
                    && Math.Abs(_regionScale - _s) < 0.001f) return;
                using (GraphicsPath p = UiPrimitives.RoundedRect(0f, 0f, ClientSize.Width, ClientSize.Height, 14f * _s))
                    Region = new Region(p);
                _regionKnown = true;
                _regionClientSize = ClientSize;
                _regionScale = _s;
                _regionWasRectangular = false;
            }
            catch { }
        }

        private void OpenDetail(Control visual, string title, bool live = false, int contentHeight = 0)
        {
            if (_detailVisual != null) _detailVisual.Dispose();
            if (_detailCache != null) { _detailCache.Dispose(); _detailCache = null; }
            _detailVisual = visual;
            _detailTitle = title ?? "";
            _detailLive = live;
            _detailContentHeight = contentHeight;
            _detailCacheAt = DateTime.MinValue;
            Invalidate();
        }

        private void CloseDetail()
        {
            if (_detailVisual != null) { _detailVisual.Dispose(); _detailVisual = null; }
            if (_detailCache != null) { _detailCache.Dispose(); _detailCache = null; }
            _detailLive = false;
            _detailContentHeight = 0;
            Invalidate();
        }

        private void OpenTrendDistribution()
        {
            // 分布口径只含完整日(RangeRules.TryNormalize 会把 end=今天 截到昨天),
            // 所以标题必须用同一个 CompleteEnd,否则会出现「标题写到 11.15、内容只有 11.14」。
            DateTime end = RangeRules.CompleteEnd(DateTime.Today);
            StatsDateRange trendBounds = StatsTimeRangeResolver.Resolve(StatsRangeAt(_trendRange), DateTime.Today);
            DateTime start = trendBounds.StartInclusive;
            if (end < start) end = start;      // 今天刚过零点时还没有完整日,退化成单日窗口
            OpenDetail(new DistributionReportVisual(start, end), "分布 · " + start.ToString("MM.dd") + "–" + end.ToString("MM.dd"), false, 430);
        }

        private void OpenHoldTrend()
        {
            StatsDateRange bounds = StatsTimeRangeResolver.Resolve(KeyStatsRangeAt(_keyRange), DateTime.Today);
            DateTime end = bounds.LastInclusive, start = bounds.StartInclusive;
            OpenDetail(new HoldTrendVisual(start, end), "按住时长趋势", false, 400);
        }

        private void OpenMouseAction()
        {
            if (_detailVisual != null) CloseDetail();
            _tab = TabId.Heat;
            _clickActionView = true;
            _clickRange = 0;
            _mouseActionCache = null;
            _mouseActionRange = -1;
            _hover = -1;
            Invalidate();
        }

        private void OpenOverviewDetail(int tile)
        {
            if (tile == 7) { OpenDetail(new ReportVisual(DateTime.Today, 4), "实时状态", true, 560); return; }
            if (tile == 3) { OpenMouseAction(); return; }
            if (tile == 5) { SetStatus("连续使用段请在「使用洞察 → 会话时间轴」查看"); return; }
            OpenDetail(new ReportVisual(DateTime.Today, 0), "输入画像 · 今日", false, 500);
        }

        private void PaintDetailOverlay(Graphics g)
        {
            if (_detailVisual == null) return;
            RectangleF card = new RectangleF(Cx, 94, Cw, 558);
            using (SolidBrush scrim = new SolidBrush(Color.FromArgb(110, Cbg)))
                g.FillRectangle(scrim, 0, 0, BW, BH);
            PaintCard(g, card.X, card.Y, card.Width, card.Height, _detailTitle);
            AppChip(g, 900, card.Right - 72, card.Y + 10, 58, "关闭", false);
            RectangleF area = new RectangleF(card.X + 16, card.Y + 42, card.Width - 32, card.Height - 56);
            float pixelScale = Math.Max(1f, _s);
            float designHeight = _detailContentHeight > 0 ? _detailContentHeight : area.Height;
            float fit = Math.Min(1f, area.Height / Math.Max(1f, designHeight));
            float renderScale = pixelScale * fit;
            int cw = Math.Max(1, (int)Math.Round(area.Width * pixelScale));
            int ch = Math.Max(1, (int)Math.Round(designHeight * renderScale));
            bool stale = _detailCache == null || _detailCache.Width != cw || _detailCache.Height != ch
                || (_detailLive && (DateTime.UtcNow - _detailCacheAt).TotalMilliseconds > 1200);
            if (stale)
            {
                if (_detailCache != null) _detailCache.Dispose();
                _detailCache = new Bitmap(cw, ch, PixelFormat.Format32bppPArgb);
                _detailVisual.Size = new Size(Math.Max(1, (int)Math.Round(area.Width / fit * renderScale)), ch);
                using (Graphics scratch = Graphics.FromImage(_detailCache))
                {
                    scratch.Clear(Color.FromArgb(255, Ccard));
                    scratch.SmoothingMode = SmoothingMode.AntiAlias;
                    scratch.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                    RenderDetailVisual(_detailVisual, scratch, renderScale);
                }
                _detailCacheAt = DateTime.UtcNow;
            }
            float drawHeight = designHeight * fit;
            RectangleF drawn = new RectangleF(area.X, area.Y + Math.Max(0, (area.Height - drawHeight) / 2), area.Width, drawHeight);
            GraphicsState imageState = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(_detailCache, drawn);
            g.Restore(imageState);
        }

        private static void RenderDetailVisual(Control visual, Graphics g, float scale)
        {
            ReportVisual report = visual as ReportVisual;
            if (report != null) { report.RenderTo(g, scale); return; }
            CrossReportVisual cross = visual as CrossReportVisual;
            if (cross != null) { cross.RenderTo(g, scale); return; }
            DistributionReportVisual distribution = visual as DistributionReportVisual;
            if (distribution != null) { distribution.RenderTo(g, scale); return; }
            HoldTrendVisual hold = visual as HoldTrendVisual;
            if (hold != null) { hold.RenderTo(g, scale); return; }
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            if (_inSizeMove || _handlingDpiChange || _fittingScreen || !IsHandleCreated) return;
            Screen screen = Screen.FromControl(this);
            // 同一显示器上像素级移动无需重夹工作区,更不能重复设置 Region。
            if (_lastScreen != null && screen != null && screen.DeviceName == _lastScreen.DeviceName) return;
            FitToCurrentScreen();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (HandleMedalKey(e)) { e.Handled = e.SuppressKeyPress = true; return; }
            if (!_medalHall && HandleHanziKey(e)) { e.Handled = e.SuppressKeyPress = true; return; }
            if (e.KeyCode == Keys.Escape
                && (_healthEditHost != null || _healthInfoHost != null || _healthResetTarget != 0))
            {
                CloseHealthPanels(false);
                ActiveControl = null;
                Focus();
                Invalidate();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (HealthEditorHasFocus())
            {
                if (e.KeyCode == Keys.Escape)
                {
                    CloseHealthPanels(false);
                    ActiveControl = null;
                    Focus();
                    Invalidate();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                return;
            }
            ClearHoverCache();
            // Phase 2:Esc 先取消持久选择，再轮到心流游标/返回上一层。
            if (IsTimelineView && e.KeyCode == Keys.Escape && _rhythmSelection.HasValue)
            {
                ClearRhythmSelection();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            // 轨道复合焦点：左右方向键遍历区间，不把每个短区间拆成 Tab 点。
            if (IsTimelineView && RhythmTrackHasFocus()
                && (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right))
            {
                MoveRhythmSelection(e.KeyCode == Keys.Right ? 1 : -1);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            // 24h / 矩阵 / 日历：复合焦点 + 方向键遍历，不登记每个格子为 Tab 点。
            if (RhythmSubviewHasFocus()
                && (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right
                    || e.KeyCode == Keys.Up || e.KeyCode == Keys.Down))
            {
                int dx = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : 0;
                int dy = e.KeyCode == Keys.Up ? -1 : e.KeyCode == Keys.Down ? 1 : 0;
                MoveRhythmSubviewFocus(dx, dy);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            // 时光机键盘导航:三重门控缺一不可,否则原样放行给切页 / Tab / Esc 关闭。
            if (IsTimelineView && _timelineDrag.HasCursor)
            {
                bool shift = (e.Modifiers & Keys.Shift) == Keys.Shift;
                if (e.KeyCode == Keys.Left)
                {
                    if (_timelineDrag.Step(shift ? -TimelineDrag.FastStepSeconds : -TimelineDrag.StepSeconds))
                        SyncRhythmFlowCursorFromDrag();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }
                if (e.KeyCode == Keys.Right)
                {
                    if (_timelineDrag.Step(shift ? TimelineDrag.FastStepSeconds : TimelineDrag.StepSeconds))
                        SyncRhythmFlowCursorFromDrag();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }
                if (e.KeyCode == Keys.Escape)
                {
                    if (_timelineDrag.ClearCursor())
                    {
                        _flowCursorInterval = null;
                        Invalidate();
                    }
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }
            }
            // 1.8.0:Esc / Backspace 先返回上一层(下钻),没有上一层时才关闭面板。
            if (e.KeyCode == Keys.Escape) { if (_detailVisual != null) { CloseDetail(); return; } if (PopCrumb()) return; Close(); return; }
            if (e.KeyCode == Keys.Back) { PopCrumb(); return; }
            // 1.8.0:Tab / Shift+Tab 在本页的 chip 之间移动,Enter / 空格激活。
            if (e.KeyCode == Keys.Tab)
            {
                int count = Math.Min(_chips.Count, _chipIds.Count);
                if (count == 0) return;
                _chipFocus = e.Shift ? (_chipFocus <= 0 ? count - 1 : _chipFocus - 1) : (_chipFocus + 1) % count;
                _chipFocusId = _chipIds[_chipFocus];
                Invalidate();
                e.Handled = true; e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                if (ActivateFocusedChip()) { e.Handled = true; e.SuppressKeyPress = true; }
                return;
            }
            // 1.8.0:左右方向键翻页。3.5:沿 8 项侧栏顺序循环,Insights 别名按 Hours 的位置计算。
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
            {
                int next = NavIndexOf(_tab) + (e.KeyCode == Keys.Right ? 1 : -1);
                if (next < 0) next = NavOrder.Length - 1;
                if (next >= NavOrder.Length) next = 0;
                NavigateTo(NavOrder[next], -1);
                e.Handled = true; e.SuppressKeyPress = true;
                return;
            }
            // 1.8.0:Ctrl+C 复制悬停明细(没有悬停就复制本页提示)。
            if (e.Control && e.KeyCode == Keys.C) { CopyText(); e.Handled = true; e.SuppressKeyPress = true; return; }
            // 数字键保留历史键位:3 与 6 都进入「时间洞察」,6 直接打开活跃日历;切页统一走 NavigateTo。
            if (e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D9)
            {
                int view;
                TabId target = TabForDigit(e.KeyCode - Keys.D0, out view);
                NavigateTo(target, view);
            }
        }

        /// <summary>数字键 1–9 → 页面。6 是历史「使用洞察」键位,落到时间洞察的活跃日历。</summary>
        private static TabId TabForDigit(int digit, out int rhythmView)
        {
            rhythmView = -1;
            switch (digit)
            {
                case 1: return TabId.Overview;
                case 2: return TabId.Trend;
                case 3: return TabId.Hours;
                case 4: return TabId.Keys;
                case 5: return TabId.Apps;
                case 6: rhythmView = RhythmViewCalendar; return TabId.Hours;
                case 7: return TabId.Text;
                case 8: return TabId.Day;
                default: return TabId.Heat;
            }
        }

        /// <summary>页面在 8 项侧栏里的位置;Insights 别名落在 Hours 的位置。</summary>
        private static int NavIndexOf(TabId tab)
        {
            tab = NormalizeTab(tab);
            for (int i = 0; i < NavOrder.Length; i++) if (NavOrder[i] == tab) return i;
            return 0;
        }

        /// <summary>
        /// 唯一的切页入口:侧栏点击、方向键、数字键、勋章馆返回都走这里,
        /// 保证悬停 / 焦点 / 面包屑 / 健康面板子窗口的清理与数据准备完全一致。
        /// rhythmView ≥ 0 时同时切换「时间洞察」的子视图。
        /// </summary>
        private void NavigateTo(TabId tab, int rhythmView)
        {
            HideHealthHosts(true);
            _keySubview = 0;
            _tab = NormalizeTab(tab);
            if (_tab == TabId.Hours && rhythmView >= 0) _hourView = Math.Min(RhythmViewCount - 1, rhythmView);
            if (_tab != TabId.Hours || rhythmView >= 0) ClearRhythmSelectionState();
            _hover = -1; _hoverDetail = ""; _chipFocus = -1; _hourlyMenuOpen = false;
            _selectedKeyName = ""; _crumb = ""; _distributionHoverSlice = -1;
            PrepareActivePage(true);
            Invalidate();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            DisposeMedalHall();
            DisposeHanziWall();
            PersistWindowLayout();   // 关窗前把尺寸与最大化状态记进 Store
            CustomThemeStore.CompositeReady -= OnCustomCompositeReady;
            IconPack.Changed -= OnIconPackChanged;
            if (_insightToolTip != null) { _insightToolTip.Dispose(); _insightToolTip = null; }
            DisposeSceneCache();
            _loadingTimer.Stop();_loadingTimer.Dispose();
            base.OnFormClosed(e);
            foreach(ContextMenuStrip menu in new[]{_keyboardMenu,_categoryMenu,_distributionMenu,_textRefreshMenu,_reportMenu})if(menu!=null)menu.Dispose();
            _timer.Stop();
            _timer.Dispose();
            _hoverPaintTimer.Stop();_hoverPaintTimer.Dispose();
            _mouseMoveTimer.Stop();_mouseMoveTimer.Dispose();
            if(_keyboardPlate!=null){_keyboardPlate.Dispose();_keyboardPlate=null;}
            if(_clickPlate!=null){_clickPlate.Dispose();_clickPlate=null;}
            if(_clickScreenMenu!=null){_clickScreenMenu.Dispose();_clickScreenMenu=null;}
            if(_healthDeviceMenu!=null){_healthDeviceMenu.Dispose();_healthDeviceMenu=null;}
            if(_healthActionMenu!=null){_healthActionMenu.Dispose();_healthActionMenu=null;}
            if (_healthEditHost != null && _healthEditHost.Visible) ApplyHealthEdit();
            DisposeHealthHosts();
            foreach (Font font in new Font[] { _fTitle, _fTab, _fH2, _fBody, _fSmall, _fAxis, _fNum, _fNum2, _fChip, _fKey, _fChar,
                _fHero, _fDevice, _fHealthLabel, _fHealthCount, _fHealthPill,
                _fInsightMetric, _fInsightMetricCompact, _fInsightUnit, _fInsightHeading, _fInsightBody, _fInsightSmall,
                _fInsightTime, _fInsightAxis })
                if (font != null) font.Dispose();
        }


        // ---------------------------------------------------------------- 弹性布局与窗口壳(3.1)

        /// <summary>
        /// 重建字体缓存。字号一律是「逻辑像素」,DPI 由 OnPaint 里唯一的 g.ScaleTransform(_s,_s) 承担。
        ///
        /// 3.0 修复:旧版在这里又乘了一次 _s,与 ScaleTransform 叠加成 _s² ——
        /// 150% 屏上正文实际是 12px→27px(应为 18px),比同卡片里不乘 _s 的标题还宽,
        /// 于是胶囊折行、文本被 … 截断、底部提示行被撑高的行距推到图表中间。
        /// 100% 屏上 _s²==_s 两个口径重合,所以问题只在副屏/高 DPI 屏暴露。
        /// 现在与 KeyboardHeatmap / ClickHeatmap / TextPanel 等内联字体完全同口径。
        /// </summary>
        private void RebuildFonts()
        {
            Font[] previous = new Font[] { _fTitle, _fTab, _fH2, _fBody, _fSmall, _fAxis, _fNum, _fNum2, _fChip, _fKey, _fKeySmall, _fKeyTiny,
                _fHero, _fDevice, _fHealthLabel, _fHealthCount, _fHealthPill, _fHeroNum, _fTileNum,
                _fInsightMetric, _fInsightMetricCompact, _fInsightUnit, _fInsightHeading, _fInsightBody, _fInsightSmall,
                _fInsightTime, _fInsightAxis };
            _fTitle = new Font("Microsoft YaHei UI", 25f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fTab = new Font("Microsoft YaHei UI", 14f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fH2 = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fBody = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fSmall = new Font("Microsoft YaHei UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fAxis = new Font("Segoe UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fNum = new Font("Segoe UI", 29f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fNum2 = new Font("Segoe UI", 19f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fChip = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fKey = new Font("Cascadia Mono", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fKeySmall = new Font("Cascadia Mono", 10f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fKeyTiny = new Font("Cascadia Mono", 8f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fHero = new Font("Segoe UI", 38f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fDevice = new Font("Microsoft YaHei UI", 18f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fHealthLabel = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fHealthCount = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fHealthPill = new Font("Microsoft YaHei UI", 10f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fHeroNum = new Font("Segoe UI", 44f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fTileNum = new Font("Segoe UI", 17f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fInsightMetric = new Font("Segoe UI", 28f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fInsightMetricCompact = new Font("Segoe UI", 24f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fInsightUnit = new Font("Microsoft YaHei UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fInsightHeading = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fInsightBody = new Font("Microsoft YaHei UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fInsightSmall = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fInsightTime = new Font("Consolas", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fInsightAxis = new Font("Segoe UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
            for (int i = 0; i < previous.Length; i++) if (previous[i] != null) previous[i].Dispose();
            if (_fChar != null) { _fChar.Dispose(); _fChar = null; }   // 字符页按需重建
        }

        /// <summary>调用方必须在 Show 前调用;直接 Show 的调用也由 SetVisibleCore 兜底。</summary>
        internal void PrepareForShow(Screen screen)
        {
            if (screen == null) screen = Screen.PrimaryScreen;
            Rectangle work = screen == null ? SystemInformation.WorkingArea : screen.WorkingArea;
            PrepareForShow(work, ReadScreenScale(work));
            _lastScreen = screen;
        }

        // 几何与渲染使用同一入口,允许回归测试注入高 DPI/负坐标工作区而不改系统设置。
        internal void PrepareForShow(Rectangle work, float scale)
        {
            if (Visible) throw new InvalidOperationException("Prepare the dashboard while hidden.");
            if (work.Width <= 0 || work.Height <= 0) throw new ArgumentOutOfRangeException("work");
            bool wasFitting = _fittingScreen;
            _showPrepared = false;
            _presentPreparedScene = false;
            _preparingShow = true;
            _fittingScreen = true;
            try
            {
                float previous = LayoutFrame.Sanitize(_dpiScale);
                float next = LayoutFrame.Clamp(LayoutFrame.Sanitize(scale), 1f, 4f);
                Rectangle restore = _maximized ? _restoreBounds
                    : WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                bool first = !_hasWindowPlacement;
                if (first) _maximized = Store.WindowMaximized;
                int width = first ? Store.WindowW : (int)Math.Round(restore.Width / previous);
                int height = first ? Store.WindowH : (int)Math.Round(restore.Height / previous);
                Size size = LayoutFrame.FitClientSize(
                    (int)Math.Round(Math.Max(0, width) * next),
                    (int)Math.Round(Math.Max(0, height) * next), next, work.Size);
                _dpiScale = next;
                StartPosition = FormStartPosition.Manual;
                // V3 是无边框工作区最大化(_maximized + Bounds),保持原语义且不触发
                // ShowWindow(SW_MAXIMIZE) 动画。最小化恢复也必须先在隐藏状态归一化。
                if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
                MinimumSize = LayoutFrame.MinClientSize(next, work.Size);
                bool center = first || !work.IntersectsWith(restore);
                int x = center ? work.Left + (work.Width - size.Width) / 2 : restore.X;
                int y = center ? work.Top + (work.Height - size.Height) / 2 : restore.Y;
                x = Math.Max(work.Left, Math.Min(x, work.Right - size.Width));
                y = Math.Max(work.Top, Math.Min(y, work.Bottom - size.Height));
                _restoreBounds = new Rectangle(new Point(x, y), size);
                Bounds = _maximized ? work : _restoreBounds;
                // 句柄在最终显示器/像素边界上创建,仍不可见;不等首个 WM_PAINT 才布局。
                if (!IsHandleCreated) CreateHandle();
                _hasWindowPlacement = true;
                SyncScaleToWindow();
                RebuildFonts();
                ApplyWindowRegion();
                LayoutHealthHosts();
                EnsureDashboardLoaded();
                PrepareActivePage(false);
                RequestCustomComposite();
                ClearHoverCache();
                _sceneCacheValid = false;  // 重开重绘,旧帧只在新帧完成前兜底。
                DisposeSceneBackBuffer();  // 隐藏期间的数据/页面可能已变,重开不用旧备用对象。
                PrepareSceneForShow();
                _showPrepared = true;
            }
            finally
            {
                _fittingScreen = wasFitting;
                _preparingShow = false;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
        [System.Runtime.InteropServices.DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        private static float ReadScreenScale(Rectangle work)
        {
            try
            {
                uint x, y;
                IntPtr monitor = MonitorFromPoint(new Point(work.Left + work.Width / 2, work.Top + work.Height / 2), 2);
                if (GetDpiForMonitor(monitor, 0, out x, out y) == 0 && x > 0) return x / 96f;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            // Windows 7 没有 per-monitor API,使用进程的系统 DPI。
            using (Graphics graphics = Graphics.FromHwnd(IntPtr.Zero)) return graphics.DpiX / 96f;
        }

        /// <summary>最大化 / 还原。铺满当前显示器工作区,最大化时圆角切成直角。</summary>
        private void ToggleMaximize()
        {
            _maximized = !_maximized;
            _fittingScreen = true;
            try
            {
                if (_maximized)
                {
                    _restoreBounds = Bounds;
                    ApplyWindowRegion(); // Clear the old rounded clip before the native size change.
                    Screen screen = Screen.FromControl(this);
                    Rectangle work = screen == null ? SystemInformation.WorkingArea : screen.WorkingArea;
                    Bounds = work;
                }
                else if (_restoreBounds.Width > 0 && _restoreBounds.Height > 0)
                {
                    Bounds = _restoreBounds;
                }
            }
            catch { }
            finally { _fittingScreen = false; }
            SyncScaleToWindow();
            ApplyWindowRegion();
            RebuildSceneCacheSynchronously();
            PersistWindowLayout();
            Invalidate();
        }

        /// <summary>把当前窗口宽高与最大化状态写回 Store(保存仍由调用方决定)。</summary>
        private void PersistWindowLayout()
        {
            try
            {
                if (!_maximized && ClientSize.Width > 0 && ClientSize.Height > 0)
                {
                    float s = LayoutFrame.Sanitize(_dpiScale);
                    Store.WindowW = (int)Math.Round(ClientSize.Width / s);
                    Store.WindowH = (int)Math.Round(ClientSize.Height / s);
                }
                Store.WindowMaximized = _maximized;
            }
            catch { }
        }

        private const int WM_DPICHANGED = 0x02E0;
        private const int WM_ENTERSIZEMOVE = 0x0231;
        private const int WM_EXITSIZEMOVE = 0x0232;
        private const int WM_DISPLAYCHANGE = 0x007E;
        private const int WM_NCHITTEST = 0x0084;
        private const int HTCAPTION_HIT = 0x0002;
        private const int HTCLIENT_HIT = 0x0001;
        private const int HTLEFT_HIT = 10, HTRIGHT_HIT = 11, HTTOP_HIT = 12, HTTOPLEFT_HIT = 13;
        private const int HTTOPRIGHT_HIT = 14, HTBOTTOM_HIT = 15, HTBOTTOMLEFT_HIT = 16, HTBOTTOMRIGHT_HIT = 17;
        private const int ResizeBorderPx = 6;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_ENTERSIZEMOVE)
            {
                BeginWindowSizeMove();
                base.WndProc(ref m);
                return;
            }
            if (m.Msg == WM_DPICHANGED)
            {
                OnDpiChangedMessage(ref m);
                return;
            }
            if (m.Msg == WM_EXITSIZEMOVE)
            {
                // 保持拖动锁直到 base 的原生消息处理也已完成。
                base.WndProc(ref m);
                EndWindowSizeMove();
                return;
            }
            if (m.Msg == WM_DISPLAYCHANGE)
            {
                // 拔插/改分辨率:下一次绘制会重新解析设备名;这里只清缓存并重夹窗口。
                base.WndProc(ref m);
                FitToCurrentScreen();
                InvalidateClickScreenCaches();
                Invalidate();
                return;
            }
            if (m.Msg == WM_NCHITTEST && !_maximized && WindowState != FormWindowState.Maximized)
            {
                base.WndProc(ref m);
                // 只在「本来会命中客户区」的地方改判,避免抢走子窗口/系统按钮。
                if ((int)m.Result == HTCLIENT_HIT && ClientSize.Width > 0 && ClientSize.Height > 0)
                {
                    long packed = m.LParam.ToInt64();
                    int screenX = unchecked((short)(packed & 0xFFFF));
                    int screenY = unchecked((short)((packed >> 16) & 0xFFFF));
                    Point p = PointToClient(new Point(screenX, screenY));
                    int border = Math.Max(4, (int)Math.Round(ResizeBorderPx * LayoutFrame.Sanitize(_s)));
                    bool left = p.X < border;
                    bool right = p.X >= ClientSize.Width - border;
                    bool top = p.Y < border;
                    bool bottom = p.Y >= ClientSize.Height - border;
                    if (top && left) m.Result = (IntPtr)HTTOPLEFT_HIT;
                    else if (top && right) m.Result = (IntPtr)HTTOPRIGHT_HIT;
                    else if (bottom && left) m.Result = (IntPtr)HTBOTTOMLEFT_HIT;
                    else if (bottom && right) m.Result = (IntPtr)HTBOTTOMRIGHT_HIT;
                    else if (left) m.Result = (IntPtr)HTLEFT_HIT;
                    else if (right) m.Result = (IntPtr)HTRIGHT_HIT;
                    else if (top) m.Result = (IntPtr)HTTOP_HIT;
                    else if (bottom) m.Result = (IntPtr)HTBOTTOM_HIT;
                }
                return;
            }
            base.WndProc(ref m);
        }

        private void BeginWindowSizeMove()
        {
            if (_inSizeMove) return;
            _inSizeMove = true;
            _dpiChangedDuringSizeMove = false;
            _timerWasRunningBeforeSizeMove = _timer.Enabled;
            _hoverTimerWasRunningBeforeSizeMove = _hoverPaintTimer.Enabled;
            _loadingTimerWasRunningBeforeSizeMove = _loadingTimer.Enabled;
            _warmTimerWasRunningBeforeSizeMove = _warmTimer != null && _warmTimer.Enabled;
            _mouseTimerWasRunningBeforeSizeMove = _mouseMoveTimer.Enabled;
            _timer.Stop();
            _hoverPaintTimer.Stop();
            _loadingTimer.Stop();
            _mouseMoveTimer.Stop();
            if (_warmTimer != null) _warmTimer.Stop();
            ClearHoverCache();
        }

        private void EndWindowSizeMove()
        {
            if (!_inSizeMove) return;
            try
            {
                // 已有 WM_DPICHANGED 时保留系统的 DPI 和 RECT,不要再用 HDC 的
                // 系统 DPI 覆盖它。兼容路径只更新缩放,不对系统最终 Bounds 二次缩放。
                if (!_dpiChangedDuringSizeMove) SyncDpiToCurrentScreen(false);
                ApplyWindowRegion();
                RequestCustomComposite();
                LayoutHealthHosts();
                RebuildSceneCacheSynchronously();
                PersistWindowLayout();
            }
            finally
            {
                _inSizeMove = false;
                if (_timerWasRunningBeforeSizeMove) _timer.Start();
                if (_hoverTimerWasRunningBeforeSizeMove) _hoverPaintTimer.Start();
                if (_loadingTimerWasRunningBeforeSizeMove) _loadingTimer.Start();
                if (_mouseTimerWasRunningBeforeSizeMove) _mouseMoveTimer.Start();
                if (_warmTimerWasRunningBeforeSizeMove && _warmTimer != null) _warmTimer.Start();
                else if (_warmTimer == null && Visible) ScheduleIdleWarmup();
                Invalidate();
            }
        }

        /// <summary>
        /// WM_DPICHANGED:重采样缩放到新显示器,重建字体,并采用系统建议的矩形。
        /// 不调用 base 处理,避免与我们的 _s 语义重复缩放。
        /// </summary>
        private void OnDpiChangedMessage(ref Message m)
        {
            // 显示准备持有最终工作区,搬屏过程的建议矩形不能覆盖它。
            if (_preparingShow) { m.Result = IntPtr.Zero; return; }
            float next = _dpiScale;
            try
            {
                int dpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                if (dpi > 0) next = Math.Max(1f, dpi / 96f);
            }
            catch { }
            Rectangle suggested = Bounds;
            try
            {
                if (m.LParam != IntPtr.Zero)
                {
                    DpiRect rect = (DpiRect)System.Runtime.InteropServices.Marshal.PtrToStructure(
                        m.LParam, typeof(DpiRect));
                    Rectangle rectangle = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
                    if (rectangle.Width > 0 && rectangle.Height > 0) suggested = rectangle;
                }
            }
            catch { }
            bool wasFitting = _fittingScreen;
            _handlingDpiChange = _fittingScreen = true;
            if (_inSizeMove) _dpiChangedDuringSizeMove = true;
            try
            {
                // 清掉旧屏最小尺寸约束后直接采纳建议矩形。OnMove / OnResize 在
                // 此批处理中只置脏,不会夹回旧工作区或重建中间尺寸的位图。
                MinimumSize = Size.Empty;
                float scale = LayoutFrame.Clamp(next, 1f, 4f);
                _dpiScale = scale;
                RebuildFonts();
                // Form.Bounds on a native maximized window can update only RestoreBounds.
                // SetWindowPos applies the system's physical RECT to the current HWND too.
                if (!IsHandleCreated || !SetWindowPos(Handle, IntPtr.Zero, suggested.Left, suggested.Top,
                    suggested.Width, suggested.Height, 0x0014)) // SWP_NOZORDER | SWP_NOACTIVATE
                    Bounds = suggested;
                Screen screen = Screen.FromRectangle(suggested);
                _lastScreen = screen;
                Size minimum = LayoutFrame.MinClientSize(scale, screen == null ? suggested.Size : screen.WorkingArea.Size);
                MinimumSize = new Size(Math.Min(minimum.Width, suggested.Width), Math.Min(minimum.Height, suggested.Height));
                SyncScaleToWindow();
            }
            finally
            {
                _handlingDpiChange = false;
                _fittingScreen = wasFitting;
            }
            _sceneCacheValid = false;
            _presentPreparedScene = false;
            ClearHoverCache();
            ApplyWindowRegion();
            RequestCustomComposite();
            LayoutHealthHosts();
            RebuildSceneCacheSynchronously();
            if (!_inSizeMove && _hasWindowPlacement) PersistWindowLayout();
            Invalidate();
            m.Result = IntPtr.Zero;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct DpiRect
        {
            internal int Left, Top, Right, Bottom;
        }
        // ---------------------------------------------------------------- 拖动/关闭

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HTCAPTION = 0x2;

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            ClearHoverCache();
            if (e.Button == MouseButtons.Left)
            {
                PointF p = ToBase(e.Location);
                if (MedalLogoBounds.Contains(p)) return;
                if (BeginMedalScroll(ToContent(p))) return;
                if (_medalHall && p.Y > TabY) return;
                if (!_medalHall && BeginHanziScroll(ToContent(p))) return;
                // 时光机:只有「时间洞察 · 单日时间轴」且起手落在轨道内才捕获,
                // 其余情况一律放行给标题栏拖动与 chip 点击。
                if (!_medalHall && _tab == TabId.Hours)
                {
                    PointF c = ToContent(p);
                    if (IsTimelineView)
                    {
                        if (HandleRhythmSelectionClick(c)) return;
                        if (FlowTrackHit(c.X, c.Y)) { _timelineDrag.BeginDrag(c.X, c.Y); return; }
                    }
                }
                if (p.Y <= TabY && !Hit(_closeRect, p) && !Hit(_maxRect, p))   // 标题栏区域拖动(避开关闭按钮)
                {
                    ReleaseCapture();
                    SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
                }
                int pressedId;
                if (_chipLedger.TryHit(ToContent(p), out pressedId))
                { _pressing = true; _pressId = pressedId; _pressPoint = ToContent(p); Invalidate(); }
                for (int i = 0; i < _tabRects.Length; i++)
                    if (Hit(_tabRects[i], p)) { _pressedTab = i; Invalidate(); break; }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            ClearHoverCache();
            if (_pressing) { _pressing = false; _pressId = -1; _pressPoint = PointF.Empty; Invalidate(); }
            if (_pressedTab >= 0) { _pressedTab = -1; Invalidate(); }
            if (e.Button == MouseButtons.Left && _medalDragging)
            {
                _medalDragging = false; Capture = false; Invalidate(); return;
            }
            if (e.Button == MouseButtons.Left && _hanziDragging)
            {
                _hanziDragging = false; Capture = false; Invalidate(); return;
            }
            if (e.Button != MouseButtons.Left || !_timelineDrag.Active) return;
            PointF p = ToBase(e.Location);
            if (_timelineDrag.EndDrag(ToContent(p).X))
                SyncRhythmFlowCursorFromDrag();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ClearHoverCache();
            if (_medalHall)
            {
                _mouse = e.Location;
                if (_medalViewport.Contains(ToContent(e.Location))) ScrollMedals(_medalScroll - e.Delta / 120f * 100);
                return;
            }
            if (_tab == TabId.Text && _textPageMode == 1)
            {
                _mouse = e.Location;
                if (_hanziLayout != null && _hanziLayout.Viewport.Contains(ToContent(e.Location)))
                    ScrollHanzi(_hanziScroll - e.Delta / 120f * HanziWallLayout.RowPitch * 3);
                return;
            }
            if (_medalHall || _tab != TabId.Hours) return;
            PointF p = ToContent(ToBase(e.Location));
            if (IsTimelineView && FlowTrackHit(p.X, p.Y))
            {
                if (_timelineDrag.Wheel(e.Delta, p.X)) { _flowViewCustom = true; Invalidate(); }
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            ClearHoverCache();
            if (MedalLogoBounds.Contains(ToBase(e.Location))) return;
            if (IsTimelineView)
            {
                PointF dp = ToContent(ToBase(e.Location));
                if (FlowTrackHit(dp.X, dp.Y))
                {
                    if (_timelineDrag.ResetView()) { _flowViewCustom = false; _flowCursorInterval = null; Invalidate(); }
                    return;
                }
            }
            if (e.Button != MouseButtons.Left) return;
            PointF p = ToBase(e.Location);
            if (p.Y <= TabY && !Hit(_closeRect, p) && !Hit(_maxRect, p)) ToggleMaximize();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ClearHoverCache();
            _sceneCacheValid = false;
            _presentPreparedScene = false;
            // 键盘底板缓存只在艺术主题下存在;尺寸变化必须立刻失效,不能等下一帧
            // 用旧 plateBounds 的位图去贴新几何。
            if (_keyboardPlate != null) { _keyboardPlate.Dispose(); _keyboardPlate = null; }
            _keyboardPlateStamp = null;
            if (_fittingScreen) return;
            SyncScaleToWindow();
            ApplyWindowRegion();
            if (!_inSizeMove && _hasWindowPlacement) PersistWindowLayout();
            RequestCustomComposite();
            LayoutHealthHosts();
            RebuildSceneCacheSynchronously();
            Invalidate();
        }
        private PointF ToBase(Point p)
        {
            return new PointF(p.X / _s, p.Y / _s);
        }

        /// <summary>窗口像素 → 内容坐标(已扣掉 ContentX/Y 并完成 DPI 缩放)。</summary>
        private PointF ToContent(Point p)
        {
            return ToContent(p.X / _s, p.Y / _s);
        }

        /// <summary>画布单位(窗口坐标) → 内容坐标。调用方已完成 DPI 缩放。</summary>
        private PointF ToContent(PointF p)
        {
            return ToContent(p.X, p.Y);
        }

        private PointF ToContent(float x, float y)
        {
            return new PointF(x - ContentX, y - ContentY);
        }

        private RectangleF ToContent(RectangleF r)
        {
            return new RectangleF(r.X - ContentX, r.Y - ContentY, r.Width, r.Height);
        }

        /// <summary>当前鼠标位置的内容坐标。悬停/命中统一从这里取,不再手写减偏移。</summary>
        private PointF MouseContent()
        {
            return ToContent(ToBase(_mouse));
        }

        /// <summary>切页/定时器调用:数据准备只发生在绘制之外。</summary>
        private void PrepareActivePage(bool force)
        {
            if (_medalHall) { RequestMedalData(force); return; }
            if (_tab == TabId.Text) PrepareTextPage();
            else if (_tab == TabId.Day) PrepareDayPage();
            else if (IsTimelineView) PrepareFlowData(force);
        }

        private bool Hit(RectangleF r, PointF p) { return r.Contains(p); }

        // ---------------------------------------------------------------- 与统计报告互跳

        /// <summary>当前页对应的报告页。</summary>
        private int ReportTabForPage()
        {
            switch (_tab)
            {
                case TabId.Trend: return 3;      // 分布
                case TabId.Hours:                // 时间洞察:24h 分布 / 作息矩阵 → 分布;时间轴 / 日历 → 输入习惯
                    return _hourView == RhythmViewHours || _hourView == RhythmViewMatrix ? 3 : 0;
                case TabId.Keys: return 4;      // 按住时长趋势
                default: return 0;              // 总览 → 输入习惯
            }
        }
        /// <summary>当前页筛选对应的日期区间,带给报告作为自定义区间。</summary>
        private void CurrentRange(out DateTime start, out DateTime end)
        {
            end = DateTime.Today;
            StatsDateRange bounds;
            switch (_tab)
            {
                case TabId.Keys:
                    bounds = StatsTimeRangeResolver.Resolve(KeyStatsRangeAt(_keyRange), DateTime.Today);
                    start = bounds.StartInclusive; end = bounds.LastInclusive;
                    break;
                case TabId.Apps:
                    start = _appDays == 0 ? (StatsTimeRangeResolver.EarliestDetailDate() ?? DateTime.Today)
                        : _appDays == -1 ? StatsTimeRangeResolver.WeekStart(DateTime.Today)
                        : _appDays == -2 ? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1)
                        : DateTime.Today.AddDays(-(Math.Max(1, _appDays) - 1));
                    break;
                case TabId.Hours:
                    if (_hourView == RhythmViewTimeline) { start = end = _insightDay; break; }
                    StatsTimeRange range = _hourView == RhythmViewCalendar ? CalendarSpans[Math.Max(0, Math.Min(CalendarSpans.Length - 1, _calendarSpan))]
                        : _hourView == RhythmViewMatrix && _matrixMode == 1 ? StatsTimeRange.Rolling7Days
                        : StatsRangeAt(_hourRange);
                    bounds = StatsTimeRangeResolver.Resolve(range, DateTime.Today);
                    start = bounds.StartInclusive; end = bounds.LastInclusive;
                    break;
                case TabId.Trend:
                    if (_trendHourly) { start = end = _hourlyTrendDay; }
                    else
                    {
                        bounds = StatsTimeRangeResolver.Resolve(StatsRangeAt(_trendRange), DateTime.Today);
                        start = bounds.StartInclusive; end = bounds.LastInclusive;
                    }
                    break;
                default:
                    start = DateTime.Today;
                    break;
            }
        }
        private void OpenReport()
        {
            DateTime start, end;
            CurrentRange(out start, out end);
            using (StatisticsReport report = new StatisticsReport(end, ReportTabForPage(), start, end)) report.ShowDialog(this);
        }
        /// <summary>报告里点「在面板中查看」时调用:切到时间洞察的单日时间轴并定位到那一天。</summary>
        internal void FocusFromReport(DateTime day)
        {
            if (_medalHall) LeaveMedalHall();
            _insightDay = day.Date > DateTime.Today ? DateTime.Today : day.Date;
            NavigateTo(TabId.Hours, RhythmViewTimeline);
            Activate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            ClearHoverCache();
            if (e.Button != MouseButtons.Left) return;
            PointF p = ToBase(e.Location);
            if (Hit(_closeRect, p)) { Close(); return; }
            if (Hit(_maxRect, p)) { ToggleMaximize(); return; }
            if (MedalLogoBounds.Contains(p)) { ToggleMedalHall(); return; }
            if (_medalHall) { HandleMedalClick(p); return; }
            if (_hourlyMenuOpen)
            {
                bool menuHit = false;
                PointF menuPoint = ToContent(p);
                for (int i = 0; i < _chips.Count && i < _chipIds.Count; i++)
                    if (_chipIds[i] >= 326 && _chipIds[i] <= 333 && Hit(_chips[i], menuPoint)) { menuHit = true; break; }
                if (!menuHit) { _hourlyMenuOpen = false; Invalidate();
                    bool side = false;
                    foreach (RectangleF r in _tabRects) if (Hit(r, p)) { side = true; break; }
                    if (!side) return;
                }
            }
            if (_detailVisual != null)
            {
                PointF detailPoint = ToContent(p);
                for (int i = 0; i < _chips.Count && i < _chipIds.Count; i++)
                    if (_chipIds[i] == 900 && Hit(_chips[i], detailPoint)) { CloseDetail(); return; }
                bool sidebar = false;
                foreach (RectangleF r in _tabRects) if (Hit(r, p)) { sidebar = true; break; }
                if (sidebar) CloseDetail();
                else return;
            }

            if (Hit(_closeRect, p)) { Close(); return; }
            if (Hit(_maxRect, p)) { ToggleMaximize(); return; }
            if (HandleThemeClick(p)) { Invalidate(); return; }
            if (Hit(_exportRect, p)) { ExportCsv(); return; }
            PointF contentPoint = ToContent(p);
            // 分布卡:点圆环上的任一段 → 下钻到「按键排行」并高亮那个键。
            // 图例行走下面的 _chips 统一循环(它们登记成 350+i)。
            if (_tab == TabId.Overview && _overviewKeyboard)
            {
                int slice;
                if (HitDistributionRing(contentPoint, out slice)) { DrillIntoKeys(slice); return; }
            }
            // 总览「按键分布」卡上的 7 个胶囊不再在这里手写 if 链分发 —— 它们已经登记进 _chips,
            // 由下面的统一循环走 ApplyChip。这样 Tab / Enter 也能到达,且命中判断只有一处。
            if (_tab == TabId.Overview && Hit(_activityRect, contentPoint))
            { using (ActivitySettings dialog = new ActivitySettings()) dialog.ShowDialog(this); Invalidate(); return; }
            if (_tab == TabId.Overview && Hit(_sessionsRect, contentPoint))
            { using (SessionDetails dialog = new SessionDetails()) dialog.ShowDialog(this); return; }
            // 1.8.0:点总览的数字卡 → 打开对应报告页(今天)。
            if (_tab == TabId.Overview && e.Button == MouseButtons.Left)
            {
                for (int i = 0; i < _overviewTiles.Count; i++)
                {
                    if (!Hit(_overviewTiles[i], contentPoint)) continue;
                    OpenOverviewDetail(i);
                    return;
                }
            }
            for (int i = 0; i < _tabRects.Length; i++)
            {
                if (Hit(_tabRects[i], p)) { NavigateTo(NavOrder[i], -1); return; }
            }
            if (_tab == TabId.Apps && HandleAppClick(contentPoint)) return;
            if (_tab == TabId.Hours && HandleInsightClick(contentPoint)) { Invalidate(); return; }
            int hitChip;
            if (_chipLedger.TryHit(contentPoint, out hitChip))
            {
                ApplyChip(hitChip);
                RestartEntrance();          // 1.8.0:换筛选后图表重新入场
                StartSoftTransition();      // 3.0:内容柔光淡入,避免筛选切换生硬
                Invalidate();
                return;
            }
            if(_tab==TabId.Trend && !_trendHourly)
            {
                _mouse=e.Location;
                int index=ComputeHover();
                List<AnalysisPt> points=TrendPoints();
                if(index>=0 && index<points.Count)
                {
                    if(!points[index].HasData) { SetStatus(points[index].Day.ToString("MM-dd")+" 没有记录（应用或电脑未运行）"); return; }
                    OpenDetail(new ReportVisual(points[index].Day, 1), points[index].Day.ToString("MM-dd") + " 当日节奏", false, 300);
                }
            }
            // 1.8.0:在键盘热力图上点某个键即下钻到该键;点空白处返回全部按键。
            if(_tab==TabId.Keys && _keySubview == 0 && _keyView == 2 && e.Button==MouseButtons.Left)
            {
                PointF content=new PointF(e.X/_s-ContentX,e.Y/_s-ContentY);
                int scan;
                if(HitKeyboardKey(content,out scan)) { SelectKey(scan); PushCrumb(SelectedKeyLabel()); }
                else if(PopCrumb()) return;
            }
        }

        /// <summary>用默认浏览器打开一个链接(字符内容页的安装引导用)。打不开就静默,不弹错误框。</summary>
        private void OpenUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            try { System.Diagnostics.Process.Start(url); }
            catch (Exception) { SetStatus("无法打开浏览器：" + url); }
        }

        private void ApplyChip(int id)
        {
            if (_medalHall) { ApplyMedalChip(id); return; }
            // 时间洞察独立 id 空间,必须先于下面所有「id ≥ N」的区间分发认领。
            if (id >= RhythmChipFirst && id <= RhythmChipLast) { ApplyRhythmChip(id); return; }
            if (id == 45) { OpenReport(); return; }   // 在报告中查看(带当前筛选)
            if (id == 44) { OpenHoldTrend(); return; }
            if (id == 302) { OpenTrendDistribution(); return; }
            if (id == KeySubviewStatsChipId) { SetKeySubview(0); return; }
            if (id == KeySubviewHealthChipId) { SetKeySubview(1); return; }
            if (ApplyBatteryChip(id)) return;
            if (id == HealthKeyboardEditChipId) { ShowHealthEdit(false); return; }
            if (id == HealthKeyboardMenuChipId) { ShowHealthActionMenu(false); return; }
            if (id == HealthMouseEditChipId) { ShowHealthEdit(true); return; }
            if (id == HealthMouseMenuChipId) { ShowHealthActionMenu(true); return; }
            if (id == HealthResetCancelChipId) { _healthResetTarget = 0; Invalidate(); return; }
            if (id == HealthResetConfirmChipId) { PerformHealthReset(); return; }
            if (id == HealthDeviceChipBase) { SelectHealthKeyboard(""); return; }
            if (id >= HealthDeviceChipBase + 1 && id < HealthMoreChipId)
            {
                int device = id - HealthDeviceChipBase - 1;
                if (device >= 0 && _healthDevices != null && device < _healthDevices.Count)
                    SelectHealthKeyboard(_healthDevices[device].Id);
                return;
            }
            if (id == HealthMoreChipId) { ShowHealthDeviceMenu(false); return; }
            if (id == HealthMergeLegacyChipId) { MergeLegacyKeyboard(); return; }
            if (id == MouseHealthChipBase) { SelectHealthMouse(""); return; }
            if (id >= MouseHealthChipBase + 1 && id < MouseHealthMoreChipId)
            {
                int mouse = id - MouseHealthChipBase - 1;
                if (mouse >= 0 && _healthMice != null && mouse < _healthMice.Count)
                    SelectHealthMouse(_healthMice[mouse].Id);
                return;
            }
            if (id == MouseHealthMoreChipId) { ShowHealthDeviceMenu(true); return; }
            if (id == MouseHealthMergeChipId) { MergeLegacyMouse(); return; }
            if (id == ExportChipId) { ExportCsv(); return; }   // 页脚「导出 CSV」
            // 字符内容页:数据源引导(小狼毫 / 雾凇拼音 / 上屏记录插件)
            if (id == 430) { OpenUrl("https://github.com/rime/weasel/releases/latest"); return; }
            if (id == 431) { OpenUrl("https://github.com/iDvel/rime-ice"); return; }
            if (id == 432) { OpenUrl("https://github.com/2814899313/KeyMouseStats/tree/main/rime/commit_logger"); return; }
            if (id >= DistributionMouseChipId && id <= DistributionPeriodChipId + 5) { ApplyDistributionChip(id); return; }
            if (id >= KeyRangeChipBase && id <= KeyRangeChipBase + 6) { _keyRange = id - KeyRangeChipBase; _hover = -1; return; }
            if (id >= AppRangeChipBase && id <= AppRangeChipBase + 5) { ApplyAppRangeChip(id); return; }
            if (id >= TextRangeChipBase && id <= TextRangeChipBase + 5) { ApplyTextRangeChip(id - TextRangeChipBase); return; }
            if (id == 518) { _tab = TabId.Heat; _clickActionView = true; _clickRange = 0; _mouseActionCache = null; _mouseActionRange = -1; return; }
            if (id == 519) { _tab = TabId.Heat; _clickActionView = false; return; }
            if (id == 520) { _tab = TabId.Heat; _clickActionView = true; return; }
            if (id == 900) { CloseDetail(); return; }
            if (id == 46)
            {
                try { if (File.Exists(_dailyReportPath)) System.Diagnostics.Process.Start(_dailyReportPath); }
                catch { }
                return;
            }
            if (id == 425)
            {
                try
                {
                    Directory.CreateDirectory(DailyReport.Directory);
                    System.Diagnostics.Process.Start("explorer.exe", DailyReport.Directory);
                }
                catch { }
                return;
            }
            if (id == 96) { _trendCompare = !_trendCompare; return; } // 区间对比
            if (id >= ClickRangeChipBase && id <= ClickRangeChipBase + 5) { _clickRange = id - ClickRangeChipBase; return; }
            if (id >= 514 && id <= 516)                                      // 点击热区:跨屏全览 / 选屏
            {
                _clickFocused = id != 515;
                return;
            }
            if (id == 517) { _clickSmooth = !_clickSmooth; _clickStamp = null; return; }   // 像素网格 / 平滑热力
            if (id == 518) { _tab = TabId.Heat; _clickActionView = true; _clickRange = 0; _mouseActionCache = null; _mouseActionRange = -1; return; }
            if (id == 519) { _tab = TabId.Heat; _clickActionView = false; return; }
            if (id == 520) { _tab = TabId.Heat; _clickActionView = true; return; }
            if (id >= 530 && id <= 539) { SelectClickScreen(id - 530); _clickFocused = true; return; }
            if (id == SampleStartChipId) { SampleData.Enter(); ResetDataCaches(); Invalidate(); return; }
            if (id == SampleExitChipId) { SampleData.Exit(); ResetDataCaches(); Invalidate(); return; }
            if (id == LoadFailedOpenFolderChipId)
            {
                try { System.Diagnostics.Process.Start("explorer.exe", Store.DataDirectory); } catch { }
                return;
            }
            if (ClickChannelUi.IsChannelChip(id))
            {
                _clickChannel = ClickChannelUi.ChannelOfChip(id);
                _clickStamp = null;
                _clickCache = null;
                return;
            }
            if (id >= 420 && id <= 429) { ApplyDayChip(id); PrepareDayPage(); return; }
            if (id >= 400) { ApplyTextChip(id); return; }
            if (id >= 300) { ApplyHourlyTrendChip(id); return; }
            if (id >= 200) return;   // 200..299 原属「使用洞察」,合并后已整体迁到 Rhythm 的 1000..1099
            // 旧的 70/76/77/71 是「今日/近7天/近30天/近90天」别名,保留给既有测试与键盘导航。
            if (_tab == TabId.Keys && (id == 70 || id == 76 || id == 77 || id == 71))
            {
                _keyRange = id == 70 ? 0 : id == 76 ? 1 : id == 77 ? 2 : 6;
                _hover = -1;
                return;
            }
            if (_tab == TabId.Keys && id == 75) { KeyboardMenu(); return; }
            if (_tab == TabId.Keys && (id >= 72 && id <= 74 || id == 82)) { _keyView = id == 82 ? 3 : id - 72; _hover = -1; return; }
            if (_tab == TabId.Keys && (id == 78 || id == 79)) { _keyMetric = id - 78; return; }
            // 80/81 是应用页「时段分布」「切换」视图胶囊,编号特意放在 70 以上以免和旧应用胶囊撞号,所以要单独放行。
            if (id < 70 || id == 80 || id == 81) { ApplyAppChip(id); return; }
            if (id >= 100) { _trendMetric = id - 100; return; }        // 100..103
            // 换区间会换掉点数与日期,旧悬停索引必须清掉,否则会指到另一天。
            if (id >= TrendRangeChipBase && id <= TrendRangeChipBase + 5) { _trendRange = id - TrendRangeChipBase; _hover = -1; return; }
        }

        /// <summary>
        /// 总览「按键分布」卡上的胶囊:鼠标 / 键盘 / Top N ▾ / 今日·本周·本月·本年。
        /// 抽出来是为了让鼠标点击和键盘 Enter 走同一条路(以前只有 OnMouseClick 里的手写 if)。
        /// </summary>
        private void ApplyDistributionChip(int id)
        {
            if (id == DistributionMouseChipId) { _overviewKeyboard = false; _distributionHoverSlice = -1; Invalidate(); return; }
            if (id == DistributionKeyboardChipId) { _overviewKeyboard = true; _distributionHoverSlice = -1; Invalidate(); return; }
            if (id == DistributionTopChipId) { ShowDistributionTopMenu(); return; }
            if (id >= DistributionSliceChipId && id < DistributionSliceChipId + 32) { DrillIntoKeys(id - DistributionSliceChipId); return; }
            int period = id - DistributionPeriodChipId;
            if (period >= 0 && period < _distributionPeriods.Length)
            {
                _distributionPeriod = period;
                _distributionHoverSlice = -1;
                Invalidate();
            }
        }

        /// <summary>应用统计的统一范围值：0 = 全部,负数 = 自然周/月,正数 = 滚动天数。</summary>
        private static readonly int[] AppRangeValues = { 1, 7, 30, -1, -2, 0 };

        private void ApplyAppRangeChip(int id)
        {
            int index = id - AppRangeChipBase;
            if (index < 0 || index >= AppRangeValues.Length) return;
            _appDays = AppRangeValues[index];
            _appPage = 0;
            _comparePicked.Clear();
            _appDetail = null;
        }

        /// <summary>字符内容页的统一范围；0..5 = 今日/近7天/近30天/本周/本月/全部。</summary>
        private void ApplyTextRangeChip(int index)
        {
            if (index < 0 || index > 5) return;
            int previous = _textRange;
            _textRange = index;
            if (_textRange == 0) _textChart = 1;
            else if (previous == 0) _textChart = 0;
            _rimeSlice = null;
            PrepareTextPage();
            Motion.Start(EnterMotionKey, 280, Ease.OutCubic);
        }

        /// <summary>
        /// 从分布卡下钻到「按键排行」。slice 是扇区下标;等于 Top N 时代表「其他」,
        /// 只切页不高亮任何单个键(用户想看的是完整榜单)。
        /// </summary>
        internal void DrillIntoKeys(int slice)
        {
            if (!_overviewKeyboard || _distributionRingNames == null) return;
            _selectedKeyName = slice >= 0 && slice < _distributionTop && slice < _distributionRingNames.Length
                ? (_distributionRingNames[slice] ?? "") : "";
            _selectedKeyScan = -1;          // 下钻来自排行,不是全键热力图,别让旧的热力选中残留
            HideHealthHosts(true);
            _keySubview = 0;
            _tab = TabId.Keys;
            _keyView = 0;                   // 按键排行
            _hover = -1;
            _chipFocus = -1;
            PushCrumb(_selectedKeyName.Length > 0 ? "按键排行 · " + _selectedKeyName : "");
            RestartEntrance();
            Invalidate();
        }

        /// <summary>Top N 下拉:菜单贴着按钮底边弹出,而不是跟着上一次鼠标坐标跑。</summary>
        private void ShowDistributionTopMenu()
        {
            ContextMenuStrip choices = PreparePopup(ref _distributionMenu);
            foreach (int count in new[] { 5, 8, 10 })
            {
                int selected = count;
                ToolStripMenuItem item = new ToolStripMenuItem("前 " + count + " 个按键");
                item.Checked = _distributionTop == count;
                item.Click += delegate { _distributionTop = selected; _distributionHoverSlice = -1; Invalidate(); };
                choices.Items.Add(item);
            }
            Point anchor = new Point((int)Math.Round(_distributionCountRect.X + ContentX),
                (int)Math.Round(_distributionCountRect.Bottom + ContentY));
            choices.Show(this, anchor);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_inSizeMove) return;
            HeartbeatMotion();          // 鼠标一动就重新采样暂停条件,释键后立刻续接
            if (_pressing)
            {
                int over;
                if (!_chipLedger.TryHit(ToContent(e.Location), out over) || over != _pressId)
                { _pressing = false; _pressId = -1; _pressPoint = PointF.Empty; Invalidate(); }
            }
            if (_pressedTab >= 0 && !Hit(_tabRects[_pressedTab], ToBase(e.Location)))
            { _pressedTab = -1; Invalidate(); }
            if (_medalDragging)
            {
                _mouseMoveTimer.Stop(); _hoverMoveGate.Cancel(); _mouse = e.Location;
                DragMedalScroll(ToContent(e.Location)); return;
            }
            if (_hanziDragging)
            {
                _mouseMoveTimer.Stop(); _hoverMoveGate.Cancel(); _mouse = e.Location;
                DragHanziScroll(ToContent(e.Location)); return;
            }
            if (_timelineDrag.Active)
            {
                _mouseMoveTimer.Stop();
                _hoverMoveGate.Cancel();
                PointF tp = ToContent(e.Location);
                _mouse = e.Location;
                if (_timelineDrag.Drag(tp.X, tp.Y)) { _flowViewCustom = true; Invalidate(); }
                return;
            }
            Point ready;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_hoverMoveGate.Offer(e.Location, now, out ready))
            {
                _mouseMoveTimer.Stop();
                ProcessMouseMove(_mouse, ready);
            }
            else if (!_mouseMoveTimer.Enabled)
            {
                _mouseMoveTimer.Interval = _hoverMoveGate.RemainingMilliseconds(now);
                _mouseMoveTimer.Start();
            }
        }

        private void ProcessMouseMove(Point previousMouse, Point currentMouse)
        {
            if (currentMouse == _mouse) return;
            _mouse = currentMouse;
            if (_medalHall) { ProcessMedalMouseMove(previousMouse, currentMouse); return; }
            if (_tab == TabId.Keys && _keySubview == 0 && _keyView == 2)
            {
                PointF old = ToContent(previousMouse), next = ToContent(currentMouse);
                int oldKey = _keyboardHoverIndex.Hit(old, false);
                if (oldKey >= 0 && oldKey == _keyboardHoverIndex.Hit(next, false)) return;
            }
            int h = ComputeHover();
            int previousGridHover = _clickGridHover;
            int previousCellHover = _clickCellHover;
            _hover = h;
            PointF p = ToBase(currentMouse);
            PointF content = ToContent(p);
            // 字符内容页的悬停靠自己登记的元素表(图表柱、排行行),与趋势/时段页的索引式悬停不同。
            if (_tab == TabId.Text) UpdateTextHover(false);
            if (_tab == TabId.Heat && _clickActionView)
            {
                bool infoHover = Hit(_mouseActionInfoRect, content);
                if (infoHover != _mouseActionInfoHover) _mouseActionInfoHover = infoHover;
            }
            if (_tab == TabId.Heat)
            {
                int gridHover = -1;
                for (int i = 0; i < _clickGridRects.Count; i++)
                    if (_clickGridRects[i].Contains(content)) { gridHover = i; break; }
                if (gridHover != _clickGridHover) _clickGridHover = gridHover;
                int cellHover = _clickActionView ? -1 : ClickCellHoverAt(content);
                if (cellHover != _clickCellHover) _clickCellHover = cellHover;
            }
            bool clickable = MedalLogoBounds.Contains(p) || Hit(_closeRect, p) || Hit(_maxRect, p) || Hit(_exportRect, p)
                || (_tab==TabId.Trend&&!_trendHourly&&h>=0) || _rhythmHover.HasValue;
            if (_tab == TabId.Overview)
            {
                clickable |= Hit(_activityRect, content) || Hit(_sessionsRect, content);
                // 分布卡:扇区与图例行都是可点的,鼠标移上去要有手型。
                UpdateDistributionHover(content);
                int slice;
                if (_overviewKeyboard) clickable |= HitDistributionRing(content, out slice);
            }
            // 分布卡的鼠标/键盘/Top N/时段胶囊已经登记进 _chips,下面统一的 foreach 会覆盖,
            // 不再在这里重复写一遍命中判断(重复的副本迟早会和真实控件走偏)。
            if (_tab == TabId.Overview)
                foreach (RectangleF r in _overviewTiles) clickable |= Hit(r, content);
            if (_tab == TabId.Keys && _keySubview == 0 && _keyView == 2)
            {
                clickable |= _keyboardHoverIndex.Hit(content, false) >= 0;
            }
            foreach (RectangleF r in _tabRects) clickable |= Hit(r, p);
            foreach (RectangleF r in _themeRects) clickable |= Hit(r, p);
            bool customHover = Hit(_customThemeRect, p);
            clickable |= customHover;
            if (customHover != _customThemeHover) _customThemeHover = customHover;
            foreach (RectangleF r in _chips) clickable |= Hit(r, content);
            if (_tab == TabId.Apps)
            {
                foreach (RectangleF r in _appEditRects) clickable |= Hit(r, content);
                foreach (RectangleF r in _appCompareRects) clickable |= Hit(r, content);
                foreach (RectangleF r in _appCategoryRects) clickable |= Hit(r, content);
            }
            if (_tab == TabId.Hours)
            {
                DateTime insightDate;
                RectangleF insightRect;
                clickable |= InsightDateAt(content, out insightDate, out insightRect);
            }
            Cursor = clickable ? Cursors.Hand : Cursors.Default;
            if(_tab==TabId.Keys && _keySubview == 0 && _keyView == 2)
            {
                PointF old=ToContent(previousMouse),next=ToContent(currentMouse);
                int oldKey = _keyboardHoverIndex.Hit(old, false);
                if (oldKey >= 0 && oldKey == _keyboardHoverIndex.Hit(next, false)) return;
            }
            // 3.0 去抖:鼠标在卡片空白处滑动时,悬停签名不变就不要再请求整帧重绘
            // (2K 下每次重绘 ≈ 30ms)。签名只取「真正影响画面」的几项。
            int signature = HoverSignature(clickable);
            if (signature != _hoverSignature)
            {
                _hoverSignature = signature;
                bool fullFrame = Motion.Active || Motion.AnyChaseMoving(0.4, "ov-");
                if (fullFrame)
                {
                    // A changed target is visible immediately; the frame timer remains for animated content.
                    Invalidate();
                    if (!_hoverPaintTimer.Enabled)
                    {
                        _hoverPaintTimer.Interval = HoverMoveFrameGate.FrameIntervalMilliseconds;
                        _hoverPaintTimer.Start();
                    }
                }
                else
                {
                    if (_hoverPaintTimer.Enabled) _hoverPaintTimer.Stop();
                    Rectangle dirty = HoverDirtyRect(previousMouse, currentMouse, previousGridHover, previousCellHover);
                    if (dirty.Width > 0 && dirty.Height > 0)
                    {
                        _hoverCacheDirty = _hoverCacheDirty.IsEmpty ? dirty : Rectangle.Union(_hoverCacheDirty, dirty);
                        _hoverCacheFrame = true;
                        Invalidate(dirty);
                    }
                }
            }
        }

        /// <summary>悬停签名:同一组「可交互目标」被命中时返回同一个值,用于鼠标去抖。</summary>
        private int HoverSignature(bool clickable)
        {
            float s = LayoutFrame.Sanitize(_s);
            PointF content = new PointF((_mouse.X / s) - ContentX, (_mouse.Y / s) - ContentY);
            PointF p = ToBase(_mouse);
            int chip = HitIndex(_chips, content);
            int tab = HitIndex(_tabRects, p);
            int theme = HitIndex(_themeRects, p);
            int header = Hit(_closeRect, p) ? 1 : Hit(_maxRect, p) ? 2 : Hit(_exportRect, p) ? 3 : MedalLogoBounds.Contains(p) ? 4 : 0;
            int tile = _tab == TabId.Overview ? HitIndex(_overviewTiles, content) + 1 : 0;
            int hourlyTrend = _tab == TabId.Trend && _trendHourly ? HourlyTrendHoverAt(content) + 1 : 0;
            int hourMatrix = _tab == TabId.Hours && _hourView == RhythmViewMatrix
                ? HourMatrixHoverAt(content) + 1 : 0;
            int key = _tab == TabId.Keys && _keySubview == 0 && _keyView == 2 ? _keyboardHoverIndex.Hit(content, false) + 1 : 0;
            int day = _tab == TabId.Day ? HitIndex(_dayHoverRects, content) + 1 : 0;
            int app = 0;
            if (_tab == TabId.Apps)
            {
                app = HitIndex(_appRowRects, content) + 1;
                if (app == 0) app = HitIndex(_appEditRects, content) + 1000;
                if (app == 0) app = HitIndex(_appCompareRects, content) + 2000;
                if (app == 0) app = HitIndex(_appCategoryRects, content) + 3000;
            }
            int insight = 0;
            DateTime insightDate;
            RectangleF insightRect;
            if (_tab == TabId.Hours && InsightDateAt(content, out insightDate, out insightRect))
                insight = (int)(insightDate.Date.Ticks / TimeSpan.TicksPerDay) + 1;
            int sig = clickable ? 7 : 3;
            sig = sig * 31 + _hover;
            sig = sig * 31 + chip;
            sig = sig * 31 + _distributionHoverSlice;
            sig = sig * 31 + _clickGridHover;
            sig = sig * 31 + _clickCellHover;
            sig = sig * 31 + (_mouseActionInfoHover ? 1 : 0);
            sig = sig * 31 + tab;
            sig = sig * 31 + theme;
            sig = sig * 31 + header;
            sig = sig * 31 + tile;
            sig = sig * 31 + hourlyTrend;
            sig = sig * 31 + hourMatrix;
            sig = sig * 31 + key;
            sig = sig * 31 + day;
            sig = sig * 31 + app;
            sig = sig * 31 + insight;
            sig = sig * 31 + _textHoverKind;
            sig = sig * 31 + _textHoverIndex;
            sig = sig * 31 + RhythmHoverSignature();
            sig = sig * 31 + BatteryHoverAt(content);
            sig = sig * 31 + (_customThemeHover ? 1 : 0);
            // Pointer-following cards must track position even when the hovered data bucket is unchanged.
            if ((_tab == TabId.Text && _textHoverKind >= 0)
                || (_tab == TabId.Heat && !_clickActionView && _clickCellHover >= 0)
                || (_tab == TabId.Hours && _hourView == RhythmViewMatrix && hourMatrix > 0))
            {
                sig = sig * 31 + _mouse.X;
                sig = sig * 31 + _mouse.Y;
            }
            return sig;
        }

        private static int HitIndex(List<RectangleF> rects, PointF point)
        {
            for (int i = 0; i < rects.Count; i++) if (rects[i].Contains(point)) return i;
            return -1;
        }

        private static int HitIndex(RectangleF[] rects, PointF point)
        {
            for (int i = 0; i < rects.Length; i++) if (rects[i].Contains(point)) return i;
            return -1;
        }

        /// <summary>悬停目标查找只使用上一帧发布的图表几何。</summary>
        private int HourlyTrendHoverAt(PointF point)
        {
            if (!_hourlyTrendHoverRect.Contains(point)) return -1;
            float span = _hourlyTrendHoverRight - _hourlyTrendHoverLeft;
            if (span <= 0) return -1;
            return Math.Max(0, Math.Min(23, (int)Math.Round((point.X - _hourlyTrendHoverLeft) / span * 23)));
        }

        /// <summary>只重绘旧/新悬停元素、提示框及关联高亮区域。</summary>
        private Rectangle HoverDirtyRect(Point oldClient, Point newClient, int oldGridHover, int oldCellHover)
        {
            float s = LayoutFrame.Sanitize(_s);
            if (s <= 0f) s = 1f;
            PointF oldContent = new PointF((oldClient.X / s) - ContentX, (oldClient.Y / s) - ContentY);
            PointF newContent = new PointF((newClient.X / s) - ContentX, (newClient.Y / s) - ContentY);
            PointF oldBase = new PointF(oldClient.X / s, oldClient.Y / s);
            PointF newBase = new PointF(newClient.X / s, newClient.Y / s);
            Rectangle union = Rectangle.Empty;
            AddContentHits(ref union, _chips, oldContent, newContent);
            AddWindowHits(ref union, _tabRects, oldBase, newBase);
            AddWindowHits(ref union, _themeRects, oldBase, newBase);
            AddWindowHit(ref union, _customThemeRect, oldBase, newBase);
            AddWindowHit(ref union, _closeRect, oldBase, newBase);
            AddWindowHit(ref union, _maxRect, oldBase, newBase);
            AddWindowHit(ref union, _exportRect, oldBase, newBase);
            AddWindowHit(ref union, MedalLogoBounds, oldBase, newBase);

            if (_tab == TabId.Overview)
            {
                AddContentHits(ref union, _overviewTiles, oldContent, newContent);
                AddContentHit(ref union, _activityRect, oldContent, newContent);
                AddContentHit(ref union, _sessionsRect, oldContent, newContent);
                RectangleF ring = _distributionRing;
                if (ring.Width > 0f && ring.Height > 0f && (ring.Contains(oldContent) || ring.Contains(newContent)))
                {
                    ring.Inflate(24f, 24f);
                    AddContentRect(ref union, ring);
                }
                AddContentHits(ref union, _distributionLegendRects, oldContent, newContent);
            }
            else if (_tab == TabId.Trend && !_trendHourly)
            {
                AddContentRectIfHit(ref union, _trendHoverRect, oldContent, newContent);
            }
            else if (_tab == TabId.Hours && (_hourView == RhythmViewHours || _hourView == RhythmViewMatrix))
            {
                AddContentRect(ref union, new RectangleF(Cx, 138, Cw, 438f + ElasticH));
            }
            else if (_tab == TabId.Heat && _clickActionView)
            {
                AddContentHit(ref union, _mouseActionInfoRect, oldContent, newContent);
            }
            else if (_tab == TabId.Heat)
            {
                // This card contains the screen projection, the 3×3-linked spotlight, and the pointer tooltip.
                AddContentRect(ref union, new RectangleF(Cx, 138, Cw, 438f + ElasticH));
                AddContentHits(ref union, _clickGridRects, oldContent, newContent);
                if (oldGridHover >= 0 && oldGridHover < _clickGridRects.Count)
                    AddContentRect(ref union, ClickGridProjectionRect(oldGridHover));
                if (_clickGridHover >= 0 && _clickGridHover < _clickGridRects.Count)
                    AddContentRect(ref union, ClickGridProjectionRect(_clickGridHover));
                if (oldCellHover >= 0 && oldCellHover < _clickCellRects.Count)
                    AddContentRect(ref union, _clickCellRects[oldCellHover]);
                if (_clickCellHover >= 0 && _clickCellHover < _clickCellRects.Count)
                    AddContentRect(ref union, _clickCellRects[_clickCellHover]);
                int currentCell = ClickCellHoverAt(newContent);
                if (currentCell >= 0 && currentCell < _clickCellRects.Count)
                    AddContentRect(ref union, _clickCellRects[currentCell]);
                AddClickHoverTip(ref union, oldClient);
                AddClickHoverTip(ref union, newClient);
            }
            else if (_tab == TabId.Keys && _keySubview == 1)
            {
                AddContentRectIfHit(ref union, _batteryCard, oldContent, newContent);
            }
            else if (_tab == TabId.Keys && _keyView == 2)
            {
                // The hovered-key detail is rendered in a fixed strip below the keyboard plate.
                AddContentRect(ref union, new RectangleF(Cx, 138, Cw, 438f + ElasticH));
                int oldKey = _keyboardHoverIndex.Hit(oldContent, false);
                int newKey = _keyboardHoverIndex.Hit(newContent, false);
                if (oldKey >= 0 && oldKey < _keyboardHoverRects.Count) AddContentRect(ref union, _keyboardHoverRects[oldKey]);
                if (newKey >= 0 && newKey < _keyboardHoverRects.Count) AddContentRect(ref union, _keyboardHoverRects[newKey]);
            }
            else if (_tab == TabId.Text)
            {
                AddContentHits(ref union, _textBars, oldContent, newContent);
                if (!_textTooltipRect.IsEmpty) AddContentRect(ref union, _textTooltipRect);
                if (_textPageMode == 1)
                {
                    // Exact same bounds as the drawn Hanzi card, including edge flips and clamping.
                    // The previous painted bounds above also cover coalesced moves before WM_PAINT.
                    if (HoveredHanzi() != null) AddContentRect(ref union, HanziTooltipBounds(newContent));
                }
                else
                {
                    AddTextHoverTip(ref union, oldClient);
                    AddTextHoverTip(ref union, newClient);
                }
            }
            else if (_tab == TabId.Day)
            {
                AddContentRect(ref union, new RectangleF(Cx, Cy, Cw, Math.Max(1, PageBottom - Cy)));
                AddContentHits(ref union, _dayHoverRects, oldContent, newContent);
                AddPointerTip(ref union, oldClient, 420, 116);
                AddPointerTip(ref union, newClient, 420, 116);
            }
            else if (_tab == TabId.Apps)
            {
                float cardTop, cardHeight, cardBottom;
                AppCardFrame(out cardTop, out cardHeight, out cardBottom);
                AddContentRect(ref union, new RectangleF(Cx, cardTop, Cw, Math.Max(cardHeight, cardBottom - cardTop)));
                AddContentHits(ref union, _appRowRects, oldContent, newContent);
                AddContentHits(ref union, _appEditRects, oldContent, newContent);
                AddContentHits(ref union, _appCompareRects, oldContent, newContent);
                AddContentHits(ref union, _appCategoryRects, oldContent, newContent);
                AddPointerTip(ref union, oldClient, 420, 120);
                AddPointerTip(ref union, newClient, 420, 120);
            }
            else if (_tab == TabId.Hours && _hourView == RhythmViewTimeline)
            {
                // 时间轴的四态悬停只影响轨道、明细行、空档行和心流联动提示；
                // 不再把整块正文合并成一个巨大的脏矩形。
                if (_insightLayout != null)
                    AddContentRect(ref union, _insightLayout.Timeline);
                AddContentHits(ref union, _rhythmSessionRowRects, oldContent, newContent);
                AddContentHits(ref union, _rhythmGapRowRects, oldContent, newContent);
                AddContentHits(ref union, _segmentBars, oldContent, newContent);
            }
            else if (_tab == TabId.Hours)
            {
                // 活跃日历:悬停同时改动远离格子的固定明细行,整块正文一起重绘。
                AddInsightDateHits(ref union, oldContent, newContent);
                AddContentRect(ref union, new RectangleF(Cx, 145, Cw, Math.Max(1, PageBottom - 145)));
            }
            else if (_tab == TabId.Trend && _trendHourly)
            {
                AddContentHits(ref union, _segmentBars, oldContent, newContent);
                AddPointerTip(ref union, oldClient, 420, 120);
                AddPointerTip(ref union, newClient, 420, 120);
            }

            if (union.IsEmpty) return Rectangle.Empty;
            union.Inflate(10, 10);
            union.Intersect(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
            return union;
        }

        private RectangleF ClickGridProjectionRect(int index)
        {
            return index >= 0 && index < _clickGridProjectedRects.Count
                ? _clickGridProjectedRects[index] : RectangleF.Empty;
        }

        private void AddPointerTip(ref Rectangle union, Point client, float width, float height)
        {
            float s = LayoutFrame.Sanitize(_s);
            PointF p = new PointF(client.X / s - ContentX, client.Y / s - ContentY);
            // Floating cards may flip to either side of the pointer or move above it near an edge.
            AddContentRect(ref union, new RectangleF(p.X - width - 16, p.Y - height - 16,
                width * 2 + 32, height * 2 + 32));
        }

        private void AddClickHoverTip(ref Rectangle union, Point client)
        {
            AddPointerTip(ref union, client, 520, 64);
        }

        private void AddTextHoverTip(ref Rectangle union, Point client)
        {
            AddPointerTip(ref union, client, Math.Min(620, Cw), 84);
        }

        private void AddInsightDateHits(ref Rectangle union, PointF oldPoint, PointF newPoint)
        {
            DateTime date;
            RectangleF rect;
            if (InsightDateAt(oldPoint, out date, out rect)) AddContentRect(ref union, rect);
            if (InsightDateAt(newPoint, out date, out rect)) AddContentRect(ref union, rect);
        }

        private void AddContentHit(ref Rectangle union, RectangleF rect, PointF oldPoint, PointF newPoint)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            if (!rect.Contains(oldPoint) && !rect.Contains(newPoint)) return;
            AddContentRect(ref union, rect);
        }

        private void AddContentHits(ref Rectangle union, List<RectangleF> rects, PointF oldPoint, PointF newPoint)
        {
            for (int i = 0; i < rects.Count; i++) AddContentHit(ref union, rects[i], oldPoint, newPoint);
        }

        private void AddWindowHit(ref Rectangle union, RectangleF rect, PointF oldPoint, PointF newPoint)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            if (!rect.Contains(oldPoint) && !rect.Contains(newPoint)) return;
            AddWindowRect(ref union, rect);
        }

        private void AddWindowHits(ref Rectangle union, RectangleF[] rects, PointF oldPoint, PointF newPoint)
        {
            for (int i = 0; i < rects.Length; i++) AddWindowHit(ref union, rects[i], oldPoint, newPoint);
        }

        private void AddContentRectIfHit(ref Rectangle union, RectangleF rect, PointF oldPoint, PointF newPoint)
        {
            if (rect.Contains(oldPoint) || rect.Contains(newPoint)) AddContentRect(ref union, rect);
        }

        private void AddContentRect(ref Rectangle union, RectangleF rect)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            float s = LayoutFrame.Sanitize(_s);
            if (s <= 0f) s = 1f;
            Rectangle px = Rectangle.Round(new RectangleF((rect.X + ContentX) * s, (rect.Y + ContentY) * s,
                rect.Width * s, rect.Height * s));
            union = union.IsEmpty ? px : Rectangle.Union(union, px);
        }

        private void AddWindowRect(ref Rectangle union, RectangleF rect)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            float s = LayoutFrame.Sanitize(_s);
            if (s <= 0f) s = 1f;
            Rectangle px = Rectangle.Round(new RectangleF(rect.X * s, rect.Y * s, rect.Width * s, rect.Height * s));
            union = union.IsEmpty ? px : Rectangle.Union(union, px);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_inSizeMove) return;
            if (_pressing) { _pressing = false; _pressId = -1; _pressPoint = PointF.Empty; Invalidate(); }
            if (_pressedTab >= 0) { _pressedTab = -1; Invalidate(); }
            if (_medalHall)
            {
                Point previous = _mouse; _mouse = new Point(-100, -100);
                _mouseMoveTimer.Stop(); _hoverMoveGate.Cancel();
                ProcessMedalMouseMove(previous, _mouse); return;
            }
            _mouseMoveTimer.Stop();
            _hoverMoveGate.Cancel();
            ClearHoverCache();
            _mouse = new Point(-100, -100);
            _hover = -1;
            _distributionHoverSlice = -1;
            _clickGridHover = -1;
            _clickCellHover = -1;
            _mouseActionInfoHover = false;
            _customThemeHover = false;
            _textHoverKind = -1;
            _textHoverIndex = -1;
            _textHoverText = "";
            _rhythmHover.Clear();
            UpdateInsightTooltip();
            _hoverDetail = "";
            _hoverSignature = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }

        private int ComputeHover()
        {
            PointF p = MouseContent();
            if (_tab == TabId.Trend)
            {
                if (_trendHoverRect.Contains(p))
                {
                    if (_trendHoverCount == 0) return -1;
                    float step = _trendHoverCount > 1 ? (_trendHoverRight - _trendHoverLeft) / (_trendHoverCount - 1) : 0;
                    int idx = step > 0 ? (int)Math.Round((p.X - _trendHoverLeft) / step) : 0;
                    if (idx >= 0 && idx < _trendHoverCount) return idx;
                }
            }
            else if (_tab == TabId.Hours)
            {
                // 单日时间轴：四态区间统一按真实时间命中；强度柱仍按段索引悬停。
                if (_hourView == RhythmViewTimeline)
                {
                    UpdateRhythmHover(p);
                    return _trackMode > 0 ? _segmentHoverIndex.Hit(p, true) : -1;
                }
                if (_hourView == RhythmViewHours)
                    return HourBarHoverAt(p);
                if (_hourView == RhythmViewMatrix)
                    return HourMatrixHoverAt(p);
            }
            return -1;
        }

        internal sealed class AnalysisPt
        {
            public DateTime Day;
            public double V;
            public long HWheel;
            /// <summary>这天有没有可用记录。false = 缺失或空壳日:折线断开并用灰带标出。</summary>
            public bool HasData;
        }

        private List<AnalysisPt> TrendPoints()
        {
            List<DayRecord> rs = StatsTimeRangeResolver.Days(StatsRangeAt(_trendRange));
            List<AnalysisPt> pts = new List<AnalysisPt>(rs.Count);
            foreach (DayRecord r in rs)
            {
                AnalysisPt p = new AnalysisPt();
                p.Day = r.Date;
                p.HWheel = r.HWheel;
                // 与 Analysis.HasRecord / PersonalStats.History 同一判据:有条目且非全 0 空壳。
                // 只判 ContainsKey 会把空壳日当成"有数据",主折线在那里连到 0 形成假深 V。
                p.HasData = Store.History.ContainsKey(r.Date) && !r.IsEmpty;
                switch (_trendMetric)
                {
                    case 0: p.V = r.Keys; break;
                    case 1: p.V = r.Clicks; break;
                    case 2: p.V = r.Wheel; break;
                    default: p.V = r.MoveMeters; break;
                }
                pts.Add(p);
            }
            return pts;
        }

        internal static string TrendValueLine(AnalysisPt point, int metric)
        {
            if (point == null) return "";
            if (metric == 3) return Analysis.FmtMeters(point.V);
            string text = Analysis.FmtCount((long)point.V) + " "
                + (metric == 0 ? "击键" : metric == 1 ? "点击" : "滚动");
            if (metric == 2 && point.HWheel > 0)
                text += " · 横向 " + Analysis.FmtCount(point.HWheel);
            return text;
        }

        internal static string OverviewWheelDetail(DayRecord day)
        {
            if (day == null || day.HWheel <= 0) return null;
            return "横向 " + Analysis.FmtCount(day.HWheel);
        }

        /// <summary>
        /// 区间日均:只统计「完整且有有效数据」的天(排除今天、排除缺失/空壳日)。
        /// 没有样本时返回 NaN,由调用方显示 -- 或不画平均线 —— 卡片与平均线以前各写一套兜底,
        /// 只有今天有数据时会给出两个互相矛盾的假均值。
        /// </summary>
        internal static double TrendAverage(List<AnalysisPt> pts, bool live, out int count)
        {
            double sum = 0;
            count = 0;
            if (pts == null) return double.NaN;
            for (int i = 0; i < pts.Count; i++)
            {
                if (!pts[i].HasData) continue;
                if (live && i == pts.Count - 1) continue;
                sum += pts[i].V;
                count++;
            }
            return count > 0 ? sum / count : double.NaN;
        }

        /// <summary>
        /// 主折线段是否应该画:两端都必须有有效数据;今天的最后一段留给虚线,不算实线段。
        /// 抽成纯函数是为了让「无记录日必须断线」有可回归的断言(见 tests/StatisticsTests.cs)。
        /// </summary>
        internal static bool TrendSegmentDrawn(bool leftValid, bool rightValid, bool live, int rightIndex, int count)
        {
            if (!leftValid || !rightValid) return false;
            if (live && rightIndex == count - 1) return false;
            return true;
        }

        // ---------------------------------------------------------------- 绘制总入口

        protected override void OnPaint(PaintEventArgs e)
        {
            if(!_inSizeMove && !_loadingTimer.Enabled && Visible)_loadingTimer.Start();
            System.Diagnostics.Stopwatch renderWatch=System.Diagnostics.Stopwatch.StartNew();
            Motion.Live = Visible;
            _tab = NormalizeTab(_tab);   // Insights(5) 只是历史别名,任何入口落到这里都按「时间洞察」绘制
            bool themeChanged = _paintedTheme >= 0 && _paintedTheme != Store.ThemeId;
            string customId = Store.CustomThemeId ?? "";
            bool customChanged = _paintedCustomTheme != null && !string.Equals(_paintedCustomTheme, customId, StringComparison.Ordinal);
            _paintedCustomTheme = customId;
            ThemeFadeTick();

            Rectangle clip = e.ClipRectangle;
            bool sizeChanged = _sceneCache != null && (_sceneCache.Width != ClientSize.Width || _sceneCache.Height != ClientSize.Height);
            bool needsFull = _tab != _paintedTab || themeChanged || customChanged || sizeChanged;
            bool fullClip = IsFullSceneClip(clip);
            bool hoverOnly = _hoverCacheFrame && !needsFull && !_hoverCacheDirty.IsEmpty;
            // 只有真正上屏的首帧才复用预绘底板;离屏预览可能在 Load 后更改页内状态。
            bool presentPrepared = ((Visible && _presentPreparedScene) || _inSizeMove) && _sceneCacheValid && !needsFull;
            bool rebuild = needsFull || !_sceneCacheValid || (fullClip && !hoverOnly && !presentPrepared);
            bool rebuilt = false;
            if (rebuild)
            {
                // A valid old frame is retained for the fallback path, while this flag
                // tells the atomic builder that a same-size page/theme change also needs
                // a new candidate rather than merely reusing the old reference.
                _sceneCacheValid = false;
                rebuilt = RebuildSceneCacheSynchronously();
            }
            if (rebuilt || (HasExactSceneCache() && _sceneCacheValid))
            {
                if (!rebuilt && !presentPrepared && (!fullClip || hoverOnly))
                {
                    // Only an already complete opaque scene may receive clipped updates.
                    // Preserve holes/disjoint invalidations, not just their bounding rectangle.
                    Graphics cacheGraphics = _sceneCacheGraphics;
                    cacheGraphics.ResetTransform();
                    cacheGraphics.ResetClip();
                    cacheGraphics.PageUnit = GraphicsUnit.Pixel;
                    cacheGraphics.PageScale = 1f;
                    GraphicsState cacheState = cacheGraphics.Save();
                    try
                    {
                        cacheGraphics.CompositingMode = CompositingMode.SourceOver;
                        Rectangle dirty = fullClip && hoverOnly ? _hoverCacheDirty : clip;
                        cacheGraphics.SetClip(dirty);
                        using (Region region = e.Graphics.Clip)
                            cacheGraphics.SetClip(region, CombineMode.Intersect);
                        PaintScene(cacheGraphics, dirty, false);
                        System.Threading.Interlocked.Increment(ref _partialPaintCount);
                    }
                    finally
                    {
                        cacheGraphics.Restore(cacheState);
                    }
                }
                // WM_PAINT commits the actual update region. Never reset that clip and expose
                // unpainted portions of WinForms' temporary double buffer.
                BlitScene(e.Graphics, clip);
            }
            else if (_sceneCacheFrameValid)
            {
                // Allocation or rendering can fail transiently under GDI pressure. The old
                // complete frame is still an opaque bitmap; stretch it over the new client
                // area so a failed swap cannot submit an uninitialised black buffer.
                BlitScaledScene(e.Graphics, clip);
            }
            else
            {
                GraphicsState state = e.Graphics.Save();
                try { PaintScene(e.Graphics, clip, false); }
                finally { e.Graphics.Restore(state); }
                _sceneCacheFrameValid = false;
            }
            ClearHoverCache();
            _presentPreparedScene = false;
            // Paint the current dirty region immediately even after a theme/page change. Returning
            // without painting would submit an empty (black) opaque double buffer for this frame.
            if (needsFull && !fullClip) Invalidate();

            renderWatch.Stop();
            _lastFrameMs = renderWatch.Elapsed.TotalMilliseconds;
            Motion.RecordFrame(_lastFrameMs);
            // 悬停重绘沿用原有节奏;动效(通道或数值滚动)在跑时按实测帧耗时定下一帧。
            if (Motion.Active || Motion.AnyChaseMoving(0.4, "ov-")) ScheduleFrame();
            else
            {
                if (_hoverPaintTimer.Enabled) _hoverPaintTimer.Stop();
                _hoverPaintTimer.Interval = Math.Max(40, Math.Min(150, (int)renderWatch.ElapsedMilliseconds * 2));
            }
        }

        /// <summary>把一帧画到给定 Graphics。whole 为真时整帧清屏;局部缓存帧只填脏区,避免 Clear 抹掉底板其余部分。</summary>
        private void PaintScene(Graphics g, Rectangle clip, bool whole)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.ScaleTransform(_s, _s);
            Color backgroundColor = Color.FromArgb(255, Cbg);
            if (whole) g.Clear(backgroundColor);
            else
            {
                using (SolidBrush background = new SolidBrush(backgroundColor))
                    g.FillRectangle(background, 0, 0, ClientSize.Width / _s, ClientSize.Height / _s);
            }
            PaintThemeTexture(g);

            _chipLedger.BeginFrame();
            PaintHeader(g);
            PaintTabs(g);
            PaintThemePicker(g);

            GraphicsState contentState = g.Save();
            // 1.8.0:换页时内容入场生长。刻意不做位移/整页位图叠加:命中测试用的 chip 矩形
            // 必须和眼睛看到的位置一致;任何 DPI 下都直接走纯矢量重绘,避免旧快照与新页面重影。
            if (_tab != _paintedTab)
            {
                _paintedTab = _tab;
                if (_tab != TabId.Keys || _keySubview == 0) HideHealthHostsVisibleOnly();
                _crumb = "";                       // 换页即离开原来那一层
                _selectedKeyScan = -1;
                _hoverSignature = -1;              // 换页后第一次鼠标移动一定要重绘
                RequestCustomComposite();          // 分页面壁纸:切页后按当前页预热合成底板
                if (Visible) StartSoftTransition();
            }
            g.TranslateTransform(ContentX, ContentY);
            MarkExploration();
            if (_medalHall) PaintMedalHall(g);
            else if (_detailVisual == null) PaintPageBody(g);
            PaintDetailOverlay(g);
            g.Restore(contentState);
            PaintSampleBanner(g);   // 示例预览横幅:常驻顶部,带一键退出
            PaintLoadFailedBanner(g);
            PaintSoftTransition(g);
            _loaderVisible=ThemeImages.Loading;
            if (_detailVisual == null) PaintFooter(g);
            // 焦点环必须画在页脚之后:页脚按钮的命中区是在 PaintFooter 里才登记的,而 _chips 每帧
            // 会在 PaintHeader 之前清空。旧顺序(页面绘制完就画笔)会让焦点落在页脚按钮时,
            // 环画到上一个 chip 上、或因为下标越界干脆不画。
            PaintFocusRing(g);
            if(_loaderVisible)PaintLoading(g);
            PaintThemeFade(g);   // 1.8.0:换主题时最后叠一层旧底色,做成一次交叉淡化
        }

        private bool IsFullSceneClip(Rectangle clip)
        {
            return clip.X <= 0 && clip.Y <= 0 && clip.Right >= ClientSize.Width && clip.Bottom >= ClientSize.Height;
        }

        /// <summary>首帧在隐藏窗口的最终物理客户区上完整离屏绘制;上屏只做 1:1 拷贝。</summary>
        private void PrepareSceneForShow()
        {
            _presentPreparedScene = false;
            _sceneCacheValid = false;
            Motion.Live = false;
            ThemeFadeTick();
            _paintedCustomTheme = Store.CustomThemeId ?? "";
            if (!RebuildSceneCacheSynchronously())
                throw new InvalidOperationException("Cannot allocate the dashboard first frame.");
            _presentPreparedScene = true;
        }

        private bool HasExactSceneCache()
        {
            return _sceneCache != null && _sceneCacheGraphics != null
                && _sceneCache.Width == ClientSize.Width && _sceneCache.Height == ClientSize.Height;
        }

        /// <summary>
        /// 在旧帧仍然可用时，把新场景画入独立的 Format32bppPArgb 位图。
        /// 只有完整绘制成功后才交换 _sceneCache 引用；失败时旧帧和其 Graphics
        /// 仍保持不动，由 OnPaint 拉伸展示。这样 WM_DPICHANGED / OnResize 的
        /// 中间尺寸永远不会把一个刚分配、尚未初始化的黑色位图交给 DWM。
        /// </summary>
        private bool RebuildSceneCacheSynchronously()
        {
            if (_fTitle == null || _chipLedger == null || WindowState == FormWindowState.Minimized
                || ClientSize.Width <= 0 || ClientSize.Height <= 0) return false;
            if (_sceneCacheRebuilding) return false;
            if (_sceneCacheValid && HasExactSceneCache()) return true;

            _sceneCacheRebuilding = true;
            Bitmap candidate = null;
            Graphics candidateGraphics = null;
            try
            {
                // Reuse the spare surface for steady-size animation/full redraws.
                // Resize/DPI changes still allocate independently of the live front frame.
                if (_sceneBackBuffer != null && _sceneBackBuffer.Size != ClientSize)
                    DisposeSceneBackBuffer();
                candidate = _sceneBackBuffer;
                candidateGraphics = _sceneBackBufferGraphics;
                _sceneBackBuffer = null;
                _sceneBackBufferGraphics = null;
                if (candidate == null) candidate = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
                if (candidateGraphics == null) candidateGraphics = Graphics.FromImage(candidate);
                candidateGraphics.ResetTransform();
                candidateGraphics.ResetClip();
                candidateGraphics.PageUnit = GraphicsUnit.Pixel;
                candidateGraphics.PageScale = 1f;
                candidateGraphics.Clear(Color.FromArgb(255, Cbg));
                GraphicsState state = candidateGraphics.Save();
                try
                {
                    candidateGraphics.CompositingMode = CompositingMode.SourceOver;
                    PaintScene(candidateGraphics, new Rectangle(Point.Empty, ClientSize), true);
                }
                finally { candidateGraphics.Restore(state); }

                Bitmap previous = _sceneCache;
                Graphics previousGraphics = _sceneCacheGraphics;
                // Commit is deliberately one UI-thread reference swap. No paint can see
                // the candidate until its alpha and every pixel have been rendered.
                _sceneCache = candidate;
                _sceneCacheGraphics = candidateGraphics;
                candidate = null;
                candidateGraphics = null;
                _sceneCacheValid = true;
                _sceneCacheFrameValid = true;
                _presentPreparedScene = Visible;
                System.Threading.Interlocked.Increment(ref _fullPaintCount);
                _sceneBackBuffer = previous;
                _sceneBackBufferGraphics = previousGraphics;
                return true;
            }
            catch
            {
                if (candidateGraphics != null) candidateGraphics.Dispose();
                if (candidate != null) candidate.Dispose();
                _sceneCacheValid = false;
                return false;
            }
            finally { _sceneCacheRebuilding = false; }
        }

        private void DisposeSceneCache()
        {
            if (_sceneCacheGraphics != null) { _sceneCacheGraphics.Dispose(); _sceneCacheGraphics = null; }
            if (_sceneCache != null) { _sceneCache.Dispose(); _sceneCache = null; }
            DisposeSceneBackBuffer();
            _sceneCacheValid = false;
            _sceneCacheFrameValid = false;
        }

        private void DisposeSceneBackBuffer()
        {
            if (_sceneBackBufferGraphics != null) { _sceneBackBufferGraphics.Dispose(); _sceneBackBufferGraphics = null; }
            if (_sceneBackBuffer != null) { _sceneBackBuffer.Dispose(); _sceneBackBuffer = null; }
        }

        private void BlitScene(Graphics target, Rectangle clip)
        {
            if (_sceneCache == null) return;
            if (!HasExactSceneCache()) { BlitScaledScene(target, clip); return; }
            Rectangle safe = Rectangle.Intersect(clip, new Rectangle(0, 0, _sceneCache.Width, _sceneCache.Height));
            if (safe.Width <= 0 || safe.Height <= 0) return;
            GraphicsState state = target.Save();
            try
            {
                target.ResetTransform();
                target.PageUnit = GraphicsUnit.Pixel;
                target.PageScale = 1f;
                target.InterpolationMode = InterpolationMode.NearestNeighbor;
                target.PixelOffsetMode = PixelOffsetMode.None;
                target.DrawImage(_sceneCache, safe, safe.X, safe.Y, safe.Width, safe.Height, GraphicsUnit.Pixel);
            }
            finally { target.Restore(state); }
        }

        private void BlitScaledScene(Graphics target, Rectangle clip)
        {
            if (_sceneCache == null || _sceneCache.Width <= 0 || _sceneCache.Height <= 0) return;
            Rectangle safe = Rectangle.Intersect(clip, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
            if (safe.Width <= 0 || safe.Height <= 0) return;
            GraphicsState state = target.Save();
            try
            {
                target.ResetTransform();
                target.PageUnit = GraphicsUnit.Pixel;
                target.PageScale = 1f;
                target.SetClip(safe, CombineMode.Intersect);
                // Some GDI+ interpolation paths retain fractional alpha at the
                // destination edge even when the source scene is visually opaque.
                // Paint an opaque base first, then blend the stretched old frame over it.
                target.CompositingMode = CompositingMode.SourceOver;
                using (SolidBrush background = new SolidBrush(Color.FromArgb(255, Cbg)))
                    target.FillRectangle(background, safe);
                target.InterpolationMode = InterpolationMode.HighQualityBicubic;
                target.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (ImageAttributes edges = new ImageAttributes())
                {
                    edges.SetWrapMode(WrapMode.TileFlipXY);
                    target.DrawImage(_sceneCache, new Rectangle(Point.Empty, ClientSize),
                        0, 0, _sceneCache.Width, _sceneCache.Height, GraphicsUnit.Pixel, edges);
                }
            }
            finally { target.Restore(state); }
        }
        /// <summary>把当前页正文画到给定画布(内容坐标,调用前已 Translate)。</summary>
        private void PaintPageBody(Graphics g)
        {
            switch (_tab)
            {
                case TabId.Overview: PaintOverview(g); break;
                case TabId.Trend: PaintTrend(g); break;
                case TabId.Hours: PaintRhythm(g); break;
                case TabId.Keys: PaintKeys(g); break;
                case TabId.Apps: PaintApps(g); break;
                case TabId.Text: PaintText(g); break;
                case TabId.Day: PaintDay(g); break;
                case TabId.Heat: PaintClickHeat(g); break;
                default: PaintRhythm(g); break;
            }
        }

        private readonly Timer _loadingTimer=new Timer { Interval=80 };
        private int _imageRevision, _loadingFrame;
        private bool _loaderVisible;
        private void PaintLoading(Graphics g)
        {
            float x=200,y=BH-42;
            using(SolidBrush background=new SolidBrush(Ccard))g.FillRectangle(background,x,y,270,32);
            string label=CustomArt.Active?"正在载入自定义壁纸":GujianArt.Active?"正在引动琴心剑魄":OriArt.Active?"正在唤醒尼博尔的灵光":EuroTruckArt.Active?"正在检查车辆与规划路线":WuxiaArt.Active?"正在展开江湖绘卷":BalatroArt.Active?"正在洗牌与准备牌桌":MinecraftArt.Active?"正在构建方块世界":ResidentArt.Active?"正在读取幸存者档案":HaloArt.Active?"正在连接战术终端":NikkiArt.Active?"正在搭配奇迹衣橱":"正在准备界面";
            using(SolidBrush ink=new SolidBrush(Csub))g.DrawString(label,_fSmall,ink,x+(GujianArt.Active||OriArt.Active?80:44),y+8);
            if(GujianArt.Active)GujianArt.Loading(g,x+4,y+2,_loadingFrame);
            else if(OriArt.Active)OriArt.Loading(g,x+4,y+2,_loadingFrame);
            else for(int i=0;i<8;i++)
            {
                // 动效关闭时整圈等亮度:旋转的渐变环定格在某一帧会被读成「卡住了」。
                int alpha=Motion.Enabled?55+((i+_loadingFrame)%8)*25:150;
                using(SolidBrush brush=new SolidBrush(Color.FromArgb(alpha,Cblue)))
                {
                    double angle=i*Math.PI/4;float px=x+19+(float)Math.Cos(angle)*10,py=y+16+(float)Math.Sin(angle)*10;
                    if(EuroTruckArt.Active){using(Pen road=new Pen(Color.FromArgb(alpha,Corange),1.4f)){g.DrawLine(road,px-3,py+2,px+3,py+2);g.DrawEllipse(road,px-3,py-2,6,4);}}
                    else if(WuxiaArt.Active){using(Pen petal=new Pen(Color.FromArgb(alpha,Corange),1.2f)){g.DrawArc(petal,px-3,py-2,4,6,210,210);g.DrawArc(petal,px,py-2,4,6,120,210);}}
                    else if(MinecraftArt.Active)g.FillRectangle(brush,px-2,py-2,5,5);
                    else if(NikkiArt.Active)NikkiArt.Star(g,px,py,3,Color.FromArgb(alpha,Cpurple));
                    else g.FillEllipse(brush,px-2,py-2,4,4);
                }
            }
            if(EuroTruckArt.Active)using(Pen lane=new Pen(Color.FromArgb(180,Corange),1.2f)){lane.DashStyle=DashStyle.Dash;g.DrawLine(lane,x+211,y+17,x+258,y+17);}
            if(ResidentArt.Active)using(Pen pulse=new Pen(Cred,1.4f))g.DrawLines(pulse,new[]{new PointF(x+215,y+17),new PointF(x+224,y+17),new PointF(x+229,y+9),new PointF(x+234,y+23),new PointF(x+240,y+17),new PointF(x+258,y+17)});
            if(HaloArt.Active)using(Pen radar=new Pen(Ccyan,1.2f))
            {g.DrawArc(radar,x+7,y+4,24,24,(_loadingFrame*24)%360,110);g.DrawLine(radar,x+19,y+16,x+28,y+16);}
        }

        private void PaintHeader(Graphics g)
        {
            using (SolidBrush b = new SolidBrush(ArtTheme.Current.Sidebar))
                g.FillRectangle(b, 0, 0, ContentX, FrameH);
            if(NikkiArt.Active)
            {
                NikkiArt.Star(g,151,87,7,Cpurple);
                NikkiArt.Star(g,146,565,4,Corange);
            }
            using (Pen pen = new Pen(Cline)) g.DrawLine(pen, ContentX, 0, ContentX, FrameH);
            using (GraphicsPath mark = RoundedRect(20, 28, 32, 32, 10))
            using (SolidBrush b = new SolidBrush(Cblue)) g.FillPath(b, mark);
            if (MedalLogoBounds.Contains(ToBase(_mouse)))
                using (GraphicsPath glow = RoundedRect(18, 26, 36, 36, 11))
                using (Pen light = new Pen(Color.FromArgb(95, Cblue), 2)) g.DrawPath(light, glow);
            if (!IconPack.Draw(g, IconPack.SlotBrand, 0, new RectangleF(23, 31, 26, 26), Cblue, ArtTheme.Current.OnAccent))
            {
                if(ThemeArt.Dark)ThemeArt.Sticker(g,0,new RectangleF(23,31,26,26));
                else if(NikkiArt.Active) NikkiArt.Star(g,36,44,11,ArtTheme.Current.OnAccent);
                else DrawGlyph(g, 0, 28, 36, ArtTheme.Current.OnAccent);
            }
            using (SolidBrush b = new SolidBrush(Ctext)) g.DrawString(BuildFlavor.ProductName, _fH2, b, 62, 28);
            using (SolidBrush b = new SolidBrush(Csub)) g.DrawString(GujianArt.Active?"琴心剑魄 · 山海行记":OriArt.Active?"SPIRIT FOREST ARCHIVE":EuroTruckArt.Active?"LONG HAUL LOG":WuxiaArt.Active?"江湖行迹":BalatroArt.Active?"JOKER ACTIVITY":MinecraftArt.Active?"BLOCK ACTIVITY":ResidentArt.Active?"SURVIVOR ARCHIVE":CustomArt.Active?"CUSTOM SKIN":ThemeArt.Dark?"SPARTAN ACTIVITY":"ACTIVITY MONITOR", _fAxis, b, 62, 48);
            using (SolidBrush b = new SolidBrush(Csub)) g.DrawString("数据分析", _fSmall, b, 24, 113);

            string pageTitle = _medalHall ? "荣誉勋章馆" : _tab == TabId.Keys && _keySubview == 1 ? "外设电量" : _tabNames[(int)_tab];
            using (SolidBrush b = new SolidBrush(Csub)) g.DrawString((GujianArt.Active?"山海剑境  /  ":OriArt.Active?"灵光森林  /  ":EuroTruckArt.Active?"长途之路  /  ":WuxiaArt.Active?"碧血丹心  /  ":BalatroArt.Active?"幻彩牌桌  /  ":MinecraftArt.Active?"方块世界  /  ":ResidentArt.Active?"幸存者档案  /  ":CustomArt.Active?"自定义壁纸  /  ":ThemeArt.Dark?"战术终端  /  ":"工作空间  /  ") + pageTitle + (!_medalHall && _crumb.Length>0?"  /  "+_crumb+"   ·   Esc 返回":""), _fSmall, b, 200, 24);
            using (SolidBrush b = new SolidBrush(Ctext)) g.DrawString(pageTitle, _fTitle, b, 198, 61);
            if (ShouldPaintTodayAccumulatingBadge())
            {
                string badgeShown = "今日 · 累积中";
                SizeF badgeSize = g.MeasureString(badgeShown, _fSmall);
                InteractionBadge.Draw(g, new RectangleF(336, 74, badgeSize.Width + 42, 23), _fSmall,
                    "● 今日 · 累积中");
            }
            string[] descriptions = {
                "每一次输入，都有迹可循。查看今天的活动与使用习惯。",
                "沿着时间轴，发现每天的节奏与变化。",
                "找到最活跃的时刻：24 小时分布、作息矩阵、单日时间轴与活跃日历，一页看清时间节奏。",
                "从常用按键中，发现你的操作习惯。",
                "这些输入用在了哪里？按应用与窗口，拆解你的每一次操作。",
                "找到最活跃的时刻：24 小时分布、作息矩阵、单日时间轴与活跃日历，一页看清时间节奏。",   // Insights 别名
                "记录输入的节奏，发现常用的文字。数据来自本机 Rime 日志。",
                "把昨天收成一张卡片：数字、时段、应用、文字，还有几句不太客气的点评。",
                "手指最常落在屏幕的哪一块？位置按 32 像素网格本地记录，不截屏。" };
            using (SolidBrush b = new SolidBrush(Csub)) g.DrawString(_medalHall ? "将每一次输入，铸成属于你的荣誉。" : _tab == TabId.Keys && _keySubview == 1 ? "记录外设电量，查看它随时间和使用量的变化。" : descriptions[(int)_tab], _fBody, b, 200, 104);
            if (!_medalHall && _tab == TabId.Keys) PaintKeySubviewChips(g);
            GraphicsState clockState=g.Save();if(ResidentArt.Active)g.TranslateTransform(-398,-52);
            using (GraphicsPath p = RoundedRect(FrameRight - 204, 72, 204, 42, 12))
            using (SolidBrush b = new SolidBrush(Ccard)) g.FillPath(b, p);
            using (SolidBrush b = new SolidBrush(Cgreen)) g.FillEllipse(b, FrameRight - 190, 88, 6, 6);
            using (SolidBrush b = new SolidBrush(Csub)) g.DrawString(InsightNow().ToString("yyyy.MM.dd   HH:mm:ss"), _fBody, b, FrameRight - 174, 82);
            g.Restore(clockState);
            if (!_medalHall && !IconPack.Draw(g, IconPack.SlotFloat, (int)_tab, new RectangleF(716, 7, 110, 110), Ccyan, Ctext))
            {
                if(NikkiArt.Active)
                {
                    int[] emotes={1,2,3,0,4,5,2,0,4};
                    int emote=IsTimelineView?3:emotes[(int)_tab];
                    NikkiArt.Sticker(g,emote,new RectangleF(716,7,110,110));
                }
                if(ThemeArt.Dark)
                {
                    RectangleF emblem=ResidentArt.Active?new RectangleF(646,6,64,64):new RectangleF(742,4,78,78);
                    if(_tab==TabId.Heat) ClickHeat.DrawIcon(g,emblem,Ccyan,3f);
                    else ThemeArt.Symbol(g,NavSymbolFor((int)_tab),emblem);
                    AppText(g,PageLabelFor((int)_tab),_fSmall,GujianArt.Active?Corange:OriArt.Active?Ccyan:EuroTruckArt.Active?Corange:WuxiaArt.Active?Corange:Ccyan,ResidentArt.Active?new RectangleF(452,64,180,22):new RectangleF(646,78,180,22),true);
                }
            }
            _closeRect = new RectangleF(FrameRight - 8, 16, 28, 28);
            bool hov = Hit(_closeRect, ToBase(_mouse));
            using (GraphicsPath p = RoundedRect(_closeRect.X, _closeRect.Y, 28, 28, 8))
            using (SolidBrush b = new SolidBrush(hov ? Color.FromArgb(75, Cred) : Ccard)) g.FillPath(b, p);
            using (Pen pen = new Pen(hov ? Ctext : Csub, 1.5f))
            {
                float cx = _closeRect.X + 14, cy = _closeRect.Y + 14;
                g.DrawLine(pen, cx - 4, cy - 4, cx + 4, cy + 4);
                g.DrawLine(pen, cx - 4, cy + 4, cx + 4, cy - 4);
            }            // 最大化 / 还原(紧挨关闭按钮左侧)
            _maxRect = new RectangleF(_closeRect.X - 36, 16, 28, 28);
            bool maxHover = Hit(_maxRect, ToBase(_mouse));
            using (GraphicsPath mp = RoundedRect(_maxRect.X, _maxRect.Y, 28, 28, 8))
            using (SolidBrush mb = new SolidBrush(maxHover ? Color.FromArgb(40, Cblue) : Ccard)) g.FillPath(mb, mp);
            using (Pen mp2 = new Pen(maxHover ? Ctext : Csub, 1.5f))
            {
                float mx = _maxRect.X + 14, my = _maxRect.Y + 14;
                if (_maximized)
                {
                    g.DrawRectangle(mp2, mx - 5, my - 3, 8, 8);
                    g.DrawRectangle(mp2, mx - 1, my - 7, 8, 8);
                }
                else
                {
                    g.DrawRectangle(mp2, mx - 5, my - 5, 10, 10);
                }
            }
        }

        /// <summary>仅在当前页明确展示今天、且今天已有活动记录时显示累计中提示。</summary>
        private bool ShouldPaintTodayAccumulatingBadge()
        {
            DateTime today = DateTime.Today;
            DayRecord todayRecord = Store.Today;
            if (_medalHall || todayRecord == null || todayRecord.Date.Date != today || todayRecord.IsEmpty)
                return false;

            switch (_tab)
            {
                case TabId.Overview:
                    return _distributionPeriod == 0;
                case TabId.Trend:
                    return _trendHourly ? _hourlyTrendDay.Date == today
                        : StatsRangeAt(_trendRange) == StatsTimeRange.Today;
                case TabId.Keys:
                    return _keySubview == 0 && KeyStatsRangeAt(_keyRange) == StatsTimeRange.Today;
                case TabId.Apps:
                    return _appDays == 1;
                case TabId.Hours:
                    if (_hourView == RhythmViewTimeline) return _insightDay.Date == today;
                    if (_hourView == RhythmViewHours)
                        return StatsRangeAt(_hourRange) == StatsTimeRange.Today;
                    if (_hourView == RhythmViewMatrix)
                        return _matrixMode == 0 && StatsRangeAt(_hourRange) == StatsTimeRange.Today;
                    return false;
                default:
                    return false;
            }
        }

        private void PaintKeySubviewChips(Graphics g)
        {
            float chipX = FrameW < 980 ? Math.Max(340, FrameRight - 208) : 500;
            float chipY = FrameW < 980 ? 130 : 62;
            PaintHeaderChip(g, new RectangleF(chipX, chipY, 96, 28), "按键统计",
                _keySubview == 0, Color.Empty, KeySubviewStatsChipId);
            PaintHeaderChip(g, new RectangleF(chipX + 104, chipY, 96, 28), "外设电量",
                _keySubview == 1, PeripheralHealthDotColor(), KeySubviewHealthChipId);
        }

        private void PaintHeaderChip(Graphics g, RectangleF rect, string text, bool selected, Color dot, int id)
        {
            PointF mouse = ToBase(_mouse);
            bool hover = rect.Contains(mouse);
            using (GraphicsPath path = RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, 8))
            {
                using (SolidBrush fill = new SolidBrush(selected ? Cblue : hover ? Ccard2 : Ccard))
                    g.FillPath(fill, path);
                using (Pen edge = new Pen(selected ? Cblue : Cline))
                    g.DrawPath(edge, path);
            }
            float textX = rect.X + 8;
            if (dot != Color.Empty)
            {
                using (SolidBrush mark = new SolidBrush(dot))
                    g.FillEllipse(mark, rect.X + 11, rect.Y + rect.Height / 2f - 3.5f, 7, 7);
                textX = rect.X + 22;
            }
            using (SolidBrush ink = new SolidBrush(selected ? ChipSelectedInk() : hover ? Ctext : FilterInkColor()))
            using (StringFormat center = new StringFormat())
            {
                center.Alignment = StringAlignment.Center;
                center.LineAlignment = StringAlignment.Center;
                center.Trimming = StringTrimming.EllipsisCharacter;
                center.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(text, _fChip, ink,
                    new RectangleF(textX, rect.Y, rect.Right - textX - 6, rect.Height), center);
            }
            _chipLedger.Add(id, ToContent(rect));
        }

        private void PaintTabs(Graphics g)
        {
            int navTop = FrameH < 600f ? 126 : 146;
            int navPitch = FrameH < 600f ? 32 : 36;
            for (int i = 0; i < NavOrder.Length; i++)
            {
                // 3.5 精简到 8 页:行距默认 36、行高 32;紧凑高度下压缩行距并隐藏非必要提示。
                TabId page = NavOrder[i];
                int pageIndex = (int)page;
                RectangleF r = new RectangleF(14, navTop + i * navPitch, 148, 32);
                _tabRects[i] = r;
                bool sel = !_medalHall && NavIndexOf(_tab) == i;
                bool hov = Hit(r, ToBase(_mouse));
                bool down = _pressedTab == i;
                if (sel || hov || down)
                    using (GraphicsPath p = RoundedRect(r.X, r.Y, r.Width, r.Height, 9))
                    using (SolidBrush b = new SolidBrush(sel ? ArtTheme.Mix(Ccard, Cblue, 0.18) : Ccard)) g.FillPath(b, p);
                if (down)
                    using (GraphicsPath p = RoundedRect(r.X, r.Y, r.Width, r.Height, 9))
                    using (SolidBrush scrim = new SolidBrush(Color.FromArgb(60, Ctext))) g.FillPath(scrim, p);
                Color color = sel ? Cblue : hov ? Ctext : Csub;
                float shift = down ? 1f : 0f;
                if (!IconPack.Draw(g, IconPack.SlotNav, pageIndex, new RectangleF(23, r.Y + 4 + shift, 28, 28), color, color))
                {
                    if (page == TabId.Heat) ClickHeat.DrawIcon(g, new RectangleF(23, r.Y + 4 + shift, 26, 26), color, 1.5f);
                    else if (ThemeArt.Dark) ThemeArt.Symbol(g, NavSymbolFor(pageIndex), new RectangleF(24, r.Y + 4 + shift, 26, 26));
                    else DrawGlyph(g, pageIndex, 28, r.Y + 9 + shift, color);
                }
                using (SolidBrush b = new SolidBrush(color)) g.DrawString(_tabNames[pageIndex], _fTab, b, 56, r.Y + 7 + shift);
                if (sel)
                    using (SolidBrush b = new SolidBrush(Cblue)) g.FillRectangle(b, 14, r.Y + 9, 3, 14);
            }
            if (FrameH < 600f)
            {
                using (SolidBrush b = new SolidBrush(Cgreen)) g.FillEllipse(b, 24, FrameH - 22, 6, 6);
                using (SolidBrush b = new SolidBrush(Csub)) g.DrawString(BuildInfo.Version + " · 本地记录 365 天", _fSmall, b, 38, FrameH - 28);
                return;
            }
            using (Pen p = new Pen(Cline)) g.DrawLine(p, 24, FrameH - 142, 152, FrameH - 142);
            PaintSidebarNavigationHint(g, FrameH - 126);
            using (SolidBrush b = new SolidBrush(Csub))
            {
                g.DrawString("Tab       选中筛选项", _fSmall, b, 24, FrameH - 104);
                g.DrawString("Ctrl+C   复制明细", _fSmall, b, 24, FrameH - 82);
                g.DrawString("Esc       返回 / 关闭", _fSmall, b, 24, FrameH - 60);
            }
            using (SolidBrush b = new SolidBrush(Cgreen)) g.FillEllipse(b, 24, FrameH - 22, 6, 6);
            using (SolidBrush b = new SolidBrush(Csub)) g.DrawString(BuildInfo.Version + " · 本地记录 365 天", _fSmall, b, 38, FrameH - 28);
        }

        private void PaintSidebarNavigationHint(Graphics g, float y)
        {
            using (SolidBrush brush = new SolidBrush(Csub))
            using (Pen pen = new Pen(Csub, 1.4f))
            {
                const float x = 24f;
                const float arrowW = 7f;
                const float gap = 4f;
                g.DrawString("1—9 /", _fSmall, brush, x, y);
                float arrowX = x + g.MeasureString("1—9 / ", _fSmall).Width + 1f;
                float centerY = y + _fSmall.GetHeight(g) * 0.48f;
                DrawSidebarArrow(g, pen, arrowX, centerY, true);
                arrowX += arrowW + gap;
                DrawSidebarArrow(g, pen, arrowX, centerY, false);
                float labelX = arrowX + arrowW + gap + 2f;
                g.DrawString("切换页面", _fSmall, brush, labelX, y);
            }
        }

        private static void DrawSidebarArrow(Graphics g, Pen pen, float x, float centerY, bool left)
        {
            float tipX = left ? x : x + 7f;
            float tailX = left ? x + 7f : x;
            g.DrawLine(pen, tailX, centerY, tipX, centerY);
            g.DrawLine(pen, left ? x + 3f : x + 4f, centerY - 3f, tipX, centerY);
            g.DrawLine(pen, left ? x + 3f : x + 4f, centerY + 3f, tipX, centerY);
        }

        /// <summary>
        /// 页脚上的按钮:在窗口坐标里画,但命中区按内容坐标登记(页脚不参与内容平移)。
        /// 直接往 _chips 里塞窗口坐标就是 1.8.1 里「在报告中查看点不动」的那个偏移 bug。
        /// </summary>
        private void PaintFooterChip(Graphics g, RectangleF windowRect, string text, int id, Color? dot = null)
        {
            PointF p = ToBase(_mouse);
            bool hov = windowRect.Contains(p);
            using (GraphicsPath path = RoundedRect(windowRect.X, windowRect.Y, windowRect.Width, windowRect.Height, 8))
            {
                using (SolidBrush b = new SolidBrush(hov ? Ccard2 : Ccard)) g.FillPath(b, path);
                using (Pen pen = new Pen(Cline)) g.DrawPath(pen, path);
            }
            RectangleF textRect = windowRect;
            if (dot.HasValue)
            {
                using (SolidBrush mark = new SolidBrush(dot.Value))
                    g.FillEllipse(mark, windowRect.X + 12, windowRect.Y + windowRect.Height / 2f - 3.5f, 7, 7);
                textRect = new RectangleF(windowRect.X + 22, windowRect.Y, windowRect.Width - 24, windowRect.Height);
            }
            using (SolidBrush b = new SolidBrush(hov ? Ctext : Csub))
            using (StringFormat format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(text, _fChip, b, textRect, format);
            _chipLedger.Add(id, ToContent(windowRect));
        }

        /// <summary>
        /// 页脚主按钮(实心 Accent 底 + OnAccent 描边)。downloadGlyph 为 true 时在文字左侧画一个
        /// 下载箭头,箭头与文字按整体宽度居中;以前「导出 CSV」是自己一份内联绘制,没有描边、
        /// 文字钉死在 (947,685)、也不进 _chips,和「保存 Markdown」长得不一样且键盘摸不到。
        /// </summary>
        private void PaintFooterPrimaryChip(Graphics g, RectangleF windowRect, string text, int id, bool downloadGlyph)
        {
            PointF p = ToBase(_mouse);
            bool hov = windowRect.Contains(p);
            // 命中区登记的是内容坐标,按下点也是内容坐标;这里换回窗口坐标再比。
            bool down = _pressing
                && windowRect.Contains(new PointF(_pressPoint.X + ContentX, _pressPoint.Y + ContentY));
            using (GraphicsPath path = RoundedRect(windowRect.X, windowRect.Y, windowRect.Width, windowRect.Height, 8))
            {
                using (SolidBrush b = new SolidBrush(hov ? ArtTheme.Mix(Cblue, Ctext, 0.18) : Cblue)) g.FillPath(b, path);
                using (Pen pen = new Pen(ArtTheme.Current.OnAccent, 1.4f)) g.DrawPath(pen, path);
                if (down)
                    using (SolidBrush scrim = new SolidBrush(Color.FromArgb(52, Color.Black))) g.FillPath(scrim, path);
            }
            Color ink = ArtTheme.Current.OnAccent;
            if (downloadGlyph)
            {
                const float glyphW = 11f, glyphGap = 6f;
                SizeF textSize = g.MeasureString(text, _fChip);
                float left = windowRect.X + (windowRect.Width - (glyphW + glyphGap + textSize.Width)) / 2f;
                float mid = windowRect.Y + windowRect.Height / 2f;
                float cx = left + glyphW / 2f;
                using (Pen pen = new Pen(ink, 1.4f))
                {
                    g.DrawLine(pen, cx, mid - 7, cx, mid + 2);
                    g.DrawLine(pen, cx - 3, mid - 1, cx, mid + 2);
                    g.DrawLine(pen, cx + 3, mid - 1, cx, mid + 2);
                    g.DrawLine(pen, cx - 5, mid + 5, cx + 5, mid + 5);
                }
                using (SolidBrush b = new SolidBrush(ink))
                using (StringFormat format = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                    g.DrawString(text, _fChip, b, new RectangleF(left + glyphW + glyphGap, windowRect.Y + (down ? 1f : 0f), textSize.Width + 8f, windowRect.Height), format);
            }
            else
            {
                using (SolidBrush b = new SolidBrush(ink))
                using (StringFormat format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(text, _fChip, b, new RectangleF(windowRect.X, windowRect.Y + (down ? 1f : 0f), windowRect.Width, windowRect.Height), format);
            }
            _chipLedger.Add(id, ToContent(windowRect));
        }

        private void PaintFooter(Graphics g)
        {
            using (Pen p = new Pen(Cline)) g.DrawLine(p, 200, FrameH - 58, FrameRight, FrameH - 58);
            // 命中区只在真的画出「导出 CSV」时才有效。以前这里无条件先写死坐标,而日报/字符内容
            // 分支又提前 return,于是 _exportRect 会残留成 (912,680,120,28) —— OnMouseClick 里
            // Hit(_exportRect) 排在 _chips 之前,正好把日报页「保存 Markdown」的 912~1032 抢走。
            // 先清空,再由导出分支自己赋值,顺序上就不可能再抢。
            _exportRect = RectangleF.Empty;
            if (_medalHall)
            {
                AppText(g, _medalStatus, _fSmall, Csub, new RectangleF(200, FrameH - 41, FrameRight - 200, 24), false);
                return;
            }
            // 字符内容页没有对应的统计报告(那份数据不进 stats.txt),所以不挂这个入口 ——
            if (_tab == TabId.Text)
            {
                // 字符内容页没有对应的统计报告,这个位置放「重新读取」。
                PaintFooterChip(g, new RectangleF(FrameRight - 232, FrameH - 44, 104, 28), "重新读取", 404);
                // 3.0:一份数据都没有时,把「需要装什么」摆在页脚 —— 用户落到这一页最常见的原因
                // 就是还没装小狼毫/雾凇/记录插件,而不是日志坏了。
                if (_textPageMode == 1 ? _hanziSnapshot == null || _hanziSnapshot.Unlocked == 0 : _rimeStats == null || !_rimeStats.HasData)
                {
                    // 从 440 起排:左边 200..~425 是「昨日报告已归档」状态徽标,不能压上去。
                    PaintFooterChip(g, new RectangleF(440, FrameH - 44, 100, 28), "下载小狼毫", 430);
                    PaintFooterChip(g, new RectangleF(548, FrameH - 44, 100, 28), "雾凇拼音", 431);
                    PaintFooterChip(g, new RectangleF(656, FrameH - 44, 100, 28), "记录插件", 432);
                }
            }
            if (_tab == TabId.Day)
            {
                // 日报页:导出换成「复制简报」和蓝色主按钮「保存 Markdown」。
                // Step 3c:战报入口与打码开关(键盘可达,经 _chips 登记)
            PaintFooterChip(g, new RectangleF(FrameRight - 476, FrameH - 44, 108, 28), "生成战报长图", 426);
            PaintFooterChip(g, new RectangleF(FrameRight - 360, FrameH - 44, 108, 28),
                PrivacyMask.Enabled ? "打码 开" : "打码 关", 425);
            PaintFooterChip(g, new RectangleF(FrameRight - 244, FrameH - 44, 108, 28), "复制简报", 424);
                PaintFooterPrimaryChip(g, new RectangleF(FrameRight - 128, FrameH - 44, 124, 28), "保存 Markdown", 423, false);
                if(!_loaderVisible)
                {
                    bool archived = _dayReportArchived;
                    bool saveFailed = !string.IsNullOrEmpty(Store.LastSaveError);
                    bool statusShown = _status.Length > 0 && DateTime.UtcNow < _statusUntil;
                    InsightSemanticColors semantic = InsightSemanticColors.Current;
                    // 失败不能继续穿成功的绿:状态色由语义令牌决定,不再由「这里恰好用了 Cgreen」决定。
                    Color tone = saveFailed ? semantic.StatusDanger : semantic.StatusSuccess;
                    RectangleF badge = new RectangleF(200, FrameH - 44, 330, 26);
                    using (GraphicsPath path = RoundedRect(badge.X, badge.Y, badge.Width, badge.Height, 13))
                    {
                        using (SolidBrush fill = new SolidBrush(Color.FromArgb(archived ? 14 : 8, tone))) g.FillPath(fill, path);
                        using (Pen edge = new Pen(Color.FromArgb(archived ? 55 : 30, tone))) g.DrawPath(edge, path);
                    }
                    using (SolidBrush dot = new SolidBrush(tone)) g.FillEllipse(dot, badge.X + 10, badge.Y + 9, 7, 7);
                    string badgeText = saveFailed ? "⚠ 本地保存失败"
                        : statusShown ? _status
                        : archived ? "✓ 已归档至本地日报目录" : "日报尚未归档 · 点击打开目录";
                    AppText(g, badgeText, _fSmall,
                        archived || statusShown || saveFailed ? Ctext : Csub,
                        new RectangleF(badge.X + 24, badge.Y + 4, badge.Width - 34, 18), false);
                    _chipLedger.Add(425, ToContent(badge));
                }
                return;
            }
            // 导出 CSV 与「保存 Markdown」是同一类主按钮,走同一个绘制函数:
            // 补上 OnAccent 描边、图标与文字整体居中,并登记进 _chips 以便 Tab / Enter 触发。
            _exportRect = new RectangleF(FrameRight - 120, FrameH - 44, 120, 28);
            PaintFooterPrimaryChip(g, _exportRect, "导出 CSV", ExportChipId, true);
            // 页码提示行按窗口高定位:旧版写死 683(只在 724 高的基准窗口成立),
            // 2K 下它会飘到页面中部,压在日常卡片上(各页 2K 截图里那条游离的灰字)。
            if(!_loaderVisible)
                PaintFooterStatus(g, StatusText(FooterHint()), new RectangleF(200, FrameH - 41, Math.Max(240f, FrameRight - 640), 24));
        }

        internal static Color PeripheralHealthDotColor()
        {
            int lowest = PeripheralBattery.LowestLevel;
            return lowest > 100 ? Csub : lowest <= 10 ? Cred : lowest <= 25 ? Corange : Cgreen;
        }

        private void PaintFooterStatus(Graphics g, string text, RectangleF area)
        {
            if (text != null && text.StartsWith("昨日日报已生成", StringComparison.Ordinal))
            {
                string suffix = text.Length > 7 ? text.Substring(7).TrimStart(':', '：') : "";
                string badgeText = "✓ 昨日日报已归档" + (suffix.Length > 0 ? " · " + suffix : "");
                SizeF badgeMeasure = g.MeasureString(badgeText, _fSmall);
                float badgeWidth = Math.Min(area.Width, badgeMeasure.Width + 40);
                RectangleF badge = new RectangleF(area.X, FrameH - 44, badgeWidth, 26);
                using (GraphicsPath path = RoundedRect(badge.X, badge.Y, badge.Width, badge.Height, 13))
                {
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(14, Cgreen))) g.FillPath(fill, path);
                    using (Pen edge = new Pen(Color.FromArgb(55, Cgreen))) g.DrawPath(edge, path);
                }
                using (SolidBrush dot = new SolidBrush(Cgreen)) g.FillEllipse(dot, badge.X + 10, badge.Y + 9, 7, 7);
                AppText(g, badgeText, _fSmall, Ctext,
                    new RectangleF(badge.X + 24, badge.Y + 4, badge.Width - 34, 18), false);
                _chipLedger.Add(46, ToContent(badge));
                return;
            }
            AppText(g, text, _fSmall, Csub, area, false);
        }

        /// <summary>页脚提示(也用于 Ctrl+C 复制「你在看什么」)。</summary>
        private string FooterHint()
        {
            if (_medalHall) return "荣誉勋章馆 · " + _medalStatus;
            if (_tab == TabId.Keys && _keySubview == 1) return PeripheralBattery.Diagnosis;
            string allNote = StatsTimeRangeResolver.AllAvailableCoverageNote();
            return _tab == TabId.Apps ? (_appView == 1 ? "APM = 每分钟击键+点击 · 只统计前台活跃 ≥60 秒的应用 · 悬停看明细"
                                              : _appView == 2 ? "时长占比 = 该应用前台活跃 ÷ 全部应用前台活跃 · 图例右侧同时给出 APM"
                                              : "按捕获时的前台窗口归因 · 分类可手动调整 · 本页导出应用明细")
                    + (_appDays == 0 ? " · " + allNote : "")
                    : _tab == TabId.Day ? DayFooterHint()
                    : _tab == TabId.Text ? TextFooterHint()
                    : _tab == TabId.Trend && _trendHourly ? "均值不含当前小时 · 数值仅为已采集部分 · 本页导出小时明细"
                    : _tab == TabId.Trend ? "今日仍在累计 · 末段虚线 · 灰带=未运行 · 环比按昨日同时段" + (_trendCompare ? " · 已叠加较上期均值" : "") + (_trendRange == 5 ? " · " + allNote : "")
                    : _tab == TabId.Hours ? RhythmFooterHint() + (_hourRange == 5 && _hourView == RhythmViewMatrix && _matrixMode == 0 ? " · " + allNote : "")
                    : _tab == TabId.Keys && _keyView == 2 ? (_keyMetric == 1 ? "物理键位热力 · 按住时长口径:逐键累计,悬停看平均与最长 · 右上角切换配列 · 导出同时包含两种口径" : "物理键位热力 · 长按计一次 · 右上角切换配列 · 导出包含配列外已归位按键") + (_keyRange == 5 ? " · " + allNote : "")
                    : _tab == TabId.Keys && _keyView == 1 ? "首次按下计 1 次 · 长按去重 · 左右合并 · 本页导出组合动作" + (_keyRange == 5 ? " · " + allNote : "")
                    : _tab == TabId.Keys && _keyMetric == 1 ? "按住时长自 v1.7.3 起采集，更早的日期没有数据 · 长按只计一次 · 可切换时间范围 · 本页导出按住时长明细" + (_keyRange == 5 ? " · " + allNote : "")
                    : _tab == TabId.Keys ? (_keyRange == 5 ? allNote : "")
                    : _tab == TabId.Heat ? (_clickActionView ? ClickRangeName() + " · 鼠标动作 · 方向/甩动/拖拽/点击均来自相对鼠标数据" : "九宫格按所选屏幕计算 · 单屏放大可看更细的格位 · " + (ClickStatsRange() == StatsTimeRange.AllAvailable ? ClickCoverageNote() : "位置明细保留 30 天"))
                    : _tab == TabId.Overview ? "本段 " + (ActivityMonitor.CurrentSession == null ? "未在计时" : ActivityMonitor.FormatDuration(ActivityMonitor.CurrentSession.Seconds)) + " · 今日峰值 " + Store.Today.PeakApm + " APM · 实时键 " + LiveRate.KeysPerMin + " / 点 " + LiveRate.ClicksPerMin
                        + (_distributionPeriod == 5 ? " · " + allNote : "")
                    : "鼠标路程为 DPI 估算值 · 设置后开始累计 · 原光标路程见导出文件";
        }

        /// <summary>短暂状态提示(2.5 秒),用于「已复制」这类反馈。</summary>
        private void SetStatus(string text)
        {
            _status = text ?? "";
            _statusUntil = DateTime.UtcNow.AddMilliseconds(2500);
            ClearHoverCache();
            // 只刷页脚本身:状态文案不参与动画,不再用 2.5 s 假通道拖整窗。
            int footerY = (int)Math.Floor((FrameH - 44f) * _s);
            Invalidate(new Rectangle((int)(200 * _s), footerY, (int)(830 * _s), (int)(28 * _s)));
        }
        /// <summary>页脚要显示的文字:状态提示优先,过期后回到本页提示。</summary>
        private string StatusText(string hint)
        {
            // 保存失败优先级高于普通提示:这是可能丢数据的持久错误,必须一直可见。
            string saveError = Store.LastSaveError;
            if (!string.IsNullOrEmpty(saveError))
                return "⚠ 本地保存失败：" + (saveError.Length > 72 ? saveError.Substring(0, 72) + "…" : saveError);
            if (_status.Length > 0 && DateTime.UtcNow < _statusUntil) return _status;
            if (_status.Length > 0) _status = "";
            return hint;
        }
        /// <summary>Ctrl+C:优先复制悬停元素的明细,否则复制本页提示(含当前筛选)。</summary>
        internal string CopyText()
        {
            string text = _hoverDetail.Length > 0 ? _hoverDetail : FooterHint();
            try { Clipboard.SetText(text); SetStatus("已复制：" + (text.Length > 60 ? text.Substring(0, 60) + "…" : text)); }
            catch (Exception) { SetStatus("剪贴板不可用，已在页脚显示内容"); }
            return text;
        }
        /// <summary>激活当前键盘选中的 chip(供测试与 Enter 使用)。</summary>
        internal bool ActivateFocusedChip()
        {
            if (_chipFocus < 0 || _chipFocus >= _chips.Count || _chipFocus >= _chipIds.Count) return false;
            ApplyChip(_chipIds[_chipFocus]);
            StartSoftTransition();
            Invalidate();
            return true;
        }

        /// <summary>
        /// Tab 选中的 chip 画一圈焦点环。_chips 记的是内容坐标(页脚按钮也按内容坐标登记),
        /// 这里已经恢复成窗口坐标,所以要补上 ContentX/ContentY 的偏移。
        /// 换页/换视图后控件集合变了,下标越界时清掉焦点,避免环压在无关控件上。
        /// </summary>
        private void PaintFocusRing(Graphics g)
        {
            if (_chipFocus < 0) { _chipFocusId = -1; return; }
            if (_chipFocusId >= 0)
            {
                int found = -1;
                for (int i = 0; i < _chipIds.Count; i++)
                    if (_chipIds[i] == _chipFocusId) { found = i; break; }
                if (found < 0)
                {
                    // 模块被隐藏后，焦点按 id 迁移到最近的可见父级(时间轴 / 子视图主卡)。
                    int parent = _tab == TabId.Hours && IsTimelineView ? RhythmTimelineChipId : RhythmSubviewChipId;
                    for (int i = 0; i < _chipIds.Count; i++)
                        if (_chipIds[i] == parent) { found = i; break; }
                    if (found < 0) { _chipFocus = -1; _chipFocusId = -1; return; }
                }
                _chipFocus = found;
                _chipFocusId = _chipIds[_chipFocus];
            }
            if (_chipFocus >= _chips.Count) { _chipFocus = -1; _chipFocusId = -1; return; }
            RectangleF focus = _chips[_chipFocus];
            bool contentFocus = _tab == TabId.Hours
                && (IsTimelineView ? _insightLayout != null : _subviewLayout != null);
            GraphicsState state = g.Save();
            try
            {
                if (contentFocus)
                {
                    RectangleF view = IsTimelineView && _insightLayout != null ? _insightLayout.Viewport
                        : _subviewLayout != null ? _subviewLayout.Viewport : RectangleF.Empty;
                    if (view.Width > 0f && view.Height > 0f)
                        g.SetClip(new RectangleF(ContentX + view.X - 2f, ContentY + view.Y - 2f,
                            view.Width + 4f, view.Height + 4f), CombineMode.Intersect);
                }
                Color ringColor = contentFocus ? InsightSemanticColors.Current.InteractionFocus : Ccyan;
                UiPrimitives.FocusRing(g,
                    new RectangleF(focus.X + ContentX - UiPrimitives.Metrics.FocusRingOutset,
                        focus.Y + ContentY - UiPrimitives.Metrics.FocusRingOutset,
                        focus.Width + UiPrimitives.Metrics.FocusRingOutset * 2f,
                        focus.Height + UiPrimitives.Metrics.FocusRingOutset * 2f),
                    StepChipRadius + 1f, ringColor);
            }
            finally { g.Restore(state); }
        }

        /// <summary>主题侧栏图标的编号。数组比标签页少一项时夹到末项,不让以后加页变成运行时越界。</summary>
        private static int NavSymbolFor(int index)
        {
            int[] symbols = GujianArt.Active ? GujianArt.NavSymbols
                : OriArt.Active ? OriArt.NavSymbols
                : EuroTruckArt.Active ? EuroTruckArt.NavSymbols
                : WuxiaArt.Active ? WuxiaArt.NavSymbols
                : BalatroArt.Active ? BalatroArt.NavSymbols : null;
            if (symbols == null || symbols.Length == 0) return index;
            return symbols[Math.Max(0, Math.Min(index, symbols.Length - 1))];
        }

        /// <summary>主题的页面英文名,同样夹取末项。</summary>
        private static string PageLabelFor(int index)
        {
            string[] labels = GujianArt.Active ? GujianArt.PageLabels
                : OriArt.Active ? OriArt.PageLabels
                : EuroTruckArt.Active ? EuroTruckArt.PageLabels
                : WuxiaArt.Active ? WuxiaArt.PageLabels
                : BalatroArt.Active ? BalatroArt.PageLabels
                : MinecraftArt.Active ? MinecraftArt.PageLabels
                : ResidentArt.Active ? ResidentArt.PageLabels
                : HaloArt.Active ? HaloArt.PageLabels : null;
            if (labels == null || labels.Length == 0) return "";
            return labels[Math.Max(0, Math.Min(index, labels.Length - 1))];
        }

        private void DrawGlyph(Graphics g, int kind, float x, float y, Color color)
        {
            using (Pen p = new Pen(color, 1.5f))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                if (kind == 0)
                {
                    g.DrawRectangle(p, x, y, 6, 6); g.DrawRectangle(p, x + 10, y, 6, 6);
                    g.DrawRectangle(p, x, y + 10, 6, 6); g.DrawRectangle(p, x + 10, y + 10, 6, 6);
                }
                else if (kind == 1)
                    g.DrawLines(p, new PointF[] { new PointF(x, y + 14), new PointF(x + 5, y + 8), new PointF(x + 10, y + 11), new PointF(x + 16, y + 2) });
                else if (kind == 2)
                {
                    g.DrawEllipse(p, x, y, 16, 16); g.DrawLine(p, x + 8, y + 3, x + 8, y + 8); g.DrawLine(p, x + 8, y + 8, x + 12, y + 10);
                }
                else if (kind == 4)
                {
                    g.DrawRectangle(p, x, y, 16, 16);
                    g.DrawLine(p, x, y + 5, x + 16, y + 5);
                    g.DrawLine(p, x + 5, y + 5, x + 5, y + 16);
                }
                else if (kind == 6)
                {
                    // 第 7 页「字符内容」:一张纸 + 三行字,最后一行短。
                    g.DrawRectangle(p, x, y, 16, 16);
                    g.DrawLine(p, x + 3, y + 5, x + 13, y + 5);
                    g.DrawLine(p, x + 3, y + 9, x + 13, y + 9);
                    g.DrawLine(p, x + 3, y + 13, x + 9, y + 13);
                }
                else
                {
                    for (int i = 0; i < 3; i++)
                    { g.DrawLine(p, x, y + 3 + i * 5, x + 1, y + 3 + i * 5); g.DrawLine(p, x + 5, y + 3 + i * 5, x + 16 - i * 3, y + 3 + i * 5); }
                }
            }
        }

        // ---------------------------------------------------------------- 标签页:总览

        /// <summary>
        /// 带分帧缓存的按键排行。总览页在实时击键时约 25fps 重绘,而「分布环」与「Top5 迷你卡」
        /// 每帧各要一次全量 KeyCounts 聚合 + 排序 —— 这是 Gen0 抖动的主要来源。
        /// 失效条件全部 O(1):窗口起点、有记录的天数、今天的击键数。
        /// 后两者合起来覆盖「跨天翻页 / 导入补数据 / 今天继续敲」三种会改变结果的情形。
        /// slot 用来区分两个不同窗口的缓存(否则分布环与 Top5 会互相顶掉,永远命中不到)。
        /// </summary>
        internal List<KeyValuePair<string, long>> CachedKeyRanking(int slot, DateTime from)
        {
            RankCache cache = _rankCaches[slot];
            int days = Store.History.Count;
            long live = Store.Today == null ? 0L : Store.Today.Keys;
            if (cache.List != null && cache.From == from && cache.Days == days && cache.Live == live)
                return cache.List;
            List<DayRecord> daysList = new List<DayRecord>();
            foreach (DayRecord day in Store.SnapshotHistory())
                if (day.Date >= from && day.Date <= DateTime.Today) daysList.Add(day);
            cache.List = Analysis.KeyRanking(daysList);
            cache.From = from;
            cache.Days = days;
            cache.Live = live;
            return cache.List;
        }


        /// <summary>示例模式切换后,所有按「数据指纹」缓存的聚合都必须失效。</summary>
        private void ResetDataCaches()
        {
            _clickCache = null;
            _clickStamp = null;
            _mouseActionCache = null;
            _mouseActionRange = -1;
            _mouseActionSignature = 0;
            _detailVisual = null;
            Motion.StopAll();
        }

        /// <summary>
        /// 冷启动引导:全新安装、零数据时占据总览页。
        /// 给两条明确的下一步 —— 先看示例效果,或去开启 Rime 中文统计。
        /// 只要产生任何一条记录,这里就再也不会被调用。
        /// </summary>
        private void PaintFreshGuide(Graphics g)
        {
            _overviewTiles.Clear();
            _activityRect = RectangleF.Empty;
            _sessionsRect = RectangleF.Empty;

            float top = Cy;
            PaintCard(g, Cx, top, Cw, 190, null);
            using (Font title = new Font("Microsoft YaHei UI", 19, FontStyle.Bold, GraphicsUnit.Pixel))
                AppText(g, "欢迎使用，先看一眼完整效果", title, Ctext, new RectangleF(Cx + 26, top + 16, Cw - 52, 30), false);
            AppText(g, "你还没有任何键鼠记录。示例预览是一份纯内存的模拟数据，覆盖总览 / 趋势 / 按键 / 热区 / 洞察等九个页面。",
                _fBody, Csub, new RectangleF(Cx + 26, top + 50, Cw - 52, 22), false);
            AppText(g, "预览期间会暂停统计，且绝不写入你的存档；随时点「退出预览」即可回到真实数据。",
                _fBody, Csub, new RectangleF(Cx + 26, top + 72, Cw - 52, 22), false);

            RectangleF button = new RectangleF(Cx + 26, top + 100, 152, 36);
            _chips.Add(button);
            _chipIds.Add(SampleStartChipId);
            PaintChip(g, button, "体验示例数据", true, null);

            string[] steps = { "① 先用一会儿电脑", "② 回来这里看真实数据", "③ 中文统计 → 开启 Rime" };
            for (int i = 0; i < steps.Length; i++)
                AppText(g, steps[i], _fSmall, Csub, new RectangleF(Cx + 200 + i * 200, top + 109, 190, 20), false);

            // 探测结果由空闲预热阶段准备;绘制路径绝不解析外部 CSV。
            bool found = _rimeProbe == 1;
            string path = RimeTextStats.DefaultPath;
            AppText(g, found ? "中文上屏字数：已检测到 Rime 日志 · 字符内容页已可用"
                             : "中文上屏字数：如需统计，请开启 Rime commit_log",
                _fSmall, found ? Cgreen : Csub, new RectangleF(Cx + 26, top + 146, Cw - 52, 18), false);
            AppText(g, string.IsNullOrEmpty(path) ? "期望位置：无法解析 %APPDATA%" : "期望位置：" + path,
                _fAxis, Csub, new RectangleF(Cx + 26, top + 166, Cw - 52, 16), false);
        }
        /// <summary>
        /// 示例预览横幅:压在主面板顶部(标题与时钟之间),常驻可见并带一键退出。
        /// 画在 g.Restore 之后 = 窗口坐标;登记 chip 时要换回内容坐标,命中测试才准。
        /// </summary>
        /// <summary>
        /// 读取失败横幅。Store.LoadFailed 之前只出现在托盘提示里 —— 界面上看,「文件读不出来」和
        /// 「你还没有数据」长得一模一样,而此时 Save 被整体拒绝,用户会在毫不知情的情况下继续用下去。
        /// 这条横幅常驻、不可关闭,并给出唯一的恢复动作:打开数据目录。
        /// 与示例预览横幅共用 124..156 那条空带;两者同时成立时本条优先 —— 预览状态会自动退出,读取失败不会。
        /// </summary>
        private void PaintLoadFailedBanner(Graphics g)
        {
            if (!Store.LoadFailed) return;
            InsightSemanticColors semantic = InsightSemanticColors.Current;
            RectangleF banner = new RectangleF(ContentX + 22, 124, BW - ContentX - 22 - 40, 32);
            using (GraphicsPath path = RoundedRect(banner.X, banner.Y, banner.Width, banner.Height, 16))
            {
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(40, semantic.StatusDanger))) g.FillPath(fill, path);
                using (Pen edge = new Pen(Color.FromArgb(155, semantic.StatusDanger))) g.DrawPath(edge, path);
            }
            using (SolidBrush dot = new SolidBrush(semantic.StatusDanger))
                g.FillEllipse(dot, banner.X + 14, banner.Y + 12, 8, 8);
            AppText(g, "⚠ 统计文件读取失败：本次运行不会保存任何数据，原文件未被改动。"
                + (SampleData.Active ? "（当前为示例预览模式）" : ""),
                _fSmall, Ctext, new RectangleF(banner.X + 30, banner.Y + 6, banner.Width - 140, 20), false);
            RectangleF open = new RectangleF(banner.Right - 112, banner.Y + 3, 104, 26);
            _chips.Add(ToContent(open));
            _chipIds.Add(LoadFailedOpenFolderChipId);
            PaintChip(g, open, "打开数据目录", true, null);
        }

        private void PaintSampleBanner(Graphics g)
        {
            if (!SampleData.Active || Store.LoadFailed) return;
            // 摆在副标题下方的整行空白带(124..156):页面内容从 ContentY+Cy=162 才开始,
            // 左侧的「今日 · 累积中」徽标与右侧时钟都在它上方,三者互不相撞。
            RectangleF banner = new RectangleF(ContentX + 22, 124, BW - ContentX - 22 - 40, 32);
            using (GraphicsPath path = RoundedRect(banner.X, banner.Y, banner.Width, banner.Height, 16))
            {
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(40, Cblue))) g.FillPath(fill, path);
                using (Pen edge = new Pen(Color.FromArgb(155, Cblue))) g.DrawPath(edge, path);
            }
            using (SolidBrush dot = new SolidBrush(Cblue))
                g.FillEllipse(dot, banner.X + 14, banner.Y + 12, 8, 8);
            AppText(g, "当前为示例预览模式：预览期间暂停统计、不计入真实数据，退出后自动恢复", _fSmall, Ctext,
                new RectangleF(banner.X + 30, banner.Y + 6, banner.Width - 140, 20), false);
            RectangleF quit = new RectangleF(banner.Right - 96, banner.Y + 3, 88, 26);
            _chips.Add(ToContent(quit));
            _chipIds.Add(SampleExitChipId);
            PaintChip(g, quit, "退出预览", true, null);
        }

        private void PaintOverview(Graphics g)
        {
            DayRecord today = Store.Today;
            _overviewTiles.Clear();
            _activityRect = RectangleF.Empty;
            _sessionsRect = RectangleF.Empty;

            // 全新安装、零数据:顶部区块让位给冷启动引导。
            // 下方的分布卡照常绘制 —— chip 305/303/304/306 等仍然登记,Tab 顺序与既有回归用例不变。
            if (SampleData.IsFreshNow())
            {
                PaintFreshGuide(g);
            }
            else
            {
                PaintOverviewHero(g, today);
                PaintOverviewSlimRow(g, today);
            }

            float cardY = Cy + 208f;          // 306,与旧版两张卡的落点逐像素一致
            float cardH = 234f + ElasticH;   // 基准 234,窗口变高时向下拉伸

            // 左卡:按键分布。绘制顺序 = Tab 顺序:
            //   Top 10 ▾ → 鼠标 → 键盘 → 今日 / 本周 / 本月 / 本年
            // 旧顺序把 Top N 放在键盘绘制函数内部、晚于鼠标/键盘两颗,于是按 Tab 会
            // 「右(鼠标) → 更右(键盘) → 回跳左(Top N) → 甩到最左列(今日)」。
            // A 批:左右双卡按 Cw 比例切分(基准 832 宽时左卡仍是 404,旧版逐像素一致)
            float ovLeft = Cw * 0.485f;
            float ovGap = 17f;
            PaintCard(g, Cx, cardY, ovLeft, cardH, "按键分布");
            _distributionLegendSlices.Clear();
            _distributionLegendRects.Clear();
            if (_overviewKeyboard) PaintDistributionTopChip(g, Cx, cardY);
            PaintDistributionModeChips(g, Cx, cardY);
            if (cardH < 234f)
            {
                // 150%/175% @ 1080p:卡片被工作区压矮,环与竖排周期胶囊放不下,
                // 切换成“横排周期 + 一行摘要”的紧凑形态,绝不越过卡片底边。
                PaintCompactOverviewDistribution(g, Cx, cardY, ovLeft, cardH);
            }
            else
            {
                PaintDistributionPeriodChips(g, Cx, cardY, cardH, ovLeft);
                if (_overviewKeyboard) PaintKeyboardDistribution(g, Cx, cardY, cardH, ovLeft);
                else PaintInputDistribution(g, Cx, cardY, ovLeft, cardH);
            }

            // 右卡:最常按键(累计)。3.0:条数随卡片高度扩展 —— 基准 5 条(178px ÷ 34px),
            // 2K 下自动换成 Top 14 并均匀分布,不再把 5 根条摊到 900px 上。
            float topCardBody = cardH - 56;
            int topRows = TopKeysRows(topCardBody);
            string topNote = "Top " + topRows + " · 累计";
            if (StatsTimeRangeResolver.EarliestArchiveMonthStart().HasValue) topNote += " · 仅可用逐日明细";
            PaintCard(g, Cx + ovLeft + ovGap, cardY, Cw - ovLeft - ovGap, cardH, "最常按键", topNote);
            PaintTopKeysMini(g, Cx + ovLeft + ovGap + 20, cardY + 40, Cw - ovLeft - ovGap - 40, topCardBody, topRows);

            // 底部洞察:基准窗口下正好 42px,给三张卡;窗口被压矮时退回单行摘要。
            float insightY = cardY + cardH + 8f;
            PaintOverviewInsights(g, insightY, PageBottom - insightY);
        }

        /// <summary>
        /// 总览顶部的主角卡:今日输入(击键 + 点击 + 滚轮)一个大数 + 24 小时走势。
        /// 旧版八张等权数字卡谁都不突出,眼睛没有落点;这里把「今天动了多少」抬成唯一的主角,
        /// 其余七项降级到下面一行小卡。占位仍是 Cy..Cy+208,下方两张卡的落点不变。
        /// 走势与环比只覆盖击键 + 点击 —— 滚轮没有逐小时桶,画进去只能靠编。
        /// </summary>
        private void PaintOverviewHero(Graphics g, DayRecord today)
        {
            const float h = 124f, leftW = 340f;
            float x = Cx, y = Cy, w = Cw;
            PaintCardBase(g, x, y, w, h);
            _overviewTiles.Add(new RectangleF(x, y, w, h));   // 1.8.0:点击下钻用,序号 0 = 输入

            AppText(g, "今日输入", _fBody, Csub, new RectangleF(x + 22, y + 12, 70, 18), false);
            AppText(g, "击键 + 点击 + 滚轮", _fAxis, Color.FromArgb(150, Csub),
                new RectangleF(x + 82, y + 14, 160, 16), false);
            long total = today.Keys + today.Clicks + today.Wheel;
            AppText(g, Analysis.FmtCount(Motion.Roll("ov-input", total, 160)), _fHeroNum, Ctext,
                new RectangleF(x + 20, y + 30, leftW - 40, 54), false);
            PaintOverviewKpiBadge(g, x + leftW - 50, y + 13, Cblue, OverviewKpiSymbol());

            // 环比只用 TrendCutoff:今天还没过完,拿半天比整天会砸出 -95% 这种假暴跌。
            TrendCutoff.Comparison compare = TrendCutoff.Compare(today,
                Analysis.GetDay(DateTime.Today.AddDays(-1)), 4, DateTime.Now);
            string delta = TrendCutoff.DeltaText(compare);
            Color ink = Csub;
            if (compare != null && compare.Available && !compare.NoInputToday)
            {
                double percent = compare.Percent.HasValue ? compare.Percent.Value : 0;
                double shown = Math.Round(percent, MidpointRounding.AwayFromZero);
                if (shown != 0)
                {
                    ink = percent < 0 ? Cred : Cgreen;
                    delta = (percent < 0 ? "▼ " : "▲ ") + delta;
                }
            }
            using (SolidBrush b = new SolidBrush(ink)) g.DrawString(delta, _fBody, b, x + 22, y + 94);
            float deltaW = g.MeasureString(delta, _fBody).Width;
            string note = TrendCutoff.NoteText(compare);
            if (compare != null && compare.Available) note += " · 不含滚轮";
            AppText(g, note, _fAxis, Csub,
                new RectangleF(x + 30 + deltaW, y + 95, Math.Max(20f, leftW - 40 - deltaW), 16), false);

            float rx = x + leftW, rw = w - leftW;
            using (Pen pen = new Pen(Color.FromArgb(34, Ctext))) g.DrawLine(pen, rx, y + 16, rx, y + h - 16);
            AppText(g, "24 小时走势 · 击键 + 点击", _fSmall, Csub, new RectangleF(rx + 20, y + 11, 240, 16), false);

            long[] hour = new long[24];
            for (int i = 0; i < 24; i++)
                hour[i] = (today.HourKeys != null && i < today.HourKeys.Length ? today.HourKeys[i] : 0)
                        + (today.HourClicks != null && i < today.HourClicks.Length ? today.HourClicks[i] : 0);
            int points = Math.Max(2, Math.Min(24, DateTime.Now.Hour + 1));
            int peak = 0;
            for (int i = 1; i < points; i++) if (hour[i] > hour[peak]) peak = i;
            if (hour[peak] > 0)
                AppText(g, "峰值 " + peak.ToString("00", CultureInfo.InvariantCulture) + ":00 · "
                    + Analysis.FmtCount(hour[peak]) + " 次", _fAxis, Csub,
                    new RectangleF(rx + rw - 20 - 220, y + 11, 220, 16), true);

            RectangleF plot = new RectangleF(rx + 20, y + 32, rw - 40, 70);
            PaintHourSpark(g, plot, hour, points, Cblue, peak);
            int[] ticks = { 0, 6, 12, 18, 23 };
            for (int i = 0; i < ticks.Length; i++)
            {
                string tick = ticks[i].ToString(CultureInfo.InvariantCulture);
                SizeF size = g.MeasureString(tick, _fAxis);
                float tx = plot.Left + plot.Width * ticks[i] / 23f - size.Width / 2f;
                tx = Math.Max(plot.Left, Math.Min(plot.Right - size.Width, tx));
                using (SolidBrush b = new SolidBrush(Csub)) g.DrawString(tick, _fAxis, b, tx, plot.Bottom + 4);
            }
        }

        /// <summary>
        /// 美术主题的 KPI 徽标。旧版八张数字卡各挂一枚,现在只留给主角卡 ——
        /// 下面那行小卡只有 64px 高,塞不下 30px 的徽标,硬放会把标签挤成省略号。
        /// </summary>
        private static int OverviewKpiSymbol()
        {
            return GujianArt.Active ? GujianArt.MetricSymbols[0] : OriArt.Active ? OriArt.MetricSymbols[0]
                : EuroTruckArt.Active ? EuroTruckArt.MetricSymbols[0] : WuxiaArt.Active ? WuxiaArt.MetricSymbols[0]
                : BalatroArt.Active ? 0 : 3;
        }

        private void PaintOverviewKpiBadge(Graphics g, float x, float y, Color c, int symbol)
        {
            using (GraphicsPath p = RoundedRect(x, y, 30, 30, 10))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(24, c))) g.FillPath(b, p);
            RectangleF box = new RectangleF(x - 3f, y - 4f, 37, 37);
            if (!IconPack.Draw(g, IconPack.SlotKpi, symbol, box, c, Ctext))
            {
                if (ThemeArt.Dark) ThemeArt.Symbol(g, symbol, box);
                else
                {
                    using (Pen p = new Pen(c, 2))
                    {
                        g.DrawLine(p, x + 8, y + 20, x + 8, y + 14);
                        g.DrawLine(p, x + 15, y + 20, x + 15, y + 9);
                        g.DrawLine(p, x + 22, y + 20, x + 22, y + 5);
                    }
                }
            }
        }

        /// <summary>
        /// 主角卡下面的一行七张小卡。序号接在主角卡之后(_overviewTiles[1..7]),
        /// OpenOverviewDetail 的 3 / 5 / 7 三个特例仍然落在路程 / 连续段 / APM 上。
        /// </summary>
        private void PaintOverviewSlimRow(Graphics g, DayRecord today)
        {
            const float gap = 8f, h = 64f;
            float y = Cy + 134f;
            float tileW = (Cw - 6f * gap) / 7f;
            string[] labels = { "今日点击", "今日滚轮", "鼠标路程(估算)", "有效使用时长", "连续使用段", "击键速率 / 分", "操作速率 APM" };
            string[] vals = {
                Analysis.FmtCount(Motion.Roll("ov-clicks", today.Clicks, 160)),
                Analysis.FmtCount(Motion.Roll("ov-wheel", today.Wheel, 160)),
                Analysis.FmtDistance(Motion.Roll("ov-meters", today.MoveMeters, 160)),
                ActivityMonitor.FormatDuration(today.ActiveSeconds),
                today.Sessions.Count + " 段",
                Motion.Roll("ov-rate", LiveRate.KeysPerMin, 160).ToString("N0", CultureInfo.InvariantCulture),
                Motion.Roll("ov-apm", LiveRate.Apm, 160).ToString("N0", CultureInfo.InvariantCulture) };
            Color[] cols = { Cgreen, Corange, Cpurple, Cgreen, Cblue, Ccyan, Cred };
            int points = Math.Max(2, Math.Min(24, DateTime.Now.Hour + 1));
            for (int i = 0; i < labels.Length; i++)
            {
                float x = Cx + i * (tileW + gap);
                RectangleF tile = new RectangleF(x, y, tileW, h);
                _overviewTiles.Add(tile);
                if (i == 3) _activityRect = tile;
                if (i == 4) _sessionsRect = tile;
                PaintCardBase(g, x, y, tileW, h);
                AppText(g, labels[i], _fAxis, Csub, new RectangleF(x + 12, y + 7, tileW - 20, 16), false);
                // 小卡只有 112px 宽:「未设置 DPI」「12 时 30 分」这类长值在 17px 下会被截成省略号,降一档字号。
                Font valueFont = g.MeasureString(vals[i], _fTileNum).Width > tileW - 20f ? _fH2 : _fTileNum;
                AppText(g, vals[i], valueFont, Ctext, new RectangleF(x + 12, y + 24, tileW - 20, 22), false);

                // 只有击键 / 点击有逐小时桶,滚轮与路程没有时间维度 —— 画一条虚线底边表示「无趋势」,
                // 不凭空造一条曲线出来。滚轮有横向分量时,那一格改写成一行小字。
                RectangleF trend = new RectangleF(x + 12, y + 46, tileW - 24, 13);
                string wheelDetail = i == 1 ? OverviewWheelDetail(today) : null;
                if (i == 0) PaintHourSpark(g, trend, today.HourClicks ?? new long[24], points, cols[i], -1);
                else if (i == 3) PaintSessionStrip(g, trend, today);
                else if (i == 6) LiveRate.PaintTrend(g, trend, Ccyan);
                else if (wheelDetail != null) AppText(g, wheelDetail, _fAxis, Csub, trend, false);
                else PaintDashedBaseline(g, trend, cols[i]);
            }
        }

        /// <summary>小时级面积趋势。只画到当前小时为止 —— 未来的钟点还没有数据,画成 0 会像「突然停手」。</summary>
        private static void PaintHourSpark(Graphics g, RectangleF rect, long[] buckets, int points, Color color, int peakIndex)
        {
            if (rect.Width <= 4f || rect.Height <= 4f || buckets == null || points < 2) return;
            float max = 1f;
            for (int i = 0; i < points && i < buckets.Length; i++) if (buckets[i] > max) max = buckets[i];
            float inner = rect.Height - 5f;
            PointF[] line = new PointF[points];
            for (int i = 0; i < points; i++)
                line[i] = new PointF(rect.Left + rect.Width * i / 23f,
                    rect.Bottom - 2f - inner * buckets[i] / max);
            PointF[] area = new PointF[points + 2];
            area[0] = new PointF(line[0].X, rect.Bottom);
            Array.Copy(line, 0, area, 1, points);
            area[points + 1] = new PointF(line[points - 1].X, rect.Bottom);
            // 底边贯穿整条 24 小时轴:线只画到当前小时,右边的空白是「今天还没到」,不是「没有数据」。
            using (Pen axis = new Pen(Color.FromArgb(30, color)))
                g.DrawLine(axis, rect.Left, rect.Bottom, rect.Right, rect.Bottom);
            using (LinearGradientBrush b = new LinearGradientBrush(rect,
                Color.FromArgb(72, color), Color.FromArgb(0, color), 90f))
                g.FillPolygon(b, area);
            using (Pen pen = new Pen(color, 1.6f) { LineJoin = LineJoin.Round })
                g.DrawLines(pen, line);
            int dot = peakIndex >= 0 && peakIndex < points ? peakIndex : points - 1;
            using (SolidBrush b = new SolidBrush(color))
                g.FillEllipse(b, line[dot].X - 3f, line[dot].Y - 3f, 6f, 6f);
        }

        /// <summary>把今天的会话摊成 24 格:每格按落在该小时内的秒数着色,一眼看出「什么时候在用」。</summary>
        private static void PaintSessionStrip(Graphics g, RectangleF rect, DayRecord day)
        {
            if (rect.Width <= 4f || rect.Height <= 2f) return;
            double[] seconds = new double[24];
            if (day != null && day.Sessions != null)
            {
                foreach (ActiveSession session in day.Sessions)
                {
                    if (session == null || session.End <= session.Start) continue;
                    for (int hour = 0; hour < 24; hour++)
                    {
                        DateTime from = day.Date.AddHours(hour), to = from.AddHours(1);
                        DateTime a = session.Start > from ? session.Start : from;
                        DateTime b = session.End < to ? session.End : to;
                        if (b > a) seconds[hour] += (b - a).TotalSeconds;
                    }
                }
            }
            double max = 1;
            for (int i = 0; i < 24; i++) if (seconds[i] > max) max = seconds[i];
            float cell = rect.Width / 24f;
            for (int i = 0; i < 24; i++)
            {
                int alpha = seconds[i] <= 0 ? 18 : (int)(48 + 170 * seconds[i] / max);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, Cgreen)))
                    g.FillRectangle(b, rect.Left + i * cell, rect.Top, Math.Max(1f, cell - 1f), rect.Height);
            }
        }

        private static void PaintDashedBaseline(Graphics g, RectangleF rect, Color color)
        {
            if (rect.Width <= 4f) return;
            using (Pen pen = new Pen(Color.FromArgb(80, color), 1.5f) { DashPattern = new float[] { 3f, 3f } })
                g.DrawLine(pen, rect.Left, rect.Bottom - 2f, rect.Right, rect.Bottom - 2f);
        }

        /// <summary>分布卡右上角的 Top N 下拉。只在键盘模式出现(鼠标模式没有 Top-N 概念)。</summary>
        private void PaintDistributionTopChip(Graphics g, float x, float y)
        {
            _distributionCountRect = new RectangleF(x + 169, y + 7, 96, ToggleChipHeight);
            PaintToggleChip(g, _distributionCountRect, "Top " + _distributionTop + " ▾", false, DistributionTopChipId);
        }

        private void PaintDistributionModeChips(Graphics g, float x, float y)
        {
            _distributionMouseRect = new RectangleF(x + 272, y + 7, 56, ToggleChipHeight);
            _distributionKeyboardRect = new RectangleF(x + 336, y + 7, 56, ToggleChipHeight);
            PaintToggleChip(g, _distributionMouseRect, "输入", !_overviewKeyboard, DistributionMouseChipId);
            PaintToggleChip(g, _distributionKeyboardRect, "键盘", _overviewKeyboard, DistributionKeyboardChipId);
        }

        /// <summary>今日 / 近7天 / 近30天 / 本周 / 本月 / 全部。鼠标与键盘两种模式共用同一个时间维度。</summary>
        private void PaintDistributionPeriodChips(Graphics g, float x, float y, float cardH, float cardW)
        {
            const float chipH = 28f;
            int count = StatsTimeRangeResolver.PrimaryOrder.Length;
            // 胶囊列与环共用一个垂直中心:卡片一高,列就跟着呼吸并居中,
            // 不会像旧版那样固定 31px 步进、卡片一长就半截断在中间。
            RectangleF ring = DistributionRingRect(x, y, cardH, cardW);
            float step = Math.Max(31f, Math.Min(46f, (ring.Height - chipH) / (count - 1)));
            float top = ring.Y + ring.Height / 2f - (step * (count - 1) + chipH) / 2f;
            for (int i = 0; i < count; i++)
            {
                _distributionPeriods[i] = new RectangleF(x + 6, top + i * step, 58, chipH);
                PaintToggleChipFont(g, _distributionPeriods[i], StatsTimeRangeResolver.Label(StatsTimeRangeResolver.PrimaryOrder[i]),
                    _distributionPeriod == i, DistributionPeriodChipId + i, _fSmall);
            }
        }

        /// <summary>紧凑总览的周期胶囊:六颗横排,高度固定塞在卡片标题下方。</summary>
        private void PaintCompactPeriodChips(Graphics g, float x, float y, float w)
        {
            for (int i = 0; i < StatsTimeRangeResolver.PrimaryOrder.Length; i++)
            {
                RectangleF chip = CompactOverviewChipRect(x, y, w, i);
                _distributionPeriods[i] = chip;
                PaintToggleChipFont(g, chip, StatsTimeRangeResolver.Label(StatsTimeRangeResolver.PrimaryOrder[i]),
                    _distributionPeriod == i, DistributionPeriodChipId + i, _fSmall);
            }
        }

        /// <summary>负 ElasticH 下的紧凑分布摘要:不画 176px 环,只保留周期筛选与 Top 摘要。</summary>
        private void PaintCompactOverviewDistribution(Graphics g, float x, float y, float w, float cardH)
        {
            _distributionRing = RectangleF.Empty;
            _distributionRingValues = null;
            _distributionRingNames = null;
            PaintCompactPeriodChips(g, x, y, w);

            long total = 0;
            string best = "--";
            if (_overviewKeyboard)
            {
                List<KeyValuePair<string, long>> rank = CachedKeyRanking(0, DistributionStart(DateTime.Today, _distributionPeriod));
                for (int i = 0; i < rank.Count; i++) total += rank[i].Value;
                if (rank.Count > 0 && rank[0].Value > 0) best = KeycapLabel(rank[0].Key);
            }
            else
            {
                long clicks, wheel, keys;
                InputPeriodValues(out clicks, out wheel, out keys);
                total = clicks + wheel + keys;
                if (total > 0)
                {
                    long max = Math.Max(clicks, Math.Max(wheel, keys));
                    best = max == clicks ? "点击" : max == wheel ? "滚轮" : "击键";
                }
            }

            string summary = total > 0
                ? (_overviewKeyboard ? "键盘 · " : "输入 · ") + Analysis.FmtCount(total) + " 次 · 最多 " + best
                : (_overviewKeyboard ? "键盘 · 该时段暂无记录" : "输入 · 该时段暂无记录");
            RectangleF area = CompactOverviewSummaryRect(x, y, w, cardH);
            AppText(g, summary, _fSmall, Csub, area, false);
        }

        internal static RectangleF CompactOverviewChipRect(float x, float y, float w, int index)
        {
            const float gap = 4f;
            float chipW = Math.Max(50f, (Math.Max(1f, w) - 24f - gap * 5f) / 6f);
            return new RectangleF(x + 12f + index * (chipW + gap), y + 38f, chipW, ToggleChipHeight);
        }

        internal static RectangleF CompactOverviewSummaryRect(float x, float y, float w, float cardH)
        {
            float top = y + Math.Min(76f, Math.Max(24f, cardH - 26f));
            return new RectangleF(x + 24f, top, Math.Max(40f, w - 48f), 20f);
        }

        private void PaintCardBase(Graphics g, float x, float y, float w, float h)
        {
            int radius = ArtTheme.Current.Radius;
            using (GraphicsPath shadow = RoundedRect(x + (Store.ThemeId == 4 ? 3 : 0), y + 3, w, h, radius))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(Store.ThemeId == 4 ? 75 : 25, ArtTheme.Current.Sidebar))) g.FillPath(b, shadow);
            using (GraphicsPath p = RoundedRect(x, y, w, h, radius))
            {
                bool portraitGlass=ThemeArt.Active && (ThemeArt.Dark || _tab!=TabId.Overview) && w>400 && h>120;
                // 高反差原画(雪山、夜路高光、车灯)会顺着半透明底板把线条透到数据上。
                // 暗色美术主题把底板抬到 85%~93%,浅色美术主题(Nikki)保持原来的通透感。
                int glassTop = ThemeArt.Dark ? 216 : 176;
                int glassBottom = ThemeArt.Dark ? 236 : 195;
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(x, y, w, h), portraitGlass?Color.FromArgb(glassTop,Ccard2):Ccard2, portraitGlass?Color.FromArgb(glassBottom,Ccard):Ccard, 90f)) g.FillPath(b, p);
                using (Pen pen = new Pen(InsightSemanticColors.Current.CardEdge)) g.DrawPath(pen, p);
                if(NikkiArt.Active)
                {
                    using(Pen light=new Pen(Color.FromArgb(210,Color.White)))g.DrawLine(light,x+radius,y+2,x+w-radius,y+2);
                    NikkiArt.Star(g,x+w-13,y+13,4,Color.FromArgb(140,Corange));
                }
                if(ThemeArt.Dark && !GujianArt.Active && !WuxiaArt.Active && !EuroTruckArt.Active && !OriArt.Active)
                    using(Pen edge=new Pen(Ccyan,2)) {g.DrawLine(edge,x+8,y,x+38,y);g.DrawLine(edge,x+8,y,x+8,y+7);}
                if(GujianArt.Active)GujianArt.CardOrnaments(g,new RectangleF(x,y,w,h));
                if(OriArt.Active)OriArt.CardOrnaments(g,new RectangleF(x,y,w,h));
                if(EuroTruckArt.Active)EuroTruckArt.CardOrnaments(g,new RectangleF(x,y,w,h));
                if(WuxiaArt.Active)WuxiaArt.CardOrnaments(g,new RectangleF(x,y,w,h));
                if (Store.ThemeId == 3)
                    using (Pen pen = new Pen(Color.FromArgb(120, Ccyan))) g.DrawLine(pen, x + 10, y, x + Math.Min(w - 10, 65), y);
            }
        }

        private void PaintCard(Graphics g, float x, float y, float w, float h, string title)
        {
            PaintCard(g, x, y, w, h, title, null);
        }

        /// <summary>
        /// 带口径的卡片标题。标题只放指标名,口径(范围 / 单位 / 色阶 / Top N)紧跟标题用弱化小字写出 ——
        /// 口径塞进标题会让「最常按键 Top 5 · 累计」这类标题读不出主词,也无法和顶栏的范围状态对齐。
        /// 口径跟在标题右侧而不是右对齐到卡片边缘:标题行右侧常被切换器占用,右对齐会压到控件上。
        /// 超宽时省略号截断,绝不压住标题;宽度不够时整条不画。
        /// </summary>
        private void PaintCard(Graphics g, float x, float y, float w, float h, string title, string note)
        {
            PaintCardBase(g, x, y, w, h);
            if (title == null) return;
            using (SolidBrush b = new SolidBrush(Ctext))
                g.DrawString(title, _fH2, b, x + 18, y + 12);
            if (string.IsNullOrEmpty(note)) return;
            float left = x + 18 + g.MeasureString(title, _fH2).Width + 12f;
            float width = x + w - 18f - left;
            if (width < 48f) return;
            using (SolidBrush b = new SolidBrush(Csub))
            using (StringFormat format = new StringFormat { Alignment = StringAlignment.Near,
                LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(note, _fAxis, b, new RectangleF(left, y + 10, width, 24), format);
        }

        /// <summary>
        /// 分布环的统一几何。两种模式必须共用同一个外接矩形与笔宽 ——
        /// 鼠标环原来自己用 Cx+112/cardY+126/r78,在时段胶囊也出现在鼠标模式之后,
        /// 它的左外沿(50)正好穿过胶囊列(36–88),环被画在胶囊上面。
        /// </summary>
        internal static RectangleF DistributionRingRect(float x, float y)
        {
            // y + 49 → 外沿 = 环心 + 97 = 346,距 Top 10 ▾ 底边 343 留 3px 净空。
            return new RectangleF(x + 82, y + 49, 176, 176);
        }

        /// <summary>
        /// 分布卡长高后的环几何。基准 234 高时与旧几何逐像素一致;多出来的高度
        /// 让环等比放大并下移居中,不再「卡片 470 高、环 176、下面一大片黑」。
        /// 环右边是固定宽度的图例列,卡片没变宽时环不许长大 —— 否则图例被挤出卡片。
        /// </summary>
        internal static RectangleF DistributionRingRect(float x, float y, float cardH, float cardW)
        {
            float extra = Math.Max(0f, cardH - 234f);
            float leftOffset = Math.Min(28f, extra * 0.12f);
            float size = 176f + Math.Min(130f, extra * 0.55f);
            float room = cardW - 10f - 20f - 17f - DistributionLegendMinWidth - 82f;
            if (leftOffset + size > room)
            {
                // 先把环收回基准大小,还放不下再让左沿往回挪。
                size = Math.Max(176f, room - leftOffset);
                if (leftOffset + size > room) leftOffset = Math.Max(0f, room - size);
            }
            float top = y + 49f + Math.Max(0f, (extra - (size - 176f)) * 0.35f);
            return new RectangleF(x + 82f + leftOffset, top, size, size);
        }

        /// <summary>图例列在基准卡片宽度下分到的宽度;环放大时必须给它留出同样多的空间。</summary>
        private const float DistributionLegendMinWidth = 98f;

        /// <summary>环笔宽随环直径同步放大,避免 2K 下细线套大环、窄卡下粗线套小环。</summary>
        internal static float DistributionRingStrokeFor(float ringSize)
        {
            return DistributionRingStroke * ringSize / 176f;
        }

        /// <summary>分布环的笔宽。两种模式一致,切模式时环不换粗细。</summary>
        internal const float DistributionRingStroke = 18f;

        /// <summary>输入构成卡:环(点击 / 滚轮 / 击键)+ 图例。</summary>
        private void PaintInputDistribution(Graphics g, float x, float y, float cardW, float cardH)
        {
            long clicks, wheel, keys, left, right, middle, extra;
            InputPeriodValues(out clicks, out wheel, out keys);
            MousePeriodValues(out left, out right, out middle, out extra);
            RectangleF ring = DistributionRingRect(x, y, cardH, cardW);
            float stroke = DistributionRingStrokeFor(ring.Width);
            PaintDonut(g, ring.X + ring.Width / 2f, ring.Y + ring.Height / 2f, ring.Width / 2f, stroke,
                new long[] { clicks, wheel, keys }, InputSliceNames);
            // 图例与键盘模式同一列起点(环右沿 + 20),两种模式的版式才对得上。
            // y 传的是环心:图例整块绕环心居中,卡片变高时不会顶在上面、底下空一片。
            float gap = 42f + Math.Min(20f, Math.Max(0f, ring.Height - 176f) * 0.16f);
            float legendX = ring.Right + 20f;
            PaintInputLegend(g, legendX, ring.Y + ring.Height / 2f, gap,
                x + cardW - 10f - (legendX + 17f), clicks, wheel, keys, left, right, middle, extra);
        }

        /// <summary>
        /// 按 _distributionPeriod 聚合三路输入通道。旧版这一格画的是左/右/中/侧四键,
        /// 而左键常年占九成以上,整圈只剩一个颜色 —— 环这个形态就没承载信息了。
        /// 三路通道量级接近,占比才读得出来;四键细分退到图例的副标里。
        /// </summary>
        internal void InputPeriodValues(out long clicks, out long wheel, out long keys)
        {
            StatsDateRange bounds = StatsTimeRangeResolver.Resolve(StatsRangeAt(_distributionPeriod), DateTime.Today);
            clicks = 0; wheel = 0; keys = 0;
            foreach (DayRecord day in Store.SnapshotHistory())
            {
                if (day == null || !bounds.Contains(day.Date)) continue;
                clicks += day.Clicks; wheel += day.Wheel; keys += day.Keys;
            }
        }

        /// <summary>
        /// 按 _distributionPeriod 从 Store.History 聚合鼠标四键(图例副标用)。
        /// 旧版这里直接读 Store.Total(建库以来全量、且含已归档月份),而键盘侧是
        /// DistributionStart 起 ≤365 天的窗口 —— 同一张卡上两个环的时间口径完全不同,
        /// 切一次模式数字毫无可比性。现在两边共用同一个时间维度。
        /// </summary>
        internal void MousePeriodValues(out long left, out long right, out long middle, out long extra)
        {
            StatsDateRange bounds = StatsTimeRangeResolver.Resolve(StatsRangeAt(_distributionPeriod), DateTime.Today);
            left = 0; right = 0; middle = 0; extra = 0;
            foreach (DayRecord day in Store.SnapshotHistory())
            {
                if (day == null || !bounds.Contains(day.Date)) continue;
                left += day.Left; right += day.Right; middle += day.Middle; extra += day.XButtons;
            }
        }

        private static readonly string[] InputSliceNames = { "点击", "滚轮", "击键" };

        /// <summary>三路输入通道的身份色。用方法而不是静态数组:静态字段初始化器在 Dashboard
        /// 的静态构造期跑,那时去读依赖 ArtTheme 的 Cblue/Cgreen 属性容易踩初始化顺序。</summary>
        private static Color InputSliceColor(int index)
        {
            switch (index)
            {
                case 0: return Cblue;
                case 1: return Cgreen;
                default: return Corange;
            }
        }

        private void PaintDonut(Graphics g, float cx, float cy, float r, float stroke, long[] vals, string[] names)
        {
            long total = 0;
            for (int i = 0; i < vals.Length; i++) total += vals[i];
            RectangleF rect = new RectangleF(cx - r, cy - r, r * 2, r * 2);
            _distributionRing = rect;
            _distributionRingStroke = stroke;
            _distributionRingValues = vals;
            _distributionRingNames = names;
            float scale = r / 88f;
            if (scale < 1f) scale = 1f;

            if (total == 0)
            {
                using (Pen pen = new Pen(Color.FromArgb(40, Ctext), stroke))
                    g.DrawArc(pen, rect, 0, 360);
                using (SolidBrush b = new SolidBrush(Csub))
                {
                    SizeF sz = g.MeasureString("该时段暂无记录", _fBody);
                    g.DrawString("该时段暂无记录", _fBody, b, cx - sz.Width / 2, cy - sz.Height / 2);
                }
                return;
            }

            float[] draw = SliceSweeps(vals, total, 0.4f);
            int hovered = _distributionHoverSlice;
            using (Pen track = new Pen(Color.FromArgb(26, Ctext), stroke))
                g.DrawArc(track, rect, 0, 360);
            if(GujianArt.Active)GujianArt.RingAura(g,rect);
            else if(OriArt.Active)OriArt.RingAura(g,rect);
            float start = -90f;
            for (int i = 0; i < vals.Length; i++)
            {
                if (draw[i] <= 0f) continue;
                float sweep = draw[i];
                // 间隙从扇区自身角度里内缩,而 start 累加的是 draw[i] ——
                // 两者严格守恒,不会再出现「抬到 0.4° 的碎扇区压到下一块身上」。
                float inset = Math.Min(1.2f, sweep / 4);
                Color color = i == hovered ? ArtTheme.Mix(InputSliceColor(i), Ctext, .25f) : InputSliceColor(i);
                using (Pen pen = new Pen(color, i == hovered ? stroke + 4 : stroke))
                    g.DrawArc(pen, rect, start + inset, Math.Max(0.1f, sweep - inset * 2));
                start += sweep;
            }

            if (hovered >= 0 && hovered < vals.Length)
            {
                int slice = hovered;
                using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center })
                using (SolidBrush text = new SolidBrush(Ctext))
                using (SolidBrush sub = new SolidBrush(Csub))
                {
                    g.DrawString(names[slice], _fBody, text, new RectangleF(cx - 53 * scale, cy - 46 * scale, 106 * scale, 24 * scale), center);
                    g.DrawString(Analysis.FmtCount(vals[slice]) + " 次", scale >= 1.3f ? _fNum : _fNum2, text,
                        new RectangleF(cx - 70 * scale, cy - 20 * scale, 140 * scale, 36 * scale), center);
                    g.DrawString("占比 " + (100.0 * vals[slice] / total).ToString("0.0", CultureInfo.InvariantCulture) + "%",
                        scale >= 1.3f ? _fBody : _fSmall, sub, new RectangleF(cx - 60 * scale, cy + 13 * scale, 120 * scale, 22 * scale), center);
                }
            }
            else
            {
                using (SolidBrush b = new SolidBrush(Ctext))
                {
                    string v = Analysis.FmtCount(total);
                    Font font = scale >= 1.3f ? _fNum : _fNum2;
                    SizeF sz = g.MeasureString(v, font);
                    g.DrawString(v, font, b, cx - sz.Width / 2, cy - 18 * scale);
                }
                using (SolidBrush b = new SolidBrush(Csub))
                {
                    Font font = scale >= 1.3f ? _fBody : _fSmall;
                    SizeF sz = g.MeasureString("次输入", font);
                    g.DrawString("次输入", font, b, cx - sz.Width / 2, cy + 11 * scale);
                }
            }
        }

        /// <summary>
        /// 把各扇区的角度算好:先按真实比例,再把小于 minSweep 的抬到 minSweep,
        /// 最后把「多出来的角度」从宽扇区里按比例扣回,保证 Σdraw == 360。
        /// 守恒是必须的 —— 旧实现把 sweep 抬到 0.4° 却让 start 按真值累加,
        /// 碎扇区画出来比它占的角度宽,于是盖在下一块身上。
        /// </summary>
        internal static float[] SliceSweeps(long[] values, long total, float minSweep)
        {
            float[] draw = new float[values.Length];
            if (total <= 0) return draw;
            float sum = 0f;
            for (int i = 0; i < values.Length; i++)
            {
                draw[i] = values[i] > 0 ? 360f * values[i] / total : 0f;
                sum += draw[i];
            }
            if (minSweep <= 0f) return draw;
            for (int i = 0; i < draw.Length; i++) if (draw[i] > 0f && draw[i] < minSweep) draw[i] = minSweep;
            float deficit = 0f;
            for (int i = 0; i < draw.Length; i++) deficit += draw[i];
            deficit -= sum;
            if (deficit <= 0.0001f) return draw;
            float pool = 0f;
            for (int i = 0; i < draw.Length; i++) if (draw[i] > minSweep) pool += draw[i];
            if (pool <= 0.0001f) return draw;
            float take = Math.Min(deficit, pool * 0.98f);
            for (int i = 0; i < draw.Length; i++)
                if (draw[i] > minSweep) draw[i] -= take * (draw[i] / pool);
            return draw;
        }

        internal static DateTime DistributionStart(DateTime today,int period)
        {
            StatsTimeRange range = StatsRangeAt(period);
            return StatsTimeRangeResolver.Resolve(range, today).StartInclusive;
        }

        /// <summary>主分析页统一顺序的下标 → 枚举。越界收口到最后一项。</summary>
        internal static StatsTimeRange StatsRangeAt(int index)
        {
            StatsTimeRange[] order = StatsTimeRangeResolver.PrimaryOrder;
            if (index < 0) return order[0];
            if (index >= order.Length) return order[order.Length - 1];
            return order[index];
        }

        /// <summary>按键排行顺序（主顺序 + 近90天）的下标 → 枚举。</summary>
        internal static StatsTimeRange KeyStatsRangeAt(int index)
        {
            StatsTimeRange[] order = StatsTimeRangeResolver.KeyOrder;
            if (index < 0) return order[0];
            if (index >= order.Length) return order[order.Length - 1];
            return order[index];
        }
        internal static int DistributionHit(PointF point,RectangleF ring,float width,long[] values)
        {
            double dx=point.X-(ring.X+ring.Width/2),dy=point.Y-(ring.Y+ring.Height/2);
            double radius=ring.Width/2,distance=Math.Sqrt(dx*dx+dy*dy);
            if(distance<radius-width/2 || distance>radius+width/2)return -1;
            long total=0;foreach(long value in values)total+=value;
            if(total<=0)return -1;
            // 0° 对应 12 点方向,顺时针增长,与 DrawArc 的 start=-90 + 正 sweep 完全一致。
            // 浮点累加的末端可能停在 359.9999,此时回退到"最后一个有值的扇区",
            // 而不是返回一个零值下标或 -1,免得 12 点方向出现一条点不中的死缝。
            double angle=(Math.Atan2(dy,dx)*180/Math.PI+450)%360,end=0;
            for(int i=0;i<values.Length;i++){end+=360.0*values[i]/total;if(values[i]>0 && angle<end)return i;}
            for (int i = values.Length - 1; i >= 0; i--) if (values[i] > 0) return i;
            return -1;
        }

        /// <summary>上一帧画出来的环是否命中;命中时给出扇区下标。</summary>
        internal bool HitDistributionRing(PointF contentPoint, out int slice)
        {
            slice = -1;
            if (_distributionRingValues == null || _distributionRingValues.Length == 0) return false;
            if (_distributionRingStroke <= 0f || _distributionRing.Width <= 0f) return false;
            slice = DistributionHit(contentPoint, _distributionRing, _distributionRingStroke, _distributionRingValues);
            return slice >= 0;
        }

        /// <summary>
        /// 双向悬停:圆环扇区命中和右侧图例行命中都归到同一个 _distributionHoverSlice,
        /// 这样环与图例永远同步高亮。几何取自上一帧的绘制结果,移动鼠标不会重算排行。
        /// </summary>
        private void UpdateDistributionHover(PointF contentPoint)
        {
            int hover = -1;
            if (HitDistributionRing(contentPoint, out hover)) { }
            else
            {
                hover = -1;
                for (int i = 0; i < _distributionLegendRects.Count && i < _distributionLegendSlices.Count; i++)
                    if (_distributionLegendRects[i].Contains(contentPoint)) { hover = _distributionLegendSlices[i]; break; }
            }
            if (hover != _distributionHoverSlice)
                _distributionHoverSlice = hover;
        }
        private void PaintKeyboardDistribution(Graphics g,float x,float y,float cardH,float cardW)
        {
            DateTime today = DateTime.Today;
            DateTime start = DistributionStart(today, _distributionPeriod);
            // 排行走分帧缓存:实时击键时每帧都做一次全量聚合 + 排序是掉帧的主因。
            List<KeyValuePair<string, long>> rank = CachedKeyRanking(0, start);
            int slices = _distributionTop + 1;
            long[] values = new long[slices];
            string[] names = new string[slices];
            names[_distributionTop] = "其他";
            long total = 0;
            for (int i = 0; i < rank.Count; i++)
            {
                total += rank[i].Value;
                if (i < _distributionTop) { values[i] = rank[i].Value; names[i] = rank[i].Key; }
                else values[_distributionTop] += rank[i].Value;
            }
            // 小于 0.35° 的碎块并入「其他」:18px 笔宽下这种角度只会画出一个孤立圆点,
            // 既看不清也点不中。合并后各扇区角度仍然是真实占比(分母 total 不变)。
            if (total > 0)
            {
                long moved = 0;
                for (int i = 0; i < _distributionTop; i++)
                {
                    if (values[i] <= 0) continue;
                    if (360.0 * values[i] / total < 0.35) { moved += values[i]; values[i] = 0; names[i] = null; }
                }
                if (moved > 0) values[_distributionTop] += moved;
            }

            // 扇区颜色绑按键名,不绑扇区顺序。零值/被合并的档位不占色板槽位。
            List<string> sliceNames = new List<string>();
            for (int i = 0; i < _distributionTop; i++)
                if (values[i] > 0 && !string.IsNullOrEmpty(names[i])) sliceNames.Add(names[i]);
            Color[] rankColors = KeyPalette.ForRanking(sliceNames);
            Color[] colors = new Color[slices];
            int colorIndex = 0;
            for (int i = 0; i < _distributionTop; i++)
                colors[i] = (values[i] > 0 && !string.IsNullOrEmpty(names[i])) ? rankColors[colorIndex++] : Csub;
            colors[_distributionTop] = Csub;   // 「其他」始终是中性灰,不参与身份色

            // 环外接矩形与笔宽走统一常量:两种模式共用一个环,切模式时不位移也不换粗细。
            RectangleF ring = DistributionRingRect(x, y, cardH, cardW);
            float stroke = DistributionRingStrokeFor(ring.Width);
            float ringScale = ring.Width / 176f;
            float cx = ring.X + ring.Width / 2f, cy = ring.Y + ring.Height / 2f;
            _distributionRing = ring;
            _distributionRingStroke = stroke;
            _distributionRingValues = values;
            _distributionRingNames = names;

            int hovered = _distributionHoverSlice;
            using (Pen pen = new Pen(Color.FromArgb(26, Ctext), stroke)) g.DrawEllipse(pen, ring);
            if (total > 0)
            {
                float[] draw = SliceSweeps(values, total, 0f);
                float angle = -90;
                for (int i = 0; i < values.Length; i++)
                {
                    if (draw[i] <= 0f) continue;
                    Color color = i == hovered ? ArtTheme.Mix(colors[i], Ctext, .25) : colors[i];
                    using (Pen pen = new Pen(color, i == hovered ? stroke + 4 : stroke))
                        g.DrawArc(pen, ring, angle, draw[i]);
                    angle += draw[i];
                }
            }

            // 环心文字全部由 (cx, cy) 派生 —— 旧版是 5 个硬编码矩形,环一挪就全歪。
            using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center })
            using (SolidBrush text = new SolidBrush(Ctext))
            using (SolidBrush sub = new SolidBrush(Csub))
            {
                if (hovered >= 0 && hovered < values.Length)
                {
                    g.DrawString(string.IsNullOrEmpty(names[hovered]) ? "其他" : names[hovered],
                        _fBody, text, new RectangleF(cx - 53 * ringScale, cy - 46 * ringScale, 106 * ringScale, 24 * ringScale), center);
                    g.DrawString(Analysis.FmtCount(values[hovered]) + " 次", ringScale >= 1.3f ? _fNum : _fNum2, text,
                        new RectangleF(cx - 70 * ringScale, cy - 20 * ringScale, 140 * ringScale, 34 * ringScale), center);
                    g.DrawString("占比 " + (100.0 * values[hovered] / total).ToString("0.0", CultureInfo.InvariantCulture) + "%",
                        ringScale >= 1.3f ? _fBody : _fSmall, sub, new RectangleF(cx - 60 * ringScale, cy + 13 * ringScale, 120 * ringScale, 22 * ringScale), center);
                }
                else
                {
                    g.DrawString(total > 0 ? Analysis.FmtCount(total) : "暂无数据", ringScale >= 1.3f ? _fNum : _fNum2, text,
                        new RectangleF(cx - 70 * ringScale, cy - 27 * ringScale, 140 * ringScale, 34 * ringScale), center);
                    g.DrawString(total > 0 ? "次已记录击键" : "该时段暂无记录", ringScale >= 1.3f ? _fBody : _fSmall, sub,
                        new RectangleF(cx - 60 * ringScale, cy + 7 * ringScale, 120 * ringScale, 19 * ringScale), center);
                }
            }

            // 图例:「其他」在 values[Top] > 0 时也要出现,否则那块最大的灰扇区没有任何文字解释。
            int visible = 0;
            for (int i = 0; i < values.Length; i++) if (values[i] > 0) visible++;
            int rows = Math.Max(1, (visible + 1) / 2);
            // 行距跟着环高走,整块绕环心居中 —— 旧版从环顶 +17 起排,卡片一高图例就顶在上面。
            float rowGap = Math.Max(28f, Math.Min(64f, (ring.Height - 24f) / Math.Max(1, rows - 1)));
            float columnGap = 60f + Math.Min(22f, Math.Max(0f, ring.Height - 176f) * 0.17f);
            float legendX = ring.Right + 20f;
            float legendY = cy - ((rows - 1) * rowGap + 24f) / 2f;
            int slot = 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] <= 0) continue;
                float row = legendY + (slot % rows) * rowGap;
                float column = legendX + (slot / rows) * columnGap;
                RectangleF hit = new RectangleF(column - 2, row - 2, 60, 26);
                _chips.Add(hit); _chipIds.Add(DistributionSliceChipId + i);
                _distributionLegendRects.Add(hit);
                _distributionLegendSlices.Add(i);
                using (SolidBrush brush = new SolidBrush(colors[i])) g.FillEllipse(brush, column, row + 5, 9, 9);
                // 字号统一 _fChip(12px):旧版图例用 _fTab(14px,一级导航字号),层级是错的。
                Color ink = i == hovered ? (i >= _distributionTop ? Cblue : colors[i]) : Ctext;
                AppText(g, string.IsNullOrEmpty(names[i]) ? "其他" : names[i], _fChip, ink,
                    new RectangleF(column + 13, row, 46, 24), false);
                slot++;
            }
        }
        /// <summary>
        /// 输入构成图例。数值必须与 PaintDonut 同源(同一时间段),否则环和图例会各说各话。
        /// 「点击」多挂一行四键细分 —— 环上只留三档,左/右/中/侧的明细从这里读。
        /// y 是环心而不是顶边:整块先量高再绕环心居中。
        /// </summary>
        private void PaintInputLegend(Graphics g, float x, float y, float gap, float width,
            long clicks, long wheel, long keys, long left, long right, long middle, long extra)
        {
            long[] vals = { clicks, wheel, keys };
            long total = clicks + wheel + keys;
            int hovered = _distributionHoverSlice;
            string detail = clicks > 0
                ? "左 " + Analysis.FmtCount(left) + " · 右 " + Analysis.FmtCount(right)
                  + " · 中 " + Analysis.FmtCount(middle) + " · 侧 " + Analysis.FmtCount(extra)
                : null;
            // 100% 下图例列只有 100px 出头,四键细分一行放不下,拆成两行;宽屏下保持一行。
            string[] detailLines = null;
            if (detail != null)
            {
                detailLines = g.MeasureString(detail, _fSmall).Width <= width
                    ? new[] { detail }
                    : new[] { "左 " + Analysis.FmtCount(left) + " · 右 " + Analysis.FmtCount(right),
                              "中 " + Analysis.FmtCount(middle) + " · 侧 " + Analysis.FmtCount(extra) };
            }

            float blockH = 2f * gap + 40f + (detailLines != null ? 16f * detailLines.Length : 0f);
            float rowY = y - blockH / 2f;
            for (int i = 0; i < vals.Length; i++)
            {
                // 输入图例只参与悬停高亮,不登记进 _chips —— 点它没有下钻动作,
                // 多出来的 Tab 停靠点只会让键盘遍历变长。
                float rowH = i == 0 && detailLines != null ? 40f + 16f * detailLines.Length : 40f;
                RectangleF row = new RectangleF(x - 2, rowY - 2, 120, rowH);
                _distributionLegendRects.Add(row);
                _distributionLegendSlices.Add(i);
                using (SolidBrush b = new SolidBrush(InputSliceColor(i)))
                    g.FillEllipse(b, x, rowY + 5, 9, 9);
                using (SolidBrush b = new SolidBrush(i == hovered ? InputSliceColor(i) : Ctext))
                    g.DrawString(InputSliceNames[i], _fBody, b, x + 17, rowY);
                string pct = total > 0 ? (100f * vals[i] / total).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "--";
                string txt = Analysis.FmtCount(vals[i]) + "  ·  " + pct;
                using (SolidBrush b = new SolidBrush(Csub))
                    g.DrawString(txt, _fBody, b, x + 17, rowY + 17);
                if (i == 0 && detailLines != null)
                    for (int line = 0; line < detailLines.Length; line++)
                        using (SolidBrush b = new SolidBrush(Csub))
                            g.DrawString(detailLines[line], _fSmall, b, x + 17, rowY + 36 + line * 16f);
                rowY += gap + (rowH - 40f);
            }
        }

        /// <summary>
        /// 总览「最常按键」卡能排几条:行高下限 34px(基准 178px 正好 5 条),
        /// 但最多 14 条 —— 再多就失去「总览」的意义,行高上限 64px 保证 2K 下均匀铺满。
        /// </summary>
        private static int TopKeysRows(float bodyHeight)
        {
            int rows = (int)(bodyHeight / 34f);
            if (rows < 1) rows = 1;
            if (rows > 14) rows = 14;
            return rows;
        }

        private void PaintTopKeysMini(Graphics g, float x, float y, float w, float h, int rows)
        {
            // 与分布环共用同一套缓存机制(独立槽位):每帧重排全量历史在 25fps 下是最贵的一步。
            List<KeyValuePair<string, long>> rank = CachedKeyRanking(1, DateTime.MinValue);
            if (rank.Count == 0)
            {
                using (SolidBrush b = new SolidBrush(Csub))
                {
                    SizeF sz = g.MeasureString("还没有键盘记录", _fBody);
                    g.DrawString("还没有键盘记录", _fBody, b, x + w / 2 - sz.Width / 2, y + h / 2 - 10);
                }
                return;
            }

            long max = rank[0].Value;
            // 1.8.0:颜色绑按键不绑排名。同一按键在任何区间都是同一个颜色,
            // 排名只由位置和条长表达;前六名做一次撞色去重。
            int n = Math.Min(rows, rank.Count);
            List<string> rankNames = new List<string>();
            for (int i = 0; i < n; i++) rankNames.Add(rank[i].Key);
            Color[] cols = KeyPalette.ForRanking(rankNames);
            float rowH = n > 0 ? Math.Min(64f, h / n) : h;
            for (int i = 0; i < n; i++)
            {
                // 行内容在行内垂直居中:2K 上行高 64px,再按 +7 顶部对齐会把文字顶到行首。
                float ry = y + i * rowH;
                float cy = ry + Math.Max(0f, (rowH - 20f) / 2f);
                using (SolidBrush b = new SolidBrush(Csub))
                    g.DrawString((i + 1).ToString(), _fAxis, b, x, cy + 3);
                using (SolidBrush b = new SolidBrush(Ctext))
                    g.DrawString(rank[i].Key, _fBody, b, x + 20, cy);

                float barX = x + 78, barW = w - 78 - 78;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(22, Ctext)))
                    g.FillRectangle(b, barX, ry + rowH / 2 - 4, barW, 8);
                float frac = max > 0 ? (float)rank[i].Value / max : 0;
                using (SolidBrush b = new SolidBrush(cols[i % cols.Length]))
                    g.FillRectangle(b, barX, ry + rowH / 2 - 4, Math.Max(3, barW * frac), 8);

                using (SolidBrush b = new SolidBrush(Csub))
                    g.DrawString(Analysis.FmtCount(rank[i].Value), _fAxis, b, x + w - 66, cy + 3);
            }
        }

        private sealed class InsightItem
        {
            public string Title;
            public string Value;
            public Color Color;
        }

        /// <summary>
        /// 底部洞察。基准窗口下有 42px,画三张卡;窗口被压矮到放不下时退回单行摘要,
        /// 再矮就整行不画 —— 宁可少一行,也不让卡片压过页脚分割线。
        /// </summary>
        private void PaintOverviewInsights(Graphics g, float y, float h)
        {
            if (h < 40f)
            {
                if (h >= 24f) PaintInsights(g, Cx, y, Cw, Math.Max(18f, h - 6f));
                return;
            }
            List<InsightItem> items = BuildInsightItems();
            const float gap = 10f;
            float w = (Cw - 2f * gap) / 3f;
            for (int i = 0; i < items.Count && i < 3; i++)
            {
                float x = Cx + i * (w + gap);
                PaintCardBase(g, x, y, w, h);
                float chip = 28f, chipY = y + (h - chip) / 2f;
                using (GraphicsPath p = RoundedRect(x + 12, chipY, chip, chip, 9))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(38, items[i].Color))) g.FillPath(b, p);
                using (SolidBrush b = new SolidBrush(items[i].Color))
                    g.FillEllipse(b, x + 12 + chip / 2f - 4f, chipY + chip / 2f - 4f, 8f, 8f);
                AppText(g, items[i].Title, _fAxis, Csub, new RectangleF(x + 50, y + 5, w - 62, 16), false);
                AppText(g, items[i].Value, _fH2, Ctext, new RectangleF(x + 50, y + 21, w - 62, 18), false);
            }
        }

        private void PaintInsights(Graphics g, float x, float y, float w, float h)
        {
            List<InsightItem> items = BuildInsightItems();
            string[] parts = new string[items.Count];
            for (int i = 0; i < items.Count; i++) parts[i] = items[i].Title + " " + items[i].Value;
            PaintCardBase(g, x, y, w, h + 6);
            AppText(g, "洞察  " + string.Join("      ·      ", parts), _fBody, Csub,
                new RectangleF(x + 16, y + 3, w - 32, h), false);
        }

        private List<InsightItem> BuildInsightItems()
        {
            List<InsightItem> items = new List<InsightItem>();
            DayRecord[] history = Store.SnapshotHistory();

            List<KeyValuePair<string, long>> rank = Analysis.KeyRanking(history);
            long total = Analysis.KeyTotal(history);
            InsightItem top = new InsightItem { Title = "最常用按键", Color = Cpurple };
            top.Value = rank.Count > 0
                ? rank[0].Key + " · " + (total > 0 ? 100.0 * rank[0].Value / total : 0)
                    .ToString("0.#", CultureInfo.InvariantCulture) + "%"
                : "暂无记录";
            items.Add(top);

            long[] hour = new long[24];
            long[] hk = Analysis.SumHourKeys(history);
            long[] hc = Analysis.SumHourClicks(history);
            for (int i = 0; i < 24; i++) hour[i] = hk[i] + hc[i];
            int peak = 0;
            long peakV = 0;
            for (int i = 0; i < 24; i++)
            {
                if (hour[i] > peakV) { peakV = hour[i]; peak = i; }
            }
            InsightItem peakItem = new InsightItem { Title = "高峰时段", Color = Corange };
            peakItem.Value = peakV > 0
                ? peak.ToString("00", CultureInfo.InvariantCulture) + ":00–"
                  + ((peak + 1) % 24).ToString("00", CultureInfo.InvariantCulture) + ":00 · "
                  + Analysis.FmtCount(peakV) + " 次"
                : "暂无记录";
            items.Add(peakItem);

            long days = 0;
            foreach (DayRecord r in history) if (!r.IsEmpty) days++;
            InsightItem average = new InsightItem { Title = days > 1 ? "日均击键" : "已记录", Color = Cblue };
            average.Value = days > 1
                ? Analysis.FmtCount((long)(Store.Total.Keys / (double)days))
                : days + " 天";
            items.Add(average);

            return items;
        }

        // ---------------------------------------------------------------- 标签页:趋势

        /// <summary>趋势页筛选器与图表共用的响应式几何。</summary>
        internal sealed class TrendFilterLayout
        {
            internal RectangleF[] Modes, Metrics, Ranges;
            internal RectangleF Compare, Today;
            internal float ChartTop;
        }

        /// <summary>
        /// 按控件的实际宽度分行，不再让趋势模式、指标、范围和对比各自占用互相冲突的硬编码坐标。
        /// 基准宽度保留单行；空间不足时整组换行，图表起点始终在最后一行之下。
        /// </summary>
        internal static TrendFilterLayout CalculateTrendFilterLayout(float x, float width, bool hourly)
        {
            TrendFilterLayout layout = new TrendFilterLayout();
            const float gap = 8f, rowStep = ToggleChipHeight + gap;
            const float modeWidth = 120f;
            width = Math.Max(LayoutFrame.MinWidth, width);
            layout.Modes = new RectangleF[2];
            layout.Metrics = new RectangleF[hourly ? 5 : 4];
            layout.Ranges = new RectangleF[hourly ? 0 : StatsTimeRangeResolver.PrimaryOrder.Length];

            float metricWidth = hourly ? 70f : 72f;
            int perRow = Math.Max(1, Math.Min(layout.Metrics.Length, (int)((width + gap) / (metricWidth + gap))));
            float metricRowWidth = perRow * (metricWidth + gap) - gap;
            bool shareModeRow = width >= metricRowWidth + 32f + modeWidth;
            float metricY = shareModeRow ? Cy : Cy + rowStep;
            float modeX = shareModeRow ? x + metricRowWidth + 32f : x;
            layout.Modes[0] = new RectangleF(modeX, Cy, 52f, ToggleChipHeight);
            layout.Modes[1] = new RectangleF(modeX + 52f + gap, Cy, 60f, ToggleChipHeight);
            for (int i = 0; i < layout.Metrics.Length; i++)
                layout.Metrics[i] = new RectangleF(x + i % perRow * (metricWidth + gap),
                    metricY + i / perRow * rowStep, metricWidth, ToggleChipHeight);

            float headerBottom = Math.Max(layout.Modes[1].Bottom,
                layout.Metrics[layout.Metrics.Length - 1].Bottom);
            float nextY = headerBottom + gap;
            if (hourly)
            {
                bool share = shareModeRow && x + width >= layout.Modes[1].Right + 12f + 190f + gap + 88f;
                float y = share ? Cy : nextY;
                float compareX = share ? layout.Modes[1].Right + 12f : x;
                layout.Compare = new RectangleF(compareX, y, 190f, ToggleChipHeight);
                layout.Today = new RectangleF(x + width - 88f, y, 88f, ToggleChipHeight);
                headerBottom = Math.Max(headerBottom, layout.Compare.Bottom);
            }
            else
            {
                // 使用全站紧凑宽度和字号，但命中区仍保持标准 30 高。
                const float rangeGap = 3f, compareWidth = 84f;
                float total = 0f;
                for (int i = 0; i < layout.Ranges.Length; i++)
                    total += StatsChipWidth(StatsTimeRangeResolver.Label(StatsTimeRangeResolver.PrimaryOrder[i]), true)
                        + (i > 0 ? rangeGap : 0f);
                float compareX = x + width - total - gap - compareWidth;
                bool share = shareModeRow && compareX >= layout.Modes[1].Right + 4f;
                float y = share ? Cy : nextY;
                if (total + gap + compareWidth > width)
                {
                    layout.Compare = new RectangleF(x, y, compareWidth, ToggleChipHeight);
                    y += rowStep;
                }
                else layout.Compare = new RectangleF(compareX, y, compareWidth, ToggleChipHeight);
                float cursor = x + width - total;
                for (int i = 0; i < layout.Ranges.Length; i++)
                {
                    float chipWidth = StatsChipWidth(StatsTimeRangeResolver.Label(StatsTimeRangeResolver.PrimaryOrder[i]), true);
                    layout.Ranges[i] = new RectangleF(cursor, y, chipWidth, ToggleChipHeight);
                    cursor += chipWidth + rangeGap;
                }
                headerBottom = Math.Max(headerBottom, layout.Ranges[layout.Ranges.Length - 1].Bottom);
                headerBottom = Math.Max(headerBottom, layout.Compare.Bottom);
            }
            layout.ChartTop = headerBottom + 22f;
            return layout;
        }

        private void PaintTrend(Graphics g)
        {
            TrendFilterLayout filters = CalculateTrendFilterLayout(Cx, Cw, _trendHourly);
            AppChip(g, 300, filters.Modes[0].X, filters.Modes[0].Y, filters.Modes[0].Width, "按天", !_trendHourly);
            AppChip(g, 301, filters.Modes[1].X, filters.Modes[1].Y, filters.Modes[1].Width, "按小时", _trendHourly);
            if (_trendHourly)
            {
                _trendHoverRect = RectangleF.Empty;
                _trendHoverCount = 0;
                PaintHourlyTrend(g);
                return;
            }
            _hourlyTrendHoverRect = RectangleF.Empty;
            // 指标选择
            string[] metrics = { "击键", "点击", "滚轮", "鼠标路程" };
            for (int i = 0; i < metrics.Length; i++)
            {
                RectangleF r = filters.Metrics[i];
                _chips.Add(r); _chipIds.Add(100 + i);
                PaintChip(g, r, metrics[i], _trendMetric == i, null);
            }
            for (int i = 0; i < filters.Ranges.Length; i++)
            {
                RectangleF r = filters.Ranges[i];
                PaintToggleChipFont(g, r, StatsTimeRangeResolver.Label(StatsTimeRangeResolver.PrimaryOrder[i]),
                    StatsTimeRangeResolver.PrimaryOrder[i] == StatsRangeAt(_trendRange), TrendRangeChipBase + i, _fSmall);
            }
            RectangleF compareChip = filters.Compare;
            _chipLedger.Add(96, compareChip);
            PaintChip(g, compareChip, "对比上期", _trendCompare, null);

            List<AnalysisPt> pts = TrendPoints();
            float chartH = Math.Max(160f, Math.Min(344f + ElasticH, PageBottom - filters.ChartTop - 32f - 78f));
            float summaryY = filters.ChartTop + chartH + 32f;
            PaintLineChart(g, new RectangleF(Cx, filters.ChartTop, Cw, chartH), pts);
            AppChip(g, 302, Cx + 100, filters.ChartTop + 4f, 58, "分布", false);
            // 汇总卡:今天仍在累计,所以「日均」只算完整且有记录的天,「较昨日」改成「较昨日同期」。
            bool live = pts.Count > 0 && pts[pts.Count - 1].Day == DateTime.Today;
            double sum = 0, max = 0;
            foreach (AnalysisPt p in pts)
            {
                sum += p.V;
                if (p.V > max) max = p.V;
            }
            // 日均与图上平均线共用同一函数、同一兜底:没有完整日时给 NaN(卡片显示 --、不画平均线),
            // 不再退化成 sum/pts.Count 这种把区间总天数当分母的假均值。
            int completeCount;
            double avg = TrendAverage(pts, live, out completeCount);
            if (_trendCompare) PaintTrendCompare(g, new RectangleF(Cx, filters.ChartTop, Cw, chartH), avg);
            TrendCutoff.Comparison compare = live
                ? TrendCutoff.Compare(Store.Today, Analysis.GetDay(DateTime.Today.AddDays(-1)), _trendMetric, DateTime.Now)
                : null;
            string delta;
            if (compare != null) delta = TrendCutoff.DeltaText(compare);
            else
            {
                double previous = pts.Count >= 2 ? pts[pts.Count - 2].V : 0;
                double current = pts.Count > 0 ? pts[pts.Count - 1].V : 0;
                if (previous == 0 && current == 0) delta = "--";
                else if (previous == 0) delta = "新增";
                else delta = (100.0 * (current - previous) / previous).ToString("+0;-0;0", CultureInfo.InvariantCulture) + "%";
            }

            string[] sTitles = { "期间合计", "日均·有记录日", "最高单日", "较昨日同期" };
            string[] sVals = {
                _trendMetric == 3 ? Analysis.FmtMeters(sum) : Analysis.FmtCount((long)sum),
                double.IsNaN(avg) ? "--" : _trendMetric == 3 ? Analysis.FmtMeters(avg) : Analysis.FmtCount((long)avg),
                _trendMetric == 3 ? Analysis.FmtMeters(max) : Analysis.FmtCount((long)max),
                delta };

            float tileW = (Cw - 3 * 16) / 4f;
            for (int i = 0; i < 4; i++)
            {
                float x = Cx + i * (tileW + 16);
                PaintCardBase(g, x, summaryY, tileW, 78);
                using (SolidBrush b = new SolidBrush(Csub))
                    g.DrawString(sTitles[i], _fSmall, b, x + 16, summaryY + 8);
                Color ink = Ctext;
                if (i == 3 && compare != null)
                {
                    // 颜色跟着"显示出来的值"走:四舍五入成 0% 的极小波动不该染成红色。
                    double percent = compare.Percent.HasValue ? compare.Percent.Value : 0;
                    double shown = Math.Round(percent, MidpointRounding.AwayFromZero);
                    ink = !compare.Available || compare.NoInputToday || shown == 0 ? Csub : percent < 0 ? Cred : Cgreen;
                }
                using (SolidBrush b = new SolidBrush(ink))
                    g.DrawString(sVals[i], i == 3 ? DeltaValueFont(sVals[i]) : _fNum2, b, x + 16, summaryY + 22);
                if (i == 3 && compare != null)
                    AppText(g, TrendCutoff.NoteText(compare), _fAxis, Csub, new RectangleF(x + 16, summaryY + 60, tileW - 28, 14), false);
            }
        }

        /// <summary>
        /// 第 4 张卡的数值字体。19px 的数字墨迹低,不会压到下面那行说明;但「累计中 / 新增 /
        /// 今日尚无输入」这类中文会填满 19px 的字框,和说明叠在一起,所以状态词改用正文字号。
        /// </summary>
        private Font DeltaValueFont(string text)
        {
            if (text != null) for (int i = 0; i < text.Length; i++) if (text[i] > 0x2E80) return _fBody;
            return _fNum2;
        }

        private void PaintTrendCompare(Graphics g, RectangleF rect, double currentAverage)
        {
            StatsDateRange current = StatsTimeRangeResolver.Resolve(StatsRangeAt(_trendRange), DateTime.Today);
            DateTime end = current.StartInclusive.AddDays(-1);
            DateTime start = end.AddDays(-(Math.Max(1, current.DayCount) - 1));
            double sum = 0; int count = 0;
            for (DateTime day = start; day <= end; day = day.AddDays(1))
            {
                DayRecord record = Analysis.GetDay(day);
                if (record == null || record.IsEmpty) continue;
                sum += TrendMetricValue(record); count++;
            }
            string text = count == 0 ? "较上期：无样本" : "较上期 " + PersonalStats.Change(currentAverage, sum / count);
            bool neutral = count == 0 || double.IsNaN(currentAverage);
            Color color = neutral ? Csub : currentAverage >= sum / count ? Cgreen : Cred;
            // 胶囊放在图例左侧同一行:原来贴在 rect.Right-196,不透明白底正好盖住右上角的
            // 「虚线：前 7 日均值」图例。不下移到绘图区,是为了不压住纵轴顶部与「今日截至」标签。
            RectangleF r = new RectangleF(rect.Right - 354, rect.Y + 11, 184, 24);
            using (GraphicsPath path = RoundedRect(r.X, r.Y, r.Width, r.Height, 12))
            using (SolidBrush fill = new SolidBrush(Ccard2)) g.FillPath(fill, path);
            using (Pen edge = new Pen(Cline))
            using (GraphicsPath path = RoundedRect(r.X, r.Y, r.Width, r.Height, 12)) g.DrawPath(edge, path);
            AppText(g, text, _fSmall, color, new RectangleF(r.X + 9, r.Y, r.Width - 18, r.Height), true);
        }
        private double TrendMetricValue(DayRecord day)
        {
            switch (_trendMetric)
            {
                case 1: return day.Clicks;
                case 2: return day.Wheel;
                case 3: return day.MoveMeters;
                default: return day.Keys;
            }
        }
        /// <summary>选中态胶囊的实际底色:美术主题自绘的是深色渐变底板,通用主题填 Accent。</summary>
        internal static Color ChipSelectedBackdrop()
        {
            if (EuroTruckArt.Active) return Color.FromArgb(74, 52, 22);
            if (GujianArt.Active) return Color.FromArgb(17, 68, 73);
            if (OriArt.Active) return Color.FromArgb(17, 74, 96);
            if (WuxiaArt.Active) return Color.FromArgb(93, 31, 27);
            return Cblue;
        }

        /// <summary>
        /// 在给定底色上挑对比度最高的字色。
        /// 旧实现用「简单亮度 ≥0.55 就取 OnAccent」这种固定阈值去猜,在边界主题上必翻车:
        /// 「生化危机」的 Accent #DA7773 简单亮度是 0.5481,差 0.0019 判成亮底,近白字压上去
        /// 只有 2.85:1。这里改成把 OnAccent / 近白 / 近黑三个候选各算一次真实 WCAG 对比度,
        /// 取最高者 —— 阈值没有了,边界也就不存在了。
        /// </summary>
        internal static Color BestInkOn(Color backdrop)
        {
            Color best = ArtTheme.Current.OnAccent;
            double bestRatio = ArtTheme.ContrastRatio(best, backdrop);
            Color[] candidates = { Color.FromArgb(245, 247, 250), Color.FromArgb(12, 14, 18) };
            foreach (Color candidate in candidates)
            {
                double ratio = ArtTheme.ContrastRatio(candidate, backdrop);
                if (ratio > bestRatio + 0.0001) { bestRatio = ratio; best = candidate; }
            }
            return best;
        }

        /// <summary>
        /// 选中态胶囊的字色:按真实底色择优,保证 13 套主题都 ≥4.5:1
        /// (见 tests/SegmentTrayTests 的全主题断言)。
        /// </summary>
        internal static Color ChipSelectedInk()
        {
            return BestInkOn(ChipSelectedBackdrop());
        }

        private void PaintChip(Graphics g, RectangleF r, string text, bool sel, string extra)
        {
            PaintChipFont(g, r, text, sel, extra, _fChip);
        }

        /// <summary>
        /// 按下态。13 套美术主题的 Button() 都没有按下变体,所以统一在这里叠一层极淡的字色蒙版:
        /// 深色主题下变亮、浅色主题下变暗,不用为每个主题补一套状态。
        /// </summary>
        private void PaintChipPressed(Graphics g, RectangleF r, float radius)
        {
            if (!_pressing || !Hit(r, _pressPoint)) return;
            using (GraphicsPath path = RoundedRect(r.X, r.Y, r.Width, r.Height, radius))
            using (SolidBrush scrim = new SolidBrush(Color.FromArgb(60, Ctext)))
                g.FillPath(scrim, path);
        }

        /// <summary>按下态的文字矩形:整体下移 1px,和蒙版一起读成「被按下去」。</summary>
        private static RectangleF PressedTextRect(RectangleF r)
        {
            return new RectangleF(r.X, r.Y + 1f, r.Width, r.Height);
        }

        private void PaintChipFont(Graphics g, RectangleF r, string text, bool sel, string extra, Font font)
        {
            PaintChipFont(g, r, text, sel, extra, font, true);
        }

        /// <summary>
        /// 胶囊的禁用态:几何与选中态一致,但不响应悬停、字色降权。
        /// 调用方负责【不登记命中区】—— 「看起来能点、点了安静地什么都不发生」比直接不画更伤信任。
        /// </summary>
        private void PaintChipFont(Graphics g, RectangleF r, string text, bool sel, string extra, Font font, bool enabled)
        {
            bool hov = enabled && Hit(r, MouseContent());
            if(GujianArt.Active)GujianArt.Button(g,r,sel,hov);
            else if(OriArt.Active)OriArt.Button(g,r,sel,hov);
            else if(EuroTruckArt.Active)EuroTruckArt.Button(g,r,sel,hov);
            else if(WuxiaArt.Active)WuxiaArt.Button(g,r,sel,hov);
            else
            using (GraphicsPath p = RoundedRect(r.X, r.Y, r.Width, r.Height, ToggleChipRadius))
            {
                using (SolidBrush b = new SolidBrush(sel ? Cblue : hov ? Ccard2 : Ccard)) g.FillPath(b, p);
                using (Pen pen = new Pen(sel ? Cblue : Cline)) g.DrawPath(pen, p);
            }
            PaintChipPressed(g, r, ToggleChipRadius);
            // 未选中字色统一走 FilterInkColor():纯色主题下它就是 Csub(与旧版逐像素一致),
            // 美术主题下自动抬到 214/255 的 Ctext —— 否则 Csub 压在美术底板上只有 1.3~1.9:1。
            Color ink = !enabled ? StepDisabledInk : sel ? ChipSelectedInk() : hov ? Ctext : FilterInkColor();
            using (SolidBrush b = new SolidBrush(ink))
            using (StringFormat format = new StringFormat { Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(text, font, b, PressedTextRect(r), format);
        }

        /// <summary>
        /// 标准 ToggleChip:独立一颗、h30、r8、Ccard 底板 + Cline 描边,选中用 ChipSelectedInk()。
        /// 统一走这里 = 同时解决「形状不一致」和「键盘 Tab 摸不到」两件事:登记命中区在绘制处完成。
        /// </summary>
        internal void PaintToggleChip(Graphics g, RectangleF r, string text, bool selected, int id)
        {
            PaintToggleChipFont(g, r, text, selected, id, _fChip);
        }

        internal void PaintToggleChipFont(Graphics g, RectangleF r, string text, bool selected, int id, Font font)
        {
            PaintToggleChipFont(g, r, text, selected, id, font, true);
        }

        internal void PaintToggleChipFont(Graphics g, RectangleF r, string text, bool selected, int id, Font font, bool enabled)
        {
            if (enabled) _chipLedger.Add(id, r);
            PaintChipFont(g, r, text, selected, null, font, enabled);
        }

        /// <summary>
        /// 统一时间胶囊。宽度按中文字数估算,返回总宽度;rightEdge 非空时右对齐。
        /// 所有页面只传 StatsTimeRange[],不再各自写一套标签。
        /// </summary>
        internal float PaintStatsRangeChips(Graphics g, float left, float y, StatsTimeRange[] ranges,
            StatsTimeRange selected, int idBase, float rightEdge, bool compact)
        {
            if (ranges == null || ranges.Length == 0) return 0f;
            float gap = compact ? 3f : 4f;
            float[] widths = new float[ranges.Length];
            float total = 0f;
            Font font = compact ? _fSmall : _fChip;
            for (int i = 0; i < ranges.Length; i++)
            {
                string label = StatsTimeRangeResolver.Label(ranges[i]);
                widths[i] = StatsChipWidth(label, compact);
                total += widths[i];
                if (i > 0) total += gap;
            }
            float x = rightEdge > 0f ? rightEdge - total : left;
            if (x < left) x = left;
            float height = compact ? 28f : ToggleChipHeight;
            for (int i = 0; i < ranges.Length; i++)
            {
                RectangleF rect = new RectangleF(x, y, widths[i], height);
                PaintToggleChipFont(g, rect, StatsTimeRangeResolver.Label(ranges[i]), ranges[i] == selected, idBase + i, font);
                x += widths[i] + gap;
            }
            return total;
        }

        /// <summary>按中文字宽估算胶囊宽度:汉字记 2 个单位,ASCII 记 1 个单位。</summary>
        internal static float StatsChipWidth(string label, bool compact)
        {
            int units = 0;
            for (int i = 0; i < (label == null ? 0 : label.Length); i++)
                units += label[i] > 127 ? 2 : 1;
            float perUnit = compact ? 5.6f : 6.2f;
            float min = compact ? 42f : 46f;
            return Math.Max(min, 12f + units * perUnit);
        }

        /// <summary>步进按钮到端点/边界时的字色。与时段分布连续段箭头同一档灰。</summary>
        internal static Color StepDisabledInk { get { return Color.FromArgb(84, Csub); } }

        /// <summary>
        /// 文字步进按钮(前一天 / 回今天 / 后一天 / 上一页 / 下一页)的统一画法:
        /// 与 ToggleChip 同一套几何(h30 / r8 / Ccard / Cline)。唯一的区别是多一个禁用态 ——
        /// 到边界时灰字且【不登记命中区】,不会出现「看起来能点、点了安静地什么都不发生」。
        /// </summary>
        internal void PaintStepChip(Graphics g, RectangleF r, string text, bool enabled, int id)
        {
            PaintStepChip(g, r, text, enabled, id, null);
        }

        internal void PaintStepChip(Graphics g, RectangleF r, string text, bool enabled, int id, Color? disabledInk)
        {
            bool hover = enabled && Hit(r, ContentMouse());
            if (enabled) _chipLedger.Add(id, r);
            using (GraphicsPath path = RoundedRect(r.X, r.Y, r.Width, r.Height, StepChipRadius))
            {
                using (SolidBrush fill = new SolidBrush(hover ? Ccard2 : Ccard)) g.FillPath(fill, path);
                using (Pen edge = new Pen(Cline)) g.DrawPath(edge, path);
            }
            PaintChipPressed(g, r, StepChipRadius);
            Color ink = !enabled ? (disabledInk.HasValue ? disabledInk.Value : StepDisabledInk)
                : hover ? Ctext : FilterInkColor();
            using (SolidBrush brush = new SolidBrush(ink))
            using (StringFormat format = new StringFormat { Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(text, _fChip, brush, PressedTextRect(r), format);
        }

        /// <summary>
        /// 箭头步进按钮(日报 &lt; &gt;):与文字步进同一几何、同一禁用语义,只画雪佛龙。
        /// 返回是否登记了命中区,方便调用方断言。
        /// </summary>
        internal bool PaintStepArrow(Graphics g, RectangleF r, bool right, bool enabled, int id)
        {
            bool hover = enabled && Hit(r, ContentMouse());
            if (enabled) _chipLedger.Add(id, r);
            using (GraphicsPath path = RoundedRect(r.X, r.Y, r.Width, r.Height, StepChipRadius))
            {
                using (SolidBrush fill = new SolidBrush(hover ? Ccard2 : Ccard)) g.FillPath(fill, path);
                using (Pen edge = new Pen(Cline)) g.DrawPath(edge, path);
            }
            PaintChipPressed(g, r, StepChipRadius);
            Color ink = !enabled ? StepDisabledInk : hover ? Ctext : FilterInkColor();
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            if (_pressing && Hit(r, _pressPoint)) cy += 1f;
            using (Pen pen = new Pen(ink, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (right)
                    g.DrawLines(pen, new[] { new PointF(cx - 2, cy - 5), new PointF(cx + 3, cy), new PointF(cx - 2, cy + 5) });
                else
                    g.DrawLines(pen, new[] { new PointF(cx + 2, cy - 5), new PointF(cx - 3, cy), new PointF(cx + 2, cy + 5) });
            }
            return enabled;
        }

        private void PaintLineChart(Graphics g, RectangleF rect, List<AnalysisPt> pts)
        {
            _trendHoverRect = rect;
            _trendHoverCount = pts == null ? 0 : pts.Count;
            // 标题固定 4 字(与「分布」chip 不打架);鼠标路程的估算口径与单位挪到副标题行。
            PaintCard(g, rect.X, rect.Y, rect.Width, rect.Height,
                _trendMetric == 3 ? "每日鼠标路程" :
                string.Format("每日{0}", _trendMetric == 0 ? "击键" : _trendMetric == 1 ? "点击" : "滚轮"));
            if(_trendMetric==0)AppText(g,"橙圈：历史高值 ≥2σ · 今日不标异常",_fSmall,Corange,new RectangleF(rect.X+190,rect.Y+12,400,22),false);
            else if(_trendMetric==3)AppText(g,"估算 · 纵轴单位 m",_fSmall,Csub,new RectangleF(rect.X+190,rect.Y+12,400,22),false);

            float left = rect.X + 56, right = rect.X + rect.Width - 16;
            _trendHoverLeft = left;
            _trendHoverRight = right;
            float top = rect.Y + 44, bottom = rect.Y + rect.Height - 30;
            float ph = bottom - top, pw = right - left;

            double rawMax = 10;
            foreach (AnalysisPt p in pts) if (p.V > rawMax) rawMax = p.V;
            // 7 日均线取 [d-7, d-1],与 Tooltip 的「较前 7 日均值」同一窗口;
            // 坐标上限也必须用同一条曲线,否则会为了一个画不出来的点抬高纵轴。
            foreach (AnalysisPt p in pts) { double moving = PersonalStats.MovingAverage(p.Day.AddDays(-1), _trendMetric); if (!double.IsNaN(moving) && moving > rawMax) rawMax = moving; }
            double max, stepY;
            AxisScale.Nice(rawMax, 4, _trendMetric != 3, out max, out stepY);

            // 网格 + y 标签:刻度对齐到整值(4k / 8k / 12k / 16k),不是「最大值 ÷ 4」。
            for (int i = 0; i <= 4; i++)
            {
                float gy = bottom - ph * i / 4f;
                using (Pen pen = new Pen(i == 0 ? Color.FromArgb(30, Ctext) : Color.FromArgb(13, Ctext)))
                {
                    if (i != 0) pen.DashStyle = DashStyle.Dash;
                    g.DrawLine(pen, left, gy, right, gy);
                }
                double v = stepY * i;
                using (SolidBrush b = new SolidBrush(Csub))
                {
                    string t = _trendMetric == 3 ? v.ToString("0.#", CultureInfo.InvariantCulture) : AxisScale.Label(v);
                    SizeF sz = g.MeasureString(t, _fAxis);
                    g.DrawString(t, _fAxis, b, left - sz.Width - 6, gy - sz.Height / 2);
                }
            }

            if (pts.Count == 0) return;

            Color main = _trendMetric == 3 ? Cpurple : _trendMetric == 1 ? Cgreen : _trendMetric == 2 ? Corange : Cblue;
            // 今日的点是「进行中」:实线只画到昨天,最后一段用虚线接上,面积也不铺到今天。
            bool live = pts[pts.Count - 1].Day == DateTime.Today;
            int lastComplete = live ? pts.Count - 2 : pts.Count - 1;

            Func<int, float> px = delegate(int i)
            {
                return pts.Count > 1 ? left + pw * i / (pts.Count - 1) : left + pw / 2;
            };
            Func<double, float> py = delegate(double v)
            {
                return bottom - (float)(v / max) * ph;
            };

            // 未运行/无记录的日子:画一条浅灰竖带并在底部标「未运行」,折线在这些日子断开。
            int missingStart = -1;
            for (int i = 0; i <= pts.Count; i++)
            {
                bool missing = i < pts.Count && !pts[i].HasData;
                if (missing) { if (missingStart < 0) missingStart = i; continue; }
                if (missingStart < 0) continue;
                int missingEnd = i - 1;
                float x0 = missingStart == 0 ? left : (px(missingStart - 1) + px(missingStart)) / 2f;
                float x1 = missingEnd == pts.Count - 1 ? right : (px(missingEnd) + px(missingEnd + 1)) / 2f;
                using (SolidBrush band = new SolidBrush(Color.FromArgb(14, Csub)))
                    g.FillRectangle(band, x0, top, Math.Max(1, x1 - x0), ph);
                if (x1 - x0 >= 42)
                {
                    string label = "未运行";
                    SizeF ls = g.MeasureString(label, _fAxis);
                    using (SolidBrush ink = new SolidBrush(Color.FromArgb(150, Csub)))
                        g.DrawString(label, _fAxis, ink, x0 + (x1 - x0 - ls.Width) / 2, bottom - ls.Height - 2);
                }
                missingStart = -1;
            }

            // 平均线:与「日均·有记录日」卡片共用 TrendAverage;没有完整日就直接不画,
            // 不再退化成 pts[0].V 这种把第一天当均值的假线。
            int avgCount;
            double avg = TrendAverage(pts, live, out avgCount);
            if (!double.IsNaN(avg))
            {
                using (Pen pen = new Pen(Color.FromArgb(90, Ctext)))
                {
                    pen.DashStyle = DashStyle.Dash;
                    g.DrawLine(pen, left, py(avg), right, py(avg));
                }
                using (SolidBrush b = new SolidBrush(Color.FromArgb(140, Csub)))
                {
                    // 今日末端有「截至 HH:mm」标签时,均值标签放到左侧,避免两者在右端叠字。
                    float avgX = (live && pts.Count > 0 && pts[pts.Count - 1].HasData) ? left + 8f : right - 70f;
                    g.DrawString("平均 " + (_trendMetric == 3 ? Analysis.FmtMeters(avg) : Analysis.FmtAxis(avg)),
                        _fAxis, b, avgX, py(avg) - 16);
                }
            }

            // 面积:只铺完整日,并按「有记录」的连续段切开,未运行的日子不填充。
            if (lastComplete >= 0)
            {
                try
                {
                    using (LinearGradientBrush fill = new LinearGradientBrush(
                        new RectangleF(left, top, pw, ph), Color.FromArgb(38, main), Color.FromArgb(0, main), 90f))
                    {
                        int areaStart = -1;
                        for (int i = 0; i <= lastComplete + 1; i++)
                        {
                            bool inside = i <= lastComplete && pts[i].HasData;
                            if (inside) { if (areaStart < 0) areaStart = i; continue; }
                            if (areaStart < 0) continue;
                            int areaEnd = i - 1;
                            if (areaEnd > areaStart)
                            {
                                using (GraphicsPath area = new GraphicsPath())
                                {
                                    area.AddLine(px(areaStart), bottom, px(areaStart), py(pts[areaStart].V));
                                    for (int j = areaStart + 1; j <= areaEnd; j++)
                                        area.AddLine(px(j - 1), py(pts[j - 1].V), px(j), py(pts[j].V));
                                    area.AddLine(px(areaEnd), bottom, px(areaStart), bottom);
                                    g.FillPath(fill, area);
                                }
                            }
                            areaStart = -1;
                        }
                    }
                }
                catch { }
            }

            // 折线。1.8.0:入场时从基线生长(悬停与坐标轴仍用真实位置)。
            // 缺失/空壳日两侧不连线;今天的最后一段单独用虚线。
            double grow = Entrance();
            using (Pen pen = new Pen(main, 2f))
            {
                pen.LineJoin = LineJoin.Round;
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    if (!TrendSegmentDrawn(pts[i].HasData, pts[i + 1].HasData, live, i + 1, pts.Count)) continue;
                    g.DrawLine(pen, px(i), py(pts[i].V) + (bottom - py(pts[i].V)) * (float)(1 - grow),
                        px(i + 1), py(pts[i + 1].V) + (bottom - py(pts[i + 1].V)) * (float)(1 - grow));
                }
            }
            if (live && lastComplete >= 0 && pts[lastComplete].HasData && pts[pts.Count - 1].HasData)
            using (Pen dashed = new Pen(Color.FromArgb(215, main), 2f))
            {
                dashed.DashStyle = DashStyle.Dash;
                g.DrawLine(dashed, px(lastComplete), py(pts[lastComplete].V),
                    px(pts.Count - 1), py(pts[pts.Count - 1].V));
            }

            // 前 7 日均值:[d-7, d-1] 七个完整日,与 Tooltip 的「较前 7 日均值」同一窗口,
            // 也不会把今天未完成的半天算进末点。缺失日仍然整点断开(History 只收 7/7 齐的天)。
            using (Pen movingPen = new Pen(Ccyan, 2f) { DashStyle = DashStyle.Dash })
            {
                double previousMean = double.NaN;
                for (int i = 0; i < pts.Count; i++)
                {
                    double moving = PersonalStats.MovingAverage(pts[i].Day.AddDays(-1), _trendMetric);
                    if (i > 0 && !double.IsNaN(previousMean) && !double.IsNaN(moving)) g.DrawLine(movingPen, px(i - 1), py(previousMean), px(i), py(moving));
                    previousMean = moving;
                }
            }
            using (SolidBrush legend = new SolidBrush(Ccyan)) g.DrawString("虚线：前 7 日均值", _fSmall, legend, rect.Right - 162, rect.Y + 12);

            // x 轴日期:从最后一个点往回按步长取,保证今天一定有标签,又不会出现两个相邻标签叠字。
            int step = Math.Max(1, (int)Math.Ceiling(pts.Count / 8.0));
            using (SolidBrush b = new SolidBrush(Csub))
            {
                for (int i = pts.Count - 1; i >= 0; i -= step)
                {
                    string t = pts[i].Day.ToString("MM-dd");
                    g.DrawString(t, _fAxis, b, px(i) - 14, bottom + 6);
                }
            }

            // 数据点(同样随入场从基线升起);未运行的日子不画点,由灰带表示。
            for (int i = 0; i < pts.Count; i++)
            {
                if (!pts[i].HasData) continue;
                bool isToday = pts[i].Day == DateTime.Today;
                float d = isToday ? 4.5f : 2.8f;
                float cy = py(pts[i].V) + (bottom - py(pts[i].V)) * (float)(1 - grow);
                using (SolidBrush b = new SolidBrush(isToday ? main : Color.FromArgb(160, main)))
                    g.FillEllipse(b, px(i) - d, cy - d, d * 2, d * 2);
                if(_trendMetric==0&&DailySignal.Get(pts[i].Day).High)using(Pen anomaly=new Pen(Corange,2))g.DrawEllipse(anomaly,px(i)-7,cy-7,14,14);
            }

            if(ThemeArt.Active && pts.Count>0)
            {
                int champion=0;for(int i=1;i<pts.Count;i++)if(pts[i].V>pts[champion].V)champion=i;
                if(pts[champion].V>0)ThemeArt.Sticker(g,2,new RectangleF(Math.Max(left,Math.Min(right-30,px(champion)-15)),Math.Max(rect.Y+30,py(pts[champion].V)-32),30,30));
            }

            // 末端标注:今天还没结束。贴着最后一个点放,放不下就翻到点的另一侧。
            if (live && pts.Count > 0 && pts[pts.Count - 1].HasData)
            {
                int last = pts.Count - 1;
                string tag = TrendCutoff.LiveTag(DateTime.Now);
                SizeF size = g.MeasureString(tag, _fSmall);
                float tw = size.Width + 16, th = 20;
                float tx = px(last) + 12;
                if (tx + tw > right) tx = px(last) - 12 - tw;
                tx = Math.Max(left, Math.Min(right - tw, tx));
                float ty = py(pts[last].V) - th - 8;
                if (ty < top) ty = Math.Min(bottom - th, py(pts[last].V) + 10);
                using (GraphicsPath path = RoundedRect(tx, ty, tw, th, 6))
                {
                    using (SolidBrush background = new SolidBrush(Ccard2)) g.FillPath(background, path);
                    using (Pen border = new Pen(Cline)) g.DrawPath(border, path);
                }
                using (SolidBrush b = new SolidBrush(Csub)) g.DrawString(tag, _fSmall, b, tx + 8, ty + 4);
            }

            // 悬停提示
            if (_hover >= 0 && _hover < pts.Count)
            {
                AnalysisPt hp = pts[_hover];
                bool hoverToday = hp.Day == DateTime.Today;
                float hx = px(_hover), hy = py(hp.V);
                using (Pen pen = new Pen(Color.FromArgb(70, Ctext)))
                {
                    pen.DashStyle = DashStyle.Dot;
                    g.DrawLine(pen, hx, top, hx, bottom);
                }
                // 无记录日只保留竖向参考线:以前还会在基线画空心圈+实心点,看起来像「这天是 0」。
                if (hp.HasData)
                {
                    using(Pen ring=new Pen(Ctext,2))g.DrawEllipse(ring,hx-8,hy-8,16,16);
                    using (SolidBrush b = new SolidBrush(main))
                        g.FillEllipse(b, hx - 4.5f, hy - 4.5f, 9, 9);
                }

                string l1 = hp.Day.ToString("MM-dd") + (hoverToday ? " · 进行中" : hp.HasData ? " · 点击查看日报" : " · 未运行");
                string l2 = !hp.HasData
                    ? "无记录"
                    : TrendValueLine(hp, _trendMetric);
                string l3 = hoverToday
                    ? "截至 " + DateTime.Now.ToString("HH:mm") + "，不要与整日比较"
                    : !hp.HasData
                        ? (Store.History.ContainsKey(hp.Day)
                            ? "这天有条目但没有任何输入，按无记录处理"
                            : "应用或电脑没有运行，这一天没有落盘记录")
                        : hp.V <= 0
                            ? "这天有记录，但没有" + (_trendMetric == 0 ? "击键" : _trendMetric == 1 ? "点击" : _trendMetric == 2 ? "滚轮" : "鼠标移动")
                            : (_trendMetric == 0 ? DailySignal.Get(hp.Day).Note : "");
                SizeF s1 = g.MeasureString(l1, _fSmall);
                SizeF s2 = g.MeasureString(l2, _fBody);
                float bw = Math.Max(Math.Max(s1.Width, s2.Width),g.MeasureString(l3,_fSmall).Width) + 20;
                float bx = hx + 12; if (bx + bw > right) bx = hx - 12 - bw;
                bx=Math.Max(left,Math.Min(right-bw,bx));
                float by = hy - 72; if (by < top) by = top;
                using (GraphicsPath bp = RoundedRect(bx, by, bw, l3.Length>0?66:46, 8))
                {
                    using (SolidBrush b = new SolidBrush(Ccard2))
                        g.FillPath(b, bp);
                    using (Pen pen = new Pen(Color.FromArgb(50, Ctext)))
                        g.DrawPath(pen, bp);
                }
                using (SolidBrush b = new SolidBrush(Csub))
                    g.DrawString(l1, _fSmall, b, bx + 10, by + 5);
                using (SolidBrush b = new SolidBrush(Ctext))
                    g.DrawString(l2, _fBody, b, bx + 10, by + 21);
                if(l3.Length>0)using(SolidBrush b=new SolidBrush(Corange))g.DrawString(l3,_fSmall,b,bx+10,by+43);
            }
        }

        // ---------------------------------------------------------------- 筛选胶囊通用件
        // 「时间洞察」页(原时段分布 + 使用洞察)的视图绘制见 Rhythm.cs。

        /// <summary>筛选胶囊未选中时的字色。美术主题下 Csub 是按深色底调的中灰,压在亮原画上只有
        /// 1.3~1.9:1;换成同色相的 214/255 亮色后,叠在近不透明底板上实测最差 6.3:1(暖暖),
        /// 其余美术主题 ≥7.3:1(见 tests/SegmentTrayTests)。</summary>
        internal static Color FilterInkColor()
        {
            int alpha = ArtTheme.FilterInkAlpha;
            return alpha >= 255 ? Csub : Color.FromArgb(alpha, Ctext);
        }

        /// <summary>鼠标在内容坐标系里的位置。胶囊与图表的命中测试统一走这里,别再各写一遍减法。</summary>
        private PointF ContentMouse()
        {
            return MouseContent();
        }

        /// <summary>
        /// 筛选胶囊的托盘底板。纯色主题背景是平的,7% 的近白雾足够;美术主题的原画会从这个 alpha
        /// 里透上来(亮部合成后 Δ&lt;1.5/255,等于没画),所以抬到与卡片同一档的近不透明底
        /// (PaintCardBase 用 216~236,这里 232)。
        /// 抽成 internal static 是为了让 tests/SegmentTrayTests 真的在离屏位图上画一次:
        /// 只断言常量的话,把这里改回旧配方测试也不会红。
        /// </summary>
        internal static void PaintSegmentTray(Graphics g, float x, float y, float width)
        {
            const float height = 32;
            using (GraphicsPath outer = RoundedRect(x, y, width, height, 10))
            {
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(ArtTheme.FilterPlateAlpha, ArtTheme.FilterPlateColor))) g.FillPath(fill, outer);
                using (Pen pen = new Pen(InsightSemanticColors.Current.CardEdge)) g.DrawPath(pen, outer);
            }
        }

        private void PaintSegmentGroup(Graphics g, float x, float y, float width, string[] labels, int[] ids, int selected, bool icons)
        {
            float gap = 3, pad = 3, height = 32;
            PaintSegmentTray(g, x, y, width);
            float segment = (width - pad * 2 - gap * (labels.Length - 1)) / labels.Length;
            PointF mouse = ContentMouse();
            Color idle = FilterInkColor();
            for (int i = 0; i < labels.Length; i++)
            {
                float sx = x + pad + i * (segment + gap);
                RectangleF r = new RectangleF(sx, y + pad, segment, height - pad * 2);
                _chipLedger.Add(ids[i], r);
                bool hover = Hit(r, mouse);
                Color ink = selected == i ? ArtTheme.Current.OnAccent : hover ? Ctext : idle;
                if (selected == i || hover)
                {
                    using (GraphicsPath path = RoundedRect(r.X, r.Y, r.Width, r.Height, 7))
                    using (SolidBrush fill = new SolidBrush(selected == i ? Cblue : Ccard2)) g.FillPath(fill, path);
                }
                if (icons)
                {
                    PaintHourModeIcon(g, sx + 10, y + 10, i, ink);
                    using (StringFormat format = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                    using (SolidBrush brush = new SolidBrush(ink))
                        g.DrawString(labels[i], _fChip, brush, new RectangleF(sx + 25, y + pad, segment - 28, height - pad * 2), format);
                }
                else
                {
                    using (StringFormat format = new StringFormat { Alignment = StringAlignment.Center,
                        LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter,
                        FormatFlags = StringFormatFlags.NoWrap })
                    using (SolidBrush brush = new SolidBrush(ink))
                        g.DrawString(labels[i], _fChip, brush, r, format);
                }
            }
        }

        private void PaintHourModeIcon(Graphics g, float x, float y, int mode, Color ink)
        {
            using (SolidBrush brush = new SolidBrush(ink))
            {
                if (mode == 0)
                {
                    g.FillRectangle(brush, x, y + 8, 2, 5);
                    g.FillRectangle(brush, x + 5, y + 5, 2, 8);
                    g.FillRectangle(brush, x + 10, y + 1, 2, 12);
                }
                else if (mode == 1)
                {
                    g.FillRectangle(brush, x, y + 1, 5, 5);
                    g.FillRectangle(brush, x + 7, y + 1, 5, 5);
                    g.FillRectangle(brush, x, y + 8, 5, 5);
                    g.FillRectangle(brush, x + 7, y + 8, 5, 5);
                }
                else
                {
                    g.FillRectangle(brush, x, y + 2, 11, 2);
                    g.FillRectangle(brush, x + 2, y + 6, 11, 2);
                    g.FillRectangle(brush, x, y + 10, 8, 2);
                }
            }
        }

        // ---------------------------------------------------------------- 标签页:按键排行

        /// <summary>按键排行的「按住时长」模式:复用区间聚合,口径与报告页一致。</summary>
        private void PaintHoldRanking(Graphics g)
        {
            StatsDateRange holdBounds = StatsTimeRangeResolver.Resolve(KeyStatsRangeAt(_keyRange), DateTime.Today);
            DateTime start = holdBounds.StartInclusive;
            DateTime end = holdBounds.LastInclusive;
            HoldReportData data = HoldReportData.Build(start, end);

            // 按住时长双栏按 Cw 比例(基准宽时仍是 560 / 260)
            float holdLeft = Cw * 0.673f;
            float holdRightX = Cx + holdLeft + 12f;
            float holdRightW = Cw - holdLeft - 12f;
            float holdCardTop = 138f;
            float holdBaseH = 438f + ElasticH;
            float holdListTop = 200f;
            int holdTotal = data.TopKeys == null ? 0 : data.TopKeys.Count;
            // 与「按键排行」同一口径:能放几条由高度反推,数据不足时卡片收敛封顶。
            int holdRows = LayoutFrame.CalcVisibleRows(holdBaseH, holdListTop - holdCardTop, 24f, 30f, 46f, holdTotal);
            float holdCardH = holdBaseH;
            if (holdTotal > 0)
            {
                float holdNeeded = (holdListTop - holdCardTop) + holdRows * 34f + 24f;
                if (holdNeeded < holdBaseH) holdCardH = holdNeeded;
            }
            float holdRowH = LayoutFrame.CalcRowHeight(holdCardH, holdListTop - holdCardTop, 24f, 26f, 46f, holdRows < 1 ? 1 : holdRows);
            float holdBottom = holdCardTop + holdCardH;
            PaintCard(g, Cx, holdCardTop, holdLeft, holdCardH, null);
            PaintCard(g, holdRightX, holdCardTop, holdRightW, holdCardH, null);
            AppText(g, "每键平均按住时长" + (data.TopKeys.Count > 0 ? " · Top " + data.TopKeys.Count : ""), _fH2, Ctext, new RectangleF(Cx + 18, 148, 400, 24), false);
            AppChip(g, 44, Cx + holdLeft - 122f, 148, 104, "按住趋势", false);
            AppText(g, "覆盖 " + data.CardValues[3] + " · 样本 " + data.Samples + " · 累计按住 " + data.CardValues[4]
                + " · 有键按下 " + data.CardValues[5], _fSmall, Csub, new RectangleF(Cx + 18, 172, holdLeft - 36, 20), false);
            if (data.Samples == 0)
            {
                AppText(g, "该区间没有按键时长样本", _fNum2, Ctext, new RectangleF(Cx + 30, 300, 500, 40), false);
                AppText(g, "按住时长自 v1.7.3 起采集，更早的日期没有数据", _fBody, Csub, new RectangleF(Cx + 30, 345, 500, 30), false);
                return;
            }
            double peak = 1;
            foreach (KeyValuePair<int, KeyHold> pair in data.TopKeys) peak = Math.Max(peak, pair.Value.Mean);
            // 条形与「次数 · 平均」两列按左卡宽度分栏,2K 下自动拉长而不是挤在左上角。
            float holdBarX = Cx + 92, holdTextX = Cx + holdLeft - 130f;
            float holdBarW = Math.Max(60f, holdTextX - 8f - holdBarX);
            for (int i = 0; i < data.TopKeys.Count && i < holdRows; i++)
            {
                KeyValuePair<int, KeyHold> pair = data.TopKeys[i];
                float y = holdListTop + i * holdRowH;
                AppText(g, Analysis.KeyName(pair.Key), _fBody, Ctext, new RectangleF(Cx + 18, y, 70, 22), false);
                RectangleF track = new RectangleF(holdBarX, y + 5, holdBarW, 12);
                using (SolidBrush b = new SolidBrush(Cbg)) g.FillRectangle(b, track);
                using (SolidBrush b = new SolidBrush(Ccyan)) g.FillRectangle(b, track.X, track.Y, (float)(pair.Value.Mean / peak * track.Width), track.Height);
                AppText(g, pair.Value.Mean.ToString("0", CultureInfo.InvariantCulture) + " ms · " + pair.Value.Count + " 次", _fSmall, Ctext,
                    new RectangleF(holdTextX, y, 120, 22), false);
            }
            if (data.TopKeys.Count == 0) AppText(g, "每个键至少 10 次样本才进入排行", _fBody, Csub, new RectangleF(Cx + 18, holdListTop, holdLeft - 36, 24), false);

            AppText(g, "按住时长分布 · 最长 " + data.CardValues[2], _fH2, Ctext, new RectangleF(holdRightX + 30, 148, holdRightW - 40, 24), false);
            long bucketPeak = 1;
            foreach (long value in data.Buckets) bucketPeak = Math.Max(bucketPeak, value);
            float histLeft = holdRightX + 30, histTop = 230;
            float histBottom = Math.Max(histTop + 60f, holdBottom - 106f);
            float step = (holdRightW - 50f) / (float)data.Buckets.Length;
            PointF mouse = MouseContent();
            int hoverBucket = mouse.X >= histLeft && mouse.X < histLeft + data.Buckets.Length * step
                && mouse.Y >= histTop - 8 && mouse.Y <= histBottom + 20
                ? Math.Max(0, Math.Min(data.Buckets.Length - 1, (int)((mouse.X - histLeft) / step))) : -1;
            for (int i = 0; i < data.Buckets.Length; i++)
            {
                float height = (float)data.Buckets[i] / bucketPeak * (histBottom - histTop);
                using (SolidBrush b = new SolidBrush(i == hoverBucket ? Ccyan : Cblue))
                    g.FillRectangle(b, histLeft + i * step + 1, histBottom - height, Math.Max(2, step - 4), height);
            }

            // X 轴只画区间边界节点,不再把 8 个「50-1..」截断标签硬塞进 27px 的槽位;
            // 完整区间、次数与占比放到悬停提示里。
            string[] ticks = { "0", "50", "100", "200", "500", "1s", "2s", "≥5s" };
            using (Pen axis = new Pen(Color.FromArgb(24, Ctext))) g.DrawLine(axis, histLeft, histBottom, histLeft + data.Buckets.Length * step, histBottom);
            using (StringFormat centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near })
            using (SolidBrush lb = new SolidBrush(Csub))
                for (int i = 0; i < ticks.Length && i < data.Buckets.Length; i++)
                    g.DrawString(ticks[i], _fAxis, lb,
                        new RectangleF(histLeft + i * step - step / 2, histBottom + 4, step, 18), centered);

            if (hoverBucket >= 0)
            {
                long count = data.Buckets[hoverBucket];
                double share = data.Samples > 0 ? count * 100.0 / data.Samples : 0;
                string range = HoldTracker.BucketLabel(hoverBucket);
                string line1 = range;
                string line2 = Analysis.FmtCount(count) + " 次 · 占 " + share.ToString("0.0", CultureInfo.InvariantCulture) + "%";
                SizeF s1 = g.MeasureString(line1, _fSmall);
                SizeF s2 = g.MeasureString(line2, _fBody);
                float boxW = Math.Max(s1.Width, s2.Width) + 20;
                float boxX = Math.Max(Cx + holdLeft + 12, Math.Min(histLeft + hoverBucket * step + step / 2 - boxW / 2, Cx + Cw - 20 - boxW));
                float boxY = Math.Max(histTop - 8, histBottom - (float)data.Buckets[hoverBucket] / bucketPeak * (histBottom - histTop) - 60);
                using (GraphicsPath bp = RoundedRect(boxX, boxY, boxW, 48, 8))
                {
                    using (SolidBrush b = new SolidBrush(Ccard2)) g.FillPath(b, bp);
                    using (Pen pen = new Pen(Color.FromArgb(50, Ctext))) g.DrawPath(pen, bp);
                }
                AppText(g, line1, _fSmall, Csub, new RectangleF(boxX + 10, boxY + 5, boxW - 20, 18), false);
                AppText(g, line2, _fBody, Ctext, new RectangleF(boxX + 10, boxY + 23, boxW - 20, 20), false);
                _hoverDetail = range + " · " + Analysis.FmtCount(count) + " 次 · 占 " + share.ToString("0.0", CultureInfo.InvariantCulture) + "%";
            }
            else _hoverDetail = "";
            AppText(g, data.Footer, _fSmall, Csub, new RectangleF(holdRightX + 30, holdBottom - 76f, holdRightW - 50f, 60), false);
        }
        private const float HealthCardTop = 104f;

        private float HealthCardHeight
        {
            get
            {
                float h = 482f + ElasticH;
                if (h < 360f) h = 360f;
                if (h > 560f) h = 560f;
                return h;
            }
        }

        private HealthLayoutResult ComputeHealthLayout()
        {
            return HealthLayout.Compute(Cw, Cx, HealthCardTop, HealthCardHeight);
        }

        private void SetKeySubview(int view)
        {
            if (view == 1)
            {
                RefreshBatterySnapshot(); PeripheralBattery.Refresh();
                HideHealthHosts(false); _keySubview = 1; _hover = -1; _chipFocus = -1; Invalidate(); return;
            }
            if (view == _keySubview)
            {
                if (view == 1) { RefreshHealthSnapshot(); Invalidate(); }
                return;
            }
            HideHealthHosts(true);
            _keySubview = view;
            _hover = -1;
            _chipFocus = -1;
            if (view == 1)
            {
                _healthInitialized = false;
                RefreshHealthSnapshot();
            }
            Invalidate();
        }

        private void RefreshHealthSnapshot()
        {
            List<KeyboardProfile> devices = PeripheralWear.SnapshotKeyboards(false);
            _healthDevices = devices;
            List<MouseProfile> mice = PeripheralMouseWear.SnapshotMice(false);
            _healthMice = mice;

            if (!_healthInitialized)
            {
                _healthInitialized = true;
                if (string.IsNullOrEmpty(_healthKeyboardId) && devices.Count > 0)
                {
                    KeyboardProfile first = null;
                    for (int i = 0; i < devices.Count; i++)
                        if (!devices[i].Legacy) { first = devices[i]; break; }
                    if (first == null) first = devices[0];
                    _healthKeyboardId = first.Id;
                }
                if (string.IsNullOrEmpty(_healthMouseId) && mice.Count > 0)
                {
                    MouseProfile firstMouse = null;
                    for (int i = 0; i < mice.Count; i++)
                        if (!mice[i].Legacy) { firstMouse = mice[i]; break; }
                    if (firstMouse == null) firstMouse = mice[0];
                    _healthMouseId = firstMouse.Id;
                }
            }

            bool foundKeyboard = false;
            for (int i = 0; i < devices.Count; i++)
                if (string.Equals(devices[i].Id, _healthKeyboardId, StringComparison.Ordinal)) { foundKeyboard = true; break; }
            if (!foundKeyboard) _healthKeyboardId = "";

            bool foundMouse = false;
            for (int i = 0; i < mice.Count; i++)
                if (string.Equals(mice[i].Id, _healthMouseId, StringComparison.Ordinal)) { foundMouse = true; break; }
            if (!foundMouse) _healthMouseId = "";

            _healthKeyboardSnapshot = WearSnapshot.CaptureKeyboard(_healthKeyboardId);
            _healthMouseSnapshot = MouseWearSnapshot.Capture(_healthMouseId);
        }

        internal void RefreshHealthAfterDeviceChange()
        {
            if (_tab != TabId.Keys || _keySubview != 1) return;
            RefreshBatterySnapshot();
            Invalidate();
        }

        private void SelectHealthKeyboard(string id)
        {
            HideHealthHosts(true);
            _healthKeyboardId = id ?? "";
            _healthInitialized = true;
            RefreshHealthSnapshot();
            Invalidate();
        }

        private void SelectHealthMouse(string id)
        {
            HideHealthHosts(true);
            _healthMouseId = id ?? "";
            _healthInitialized = true;
            RefreshHealthSnapshot();
            Invalidate();
        }

        private void ShowHealthDeviceMenu(bool mouse)
        {
            ContextMenuStrip menu = PreparePopup(ref _healthDeviceMenu);
            menu.Items.Clear();
            ToolStripMenuItem all = new ToolStripMenuItem(mouse ? "全部鼠标" : "全部键盘");
            all.Checked = mouse ? string.IsNullOrEmpty(_healthMouseId) : string.IsNullOrEmpty(_healthKeyboardId);
            if (mouse) all.Click += delegate { SelectHealthMouse(""); };
            else all.Click += delegate { SelectHealthKeyboard(""); };
            menu.Items.Add(all);
            menu.Items.Add(new ToolStripSeparator());
            if (mouse)
            {
                for (int i = 0; i < _healthMice.Count; i++)
                {
                    MouseProfile profile = _healthMice[i];
                    ToolStripMenuItem item = new ToolStripMenuItem(profile.DisplayName);
                    item.Checked = string.Equals(profile.Id, _healthMouseId, StringComparison.Ordinal);
                    string id = profile.Id;
                    item.Click += delegate { SelectHealthMouse(id); };
                    menu.Items.Add(item);
                }
            }
            else
            {
                for (int i = 0; i < _healthDevices.Count; i++)
                {
                    KeyboardProfile profile = _healthDevices[i];
                    ToolStripMenuItem item = new ToolStripMenuItem(profile.DisplayName);
                    item.Checked = string.Equals(profile.Id, _healthKeyboardId, StringComparison.Ordinal);
                    string id = profile.Id;
                    item.Click += delegate { SelectHealthKeyboard(id); };
                    menu.Items.Add(item);
                }
            }
            menu.Show(this, PointToClient(Cursor.Position));
        }

        private void ShowHealthActionMenu(bool mouse)
        {
            if (mouse ? string.IsNullOrEmpty(_healthMouseId) : string.IsNullOrEmpty(_healthKeyboardId)) return;
            ContextMenuStrip menu = PreparePopup(ref _healthActionMenu);
            menu.Items.Clear();
            ToolStripMenuItem info = new ToolStripMenuItem("设备信息");
            info.Click += delegate { ShowHealthInfo(mouse); };
            menu.Items.Add(info);
            ToolStripMenuItem reset = new ToolStripMenuItem("换新 / 重置…");
            reset.Click += delegate
            {
                _healthResetTarget = mouse ? 2 : 1;
                Invalidate();
            };
            menu.Items.Add(reset);
            menu.Show(this, PointToClient(Cursor.Position));
        }

        private void EnsureHealthEditHost()
        {
            if (_healthEditHost != null) return;
            _healthEditHost = new HealthEditHost();
            _healthEditHost.SaveRequested = delegate { ApplyHealthEdit(); CloseHealthPanels(false); };
            _healthEditHost.CancelRequested = delegate { CloseHealthPanels(false); };
            Controls.Add(_healthEditHost);
            _healthEditHost.Visible = false;
        }

        private void ShowHealthEdit(bool mouse)
        {
            if (mouse ? string.IsNullOrEmpty(_healthMouseId) : string.IsNullOrEmpty(_healthKeyboardId)) return;
            if (_healthEditHost != null && _healthEditHost.Visible && _healthEditMouse == mouse)
            {
                CloseHealthPanels(false);
                return;
            }
            if (_healthEditHost != null && _healthEditHost.Visible) ApplyHealthEdit();
            DisposeHealthInfo();
            _healthResetTarget = 0;
            EnsureHealthEditHost();
            HealthLayoutResult layout = ComputeHealthLayout();
            _healthEditHost.Bounds = ToWindowRect(mouse ? layout.MouseEdit : layout.KeyboardEdit);
            _healthEditMouse = mouse;
            if (mouse)
            {
                MouseProfile p = PeripheralMouseWear.Find(_healthMouseId);
                _healthEditHost.SetMode(true, p == null ? "" : p.Alias, p == null ? PeripheralWear.DefaultMouseRated : p.RatedLeft,
                    p == null ? PeripheralWear.DefaultMouseRated : p.RatedRight, _s);
            }
            else
            {
                KeyboardProfile p = PeripheralWear.FindKeyboard(_healthKeyboardId);
                _healthEditHost.SetMode(false, p == null ? "" : p.Alias, p == null ? PeripheralWear.DefaultKeyboardRated : p.Rated,
                    PeripheralWear.DefaultMouseRated, _s);
            }
            _healthEditHost.Visible = true;
            _healthEditHost.BringToFront();
            _healthEditHost.FocusAlias();
            Invalidate();
        }

        private void ApplyHealthEdit()
        {
            if (_healthEditHost == null || !_healthEditHost.Visible) return;
            if (_healthEditMouse)
            {
                MouseProfile p = PeripheralMouseWear.Find(_healthMouseId);
                if (p != null)
                {
                    p.Alias = _healthEditHost.AliasText;
                    p.RatedLeft = PeripheralWear.ClampRated(_healthEditHost.Rated1, PeripheralWear.DefaultMouseRated);
                    p.RatedRight = PeripheralWear.ClampRated(_healthEditHost.Rated2, PeripheralWear.DefaultMouseRated);
                    p.Seeded = true;
                }
            }
            else
            {
                KeyboardProfile p = PeripheralWear.FindKeyboard(_healthKeyboardId);
                if (p != null)
                {
                    p.Alias = _healthEditHost.AliasText;
                    p.Rated = PeripheralWear.ClampRated(_healthEditHost.Rated1, PeripheralWear.DefaultKeyboardRated);
                    p.Seeded = true;
                }
            }
            Store.SaveAsync();
            RefreshHealthSnapshot();
        }

        private void EnsureHealthInfoHost()
        {
            if (_healthInfoHost != null) return;
            _healthInfoHost = new HealthInfoHost();
            _healthInfoHost.CopyRequested = delegate
            {
                try
                {
                    if (_healthInfoHost != null) Clipboard.SetText(_healthInfoHost.PathText);
                    _status = "设备路径已复制";
                    _statusUntil = DateTime.Now.AddSeconds(2.5);
                    Invalidate();
                }
                catch { }
            };
            _healthInfoHost.CloseRequested = delegate { DisposeHealthInfo(); Invalidate(); };
            Controls.Add(_healthInfoHost);
            _healthInfoHost.Visible = false;
        }

        private void ShowHealthInfo(bool mouse)
        {
            if (mouse ? string.IsNullOrEmpty(_healthMouseId) : string.IsNullOrEmpty(_healthKeyboardId)) return;
            CloseHealthPanels(false);
            _healthResetTarget = 0;
            EnsureHealthInfoHost();
            HealthLayoutResult layout = ComputeHealthLayout();
            _healthInfoHost.Bounds = ToWindowRect(mouse ? layout.MouseEdit : layout.KeyboardEdit);
            _healthInfoMouse = mouse;
            if (mouse)
            {
                MouseProfile p = PeripheralMouseWear.Find(_healthMouseId);
                _healthInfoHost.SetInfo(p == null ? "" : p.FriendlyName, p == null ? "" : p.DevicePath, _s);
            }
            else
            {
                KeyboardProfile p = PeripheralWear.FindKeyboard(_healthKeyboardId);
                _healthInfoHost.SetInfo(p == null ? "" : p.FriendlyName, p == null ? "" : p.DevicePath, _s);
            }
            _healthInfoHost.Visible = true;
            _healthInfoHost.BringToFront();
            Invalidate();
        }

        private void DisposeHealthInfo()
        {
            if (_healthInfoHost == null) return;
            Controls.Remove(_healthInfoHost);
            _healthInfoHost.Dispose();
            _healthInfoHost = null;
        }

        private void DisposeHealthHosts()
        {
            DisposeHealthInfo();
            if (_healthEditHost != null)
            {
                Controls.Remove(_healthEditHost);
                _healthEditHost.Dispose();
                _healthEditHost = null;
            }
        }

        private void CloseHealthPanels(bool commit)
        {
            if (commit) ApplyHealthEdit();
            if (HealthEditorHasFocus()) { ActiveControl = null; Focus(); }
            DisposeHealthHosts();
            _healthEditMouse = false;
            _healthInfoMouse = false;
            _healthResetTarget = 0;
            Invalidate();
        }

        private void HideHealthHosts(bool commit)
        {
            CloseHealthPanels(commit);
        }

        private void HideHealthHostsVisibleOnly()
        {
            if (_healthEditHost != null) _healthEditHost.Visible = false;
            if (_healthInfoHost != null) _healthInfoHost.Visible = false;
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    if (_tab != TabId.Keys || _keySubview == 0) CloseHealthPanels(true);
                }));
            }
            catch { }
        }

        private bool HealthEditorHasFocus()
        {
            return (_healthEditHost != null && _healthEditHost.Visible && _healthEditHost.ContainsFocus)
                || (_healthInfoHost != null && _healthInfoHost.Visible && _healthInfoHost.ContainsFocus);
        }

        private void LayoutHealthHosts()
        {
            HealthLayoutResult layout = ComputeHealthLayout();
            if (_healthEditHost != null && _healthEditHost.Visible)
            {
                _healthEditHost.Bounds = ToWindowRect(_healthEditMouse ? layout.MouseEdit : layout.KeyboardEdit);
                _healthEditHost.SetScale(_s);
            }
            if (_healthInfoHost != null && _healthInfoHost.Visible)
            {
                _healthInfoHost.Bounds = ToWindowRect(_healthInfoMouse ? layout.MouseEdit : layout.KeyboardEdit);
                _healthInfoHost.SetScale(_s);
            }
        }

        private Rectangle ToWindowRect(RectangleF content)
        {
            return new Rectangle(
                (int)Math.Round((ContentX + content.X) * _s),
                (int)Math.Round((ContentY + content.Y) * _s),
                Math.Max(1, (int)Math.Round(content.Width * _s)),
                Math.Max(1, (int)Math.Round(content.Height * _s)));
        }

        private bool CanMergeLegacyKeyboard()
        {
            KeyboardProfile selected = PeripheralWear.FindKeyboard(_healthKeyboardId);
            if (selected == null || !selected.Legacy) return false;
            KeyboardProfile target = PeripheralWear.PrimaryProfile;
            return target != null && !target.Legacy && !target.Pending;
        }

        private bool CanMergeLegacyMouse()
        {
            MouseProfile selected = PeripheralMouseWear.Find(_healthMouseId);
            if (selected == null || !selected.Legacy) return false;
            MouseProfile target = PeripheralMouseWear.PrimaryMouse;
            return target != null && !target.Legacy && !target.Pending;
        }

        private void MergeLegacyKeyboard()
        {
            CloseHealthPanels(false);
            KeyboardProfile target = PeripheralWear.PrimaryProfile;
            if (target == null || target.Legacy || target.Pending) return;
            if (!PeripheralWear.MergeLegacyInto(target.Id)) return;
            _healthKeyboardId = target.Id;
            Store.SaveAsync();
            RefreshHealthSnapshot();
            Invalidate();
        }

        private void MergeLegacyMouse()
        {
            CloseHealthPanels(false);
            MouseProfile target = PeripheralMouseWear.PrimaryMouse;
            if (target == null || target.Legacy || target.Pending) return;
            if (!PeripheralMouseWear.MergeLegacyInto(target.Id)) return;
            _healthMouseId = target.Id;
            Store.SaveAsync();
            RefreshHealthSnapshot();
            Invalidate();
        }

        private void PerformHealthReset()
        {
            if (_healthResetTarget == 1 && !string.IsNullOrEmpty(_healthKeyboardId))
                PeripheralWear.ResetKeyboard(_healthKeyboardId, DateTime.Now);
            else if (_healthResetTarget == 2 && !string.IsNullOrEmpty(_healthMouseId))
                PeripheralWear.ResetMouse(_healthMouseId, DateTime.Now);
            _healthResetTarget = 0;
            Store.SaveAsync();
            RefreshHealthSnapshot();
            Invalidate();
        }

        private void PaintPeripheralHealth(Graphics g)
        {
            if (_healthKeyboardSnapshot == null) RefreshHealthSnapshot();
            HealthLayoutResult layout = ComputeHealthLayout();
            PaintCard(g, layout.KeyboardCard.X, layout.KeyboardCard.Y, layout.KeyboardCard.Width, layout.KeyboardCard.Height, null);
            PaintCard(g, layout.MouseCard.X, layout.MouseCard.Y, layout.MouseCard.Width, layout.MouseCard.Height, null);
            PaintKeyboardHealth(g, layout);
            PaintMouseHealth(g, layout);
        }

        private void PaintKeyboardHealth(Graphics g, HealthLayoutResult layout)
        {
            WearSnapshot snapshot = _healthKeyboardSnapshot;
            if (snapshot == null) return;
            RectangleF card = layout.KeyboardCard;
            bool all = string.IsNullOrEmpty(_healthKeyboardId);
            bool legacy = !all && snapshot.KeyboardLegacy;
            string type = all ? "聚合" : snapshot.KeyboardBuiltIn ? "内置" : legacy ? "旧版" : "外接";
            PaintHealthHeader(g, false, card, snapshot.KeyboardName, type, all, legacy,
                HealthKeyboardEditChipId, HealthKeyboardMenuChipId);
            PaintHealthPills(g, false, card, layout.KeyboardPills, _healthDevices.Count,
                _healthKeyboardId, HealthDeviceChipBase, HealthMoreChipId, legacy && CanMergeLegacyKeyboard(),
                HealthMergeLegacyChipId);

            float pad = layout.Compact ? 16f : 20f;
            RectangleF hero = layout.KeyboardHero;
            string keyName = all ? (snapshot.KeyboardWorstKey ?? "") : (snapshot.TopKeys.Count > 0 ? snapshot.TopKeys[0].Name : "");
            long keyCount = all ? snapshot.KeyboardWorstCount : (snapshot.TopKeys.Count > 0 ? snapshot.TopKeys[0].Count : 0);
            double keyRatio = all ? snapshot.KeyboardWorstRatio
                : (snapshot.TopKeys.Count > 0 ? PeripheralWear.Ratio(snapshot.TopKeys[0].Count, snapshot.KeyboardRated) : 0);
            long rated = all
                ? (keyRatio > 0 ? (long)Math.Round(keyCount / keyRatio) : 0)
                : snapshot.KeyboardRated;
            if (string.IsNullOrEmpty(keyName))
            {
                HealthText(g, "暂无按键数据，先用一段时间再回来。", _fBody, Csub,
                    new RectangleF(hero.X, hero.Y + 24, hero.Width, 24), StringAlignment.Near, false);
            }
            else
            {
                HealthText(g, "最高磨损键", _fHealthLabel, Csub,
                    new RectangleF(hero.X, hero.Y, hero.Width, 14), StringAlignment.Near, false);
                string capText = KeycapLabel(keyName);
                float capW = Math.Min(hero.Width * 0.52f, g.MeasureString(capText, _fDevice).Width + 26f);
                PaintHealthKeycap(g, new RectangleF(hero.X, hero.Y + 17, capW, layout.Compact ? 32 : 38), capText, true);
                PaintHealthPercentRight(g, new RectangleF(hero.X, hero.Y + 12, hero.Width, layout.Compact ? 34 : 42), keyRatio);
                float trackY = hero.Y + (layout.Compact ? 59 : 66);
                PaintHealthTrack(g, new RectangleF(hero.X, trackY, hero.Width, 6), keyRatio);
                string left = all
                    ? HealthShortName(snapshot.KeyboardWorstDevice, _healthDevices) + " · " + Analysis.FmtCount(keyCount) + " 次"
                    : Analysis.FmtCount(keyCount) + " 次";
                string right = rated > 0 ? "额定 " + Analysis.FmtCount(rated) + " 次" : "";
                HealthText(g, left, _fHealthCount, Csub, new RectangleF(hero.X, trackY + 10, hero.Width * 0.66f, 14), StringAlignment.Near, true);
                HealthText(g, right, _fHealthCount, Csub, new RectangleF(hero.X + hero.Width * 0.5f, trackY + 10, hero.Width * 0.5f, 14), StringAlignment.Far, true);
            }

            RectangleF list = layout.KeyboardList;
            float rowH = layout.ListRowHeight;
            if (all && snapshot.KeyboardDeviceWorsts != null && snapshot.KeyboardDeviceWorsts.Count > 0)
            {
                HealthText(g, "各设备最高磨损", _fHealthLabel, Csub, new RectangleF(list.X, list.Y, list.Width * 0.7f, 14), StringAlignment.Near, false);
                HealthText(g, "占额定", _fHealthLabel, Csub, new RectangleF(list.X + list.Width * 0.7f, list.Y, list.Width * 0.3f, 14), StringAlignment.Far, false);
                float y = list.Y + 18f;
                for (int i = 0; i < snapshot.KeyboardDeviceWorsts.Count && i < 4; i++)
                {
                    KeyDeviceWorst row = snapshot.KeyboardDeviceWorsts[i];
                    float nameW = 104f;
                    PaintHealthKeycap(g, new RectangleF(list.X + nameW + 8f, y + 2f, 58f, Math.Max(20f, rowH - 8f)),
                        KeycapLabel(row.KeyName), false);
                    float trackX = list.X + nameW + 74f;
                    float trackW = Math.Max(30f, list.Right - trackX - 44f);
                    HealthText(g, row.DeviceName, _fHealthPill, Csub, new RectangleF(list.X, y, nameW, rowH), StringAlignment.Near, true);
                    PaintHealthTrack(g, new RectangleF(trackX, y + rowH / 2f - 2f, trackW, 4f), row.Ratio);
                    HealthText(g, WearDraw.Percent(row.Ratio), _fHealthCount, WearDraw.TextColor(row.Ratio),
                        new RectangleF(list.Right - 44f, y, 44f, rowH), StringAlignment.Far, false);
                    y += rowH;
                }
            }
            else if (snapshot.TopKeys != null && snapshot.TopKeys.Count > 1)
            {
                HealthText(g, "其他高磨损键", _fHealthLabel, Csub, new RectangleF(list.X, list.Y, list.Width * 0.6f, 14), StringAlignment.Near, false);
                HealthText(g, "次数 / 占额定", _fHealthLabel, Csub, new RectangleF(list.X + list.Width * 0.6f, list.Y, list.Width * 0.4f, 14), StringAlignment.Far, false);
                float y = list.Y + 18f;
                for (int i = 1; i < snapshot.TopKeys.Count && i < 5; i++)
                {
                    KeyWear row = snapshot.TopKeys[i];
                    double r = PeripheralWear.Ratio(row.Count, snapshot.KeyboardRated);
                    PaintHealthKeycap(g, new RectangleF(list.X, y + 2f, 68f, Math.Max(20f, rowH - 8f)),
                        KeycapLabel(row.Name), false);
                    float trackX = list.X + 78f;
                    float trackW = Math.Max(30f, list.Right - trackX - 96f);
                    PaintHealthTrack(g, new RectangleF(trackX, y + rowH / 2f - 2f, trackW, 4f), r);
                    HealthText(g, Analysis.FmtCount(row.Count), _fHealthCount, Csub,
                        new RectangleF(trackX + trackW + 8f, y, 50f, rowH), StringAlignment.Far, false);
                    HealthText(g, WearDraw.Percent(r), _fHealthCount, Csub,
                        new RectangleF(list.Right - 40f, y, 40f, rowH), StringAlignment.Far, false);
                    y += rowH;
                }
            }

            PaintHealthMeta(g, layout.KeyboardMeta, all ? "" : type, all ? "汇总 " + _healthDevices.Count + " 个键盘"
                : (legacy ? "起始 " + HealthDate(snapshot.KeyboardSince) + " · 升级前累计"
                    : "起始 " + HealthDate(snapshot.KeyboardSince)));
            if (_healthResetTarget == 1) PaintHealthResetBar(g, card, snapshot.KeyboardName, false);
        }

        private void PaintMouseHealth(Graphics g, HealthLayoutResult layout)
        {
            MouseWearSnapshot snapshot = _healthMouseSnapshot;
            if (snapshot == null) return;
            RectangleF card = layout.MouseCard;
            bool all = string.IsNullOrEmpty(_healthMouseId);
            bool legacy = !all && snapshot.Legacy;
            string type = all ? "聚合" : snapshot.BuiltIn ? "内置" : legacy ? "旧版" : "外接";
            PaintHealthHeader(g, true, card, snapshot.Name, type, all, legacy,
                HealthMouseEditChipId, HealthMouseMenuChipId);
            PaintHealthPills(g, true, card, layout.MousePills, _healthMice.Count,
                _healthMouseId, MouseHealthChipBase, MouseHealthMoreChipId, legacy && CanMergeLegacyMouse(),
                MouseHealthMergeChipId);

            RectangleF metrics = layout.MouseMetrics;
            float gap = 16f;
            float mw = layout.MouseMetricWidth;
            double leftRatio = all ? snapshot.WorstLeft : PeripheralWear.Ratio(snapshot.Left, snapshot.RatedLeft);
            double rightRatio = all ? snapshot.WorstRight : PeripheralWear.Ratio(snapshot.Right, snapshot.RatedRight);
            string leftSub = all
                ? HealthShortName(snapshot.WorstLeftSource, _healthMice) + " · " + Analysis.FmtCount(snapshot.Left) + " / " + Analysis.FmtCount(snapshot.RatedLeft)
                : Analysis.FmtCount(snapshot.Left) + " / " + Analysis.FmtCount(snapshot.RatedLeft) + " 次";
            string rightSub = all
                ? HealthShortName(snapshot.WorstRightSource, _healthMice) + " · " + Analysis.FmtCount(snapshot.Right) + " / " + Analysis.FmtCount(snapshot.RatedRight)
                : Analysis.FmtCount(snapshot.Right) + " / " + Analysis.FmtCount(snapshot.RatedRight) + " 次";
            PaintHealthMetric(g, new RectangleF(metrics.X, metrics.Y, mw, metrics.Height), "左键微动", leftRatio, leftSub, layout.Compact);
            PaintHealthMetric(g, new RectangleF(metrics.X + mw + gap, metrics.Y, mw, metrics.Height), "右键微动", rightRatio, rightSub, layout.Compact);

            double worst = Math.Max(leftRatio, rightRatio);
            if (worst >= 0.8)
            {
                bool leftWorse = leftRatio >= rightRatio;
                string label = (leftWorse ? "左" : "右") + "微动" + (worst >= 1 ? "已超额定" : "接近寿命");
                PaintHealthStatus(g, layout.MouseStatus, label, worst, worst >= 1 ? "建议检查或更换微动" : "建议留意单击变双击");
            }
            HealthText(g, "中键 " + Analysis.FmtCount(snapshot.Middle) + " · 侧键 " + Analysis.FmtCount(snapshot.X),
                _fHealthLabel, Csub, layout.MouseStats, StringAlignment.Near, false);

            RectangleF spark = layout.MouseSpark;
            if (all)
            {
                PaintHealthContributions(g, spark, snapshot.Contributions);
            }
            else if (legacy)
            {
                HealthText(g, "升级前的单鼠标累计档案 · 可归入当前鼠标", _fHealthLabel, Csub,
                    new RectangleF(spark.X, spark.Y + 8, spark.Width, 20), StringAlignment.Near, true);
            }
            else
            {
                PaintHealthSpark(g, spark, snapshot.Days);
            }

            PaintHealthMeta(g, layout.MouseMeta, all ? "" : type, all ? "汇总 " + _healthMice.Count + " 个鼠标"
                : (legacy ? "起始 " + HealthDate(snapshot.Since) + " · 升级前累计"
                    : "起始 " + HealthDate(snapshot.Since)));
            if (_healthResetTarget == 2) PaintHealthResetBar(g, card, snapshot.Name, true);
        }

        private void PaintHealthHeader(Graphics g, bool mouse, RectangleF card, string name, string type,
            bool all, bool legacy, int editId, int menuId)
        {
            HealthLayoutResult layout = ComputeHealthLayout();
            float pad = layout.Compact ? 16f : 20f;
            float right = card.Right - pad;
            float top = card.Y + pad;
            float actionY = top - 1f;
            if (!all)
            {
                PaintHealthTextButton(g, new RectangleF(right - 22f, actionY, 22f, 22f), "···", menuId, Csub);
                right -= 26f;
                PaintHealthTextButton(g, new RectangleF(right - 36f, actionY, 36f, 22f), "编辑", editId, Csub);
                right -= 40f;
                if (legacy)
                {
                    int mergeId = mouse ? MouseHealthMergeChipId : HealthMergeLegacyChipId;
                    PaintHealthTextButton(g, new RectangleF(right - 58f, actionY, 58f, 22f), "归入当前", mergeId, Cblue);
                    right -= 62f;
                }
            }
            float tagW = g.MeasureString(type, _fHealthLabel).Width + 14f;
            PaintHealthTypeTag(g, new RectangleF(right - tagW, actionY, tagW, 18f), type);
            right -= tagW + 8f;

            HealthText(g, mouse ? "鼠标健康 · " + _healthMice.Count + " 个档案" : "键盘健康 · " + _healthDevices.Count + " 个档案",
                _fHealthLabel, Csub, new RectangleF(card.X + pad, top, Math.Max(20f, right - (card.X + pad)), 12f),
                StringAlignment.Near, false);
            HealthText(g, name, _fDevice, Ctext, new RectangleF(card.X + pad, top + 12f, Math.Max(20f, right - (card.X + pad)), 26f),
                StringAlignment.Near, true);
        }

        private void PaintHealthPills(Graphics g, bool mouse, RectangleF card, RectangleF rect, int count,
            string selectedId, int baseId, int moreId, bool canMerge, int mergeId)
        {
            List<string> names = new List<string>();
            List<string> ids = new List<string>();
            List<bool> legacyFlags = new List<bool>();
            if (mouse)
            {
                for (int i = 0; i < _healthMice.Count; i++) { names.Add(_healthMice[i].DisplayName); ids.Add(_healthMice[i].Id); legacyFlags.Add(_healthMice[i].Legacy); }
            }
            else
            {
                for (int i = 0; i < _healthDevices.Count; i++) { names.Add(_healthDevices[i].DisplayName); ids.Add(_healthDevices[i].Id); legacyFlags.Add(_healthDevices[i].Legacy); }
            }
            List<int> visible = new List<int>();
            int maxVisible = count > 3 ? 3 : count;
            for (int i = 0; i < maxVisible; i++) visible.Add(i);
            if (!string.IsNullOrEmpty(selectedId))
            {
                int selected = ids.IndexOf(selectedId);
                if (selected >= 0 && visible.IndexOf(selected) < 0 && visible.Count > 0)
                    visible[visible.Count - 1] = selected;
            }
            float x = rect.X;
            float pillH = layoutPillHeight();
            string allLabel = "全部";
            float allW = g.MeasureString(allLabel, _fHealthPill).Width + 26f;
            PaintHealthPill(g, new RectangleF(x, rect.Y, allW, pillH), allLabel,
                string.IsNullOrEmpty(selectedId), HealthAggregateDot(mouse), baseId);
            x += allW + 5f;
            bool more = visible.Count < count;
            for (int v = 0; v < visible.Count; v++)
            {
                int index = visible[v];
                string label = HealthShortName(names[index], names);
                float w = Math.Min(118f, g.MeasureString(label, _fHealthPill).Width + 28f);
                if (x + w > rect.Right - (more ? 48f : 0f))
                {
                    more = true;
                    break;
                }
                PaintHealthPill(g, new RectangleF(x, rect.Y, w, pillH), label,
                    string.Equals(ids[index], selectedId, StringComparison.Ordinal),
                    HealthDeviceDot(mouse, index), baseId + 1 + index);
                x += w + 5f;
            }
            if (more)
                PaintHealthPill(g, new RectangleF(Math.Min(x, rect.Right - 44f), rect.Y, 44f, pillH), "更多",
                    false, Color.Empty, moreId);
        }

        private float layoutPillHeight() { return 26f; }

        private void PaintHealthPill(Graphics g, RectangleF rect, string text, bool selected, Color dot, int id)
        {
            ArtTheme theme = ArtTheme.Current;
            Color fill = selected ? Color.FromArgb(32, theme.Accent) : Color.FromArgb(9, theme.Text);
            Color line = selected ? Color.FromArgb(76, theme.Accent) : Color.FromArgb(14, theme.Text);
            using (GraphicsPath path = UiPrimitives.RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, 7f))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
                using (Pen p = new Pen(line)) g.DrawPath(p, path);
            }
            float textX = rect.X + 9f;
            if (dot != Color.Empty)
            {
                using (SolidBrush b = new SolidBrush(dot))
                    g.FillEllipse(b, rect.X + 7f, rect.Y + rect.Height / 2f - 2.5f, 5f, 5f);
                textX = rect.X + 16f;
            }
            HealthText(g, text, _fHealthPill, selected ? Ctext : Csub,
                new RectangleF(textX, rect.Y, Math.Max(4f, rect.Right - textX - 5f), rect.Height),
                StringAlignment.Near, true);
            _chipLedger.Add(id, rect);
        }

        private void PaintHealthTypeTag(Graphics g, RectangleF rect, string text)
        {
            using (GraphicsPath path = UiPrimitives.RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, 5f))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(11, Ctext))) g.FillPath(b, path);
            }
            HealthText(g, text, _fHealthLabel, Csub, rect, StringAlignment.Center, false);
        }

        private void PaintHealthTextButton(Graphics g, RectangleF rect, string text, int id, Color color)
        {
            bool hover = Hit(rect, ContentMouse());
            if (hover)
            {
                using (GraphicsPath path = UiPrimitives.RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, 5f))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(10, Ctext))) g.FillPath(b, path);
            }
            HealthText(g, text, _fHealthPill, hover ? Ctext : color, rect, StringAlignment.Center, false);
            _chipLedger.Add(id, rect);
        }

        private void PaintHealthMetric(Graphics g, RectangleF rect, string label, double ratio, string sub, bool compact)
        {
            HealthText(g, label, _fHealthLabel, Csub, new RectangleF(rect.X, rect.Y, rect.Width, 14f), StringAlignment.Near, false);
            PaintHealthPercentLeft(g, new RectangleF(rect.X, rect.Y + 14f, rect.Width, compact ? 34f : 40f), ratio);
            float trackY = rect.Y + (compact ? 50f : 56f);
            PaintHealthTrack(g, new RectangleF(rect.X, trackY, rect.Width, 6f), ratio);
            HealthText(g, sub, _fHealthCount, Csub, new RectangleF(rect.X, trackY + 10f, rect.Width, 14f), StringAlignment.Near, true);
        }

        private void PaintHealthPercentLeft(Graphics g, RectangleF rect, double ratio)
        {
            Color color = ratio >= 1 ? Cred : ratio >= 0.8f ? Corange : Ctext;
            string number = WearDraw.PercentNumber(ratio);
            SizeF size = g.MeasureString(number, _fHero);
            size.Width /= _s;
            size.Height /= _s;
            float y = rect.Y + Math.Max(0f, (rect.Height - size.Height) / 2f);
            using (SolidBrush b = new SolidBrush(color)) g.DrawString(number, _fHero, b, rect.X, y);
            using (SolidBrush b = new SolidBrush(Csub)) g.DrawString("%", _fHealthPill, b, rect.X + size.Width - 1f, y + size.Height - 15f);
        }

        private void PaintHealthPercentRight(Graphics g, RectangleF rect, double ratio)
        {
            Color color = ratio >= 1 ? Cred : ratio >= 0.8f ? Corange : Ctext;
            string number = WearDraw.PercentNumber(ratio);
            SizeF size = g.MeasureString(number, _fHero);
            SizeF pct = g.MeasureString("%", _fHealthPill);
            size.Width /= _s; size.Height /= _s; pct.Width /= _s;
            float x = rect.Right - size.Width - pct.Width - 2f;
            float y = rect.Y + Math.Max(0f, (rect.Height - size.Height) / 2f);
            using (SolidBrush b = new SolidBrush(color)) g.DrawString(number, _fHero, b, x, y);
            using (SolidBrush b = new SolidBrush(Csub)) g.DrawString("%", _fHealthPill, b, x + size.Width - 1f, y + size.Height - 15f);
        }

        private void PaintHealthTrack(Graphics g, RectangleF rect, double ratio)
        {
            WearDraw.Bar(g, rect, ratio);
        }

        private void PaintHealthKeycap(Graphics g, RectangleF rect, string text, bool big)
        {
            ArtTheme theme = ArtTheme.Current;
            using (GraphicsPath path = UiPrimitives.RoundedRect(rect.X, rect.Y, rect.Width, rect.Height, 5f))
            {
                int alpha = big ? 26 : 9;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, big ? theme.Accent : theme.Text))) g.FillPath(b, path);
                using (Pen p = new Pen(Color.FromArgb(big ? 55 : 16, big ? theme.Accent : theme.Text))) g.DrawPath(p, path);
            }
            HealthText(g, text, big ? _fDevice : _fHealthPill, big ? Ctext : Csub, rect, StringAlignment.Center, true);
        }

        private void PaintHealthStatus(Graphics g, RectangleF rect, string label, double ratio, string hint)
        {
            Color color = ratio >= 1 ? Cred : Corange;
            float w = g.MeasureString(label, _fHealthLabel).Width + 22f;
            RectangleF pill = new RectangleF(rect.X, rect.Y, w, Math.Min(20f, rect.Height));
            using (GraphicsPath path = UiPrimitives.RoundedRect(pill.X, pill.Y, pill.Width, pill.Height, 10f))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(14, color))) g.FillPath(b, path);
                using (Pen p = new Pen(Color.FromArgb(35, color))) g.DrawPath(p, path);
            }
            using (SolidBrush b = new SolidBrush(color))
                g.FillEllipse(b, pill.X + 8f, pill.Y + pill.Height / 2f - 2.5f, 5f, 5f);
            HealthText(g, label, _fHealthLabel, color,
                new RectangleF(pill.X + 17f, pill.Y, pill.Width - 20f, pill.Height), StringAlignment.Near, true);
            HealthText(g, hint, _fHealthLabel, Csub,
                new RectangleF(pill.Right + 8f, rect.Y, Math.Max(20f, rect.Right - pill.Right - 8f), rect.Height),
                StringAlignment.Near, true);
        }

        private void PaintHealthSpark(Graphics g, RectangleF rect, long[] days)
        {
            if (rect.Height < 30f) return;
            using (Pen line = new Pen(Color.FromArgb(13, Ctext)))
                g.DrawLine(line, rect.X, rect.Y, rect.Right, rect.Y);
            long max = 1;
            long sum = 0;
            if (days != null)
                for (int i = 0; i < days.Length; i++) { if (days[i] > max) max = days[i]; sum += days[i]; }
            HealthText(g, "最近 7 个活跃日点击", _fHealthLabel, Csub, new RectangleF(rect.X, rect.Y + 5f, rect.Width * 0.72f, 14f), StringAlignment.Near, false);
            HealthText(g, "日均 " + Math.Round(sum / 7.0), _fHealthLabel, Csub, new RectangleF(rect.X + rect.Width * 0.55f, rect.Y + 5f, rect.Width * 0.45f, 14f), StringAlignment.Far, false);
            float top = rect.Y + 24f;
            float bottom = rect.Bottom - 2f;
            float h = Math.Max(8f, bottom - top);
            float gap = 5f;
            float w = (rect.Width - gap * 6f) / 7f;
            for (int i = 0; i < 7; i++)
            {
                long value = days != null && i < days.Length ? days[i] : 0;
                float bh = Math.Max(3f, h * (value / (float)max));
                RectangleF bar = new RectangleF(rect.X + i * (w + gap), bottom - bh, w, bh);
                using (GraphicsPath path = UiPrimitives.RoundedRect(bar.X, bar.Y, bar.Width, bar.Height, 3f))
                using (SolidBrush b = new SolidBrush(i == 6 ? Color.FromArgb(150, Cblue) : Color.FromArgb(58, Cblue)))
                    g.FillPath(b, path);
            }
        }

        private void PaintHealthContributions(Graphics g, RectangleF rect, List<MouseContribution> rows)
        {
            if (rows == null || rows.Count == 0) return;
            using (Pen line = new Pen(Color.FromArgb(13, Ctext)))
                g.DrawLine(line, rect.X, rect.Y, rect.Right, rect.Y);
            HealthText(g, "设备贡献 · 左右键合计", _fHealthLabel, Csub,
                new RectangleF(rect.X, rect.Y + 5f, rect.Width, 14f), StringAlignment.Near, false);
            long max = 1;
            for (int i = 0; i < rows.Count; i++) if (rows[i].Total > max) max = rows[i].Total;
            float top = rect.Y + 24f;
            float rowH = Math.Max(20f, (rect.Bottom - top) / Math.Max(1, Math.Min(4, rows.Count)));
            for (int i = 0; i < rows.Count && i < 4; i++)
            {
                MouseContribution row = rows[i];
                HealthText(g, row.Name, _fHealthLabel, Csub, new RectangleF(rect.X, top + i * rowH, 132f, rowH), StringAlignment.Near, true);
                float tx = rect.X + 138f;
                float tw = Math.Max(24f, rect.Width - 138f - 62f);
                RectangleF track = new RectangleF(tx, top + i * rowH + rowH / 2f - 2f, tw, 4f);
                using (GraphicsPath path = UiPrimitives.RoundedRect(track.X, track.Y, track.Width, track.Height, 2f))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(15, Ctext))) g.FillPath(b, path);
                float fw = Math.Max(2f, tw * (row.Total / (float)max));
                RectangleF fill = new RectangleF(tx, track.Y, fw, 4f);
                using (GraphicsPath path = UiPrimitives.RoundedRect(fill.X, fill.Y, fill.Width, fill.Height, 2f))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(90, Cblue))) g.FillPath(b, path);
                HealthText(g, Analysis.FmtCount(row.Total), _fHealthCount, Csub,
                    new RectangleF(rect.Right - 58f, top + i * rowH, 58f, rowH), StringAlignment.Far, false);
            }
        }

        private void PaintHealthMeta(Graphics g, RectangleF rect, string type, string line)
        {
            using (Pen pen = new Pen(Color.FromArgb(13, Ctext)))
                g.DrawLine(pen, rect.X, rect.Y - 5f, rect.Right, rect.Y - 5f);
            HealthText(g, string.IsNullOrEmpty(type) ? line : type + " · " + line,
                _fHealthLabel, Csub, rect, StringAlignment.Near, true);
        }

        private void PaintHealthResetBar(Graphics g, RectangleF card, string name, bool mouse)
        {
            float pad = 12f;
            RectangleF bar = new RectangleF(card.X + pad, card.Bottom - 52f, card.Width - pad * 2f, 40f);
            using (GraphicsPath path = UiPrimitives.RoundedRect(bar.X, bar.Y, bar.Width, bar.Height, 9f))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(235, Ccard2))) g.FillPath(b, path);
                using (Pen p = new Pen(Color.FromArgb(48, Corange))) g.DrawPath(p, path);
            }
            HealthText(g, "清零「" + name + "」的" + (mouse ? "左右微动" : "按键") + "计数？", _fHealthPill, Ctext,
                new RectangleF(bar.X + 10f, bar.Y, bar.Width - 156f, bar.Height), StringAlignment.Near, true);
            PaintHealthTextButton(g, new RectangleF(bar.Right - 142f, bar.Y + 9f, 60f, 22f), "取消", HealthResetCancelChipId, Csub);
            PaintHealthTextButton(g, new RectangleF(bar.Right - 76f, bar.Y + 9f, 66f, 22f), "确认换新", HealthResetConfirmChipId, Cred);
        }

        private string HealthDate(DateTime date)
        {
            return date == DateTime.MinValue ? "尚未记录" : date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private static string HealthShortName(string name, List<KeyboardProfile> devices)
        {
            if (string.IsNullOrEmpty(name)) return "未命名";
            string[] parts = name.Split(new string[] { " · " }, StringSplitOptions.None);
            string prefix = parts.Length > 1 ? parts[0] : name;
            int same = 0;
            for (int i = 0; i < devices.Count; i++)
            {
                string[] p = devices[i].DisplayName.Split(new string[] { " · " }, StringSplitOptions.None);
                if (string.Equals(p.Length > 1 ? p[0] : devices[i].DisplayName, prefix, StringComparison.Ordinal)) same++;
            }
            if (same > 1) prefix = name;
            return prefix.Length > 9 ? prefix.Substring(0, 8) + "…" : prefix;
        }

        private static string HealthShortName(string name, List<MouseProfile> mice)
        {
            if (string.IsNullOrEmpty(name)) return "未命名";
            string[] parts = name.Split(new string[] { " · " }, StringSplitOptions.None);
            string prefix = parts.Length > 1 ? parts[0] : name;
            int same = 0;
            for (int i = 0; i < mice.Count; i++)
            {
                string[] p = mice[i].DisplayName.Split(new string[] { " · " }, StringSplitOptions.None);
                if (string.Equals(p.Length > 1 ? p[0] : mice[i].DisplayName, prefix, StringComparison.Ordinal)) same++;
            }
            if (same > 1) prefix = name;
            return prefix.Length > 9 ? prefix.Substring(0, 8) + "…" : prefix;
        }

        private static string HealthShortName(string name, List<string> names)
        {
            if (string.IsNullOrEmpty(name)) return "未命名";
            string[] parts = name.Split(new string[] { " · " }, StringSplitOptions.None);
            string prefix = parts.Length > 1 ? parts[0] : name;
            int same = 0;
            for (int i = 0; i < names.Count; i++)
            {
                string[] p = names[i].Split(new string[] { " · " }, StringSplitOptions.None);
                if (string.Equals(p.Length > 1 ? p[0] : names[i], prefix, StringComparison.Ordinal)) same++;
            }
            if (same > 1) prefix = name;
            return prefix.Length > 9 ? prefix.Substring(0, 8) + "…" : prefix;
        }

        private Color HealthDeviceDot(bool mouse, int index)
        {
            if (mouse)
            {
                if (index < 0 || index >= _healthMice.Count) return Csub;
                MouseProfile p = _healthMice[index];
                return WearDraw.BarColor(Math.Max(p.WorstLeft, p.WorstRight));
            }
            if (index < 0 || index >= _healthDevices.Count) return Csub;
            KeyboardProfile k = _healthDevices[index];
            double worst = 0;
            for (int vk = 0; vk < PeripheralWear.KeySlots; vk++)
            {
                long value = System.Threading.Interlocked.Read(ref k.Keys[vk]);
                if (value > 0) worst = Math.Max(worst, PeripheralWear.Ratio(value, k.Rated));
            }
            return WearDraw.BarColor(worst);
        }

        private Color HealthAggregateDot(bool mouse)
        {
            double worst = 0;
            if (mouse)
            {
                for (int i = 0; i < _healthMice.Count; i++)
                    worst = Math.Max(worst, Math.Max(_healthMice[i].WorstLeft, _healthMice[i].WorstRight));
            }
            else
            {
                for (int i = 0; i < _healthDevices.Count; i++)
                {
                    KeyboardProfile k = _healthDevices[i];
                    for (int vk = 0; vk < PeripheralWear.KeySlots; vk++)
                    {
                        long value = System.Threading.Interlocked.Read(ref k.Keys[vk]);
                        if (value > 0) worst = Math.Max(worst, PeripheralWear.Ratio(value, k.Rated));
                    }
                }
            }
            return worst > 0 ? WearDraw.BarColor(worst) : Csub;
        }

        private float HealthMeasure(Graphics g, string text, Font font)
        {
            float width = g.MeasureString(text, font).Width;
            return _s > 0f ? width / _s : width;
        }

        private void HealthText(Graphics g, string text, Font font, Color color, RectangleF rect,
            StringAlignment align, bool ellipsis)
        {
            if (string.IsNullOrEmpty(text) || rect.Width <= 0 || rect.Height <= 0) return;
            using (StringFormat format = new StringFormat())
            {
                format.Alignment = align;
                format.LineAlignment = StringAlignment.Center;
                format.FormatFlags = StringFormatFlags.NoWrap;
                format.Trimming = ellipsis ? StringTrimming.EllipsisCharacter : StringTrimming.None;
                using (SolidBrush brush = new SolidBrush(color)) g.DrawString(text, font, brush, rect, format);
            }
        }

        /// <summary>
        /// 输入节奏:按 15 秒空档切出的输入爆发段。写入侧每段只存了平均击键间隔
        /// (iki_p50_ms 是死列,填的是硬编码 0),所以这里的分布是「各段平均间隔的分布」,
        /// 不是逐次击键间隔的分布——它能分出快段和慢段,看不出段内节奏。
        /// </summary>
        private void PaintBurstRhythm(Graphics g, IEnumerable<DayRecord> days)
        {
            float cardH = 438f + ElasticH;
            PaintCard(g, Cx, 138, Cw, cardH, null);
            float left = Cx + 22, right = Cx + Cw - 22;
            float width = right - left;
            float footTop = 138f + cardH - 40f;

            AppText(g, "输入节奏 · 每段一个平均值", _fH2, Ctext, new RectangleF(left, 153, width, 26), false);
            AppText(g, "按 15 秒空档切出输入爆发段；每段只存了平均击键间隔，看的是段与段之间的快慢，不是逐次击键。",
                _fSmall, Csub, new RectangleF(left, 185, width, 20), false);

            if (!FlowBoard.Available)
            {
                AppText(g, FlowBoard.UnavailableHint, _fBody, Csub, new RectangleF(left, 240, width, 40), false);
                return;
            }

            DateTime from = DateTime.MaxValue, to = DateTime.MinValue;
            foreach (DayRecord day in days)
            {
                if (day == null) continue;
                if (day.Date < from) from = day.Date;
                if (day.Date > to) to = day.Date;
            }
            if (from > to)
            {
                AppText(g, "当前范围没有输入记录", _fBody, Csub, new RectangleF(left, 240, width, 30), false);
                return;
            }
            // 爆发段是按 15 秒切出来的,几年下来能到几十万行;超长区间只取最近一年,
            // 免得一次查询把整张表搬进内存。
            bool clamped = false;
            if ((to - from).TotalDays > 366)
            {
                from = to.AddDays(-366);
                clamped = true;
            }

            List<FlowBurstRow> bursts = FlowBoard.BurstsForRange(from, to);
            int[] bounds = { 80, 150, 250, 400, 800 };
            string[] bucketLabels = { "<80", "80–150", "150–250", "250–400", "400–800", ">800" };
            long[] bucketBursts = new long[6];
            long totalKeys = 0, usedBursts = 0;
            double weightedBackspace = 0;
            List<double> iki = new List<double>();
            Dictionary<string, double[]> byDay = new Dictionary<string, double[]>(StringComparer.Ordinal);
            for (int i = 0; i < bursts.Count; i++)
            {
                FlowBurstRow burst = bursts[i];
                if (burst == null || burst.KeyCount <= 0) continue;
                int slot = bounds.Length;
                for (int k = 0; k < bounds.Length; k++)
                    if (burst.IkiAvgMs < bounds[k]) { slot = k; break; }
                bucketBursts[slot]++;
                usedBursts++;
                totalKeys += burst.KeyCount;
                weightedBackspace += burst.BackspaceRate * burst.KeyCount;
                iki.Add(burst.IkiAvgMs);
                string key = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                    .AddMilliseconds(burst.StartMs).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                double[] acc;
                if (!byDay.TryGetValue(key, out acc)) { acc = new double[2]; byDay[key] = acc; }
                acc[0] += burst.BackspaceRate * burst.KeyCount;
                acc[1] += burst.KeyCount;
            }
            if (usedBursts == 0)
            {
                AppText(g, "当前范围没有可分析的输入爆发段，继续使用后将自动生成。", _fBody, Csub,
                    new RectangleF(left, 240, width, 30), false);
                return;
            }

            iki.Sort();
            double median = iki[iki.Count / 2];
            double backspacePercent = totalKeys > 0 ? weightedBackspace / totalKeys * 100 : 0;
            string[] labels = { "爆发段数", "击键总数", "加权退格率", "中位段均间隔" };
            string[] values = {
                Analysis.FmtCount(usedBursts),
                Analysis.FmtCount(totalKeys),
                backspacePercent.ToString("0.0", CultureInfo.InvariantCulture) + "%",
                median.ToString("0", CultureInfo.InvariantCulture) + " ms"
            };
            float tileGap = 12f;
            float tileW = (width - tileGap * 3) / 4f;
            for (int i = 0; i < 4; i++)
            {
                float x = left + i * (tileW + tileGap);
                PaintCard(g, x, 216, tileW, 52, null);
                AppText(g, labels[i], _fSmall, Csub, new RectangleF(x + 12, 222, tileW - 24, 16), false);
                AppText(g, values[i], _fNum2, i == 2 ? Cblue : Ctext, new RectangleF(x + 12, 238, tileW - 24, 24), false);
            }

            float chartTop = 292f, chartBottom = footTop - 26f;
            float chartH = chartBottom - chartTop;
            if (chartH < 40f) return;
            float histLeft = left, histRight = left + width * 0.44f;
            float trendLeft = left + width * 0.54f, trendRight = right;

            // 左:各段平均间隔的分布。纵轴是段数,不是击键数。
            long bucketMax = 0;
            for (int i = 0; i < bucketBursts.Length; i++) if (bucketBursts[i] > bucketMax) bucketMax = bucketBursts[i];
            AppText(g, "段均间隔分布（段数）", _fSmall, Ctext, new RectangleF(histLeft, chartTop - 4, histRight - histLeft, 18), false);
            float histTop = chartTop + 22f, histBottom = chartBottom - 22f;
            float histH = histBottom - histTop;
            float slotW = (histRight - histLeft) / bucketBursts.Length;
            float barW = Math.Max(4f, Math.Min(48f, slotW - 10f));
            for (int i = 0; i < bucketBursts.Length; i++)
            {
                float barH = bucketMax > 0 ? (float)(bucketBursts[i] / (double)bucketMax) * histH : 0f;
                float x = histLeft + i * slotW + (slotW - barW) / 2f;
                using (SolidBrush brush = new SolidBrush(bucketBursts[i] > 0 ? Cblue : Color.FromArgb(20, Ctext)))
                    g.FillRectangle(brush, x, histBottom - barH, barW, Math.Max(1f, barH));
                AppText(g, bucketLabels[i], _fAxis, Csub,
                    new RectangleF(histLeft + i * slotW, histBottom + 4, slotW, 16), false);
                if (bucketBursts[i] > 0)
                    AppText(g, (bucketBursts[i] * 100.0 / usedBursts).ToString("0", CultureInfo.InvariantCulture) + "%",
                        _fAxis, Csub, new RectangleF(histLeft + i * slotW, histBottom - barH - 18, slotW, 16), false);
            }
            using (Pen axis = new Pen(Cline))
                g.DrawLine(axis, histLeft, histBottom, histRight, histBottom);

            // 右:加权退格率逐日趋势。退格率按击键数加权,避免只有几个键的长段把曲线拽偏。
            List<string> dayKeys = new List<string>(byDay.Keys);
            dayKeys.Sort(StringComparer.Ordinal);
            AppText(g, "加权退格率逐日", _fSmall, Ctext, new RectangleF(trendLeft, chartTop - 4, trendRight - trendLeft, 18), false);
            if (dayKeys.Count == 0)
            {
                AppText(g, "没有可绘制的逐日数据", _fBody, Csub, new RectangleF(trendLeft, histTop, trendRight - trendLeft, 24), false);
            }
            else
            {
                double rateMax = 0;
                for (int i = 0; i < dayKeys.Count; i++)
                {
                    double[] acc = byDay[dayKeys[i]];
                    if (acc[1] > 0) rateMax = Math.Max(rateMax, acc[0] / acc[1] * 100);
                }
                if (rateMax <= 0) rateMax = 1;
                float trendW = trendRight - trendLeft - 46f;
                float plotLeft = trendLeft + 46f;
                using (Pen grid = new Pen(Color.FromArgb(25, Ctext)))
                    for (int i = 0; i <= 2; i++)
                    {
                        float y = histBottom - histH * i / 2f;
                        g.DrawLine(grid, plotLeft, y, trendRight, y);
                        AppText(g, (rateMax * i / 2).ToString("0.0", CultureInfo.InvariantCulture) + "%", _fAxis, Csub,
                            new RectangleF(trendLeft, y - 8, 40, 16), true);
                    }
                if (dayKeys.Count > 1)
                {
                    List<PointF> points = new List<PointF>();
                    for (int i = 0; i < dayKeys.Count; i++)
                    {
                        double[] acc = byDay[dayKeys[i]];
                        double rate = acc[1] > 0 ? acc[0] / acc[1] * 100 : 0;
                        points.Add(new PointF(plotLeft + trendW * i / (dayKeys.Count - 1f),
                            histBottom - (float)(rate / rateMax) * histH));
                    }
                    using (Pen line = new Pen(Cblue, 2f))
                    {
                        for (int i = 1; i < points.Count; i++) g.DrawLine(line, points[i - 1], points[i]);
                    }
                    using (SolidBrush dot = new SolidBrush(Cblue))
                        for (int i = 0; i < points.Count; i++) g.FillEllipse(dot, points[i].X - 2.5f, points[i].Y - 2.5f, 5f, 5f);
                }
                else
                {
                    double[] acc = byDay[dayKeys[0]];
                    double rate = acc[1] > 0 ? acc[0] / acc[1] * 100 : 0;
                    float y = histBottom - (float)(rate / rateMax) * histH;
                    using (SolidBrush dot = new SolidBrush(Cblue)) g.FillEllipse(dot, plotLeft + trendW / 2f - 3f, y - 3f, 6f, 6f);
                }
                AppText(g, dayKeys[0].Substring(5), _fAxis, Csub, new RectangleF(plotLeft, histBottom + 4, 60, 16), false);
                if (dayKeys.Count > 1)
                    AppText(g, dayKeys[dayKeys.Count - 1].Substring(5), _fAxis, Csub,
                        new RectangleF(trendRight - 60, histBottom + 4, 60, 16), true);
            }

            string foot = "退格率 = 退格次数 ÷ 该段击键数，按击键数加权后逐日汇总；段均间隔是每段的平均值，不是逐次击键间隔。"
                + (clamped ? "区间超过一年，只统计最近一年。" : "");
            AppText(g, foot, _fSmall, Csub, new RectangleF(left, footTop, width, 18), false);
        }

        private void PaintKeys(Graphics g)
        {
            if (_keySubview == 1) { PaintBatteryPage(g); return; }
            // 一级主视图:看什么形态。三组控制分别放在左/中/右,用留白和竖线隔开维度。
            string[] views = { "按键", "组合键", "热力", "节奏" };
            PaintSegmentGroup(g, Cx, 98, 240, views, new[] { 72, 73, 74, 82 }, _keyView, false);
            using (Pen divider = new Pen(Color.FromArgb(28, Ctext)))
                g.DrawLine(divider, Cx + 252, 104, Cx + 252, 122);

            // 统一时间胶囊：今日 / 近7天 / 近30天 / 本周 / 本月 / 全部 / 近90天。
            PaintStatsRangeChips(g, Cx + 264, 99, StatsTimeRangeResolver.KeyOrder,
                KeyStatsRangeAt(_keyRange), KeyRangeChipBase, Cx + Cw - 160, true);
            if (_keyView != 1 && _keyView != 3)
                PaintSegmentGroup(g, Cx + Cw - 150, 98, 150, new[] { "击键次数", "按住时长" }, new[] { 78, 79 }, _keyMetric, false);

            IEnumerable<DayRecord> src = KeyRangeDays();
            if (_keyView == 2) { PaintKeyboardHeatmap(g, src); return; }
            if (_keyView == 3) { PaintBurstRhythm(g, src); return; }
            if (_keyView == 0 && _keyMetric == 1) { PaintHoldRanking(g); return; }

            bool combos = _keyView == 1;
            // 3.0 性能:排行榜要遍历整个区间(365 天 × 每键),实测占该页 ~23ms。
            // 按「区间 + 口径 + 当天 + 数据版本」缓存快照,未变更时切页/重绘直接命中。
            List<KeyValuePair<string, long>> rank = CachedRangeRanking(src, combos);
            long total = 0;
            foreach (KeyValuePair<string, long> item in rank) total += item.Value;

            // 左侧:排行表格(排名 / 键帽 / 频次 / 平均按住 / 频次条内嵌占比)
            // B 批:按 Cw 比例(基准 832 宽时仍是 560)
            float keyLeft = Cw * 0.673f;
            float rightX = Cx + keyLeft + 12f;              // 右栏紧接左栏右侧,不再写死 Cx+576
            float rightW = Cw - keyLeft - 12f;

            // 3.0 内容密度:行数由可用高度反推。基准窗口 356px ÷ 35px = 10 行(与旧版一致),
            // 2K 自动扩到 24 行以上;数据不足时按实际行数把卡片高度收敛封顶,不再留一片黑壳。
            float cardTop = 138f, listTop = 176f, footerH = 44f;
            float baseCardH = 438f + ElasticH;
            float listBody = baseCardH - (listTop - cardTop) - footerH;
            int rows = LayoutFrame.CalcVisibleRows(listBody, 0f, 0f, 35f, 44f, rank.Count);
            if (rows < 1) rows = 1;
            // 卡片高度:基准 438 起,随条目数长到 438+ElasticH 封顶。
            // 组合键条目少(16 个)时 180+16*37=772,正好把 2K 的下半屏填掉;
            // 按键条目多时直接顶到 438+ElasticH,两栏各自铺满。
            float leftCardH = Math.Min(baseCardH, Math.Max(Math.Min(438f, baseCardH), 180f + rank.Count * 37f));
            if (leftCardH < 1f) leftCardH = baseCardH;
            float rowH = LayoutFrame.CalcRowHeight(leftCardH, listTop - cardTop, footerH, 30f, combos ? 56f : 40f, rows);
            float leftBottom = cardTop + leftCardH;
            PaintCard(g, Cx, cardTop, keyLeft, leftCardH, null);

            // 列位:排名/按键/频次/平均按住保持基准窗口的固定间距(2K 下不会把四列拉得七零八落),
            // 多出来的宽度全部给「频次条」列 —— 这才是宽屏表格该有的样子。
            float tableW = keyLeft - 32f;
            float tableExtra = Math.Max(0f, tableW - 528f);
            float xRank = Cx + 16;
            float capW = 110f + Math.Min(60f, tableExtra * 0.05f);   // 基准 110,2K 150
            float xKey = xRank + 34f;
            float xCount = xKey + capW + 10f;
            float xHold = xCount + 66f;
            float xBar = combos ? xHold : xHold + 76f;
            float countW = 62f;
            float holdW = 68f;
            float percentW = 46f;
            float rightEdge = Cx + keyLeft - 16f;           // 基准 568
            float percentX = rightEdge - percentW;         // 基准 522
            float barW = Math.Max(48f, percentX - 4f - xBar);
            using (SolidBrush head = new SolidBrush(Csub))
            {
                g.DrawString("排名", _fSmall, head, xRank, 148);
                g.DrawString(combos ? "组合" : "按键", _fSmall, head, xKey, 148);
                SizeF sz = g.MeasureString("频次", _fSmall);
                g.DrawString("频次", _fSmall, head, xCount + countW - sz.Width, 148);
                if (!combos)
                {
                    sz = g.MeasureString("平均按住", _fSmall);
                    g.DrawString("平均按住", _fSmall, head, xHold + holdW - sz.Width, 148);
                }
                g.DrawString("频次条", _fSmall, head, xBar, 148);
                sz = g.MeasureString("占比", _fSmall);
                g.DrawString("占比", _fSmall, head, percentX + percentW - sz.Width, 148);
            }
            using (Pen pen = new Pen(Color.FromArgb(22, Ctext))) g.DrawLine(pen, xRank, 168, rightEdge, 168);

            if (rank.Count == 0)
            {
                using (SolidBrush b = new SolidBrush(Csub))
                {
                    string empty = combos ? "还没有组合动作，试试 Ctrl+C 或 Win+Shift+S" : "暂无按键数据";
                    SizeF sz = g.MeasureString(empty, _fBody);
                    g.DrawString(empty, _fBody, b, Cx + keyLeft / 2f - sz.Width / 2, cardTop + leftCardH / 2f - 10);
                }
            }
            else
            {
                int n = Math.Min(rows, rank.Count);
                long max = rank[0].Value;
                // 从总览分布卡下钻过来时高亮那一行(按显示名匹配,与 KeyRanking 的归并口径一致)。
                int highlighted = -1;
                if (!combos && _selectedKeyName.Length > 0)
                    for (int i = 0; i < n; i++) if (rank[i].Key == _selectedKeyName) { highlighted = i; break; }
                for (int i = 0; i < n; i++)
                {
                    float ry = listTop + i * rowH;
                    if (i == highlighted)
                        using (GraphicsPath band = RoundedRect(Cx + 8, ry - 4, keyLeft - 22f, Math.Min(30f, rowH - 4f), 8))
                        using (SolidBrush fill = new SolidBrush(Color.FromArgb(34, Cblue)))
                        using (Pen edge = new Pen(Color.FromArgb(120, Cblue)))
                        {
                            g.FillPath(fill, band);
                            g.DrawPath(edge, band);
                        }
                    using (SolidBrush b = new SolidBrush(i < 3 ? Color.FromArgb(70, Cblue) : Color.FromArgb(26, Ctext)))
                        g.FillEllipse(b, xRank, ry + 3, 18, 18);
                    using (SolidBrush b = new SolidBrush(i < 3 ? Ctext : Csub))
                    {
                        string t = (i + 1).ToString();
                        SizeF sz = g.MeasureString(t, _fSmall);
                        g.DrawString(t, _fSmall, b, xRank + 9 - sz.Width / 2, ry + 5);
                    }
                    PaintKeycap(g, rank[i].Key, new RectangleF(xKey, ry + 2, capW, 22), i < 3 || i == highlighted);
                    AppText(g, Analysis.FmtCount(rank[i].Value), _fBody, Ctext,
                        new RectangleF(xCount, ry, countW, 22), true);
                    if (!combos) PaintHoldCell(g, rank[i].Key, new RectangleF(xHold, ry + 2, holdW, 20));

                    double share = total > 0 ? rank[i].Value * 100.0 / total : 0;
                    using (SolidBrush track = new SolidBrush(Color.FromArgb(18, Ctext)))
                        g.FillRectangle(track, xBar, ry + 11, barW, 7);
                    float frac = max > 0 ? (float)rank[i].Value / max : 0;
                    frac *= (float)Entrance();
                    Color c = i == 0 ? Cblue : i == 1 ? Ccyan : i == 2 ? Cgreen : Color.FromArgb(150, Csub);
                    using (GraphicsPath bp = RoundedRect(xBar, ry + 11, Math.Max(4, barW * frac), 7, 4))
                    using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, bp);
                    AppText(g, share.ToString("0.0", CultureInfo.InvariantCulture) + "%", _fAxis,
                        Color.FromArgb(220, Ctext), new RectangleF(percentX - 10f, ry + 2, percentW + 10f, 18), true);
                }
                string noun = combos ? "组合动作 " : "击键 ";
                AppText(g, "共 " + rank.Count + " 种 · 总" + noun + Analysis.FmtCount(total)
                    + " · 前三占比 " + Top3Pct(rank, total), _fSmall, Csub, new RectangleF(xRank, leftBottom - 28f, tableW, 18), false);
                if (combos) PaintShortcutSavings(g, src, leftBottom - 14f, tableW);
            }

            // 右侧:Top (N+1)–2N + 底部输入画像卡片。两栏底边严格齐平,画像卡贴紧右栏底边。
            float rx = rightX, rw = rightW;
            int remaining = rank.Count - rows;
            bool hasMore = remaining > 0;
            float columnH = leftBottom - cardTop;
            long keyDays = 0;
            foreach (DayRecord r in src) if (combos ? r.ComboCounts.Count > 0 : r.KeyCounts.Count > 0) keyDays++;

            // 没有尾巴时不再留一张 64 高的空心摘要 + 一大片空背景,而是把右栏整块交给画像卡,
            // 并在卡内补「修饰键构成 / 按键类型」明细,2K 下两栏底边依旧齐平。
            if (!hasMore)
            {
                PaintCard(g, rx, cardTop, rw, columnH, combos ? "组合键画像" : "输入画像");
                PaintKeyProfileTall(g, rx + 24, cardTop + 42, rw - 48, columnH - 54, rank, total, keyDays, combos, src);
                return;
            }

            // 画像卡:有尾巴时贴底 148 高(比旧版高 16,末行不再被底边框压住)。
            float profileH = 148f;
            if (hasMore && columnH < 440f) profileH = Math.Max(112f, columnH * 0.36f);
            float moreCardH = Math.Max(60f, (leftBottom - profileH) - 12f - cardTop);
            float profileY = leftBottom - profileH;
            PaintCard(g, rx, cardTop, rw, moreCardH, combos ? "更多组合" : "更多按键");

            // 「更多按键」列表的行数同样由右栏剩余高度反推:基准 23px 一行,2K 自动加密。
            float moreListTop = 194f;
            float moreListBottom = Math.Max(moreListTop + 18f, profileY - 16f);
            int moreRows = LayoutFrame.CalcVisibleRows(moreListBottom - moreListTop, 0f, 0f, 23f, 44f, remaining);
            float moreRowH = LayoutFrame.CalcRowHeight(moreListBottom - moreListTop, 0f, 0f, 23f, 44f, moreRows);
            AppText(g, "Top " + (rows + 1) + "–" + (rows + Math.Min(moreRows, remaining)),
                _fSmall, Csub, new RectangleF(rx + 16, 172, rw - 32, 18), false);
            int shown = Math.Min(moreRows, remaining);
            long sideMax = rank[rows].Value;
            for (int i = 0; i < shown; i++)
            {
                int index = rows + i;
                float ry = moreListTop + i * moreRowH;
                float cy = ry + Math.Max(0f, (moreRowH - 18f) / 2f);
                AppText(g, (index + 1).ToString(), _fAxis, Csub, new RectangleF(rx + 16, cy, 22, 18), false);
                PaintKeycap(g, CompactKeycapLabel(rank[index].Key), new RectangleF(rx + 42, cy + 1, 92, 18), false);
                float frac = sideMax > 0 ? (float)rank[index].Value / sideMax : 0;
                // 迷你频次条压到行底,次数写在行内上方:旧版两者共用 ry+15,数字正好骑在条上。
                float barY = ry + moreRowH - 5f;
                using (SolidBrush track = new SolidBrush(Color.FromArgb(20, Ctext)))
                    g.FillRectangle(track, rx + rw - 78f, barY, 60, 3);
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(130, Csub)))
                    g.FillRectangle(fill, rx + rw - 78f, barY, 60 * frac, 3);
                AppText(g, Analysis.FmtCount(rank[index].Value), _fAxis, Csub, new RectangleF(rx + rw - 78f, cy, 64, 18), true);
            }

            using (Pen pen = new Pen(Color.FromArgb(20, Ctext))) g.DrawLine(pen, rx + 16, profileY - 8, rx + rw - 16, profileY - 8);
            using (GraphicsPath profile = RoundedRect(rx + 12, profileY, rw - 24, profileH, 9))
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(12, Ctext))) g.FillPath(fill, profile);
            using (Pen edge = new Pen(Color.FromArgb(28, Ctext)))
            using (GraphicsPath profile = RoundedRect(rx + 12, profileY, rw - 24, profileH, 9)) g.DrawPath(edge, profile);
            AppText(g, "输入画像", _fBody, Ctext, new RectangleF(rx + 24, profileY + 10, rw - 48, 20), false);
            AppText(g, "共 " + rank.Count + " 种 · 总" + (combos ? "动作 " : "击键 ") + Analysis.FmtCount(total),
                _fSmall, Csub, new RectangleF(rx + 24, profileY + 36, rw - 48, 18), false);
            AppText(g, "最常用 " + (rank.Count > 0 ? KeycapLabel(rank[0].Key) : "--") + " · 前三 " + Top3Pct(rank, total),
                _fSmall, Csub, new RectangleF(rx + 24, profileY + 62, rw - 48, 18), false);
            AppText(g, "记录 " + keyDays + " 天 · " + (combos ? "长按计一次" : "键鼠比 " + MouseKeyRatio(src)),
                _fSmall, Csub, new RectangleF(rx + 24, profileY + 88, rw - 48, 18), false);
            AppText(g, combos ? "组合动作按首次按下计 1 次" : "按住时长自 v1.7.3 起采集",
                _fAxis, Color.FromArgb(150, Csub), new RectangleF(rx + 24, profileY + 114, rw - 48, 16), false);
        }

        /// <summary>
        /// 右栏没有「更多」条目时的大卡片正文:前四行与紧凑画像一致,余量全部给
        /// 「修饰键构成 / 按键类型」明细,避免 2K 下留出一大块空背景。
        /// </summary>
        private void PaintKeyProfileTall(Graphics g, float x, float y, float w, float h,
            List<KeyValuePair<string, long>> rank, long total, long keyDays, bool combos, IEnumerable<DayRecord> src)
        {
            AppText(g, "共 " + rank.Count + " 种 · 总" + (combos ? "动作 " : "击键 ") + Analysis.FmtCount(total),
                _fSmall, Csub, new RectangleF(x, y, w, 18), false);
            AppText(g, "最常用 " + (rank.Count > 0 ? KeycapLabel(rank[0].Key) : "--") + " · 前三 " + Top3Pct(rank, total),
                _fSmall, Csub, new RectangleF(x, y + 24, w, 18), false);
            AppText(g, "记录 " + keyDays + " 天 · " + (combos ? "长按计一次" : "键鼠比 " + MouseKeyRatio(src)),
                _fSmall, Csub, new RectangleF(x, y + 48, w, 18), false);
            AppText(g, combos ? "组合动作按首次按下计 1 次" : "按住时长自 v1.7.3 起采集",
                _fAxis, Color.FromArgb(150, Csub), new RectangleF(x, y + 72, w, 16), false);
            if (h < 160f) return;

            string[] names = combos
                ? new string[] { "Ctrl", "Alt", "Shift", "Win" }
                : new string[] { "字母", "数字", "空格 / 回车", "符号 / 功能键" };
            string[] tokens = combos
                ? new string[] { "ctrl", "alt", "shift", "win" }
                : null;
            long[] counts = new long[names.Length];
            for (int i = 0; i < rank.Count; i++)
            {
                string key = rank[i].Key ?? "";
                if (combos)
                {
                    string lower = key.ToLowerInvariant();
                    for (int group = 0; group < tokens.Length; group++)
                        if (lower.IndexOf(tokens[group], StringComparison.Ordinal) >= 0) counts[group] += rank[i].Value;
                }
                else
                {
                    string label = KeycapLabel(key);
                    if (label.Length == 1 && char.IsLetter(label[0])) counts[0] += rank[i].Value;
                    else if (label.Length == 1 && char.IsDigit(label[0])) counts[1] += rank[i].Value;
                    else if (key == "空格" || key == "回车") counts[2] += rank[i].Value;
                    else counts[3] += rank[i].Value;
                }
            }
            long sum = 0, maximum = 1;
            for (int i = 0; i < counts.Length; i++) { sum += counts[i]; if (counts[i] > maximum) maximum = counts[i]; }
            if (sum <= 0) return;

            float top = y + 108f;
            AppText(g, combos ? "修饰键构成 · 同一组合可计入多个修饰键" : "按键类型构成",
                _fSmall, Csub, new RectangleF(x, top, w, 18), false);
            float listTop = top + 28f;
            float listH = Math.Max(80f, y + h - listTop);
            float rowH = LayoutFrame.Clamp(listH / counts.Length, 34f, 86f);
            float barX = x + 96f, barW = Math.Max(40f, w - 96f - 64f);
            for (int i = 0; i < counts.Length; i++)
            {
                float ry = listTop + i * rowH;
                AppText(g, names[i], _fBody, Csub, new RectangleF(x, ry + Math.Max(0f, (rowH - 20f) / 2f), 88, 20), false);
                float cy = ry + rowH / 2f - 4f;
                using (SolidBrush track = new SolidBrush(Color.FromArgb(20, Ctext)))
                    g.FillRectangle(track, barX, cy, barW, 8);
                using (SolidBrush fill = new SolidBrush(i == 0 ? Cblue : i == 1 ? Ccyan : i == 2 ? Cgreen : Cpurple))
                    g.FillRectangle(fill, barX, cy, Math.Max(3f, barW * (float)counts[i] / maximum), 8);
                AppText(g, Analysis.FmtCount(counts[i]), _fBody, Ctext, new RectangleF(barX + barW + 10, ry, 54, 20), true);
            }
        }

        private static string KeycapLabel(string key)
        {
            if (string.IsNullOrEmpty(key)) return "--";
            switch (key)
            {
                case "空格": return "Space";
                case "退格": return "⌫ Bksp";
                case "回车": return "⏎ Enter";
                case "Esc": return "Esc";
                case "左上": return "↖";
                case "上": return "↑";
                case "右下": return "↘";
                case "下": return "↓";
                case "左下": return "↙";
                case "右": return "→";
                case "右上": return "↗";
                case "左": return "←";
                default: return key;
            }
        }

        /// <summary>右栏「更多组合」的窄键帽:超长组合改用首字母修饰键,避免省略号。</summary>
        private static string CompactKeycapLabel(string key)
        {
            string label = KeycapLabel(key);
            if (label.Length <= 16) return label;
            return label.Replace("Ctrl", "C").Replace("Alt", "A").Replace("Shift", "S").Replace("Win", "W");
        }

        private void PaintKeycap(Graphics g, string key, RectangleF area, bool accent)
        {
            string label = KeycapLabel(key);
            Font font = _fKey;
            SizeF size = g.MeasureString(label, font);
            if (size.Width + 10f > area.Width)
            {
                font = _fKeySmall;
                size = g.MeasureString(label, font);
            }
            if (size.Width + 8f > area.Width)
            {
                font = _fKeyTiny;
                size = g.MeasureString(label, font);
            }
            float w = Math.Min(area.Width, Math.Max(24, size.Width + 14));
            RectangleF cap = new RectangleF(area.X + (area.Width - w) / 2, area.Y, w, area.Height);
            using (GraphicsPath path = RoundedRect(cap.X, cap.Y, cap.Width, cap.Height, 5))
            {
                using (SolidBrush fill = new SolidBrush(accent ? Color.FromArgb(34, Cblue) : Color.FromArgb(15, Ctext))) g.FillPath(fill, path);
                using (Pen edge = new Pen(accent ? Color.FromArgb(85, Cblue) : Color.FromArgb(34, Ctext))) g.DrawPath(edge, path);
            }
            using (StringFormat format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (SolidBrush ink = new SolidBrush(accent ? Ctext : Csub))
                g.DrawString(label, font, ink, cap, format);
        }

        private void PaintHoldCell(Graphics g, string key, RectangleF area)
        {
            string text = AverageHoldText(key);
            bool longHold = IsLongHold(text);
            AppText(g, text, _fSmall, longHold ? Corange : Csub, new RectangleF(area.X, area.Y, area.Width - 16, area.Height), true);
            if (longHold) AppText(g, "长", _fAxis, Corange, new RectangleF(area.Right - 14, area.Y, 14, area.Height), true);
        }

        private static bool IsLongHold(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            double value;
            string number = text.Trim();
            if (number.EndsWith("ms", StringComparison.OrdinalIgnoreCase))
            {
                number = number.Substring(0, number.Length - 2).Trim();
                if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return value >= 250;
            }
            if (number.EndsWith("s", StringComparison.OrdinalIgnoreCase))
            {
                number = number.Substring(0, number.Length - 1).Trim();
                if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return value >= 0.25;
            }
            return false;
        }

        private void PaintShortcutSavings(Graphics g, IEnumerable<DayRecord> days, float y, float width)
        {
            DayRecord comboDay = new DayRecord();
            foreach (DayRecord day in days)
                foreach (KeyValuePair<string, long> pair in day.ComboCounts)
                {
                    long count; comboDay.ComboCounts.TryGetValue(pair.Key, out count);
                    comboDay.ComboCounts[pair.Key] = count + pair.Value;
                }
            CrossReportData savings = ShortcutSavings.Build(comboDay);
            AppText(g, "快捷键估算节省 " + savings.CardValues[2] + " · 假设模型，不计入活跃时长",
                _fAxis, Csub, new RectangleF(Cx + 16, y, width, 14), false);
        }
        private Dictionary<string, string> _holdAverageCache;
        private int _holdAverageRange = -1;
        private DateTime _holdAverageDay = DateTime.MinValue;

        /// <summary>表格里的「平均按住」:按当前区间构建一次 HoldReportData 并缓存,避免逐帧重算。</summary>
        private string AverageHoldText(string keyName)
        {
            if (_holdAverageCache == null || _holdAverageRange != _keyRange || _holdAverageDay != DateTime.Today)
            {
                _holdAverageCache = new Dictionary<string, string>(StringComparer.Ordinal);
                try
                {
                    StatsDateRange holdBounds = StatsTimeRangeResolver.Resolve(KeyStatsRangeAt(_keyRange), DateTime.Today);
                    HoldReportData data = HoldReportData.Build(holdBounds.StartInclusive, holdBounds.LastInclusive);
                    foreach (string[] row in data.Rows) if (row.Length > 2) _holdAverageCache[row[0]] = row[2];
                }
                catch { }
                _holdAverageRange = _keyRange;
                _holdAverageDay = DateTime.Today;
            }
            string text;
            return _holdAverageCache.TryGetValue(keyName ?? "", out text) ? text : "—";
        }

        private string Top3Pct(List<KeyValuePair<string, long>> rank, long total)
        {
            if (total == 0 || rank.Count == 0) return "--";
            long s = 0;
            for (int i = 0; i < Math.Min(3, rank.Count); i++) s += rank[i].Value;
            return (100.0 * s / total).ToString("0.#", CultureInfo.InvariantCulture) + "%";
        }

        private IEnumerable<DayRecord> KeyRangeDays()
        {
            return StatsTimeRangeResolver.Days(KeyStatsRangeAt(_keyRange));
        }

        // ---- 区间排行榜快照缓存(3.0 性能) ----
        private List<KeyValuePair<string, long>> _rangeRankCache;
        private string _rangeRankKey = "";
        private bool _rangeRankCombos;
        /// <summary>
        /// 按键/组合键排行榜的区间快照。KeyRanking 要遍历区间内每一天的每个按键,
        /// 365 天数据实测 ~23ms —— 这是切到「按键排行」时那一下卡顿的主因。
        /// 快照以「区间 + 口径 + 当天 + 数据版本(总计数 + 天数量)」为键,数据没变就直接复用。
        /// </summary>
        private List<KeyValuePair<string, long>> CachedRangeRanking(IEnumerable<DayRecord> days, bool combos)
        {
            string key = (combos ? "c|" : "k|") + _keyRange.ToString(CultureInfo.InvariantCulture)
                + "|" + DateTime.Today.Ticks.ToString(CultureInfo.InvariantCulture)
                + "|" + (Store.Total == null ? 0 : Store.Total.Keys + Store.Total.Clicks)
                + "|" + Store.History.Count.ToString(CultureInfo.InvariantCulture);
            if (_rangeRankCache != null && _rangeRankCombos == combos && _rangeRankKey == key)
                return _rangeRankCache;
            _rangeRankCache = combos ? ShortcutStats.Ranking(days) : Analysis.KeyRanking(days);
            _rangeRankKey = key;
            _rangeRankCombos = combos;
            return _rangeRankCache;
        }

        private string MouseKeyRatio(IEnumerable<DayRecord> days)
        {
            long clicks=Analysis.SumClicks(days);if (clicks == 0) return "--";
            double r = Analysis.SumKeys(days) / (double)clicks;
            return r.ToString("0.0", CultureInfo.InvariantCulture) + " : 1";
        }

        // ---------------------------------------------------------------- 导出

        private void ExportCsv()
        {
            MedalExploration.Mark("report.export");
            if (_tab == TabId.Keys && _keySubview == 1) { ExportBatteryCsv(); return; }
            if (_tab == TabId.Text) { ExportText(); return; }
            if (_tab == TabId.Heat) { if (_clickActionView) ExportMouseAction(); else ExportClickHeat(); return; }
            if (_tab == TabId.Keys && _keyView == 2) { ExportKeyboardHeatmap(); return; }
            if (_tab == TabId.Trend && _trendHourly) { ExportHourlyTrend(); return; }
            if (IsTimelineView) { ExportInsights(); return; }
            if (_tab == TabId.Apps) { ExportApps(); return; }
            if (_tab == TabId.Keys && _keyView == 1)
            {
                try
                {
                    string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "组合键统计_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".csv");
                    IEnumerable<DayRecord> days = KeyRangeDays();
                    File.WriteAllText(path, ShortcutStats.Export(days), new UTF8Encoding(true));
                    ThemeMessage.Show(this, "已导出：\n" + path, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) { ThemeMessage.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                return;
            }
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                string path = Path.Combine(desktop,
                    string.Format("键鼠统计导出_{0:yyyyMMdd_HHmmss}.csv", DateTime.Now));

                DayRecord[] history = Store.SnapshotHistory();
                Dictionary<DateTime, DayRecord> byDay = new Dictionary<DateTime, DayRecord>();
                for (int i = 0; i < history.Length; i++) byDay[history[i].Date] = history[i];
                List<DateTime> days = new List<DateTime>();
                if (_tab == TabId.Trend)
                {
                    // 按天视图导出跟随页面所选区间,由统一解析器给出起止。
                    StatsDateRange trendExport = StatsTimeRangeResolver.Resolve(StatsRangeAt(_trendRange), DateTime.Today);
                    for (DateTime d = trendExport.StartInclusive; d < trendExport.EndExclusive; d = d.AddDays(1)) days.Add(d);
                }
                else
                {
                    days.AddRange(byDay.Keys);
                    days.Sort();
                }
                List<DayRecord> rows = new List<DayRecord>();
                foreach (DateTime d in days)
                {
                    DayRecord r;
                    if (byDay.TryGetValue(d, out r) && !r.IsEmpty) rows.Add(r);
                }
                File.WriteAllText(path, BuildCsv(rows), new UTF8Encoding(true));
                ThemeMessage.Show(this, "已导出到:\n" + path, "导出成功",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                ThemeMessage.Show(this, "导出失败:\n" + ex.Message, "导出失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        internal const string CsvHeader = "日期,击键,点击,左键,右键,中键,侧键,滚轮,横向滚轮,鼠标路程估算(m;设置DPI后累计),光标路程(px;含旧版数据),有效使用秒数,观测空闲秒数,连续使用段数";

        internal static string BuildCsv(IEnumerable<DayRecord> records)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(CsvHeader);
            if (records == null) return sb.ToString();
            foreach (DayRecord r in records)
            {
                if (r == null || r.IsEmpty) continue;
                sb.Append(r.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',');
                sb.Append(r.Keys).Append(',');
                sb.Append(r.Clicks).Append(',');
                sb.Append(r.Left).Append(',');
                sb.Append(r.Right).Append(',');
                sb.Append(r.Middle).Append(',');
                sb.Append(r.XButtons).Append(',');
                sb.Append(r.Wheel).Append(',');
                sb.Append(r.HWheel).Append(',');
                sb.Append(r.MoveMeters.ToString("R", CultureInfo.InvariantCulture)).Append(',');
                sb.Append(r.MovePx.ToString("0.###", CultureInfo.InvariantCulture)).Append(',');
                sb.Append(r.ActiveSeconds.ToString("0.###", CultureInfo.InvariantCulture)).Append(',');
                sb.Append(r.IdleSeconds.ToString("0.###", CultureInfo.InvariantCulture)).Append(',');
                sb.AppendLine(r.Sessions.Count.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- 通用

        internal static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
        {
            return UiPrimitives.RoundedRect(x, y, w, h, r);
        }
    }
}







