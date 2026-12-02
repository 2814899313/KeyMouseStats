using System;
using System.Collections.Generic;
using System.Globalization;

namespace KeyMouseStats
{
    internal enum MedalTier { Iron, Bronze, Silver, Gold, Diamond }
    internal enum MedalOutline { Shield, Polygon, HarmonicStar, Superellipse }
    internal enum MedalPattern { Rhodonea, Hypotrochoid, DialTicks, ConcentricWave, Grid, Speed, Track, Shock, Depth, Stars, Dawn, Fireworks, YinYang, Fractal, Lissajous, Spiral, PianoKeys, Clock, DoubleRing }
    internal enum MedalFilter { All, Unlocked, Locked, NearPromotion }

    /// <summary>All geometry lives in [-1,1]^2. Catalog order is also the stable metric/totem index.</summary>
    internal sealed class ProceduralMedalSpec
    {
        internal readonly string Id, Name, Flavor, Condition, Unit;
        internal readonly int Index, Cabinet, Teeth, MajorStep;
        internal readonly MedalOutline Outline;
        internal readonly MedalPattern Pattern;
        internal readonly double Shape, Amp1, Amp2, PatternA, PatternB, PatternC;
        internal readonly double[] Thresholds;
        internal readonly MedalTier EggTier;
        /// <summary>彩蛋没有四阶阈值，只在达成时直接点亮一个固定档位。</summary>
        internal bool IsEgg { get { return Thresholds.Length == 0; } }

        internal ProceduralMedalSpec(int index, int cabinet, string id, string name, string flavor, string condition,
            string unit, double[] thresholds, MedalOutline outline, int teeth, double shape, double amp1, double amp2,
            MedalPattern pattern, double a, double b, double c, MedalTier eggTier)
        {
            Index = index; Cabinet = cabinet; Id = id; Name = name; Flavor = flavor; Condition = condition; Unit = unit;
            Thresholds = thresholds; Outline = outline; Teeth = teeth; Shape = shape; Amp1 = amp1; Amp2 = amp2;
            Pattern = pattern; PatternA = a; PatternB = b; PatternC = c; MajorStep = Math.Max(1, (int)b); EggTier = eggTier;
        }

        internal string TargetLabel(int tier)
        {
            if (IsEgg) return tier == (int)EggTier ? "达成即亮" : "—";
            double value = Thresholds[tier - 1];
            if (Unit == "米") return (value / 1000).ToString("0.###", CultureInfo.InvariantCulture) + " km";
            if (value >= 10000) return (value / 10000).ToString("0.###", CultureInfo.InvariantCulture) + "万" + Unit;
            return value.ToString("#,0.###", CultureInfo.InvariantCulture) + Unit;
        }
    }

    internal static class MedalCatalog
    {
        /// <summary>四个主题展柜，每柜 12 枚。展柜只影响展示分组；索引与 ID 才是台账的稳定键，永不重排。</summary>
        internal static readonly string[] Cabinets = { "体量耐力", "速度心流", "节律时辰", "外设探索" };
        internal static readonly string[] TierNames = { "灰铁 · 未解锁", "青铜 I", "白银 II", "鎏金 III", "星钻 IV" };
        internal static readonly ProceduralMedalSpec[] All = Build();
        internal static int MaxStars
        {
            get { int count = 0; foreach (ProceduralMedalSpec spec in All) count += spec.IsEgg ? (int)spec.EggTier : 4; return count; }
        }
        private static ProceduralMedalSpec S(int i, int cabinet, string id, string name, string flavor, string condition,
            string unit, double[] limits, MedalOutline outline, int teeth, double shape, double amp1, double amp2,
            MedalPattern pattern, double a, double b, double c)
        {
            return new ProceduralMedalSpec(i, cabinet, id, name, flavor, condition, unit, limits, outline, teeth, shape,
                amp1, amp2, pattern, a, b, c, i == 20 || i == 23 ? MedalTier.Diamond : MedalTier.Gold);
        }
        private static ProceduralMedalSpec[] Build()
        {
            return new[] {
                S(0,0,"key.crusher","键盘粉碎机","轴体寿命测试员，每一声清脆回弹都是战歌。","全历史累计总击键数","次",new double[]{10000,100000,500000,1000000},MedalOutline.HarmonicStar,8,0,.08,.03,MedalPattern.DialTicks,24,3,0),
                S(1,0,"key.telegraph","电报发报员","指尖在键帽上跳踢踏舞，单日输出直接拉满。","历史最高单日击键数","次",new double[]{5000,15000,30000,50000},MedalOutline.Polygon,6,.12,0,0,MedalPattern.ConcentricWave,3,0,0),
                S(2,3,"key.regret","后悔药批发商","删改也是一种创作，Backspace 才是灵魂编辑。","累计 Backspace + Delete 次数","次",new double[]{1000,10000,50000,100000},MedalOutline.Shield,0,0,0,0,MedalPattern.Rhodonea,4,1,0),
                S(3,3,"key.copypasta","复制粘贴工程师","站在巨人的肩膀上，Ctrl+C/V 拯救世界。","累计 Ctrl+C + Ctrl+V 组合次数","次",new double[]{500,5000,20000,50000},MedalOutline.Superellipse,0,3.4,0,0,MedalPattern.Grid,0,0,0),
                S(4,3,"key.spacebar","空格键起飞员","大拇指肌肉量严重超标，随时准备起飞。","累计敲击 Space 键次数","次",new double[]{2000,20000,100000,300000},MedalOutline.HarmonicStar,6,0,.10,0,MedalPattern.Speed,0,0,0),
                S(5,3,"key.ctrl_s","保存强迫症","没连按三遍 Ctrl+S，绝不安心关掉窗口。","累计触发 Ctrl+S 次数","次",new double[]{100,1000,5000,10000},MedalOutline.Polygon,8,.08,0,0,MedalPattern.DialTicks,16,4,0),
                S(6,0,"mouse.golden_hand","黄金右手","每一声微动清脆点击，都精准命中像素靶心。","累计鼠标左键点击数","次",new double[]{10000,100000,500000,1000000},MedalOutline.HarmonicStar,12,0,.06,.02,MedalPattern.ConcentricWave,4,0,0),
                S(7,0,"mouse.wheel_master","无情滚轮人","网页与长文档的尽头，全在你的食指之下。","累计滚轮滚动格数","格",new double[]{5000,50000,200000,500000},MedalOutline.Polygon,10,.10,0,0,MedalPattern.Hypotrochoid,5,3,2),
                S(8,0,"mouse.marathon","桌游马拉松","鼠标垫上的长征路，一不小心跑出全程马拉松。","鼠标累计移动总距离（DPI 实测估算）","米",new double[]{1000,10000,42195,100000},MedalOutline.Shield,0,0,0,0,MedalPattern.Track,0,0,0),
                S(9,1,"mouse.sonic_apm","手速破音障","键盘冒烟、鼠标起飞，操作速率突破音障。","历史峰值 APM（每分钟击键 + 点击）"," APM",new double[]{120,200,300,400},MedalOutline.HarmonicStar,16,0,.07,0,MedalPattern.Shock,0,0,0),
                S(10,1,"flow.time_chamber","精神时光屋","外界已过半日，屏幕前的你仍沉浸在心流之中。","单次无中断深度专注最长时长","分钟",new double[]{45,90,180,300},MedalOutline.Superellipse,0,2.8,0,0,MedalPattern.Hypotrochoid,7,4,3),
                S(11,0,"flow.time_lord","时间管理大师","每一秒有效输入，都在为你的作品添砖加瓦。","全历史累计有效使用总时长","小时",new double[]{50,200,1000,3000},MedalOutline.Polygon,12,.06,0,0,MedalPattern.DialTicks,60,5,0),
                S(12,1,"flow.perpetual","全勤永动机","无论风雨寒暑，键盘与鼠标每天都在等你唤醒。","历史最长连续活跃打卡天数","天",new double[]{7,30,100,365},MedalOutline.HarmonicStar,10,0,.06,.03,MedalPattern.Rhodonea,5,1,0),
                S(13,1,"flow.deep_diver","深海潜行者","拒绝碎片化切换，把整块时间留给真正的思考。","累计完成 ≥45 分钟深度专注段次数","次",new double[]{5,30,100,300},MedalOutline.Shield,0,0,0,0,MedalPattern.Depth,0,0,0),
                S(14,2,"rhythm.cultivator","修仙渡劫者","万籁俱寂的凌晨两点，唯有你的屏幕还亮着微光。","02:00–05:00 高频输入天数（区间击键 + 点击 ≥120）","天",new double[]{3,15,50,100},MedalOutline.HarmonicStar,8,0,.09,0,MedalPattern.Stars,12,0,0),
                S(15,2,"rhythm.early_bird","闻鸡起舞","清晨的第一缕阳光，与你的第一行输入同时抵达。","06:00–08:00 开启活跃的天数（当日首次输入时段）","天",new double[]{5,20,60,150},MedalOutline.HarmonicStar,12,0,.08,0,MedalPattern.Dawn,0,0,0),
                S(16,2,"rhythm.weekend","周末加班狂","别人周末在逛街，你在键盘上攻城略地。","周六 / 周日单日有效活跃 ≥6 小时天数","天",new double[]{4,16,50,100},MedalOutline.Polygon,6,.10,0,0,MedalPattern.DialTicks,14,2,0),
                S(17,3,"rime.collector","字海拾贝","从常用基石到千字文，亲手点亮属于你的汉字星图。","汉字成就墙累计点亮不同汉字数","字",new double[]{500,1500,2500,3500},MedalOutline.Superellipse,0,3.6,0,0,MedalPattern.Rhodonea,6,1,0),
                S(18,3,"rime.rare_hunter","生僻字猎人","专挑字典角落里的冷僻字下手，仓颉看了都点头。","点亮第四卷（3500 字外）珍稀汉字数","字",new double[]{10,50,150,300},MedalOutline.Polygon,8,.05,0,0,MedalPattern.Hypotrochoid,6,2,1),
                S(19,1,"rime.one_shot","一发入魂","脑手合一，候选词永远排在第一位，行云流水。","单日上屏 ≥500 字且首选率 ≥95% 的天数（完整候选样本）","天",new double[]{3,15,50,100},MedalOutline.HarmonicStar,8,0,.07,.03,MedalPattern.ConcentricWave,3,0,0),
                S(20,2,"easter.new_year","赛博跨年","烟花在窗外绽放，你在零点钟声里敲下新年第一击。","12 月 31 日 23:55 至 1 月 1 日 00:05 存在精确输入记录","",new double[0],MedalOutline.HarmonicStar,16,0,.10,.04,MedalPattern.Fireworks,0,0,0),
                S(21,3,"easter.ambidextrous","左右互搏","右手无名指突然觉醒，右键点击居然反超了左键！","存在某日总点击 ≥500 且右键次数 > 左键次数","",new double[0],MedalOutline.Polygon,8,.12,0,0,MedalPattern.YinYang,0,0,0),
                S(22,3,"easter.one_finger","一指禅宗师","键盘彻底放假，仅凭一只鼠标就操控了整片江山。","存在某日鼠标点击 ≥1000 且键盘击键 ≤20","",new double[0],MedalOutline.Superellipse,0,2.2,0,0,MedalPattern.ConcentricWave,5,0,0),
                S(23,1,"easter.symmetry","强迫症的胜利","宇宙的尽头是整整齐齐，连敲键盘都能凑出神秘数字。","任意单日击键或点击为正整万，或 ≥1000 的回文数","",new double[0],MedalOutline.Polygon,6,.04,0,0,MedalPattern.Fractal,0,0,0),
                // ---- v3.5 扩容：索引 24–47 只追加，不改动上方 24 枚的 ID、索引与阈值 ----
                S(24,0,"vol.hold_hours","百炼成钢","每一次稳稳按住，都在键帽上淬出一层钢火。","累计至少一键被按住的时长（区间并集，不重复计）","小时",new double[]{5,30,100,300},MedalOutline.Shield,0,0,0,0,MedalPattern.Lissajous,3,2,0),
                S(25,0,"vol.combo","双键交响","左手修饰、右手主键，快捷键弹成了二重奏。","累计触发全部组合快捷键次数","次",new double[]{1000,10000,50000,200000},MedalOutline.Polygon,8,.10,0,0,MedalPattern.DoubleRing,0,0,0),
                S(26,0,"vol.rime_words","万词奔腾","字句如江河奔涌，一路从候选框流进文档。","Rime 全历史累计上屏字数（不含换行）","字",new double[]{10000,100000,500000,1000000},MedalOutline.Superellipse,0,3.0,0,0,MedalPattern.ConcentricWave,6,0,0),
                S(27,0,"vol.wheel_day","滚轮巡航","一天之内刷完整座知识库，滚轮转出了巡航速度。","历史最高单日滚轮格数","格",new double[]{2000,5000,10000,20000},MedalOutline.HarmonicStar,10,0,.07,.02,MedalPattern.Spiral,3,0,0),
                S(28,0,"vol.dual_day","键鼠双修","键盘与鼠标同日开工，左右开弓双线并进。","单日击键 ≥8000 且点击 ≥2000 的天数","天",new double[]{3,15,50,150},MedalOutline.Polygon,6,.14,0,0,MedalPattern.Lissajous,1,2,0),
                S(29,0,"vol.active_days","全年不辍","不必天天连胜，但每一个出勤日都算数。","累计有输入或有效时长的活跃天数（含月归档天数）","天",new double[]{30,100,365,1000},MedalOutline.HarmonicStar,12,0,.05,.03,MedalPattern.DialTicks,52,4,0),
                S(30,1,"flow.deep_day","心流深潜","整整一天都在深水区，专注时长一路下潜。","单日深度专注段累计时长最高值","分钟",new double[]{60,120,240,360},MedalOutline.Superellipse,0,2.6,0,0,MedalPattern.Depth,0,0,0),
                S(31,1,"flow.burst_cpm","疾风骤雨","灵感爆发的那一分钟，字符像暴雨一样落下。","Rime 任意 60 秒窗口内最高上屏字数"," 字/分",new double[]{60,100,150,200},MedalOutline.HarmonicStar,14,0,.09,0,MedalPattern.Shock,0,0,0),
                S(32,1,"flow.steady","稳如磐石","不靠一时爆发，靠的是每天都稳定输出。","最长连续高效日（有效 ≥1 小时且每分钟输入 ≥40）","天",new double[]{3,7,21,60},MedalOutline.Polygon,6,.03,0,0,MedalPattern.Grid,0,0,0),
                S(33,1,"flow.fragments","碎片炼金","零碎时间也能炼成金，短段专注、绝不摸鱼。","单日 ≥6 段 10–40 分钟活跃段且空闲占比 ≤30% 的天数","天",new double[]{3,15,50,120},MedalOutline.Polygon,10,.08,0,0,MedalPattern.Stars,0,0,0),
                S(34,1,"flow.long_run","长文狂热","一段长文一气呵成，上屏的节奏从不停顿。","Rime 连续上屏（相邻间隔 ≤60 秒）单段最高字数","字",new double[]{200,500,1000,3000},MedalOutline.Shield,0,0,0,0,MedalPattern.Lissajous,5,4,0),
                S(35,1,"flow.golden_hour","黄金一小时","这一小时里，每一分钟都被输入填满。","单个整点小时内击键 + 点击最高值","次",new double[]{3000,6000,9000,12000},MedalOutline.HarmonicStar,8,0,.06,.04,MedalPattern.Clock,12,0,0),
                S(36,2,"rhythm.midnight","子夜钟声","钟声敲响十二下，你仍在屏幕前跨过零点。","23:30–00:30 活跃段覆盖 ≥45 分钟的夜晚数","夜",new double[]{3,15,50,120},MedalOutline.Superellipse,0,2.4,0,0,MedalPattern.Stars,0,0,0),
                S(37,2,"rhythm.noon","午间不休","别人在午睡，你在午间把待办清空。","12:00–13:30 活跃段累计时长","小时",new double[]{5,25,80,200},MedalOutline.Polygon,12,.07,0,0,MedalPattern.Dawn,0,0,0),
                S(38,2,"rhythm.dusk","黄昏余晖","夕阳落进窗台，键盘声还在晚霞里回响。","17:00–19:00 击键 + 点击 ≥2000 的天数","天",new double[]{5,20,60,150},MedalOutline.HarmonicStar,9,0,.08,0,MedalPattern.ConcentricWave,4,0,0),
                S(39,2,"rhythm.all_day","全天候制霸","从晨光到深夜，一天里的大半个钟面都被你点亮。","单日出现输入的不同整点小时数最高值","小时",new double[]{12,15,18,21},MedalOutline.Polygon,12,.05,0,0,MedalPattern.Clock,24,0,0),
                S(40,2,"rhythm.monday","周一克星","周一综合征？不存在的，开周第一天就火力全开。","周一有效 ≥1 小时且高于前 7 天日均有效时长的次数","天",new double[]{3,10,30,80},MedalOutline.Shield,0,0,0,0,MedalPattern.Speed,0,0,0),
                S(41,2,"rhythm.festival","岁时坚守","万家团圆的节日里，你依旧守着自己的那片键盘。","法定节日当天（不含调休）有效 ≥30 分钟的天数","天",new double[]{1,5,15,40},MedalOutline.HarmonicStar,16,0,.06,.03,MedalPattern.Fireworks,0,0,0),
                S(42,2,"rhythm.nine_am","早九冲锋","九点整准时发车，第一个小时就冲到满速。","09:00–10:00 击键 + 点击 ≥1500 的天数","天",new double[]{5,20,60,150},MedalOutline.Polygon,9,.09,0,0,MedalPattern.Clock,12,0,0),
                S(43,2,"rhythm.night_reader","夜读书生","夜深人静时提笔，一盏灯照着满屏文字。","22:00–24:00 Rime 上屏 ≥300 字的天数","天",new double[]{3,15,50,120},MedalOutline.Superellipse,0,3.2,0,0,MedalPattern.Stars,0,0,0),
                S(44,3,"gear.piano","全键钢琴家","从 Esc 到小键盘，整张键盘被你弹成了钢琴。","单日触发的不同物理键位数最高值","键",new double[]{40,60,80,100},MedalOutline.Polygon,8,.06,0,0,MedalPattern.PianoKeys,36,0,0),
                S(45,3,"gear.side_buttons","侧键玩家","前进后退一指搞定，中键与侧键才是隐藏主力。","累计鼠标中键 + 侧键点击次数","次",new double[]{500,5000,20000,60000},MedalOutline.Superellipse,0,2.0,0,0,MedalPattern.Hypotrochoid,5,2,1),
                S(46,3,"gear.balance","双持平衡","左键右键雨露均沾，双手持械讲究平衡。","单日点击 ≥300 时 较少键 / 较多键 的最高百分比","%",new double[]{20,35,50,70},MedalOutline.HarmonicStar,6,0,.08,.02,MedalPattern.YinYang,0,0,0),
                S(47,3,"gear.explorer","秘境探索者","每个页面、每个主题、每份导出，都是一处待发现的秘境。","探索过的面板功能数（8 个页面 / 勋章馆 / 汉字墙 / 换主题 / 导出）","项",new double[]{3,6,9,12},MedalOutline.Polygon,8,.10,0,0,MedalPattern.Hypotrochoid,8,3,2)
            };
        }
    }

    internal sealed class MedalAchievement
    {
        internal readonly ProceduralMedalSpec Spec;
        internal readonly MedalTier Tier;
        internal readonly double Value, Progress;
        internal readonly DateTime?[] Dates;
        internal readonly string ValueLabel, Detail, Evidence;
        internal DateTime? LatestDate { get { for (int i = 3; i >= 0; i--) if (Dates[i].HasValue) return Dates[i]; return null; } }
        internal bool NearPromotion { get { return !Spec.IsEgg && Tier < MedalTier.Diamond && Progress >= .8; } }

        internal MedalAchievement(ProceduralMedalSpec spec, double value, DateTime?[] dates, string evidence)
        {
            Spec = spec; Value = value; Dates = (DateTime?[])dates.Clone(); Evidence = evidence ?? "";
            int tier = 0;
            if (spec.IsEgg) tier = value > 0 ? (int)spec.EggTier : 0;
            else for (int i = 0; i < 4; i++) if (value >= spec.Thresholds[i]) tier = i + 1;
            Tier = (MedalTier)tier;
            Progress = spec.IsEgg ? (tier > 0 ? 1 : 0) : tier == 4 ? 1 : Math.Max(0, Math.Min(1, value / spec.Thresholds[tier]));
            ValueLabel = spec.IsEgg ? (tier > 0 ? "已发现" : "等待发现") : spec.Unit == "米"
                ? (value / 1000).ToString("0.###", CultureInfo.InvariantCulture) + " km"
                : value.ToString("#,0.##", CultureInfo.InvariantCulture) + spec.Unit;
            Detail = spec.Name + " · " + MedalCatalog.TierNames[tier] + "\n" + spec.Flavor + "\n" + spec.Condition + "\n当前 " + ValueLabel;
            for (int i = 1; i <= 4; i++) Detail += "\n" + MedalCatalog.TierNames[i] + " · " + spec.TargetLabel(i) + " · " + DateLabel(i);
            if (Evidence.Length > 0) Detail += "\n" + Evidence;
        }
        internal string DateLabel(int tier)
        {
            if (Spec.IsEgg && tier != (int)Spec.EggTier) return "一次性勋章";
            return Dates[tier - 1].HasValue ? Dates[tier - 1].Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : (int)Tier >= tier ? "已达成 · 日期缺失" : "尚未达成";
        }
    }

    internal sealed class MedalHallSnapshot
    {
        internal readonly MedalAchievement[] Entries, Recent;
        internal readonly int Unlocked, Stars;
        internal readonly DateTime EvaluatedAt;
        internal MedalHallSnapshot(MedalAchievement[] entries, DateTime at)
        {
            Entries = entries; EvaluatedAt = at;
            List<MedalAchievement> recent = new List<MedalAchievement>();
            foreach (MedalAchievement entry in entries)
            {
                if (entry.Tier == MedalTier.Iron) continue;
                Unlocked++; Stars += (int)entry.Tier;
                if (entry.LatestDate.HasValue) recent.Add(entry);
            }
            recent.Sort(delegate(MedalAchievement a, MedalAchievement b) {
                int c = b.LatestDate.Value.CompareTo(a.LatestDate.Value); return c != 0 ? c : a.Spec.Index.CompareTo(b.Spec.Index); });
            if (recent.Count > 3) recent.RemoveRange(3, recent.Count - 3);
            Recent = recent.ToArray();
        }
        internal MedalAchievement[] Select(int cabinet, MedalFilter filter)
        {
            List<MedalAchievement> result = new List<MedalAchievement>();
            foreach (MedalAchievement entry in Entries)
            {
                if (cabinet >= 0 && entry.Spec.Cabinet != cabinet) continue;
                if (filter == MedalFilter.Unlocked && entry.Tier == MedalTier.Iron) continue;
                if (filter == MedalFilter.Locked && entry.Tier != MedalTier.Iron) continue;
                if (filter == MedalFilter.NearPromotion && !entry.NearPromotion) continue;
                result.Add(entry);
            }
            return result.ToArray();
        }
    }
}
