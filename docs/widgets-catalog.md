# Widgets 全量资产与数据契约台账

> Wave 1 后台账：`WidgetRegistry` 静态显式注册，共 **82 个模块**。模块以 `OwnerPage` 归入一个页面；`AllowedPages` 是复用范围，不重复计数。变体表列出已落地实现，后附 Wave 1 优先级完成状态。

## 页面分布与口径

| 页面 | OwnerPage 模块数 | 补充 |
|---|---:|---|
| 总览 | 10 | 另有 5 个其他页模块通过 `AllowedPages` 可复用，总览编辑器可用 15 个 |
| 趋势 | 9 | — |
| 时段分布 | 9 | `PageId.Hourly`，稳定 pageId=`hourly` |
| 按键排行 | 14 | — |
| 应用统计 | 8 | — |
| 使用洞察 | 8 | — |
| 字符内容 | 9 | — |
| 日报 | 6 | — |
| 点击热区 | 9 | 稳定 pageId=`heat` |
| **合计** | **82** | 模块归属互斥；可复用模块另计为可用性，不计入合计 |

## 数据契约索引

各行“输入”列引用以下强类型数据字段；省略字段即表示该模块不读取该字段。统计范围均来自 `WidgetContext.Scope`，按日期读取 `StatsData.History[yyyy-MM-dd]`。能力门控表达“按应用精确过滤所需能力”，`GlobalOnly=是` 的模块不参加应用门控。

| 代号 | 精确输入字段 |
|---|---|
| `O-KPI` | 范围 `DayRecord.Keys`、`Clicks`、`Wheel`、`MoveMeters`、`ActiveSeconds`、`Sessions`、`PeakApm`；总览全局实时卡另读 `WidgetLiveSnapshot.Keys/Clicks/Wheel/Meters/ActiveSeconds/Sessions/KeysPerMinute/Apm`。单应用实时速率由已过滤范围总量计算，不冒用全局实时值。 |
| `O-keys` | `DayRecord.KeyCounts[VK,count]`、`Left/Right/Middle/XButtons`；单应用排行可用 `AppProfileSnapshot.Keys(Vk,Count)`。 |
| `O-insight` | `O-keys` 的按键频次，另读 `DayRecord.HourKeys[24]` 与范围活跃日数。 |
| `T-series` | `DayRecord.Keys/Clicks/Wheel/PeakApm` 的逐日值；今日模式读取 `DayRecord.HourKeys/HourClicks/ActiveHours[24]`，单应用小时值读取 `AppProfileSnapshot.Hours(Keys,Clicks,ActiveSeconds)`。对比期从同一 `StatsData.History` 的相邻日期读取。 |
| `H-hour` | `DayRecord.HourKeys/HourClicks/ActiveHours[24]`、汇总 `Keys/Clicks/ActiveSeconds`；单应用数据读取 `AppProfileSnapshot.Hours/DatedHours(Date,Hour,Keys,Clicks,ActiveSeconds)` 和 `Totals`。 |
| `K-detail` | `DayRecord.KeyCounts`、`ComboCounts`、`Holds[VK](Count,TotalMs,MaxMs)`、`PhysicalKeys[ScanCode,count]`、`HoldBuckets[8]`、`HoldCount/HoldTotalMs/HoldMaxMs/HoldActiveSeconds/ActiveSeconds`；单应用按键排行读 `AppProfileSnapshot.Keys`。 |
| `HW-profile` | `StatsData.Keyboards`: `DisplayName/Pending/Keys[]/Rated`；`StatsData.Mice`: `DisplayName/Pending/Left/Right/TotalClicks/RatedLeft/RatedRight`。磨损比例和最重单键现由 `PeripheralSnapshot` 一次投影。 |
| `I-focus` | 日期记录 `ActiveSeconds/IdleSeconds/Sessions(Start,End,Seconds,PeakApm,ProcessPath,ProcessName,WindowTitle)/IdlePeriods/AppSwitches`；`InsightsAnalysis` 调用心流分析与分类服务生成分段、评分、最长专注和细节日快照。 |
| `C-rime` | `WidgetContext.Rime`（缺省按需加载 `RimeLogStats`），按范围和应用键调用 `Slice`。切片字段包括 `Chars/Commits/TextChars/TextCommits/ActiveDays/CharCounts/PhraseCounts/HourChars/HourCommits/WordLen/Composition/CandidateKnown/CandidateFirst/CandidatePaged/CodeSamples/CodeLengthTotal/CodeHanziTotal/Apps/Recent`。 |
| `D-day` | `DayRecord.Date/Keys/Clicks/Wheel/MoveMeters/ActiveSeconds/IdleSeconds/Sessions/IdlePeriods/KeyCounts/Apps`；区间模式用 `StatsRange.Totals`，应用明细读取 `AppUsage(ProcessPath,Title,Keys,Clicks,Wheel,ActiveSeconds,KeyGroups)`。 |
| `HM-click` | `DayRecord.ClickCells/ClickCellsV1`；按应用查询可读 `AppProfileSnapshot.Heat(Channel,CellX,CellY,Count)`；屏幕范围来自 `DisplayLayout.GetMonitors()`。矩阵、区域和采样格投影由 `HeatMatrix` 提供。 |
| `A-app` | `DayRecord.Apps` 中 `AppUsage(ProcessPath,Title,Keys,Clicks,Wheel,ActiveSeconds,KeyGroups)`、精确 VK 投影 `DayRecord.AppInputGroups[ProcessPath][6]`，以及 `AppObservedSeconds/AppSwitches`；`AppCategoryService.Resolve(ProcessPath,Title)` 供分类使用；应用画像可读 `AppProfileSnapshot.Totals/Windows`。 |

## 注册模块明细

跨页复用模块仍列在其唯一归属页；“允许跨度”不含默认跨度重复以外的隐藏尺寸，准确对应 `SupportedSpans`。变体写作 `标识（中文显示名）`，最小跨度是 UI 选择器展示的推荐提示。

### 总览（10）

| ModuleId / 中文名 | 默认 / 允许跨度 | 能力门控（RequiredCapabilities / GlobalOnly） | 输入 | 现有变体 | 架构状态与优先扩展方向 |
|---|---|---|---|---|---|
| `overview.kpi.keys` / 击键 | 3×1 / 3×1、4×1、6×1、4×2、6×2 | AppTotals / 否 | O-KPI：`Keys`、实时 `Keys/KeysPerMinute` | sparkline（趋势微图）、minimal（极简数值） | 已共享总览模型；建议微型仪表或同比徽标。 |
| `overview.kpi.clicks` / 点击 | 3×1 / 3×1、4×1、6×1、4×2、6×2 | AppTotals / 否 | O-KPI：`Clicks`、实时 `Clicks` | sparkline、minimal | 已共享总览模型；建议微型仪表或同比徽标。 |
| `overview.kpi.wheel` / 滚轮 | 3×1 / 3×1、4×1、6×1、4×2、6×2 | AppTotals / 否 | O-KPI：`Wheel`、实时 `Wheel` | sparkline、minimal | 已共享总览模型；建议微型仪表或同比徽标。 |
| `overview.kpi.distance` / 鼠标路程 | 3×1 / 3×1、4×1、6×1、4×2、6×2 | AppTotals / 否 | O-KPI：`MoveMeters`、实时 `Meters` | sparkline、minimal | 已共享总览模型；建议面积微图或目标进度环。 |
| `overview.kpi.active` / 有效使用时长 | 3×1 / 3×1、4×1、6×1、4×2、6×2 | AppTotals / 否 | O-KPI：`ActiveSeconds`、实时 `ActiveSeconds` | sparkline、minimal | 已共享总览模型；建议活跃/空闲比例环。 |
| `overview.kpi.sessions` / 连续使用段 | 3×1 / 3×1、4×1、6×1、4×2、6×2 | AppTotals / 否 | O-KPI：`Sessions`、实时 `Sessions` | sparkline、minimal | 已共享总览模型；建议微型频次直方图。 |
| `overview.kpi.key_rate` / 击键速率 | 3×1 / 3×1、4×1、6×1、4×2、6×2 | AppTotals / 否 | O-KPI：实时 `KeysPerMinute`；单应用以范围 `Keys/ActiveSeconds` 计算 | sparkline、minimal | 已共享总览模型；建议速率仪表（仅在 4×2 展示）。 |
| `overview.kpi.apm` / 操作速率 | 3×1 / 3×1、4×1、6×1、4×2、6×2 | AppTotals / 否 | O-KPI：实时 `Apm`；单应用以范围 `Keys+Clicks/ActiveSeconds` 计算 | sparkline、minimal | 已共享总览模型；建议速率仪表或峰值徽标。 |
| `overview.distribution_ring` / 按键分布 | 6×3 / 6×3、6×2、3×2、12×2、12×3 | KeyDetail / 否 | O-keys：`KeyCounts` 或 `Left/Right/Middle/XButtons` | ring（环形图）、bars（条形图）、treemap（矩形树图） | 聚合留在 `OverviewWidgetModel`；渲染分离。已有覆盖较全，优先补气泡分布以比较长尾。 |
| `overview.insight_bar` / 区间洞察 | 12×1 / 12×1、12×2 | KeyDetail\|Hourly / 否 | O-insight：按键分布、`HourKeys`、活跃日数 | inline（单行摘要） | `InsightText` 在模型生成；建议增加 12×2 的迷你峰值时段面积图。 |

### 趋势（9）

| ModuleId / 中文名 | 默认 / 允许跨度 | 能力门控 | 输入 | 现有变体 | 架构状态与优先扩展方向 |
|---|---|---|---|---|---|
| `trends.period_summary` / 区间摘要 | 12×1 / 12×1、12×2 | AppTotals / 否 | T-series：所选指标总量、均值、峰值、上期对比、活跃点 | strip（横向摘要） | 已由 `TrendMetricProjection` 供数；建议 12×2 增长率火花线。 |
| `trends.metric_selector_chart` / 趋势曲线 | 8×3 / 8×3、8×4、12×3、6×2、3×2 | AppTotals / 否 | T-series：序列值、标签、时间戳和对比期 | line（折线图）、impulse（脉冲柱图）、cumulative（累计曲线） | 模型缓存强类型逐指标投影；渲染器只选图形。建议滚动均线/区间带。 |
| `trends.detail_list` / 逐时明细 | 4×3 / 4×3、4×2 | AppTotals / 否 | T-series：逐日/逐时数值和标签 | list（排行列表） | 页面模型供序列；排序/分页为列表展示逻辑。建议日历紧凑热力条。 |
| `trends.rhythm_profile` / 节奏 | 6×2 / 6×2、6×1、12×2 | AppTotals / 否 | T-series：小时序列或星期维度的逐日记录 | weekday（星期节奏） | 聚合逻辑主要在模型；建议雷达/周内面积对照。 |
| `trends.insight_notes` / 区间洞察 | 6×2 / 6×2、6×1、12×2 | AppTotals / 否 | T-series：逐日值、范围边界与时间标签 | list（排行列表） | 洞察值部分在视图构建期派生；建议把洞察条目提至 Snapshot，再补异常点散点图。 |
| `trends.kpi.total` / 周期总量 | 3×1 / 3×1、3×2 | AppTotals / 否 | T-series：击键序列 `Keys` | value（数值卡） | 与主趋势投影共用缓存；建议趋势火花线。 |
| `trends.kpi.daily_avg` / 日均均值 | 3×1 / 3×1、3×2 | AppTotals / 否 | T-series：击键序列的有限值均值 | value | 与主趋势投影共用缓存；建议均值基线徽标。 |
| `trends.kpi.peak_day` / 峰值日 | 3×1 / 3×1、3×2 | AppTotals / 否 | T-series：击键峰值及对应日期/小时 | value | 峰值索引已在投影构建；建议峰值对比标记。 |
| `trends.kpi.growth` / 环比变化 | 3×1 / 3×1、3×2 | AppTotals / 否 | T-series：当前总量和前一等长区间总量 | value | 增长率已在投影构建；建议正负趋势箭头/微型仪表。 |

### 时段分布（9）

| ModuleId / 中文名 | 默认 / 允许跨度 | 能力门控 | 输入 | 现有变体 | 架构状态与优先扩展方向 |
|---|---|---|---|---|---|
| `hourly.summary_strip` / 小时摘要 | 12×1 / 12×1、12×2 | Hourly / 否 | H-hour：`Keys/Clicks/ActiveSeconds`、逐小时峰值和活跃时段 | strip（横向摘要） | `HourlyWidgetModel` 持有范围聚合；摘要有少量派生计算。建议小时强度微型面积带。 |
| `hourly.distribution_chart` / 24 小时柱状 | 8×3 / 8×3、8×4、12×3、6×2、3×2 | Hourly / 否 | H-hour：逐小时 `HourKeys/HourClicks/ActiveHours`，单应用 `DatedHours` | columns（分时柱图）、area（面积曲线）、polar（极坐标图）、matrix（星期×小时热力矩阵） | `HourlyWidgetModel.WeekdayHourMatrix[7,24]` 固化击键/点击/活跃分钟、三通道峰值和当天星期行；日期未知的单应用跨日桶不猜测归属。 |
| `hourly.hour_detail` / 小时详情 | 4×3 / 4×3、4×2 | Hourly / 否 | H-hour：选中小时的击键、点击、活跃分钟 | ring（环形图） | 快照/选中态分离；建议分通道堆叠条或小时仪表。 |
| `hourly.top_hours` / Top 小时 | 6×2 / 6×2、6×1、12×2 | Hourly / 否 | H-hour：按当前指标排序的 24 个小时值 | list（排行列表） | 排序主要属于视图投影；建议 24 小时玫瑰图。 |
| `hourly.peak_windows` / 黄金时段 | 6×2 / 6×2、6×1、12×2 | Hourly / 否 | H-hour：`ActiveHours/HourKeys` 的高峰区间 | strip（横向摘要） | 聚合由页面模型供给；建议峰值时段甘特带。 |
| `hourly.kpi.peak_hour` / 黄金高峰 | 3×1 / 3×1、3×2 | Hourly / 否 | H-hour：`HourKeys[24]` 峰值索引和值 | value（数值卡） | 目前工厂从模型数组取峰值；可收敛为 Snapshot 字段，再加迷你仪表。 |
| `hourly.kpi.active_hours` / 活跃小时 | 3×1 / 3×1、3×2 | Hourly / 否 | H-hour：逐小时 `HourKeys` 非零个数 | value | 统计在工厂层，建议迁到投影并加小型进度环。 |
| `hourly.kpi.night_ratio` / 夜间占比 | 3×1 / 3×1、3×2 | Hourly / 否 | H-hour：`HourKeys`，窗口 22:00–06:00 | value | 比例统计在工厂层；建议夜间/白天双段条。 |
| `hourly.kpi.offpeak_hour` / 低谷时段 | 3×1 / 3×1、3×2 | Hourly / 否 | H-hour：`HourKeys` 中最小正值小时 | value | 极值统计在工厂层；建议谷值标注微图。 |

### 按键排行（14）

| ModuleId / 中文名 | 默认 / 允许跨度 | 能力门控 | 输入 | 现有变体 | 架构状态与优先扩展方向 |
|---|---|---|---|---|---|
| `keys.top5_bars` / 最常按键 | 6×3 / 6×3、6×2、12×2、12×3 | KeyDetail / 否；允许总览 | O-keys：`KeyCounts` 或单应用 `AppProfileSnapshot.Keys` | bars（条形图）、keycaps（键帽矩阵）、list（排行列表） | 共用总览按键排名模型；建议键位组 100% 堆叠对照。 |
| `keys.summary_strip` / 按键摘要 | 12×1 / 12×1、12×2 | KeyDetail / 否 | K-detail：总击键、独立键、按住次数/时长、最长按住 | strip（横向摘要） | `KeysAggregate` 已聚合；摘要值仍由工厂拼装。建议加入按住时长分布迷你条。 |
| `keys.ranking_list` / 按键排行 | 8×5 / 8×5、8×4、12×5、6×2、3×2 | KeyDetail / 否；允许总览 | K-detail：`KeyCounts/Holds`，单应用 `AppProfileSnapshot.Keys` | bars（条形图）、keycaps（键帽矩阵）、list（排行列表） | 聚合模型分离，排名/分页视图投影尚在渲染端。建议键位组占比堆叠视图。 |
| `keys.combo_list` / 组合键 Top 10 | 7×5 / 7×5、7×4、12×5、6×2、3×2 | KeyDetail / 否 | K-detail：`ComboCounts[组合键,count]` | list（排行列表） | 组合统计由聚合模型给出；建议组合键网络图或树图。 |
| `keys.hold_chart` / 按住时长 | 4×5 / 4×5、5×5、12×5 | KeyDetail / 否 | K-detail：`HoldBuckets[8]`、`HoldCount/TotalMs/MaxMs` | histogram（时长直方图） | 聚合已在 `KeysAggregate`；建议分键位组箱线图/分位带。 |
| `keys.keyboard_heatmap` / 全键热力 | 8×5 / 8×5、8×4、12×5 | KeyDetail / 否 | K-detail：`PhysicalKeys[ScanCode,count]` | heatmap（键位热力图） | 扫描码聚合与键盘图层分开；建议当前/个人基线差值图。 |
| `keys.key_group_mix` / 键位构成 | 4×5 / 4×5、4×4、12×5 | KeyDetail / 否 | K-detail：`KeyCounts` 映射六类语义组 | mix（分组构成） | 组间映射有模型基础，视图做比例转换；建议 100% 堆叠条。 |
| `hardware.peripheral_wear` / 设备磨损 | 8×6 / 8×6、8×5、12×6、6×2 | None / 是；允许总览 | HW-profile：设备累计计数、额定寿命、最重键 | wear（设备磨损） | 已由 `PeripheralSnapshot` 投影行、比率与极值；建议多设备磨损仪表板。 |
| `hardware.health_summary` / 健康摘要 | 4×3 / 4×3、4×2 | None / 是 | HW-profile：设备类别计数、Pending 计数、最高磨损名/比例 | summary（健康摘要） | 共享 `PeripheralSnapshot`；建议健康阈值灯号与小型仪表。 |
| `hardware.health_notes` / 估算说明 | 4×3 / 4×3、4×2 | None / 是 | 固定说明文本；无统计字段 | notes（说明卡） | 纯展示，无统计耦合；建议增加额定次数编辑入口而非图形变体。 |
| `keys.kpi.total` / 总击键 | 3×1 / 3×1、3×2 | AppTotals / 否 | K-detail：聚合 `KeyCounts` 总量与不同 VK 数 | value（数值卡） | 来自 `KeysAggregate`；简单求和在工厂层。建议微型频次 sparkline。 |
| `keys.kpi.top_key` / 最高频按键 | 3×1 / 3×1、3×2 | KeyDetail / 否 | K-detail：最高频 `KeyCounts[VK,count]` | value | 排名在工厂层；建议峰值按键徽标/占比环。 |
| `keys.kpi.avg_hold` / 平均按住 | 3×1 / 3×1、3×2 | KeyDetail / 否 | K-detail：`HoldTotalMs/HoldCount` | value | 均值在工厂层；建议分位数范围徽标。 |
| `keys.kpi.combo_ratio` / 组合键占比 | 3×1 / 3×1、3×2 | KeyDetail / 否 | K-detail：`ComboCounts` 总量与 `KeyCounts` 总量 | value | 比例在工厂层；建议紧凑构成环。 |

### 应用统计（8）

| ModuleId / 中文名 | 默认 / 允许跨度 | 能力门控 | 输入 | 现有变体 | 架构状态与优先扩展方向 |
|---|---|---|---|---|---|
| `apps.summary_strip` / 归因概览 | 12×1 / 12×1、12×2 | AppTotals / 否 | A-app：观测/归因活跃秒数、应用数、切换数、总输入 | strip（横向摘要） | `AppSnapshot` 已聚合；建议加入归因覆盖率仪表。 |
| `apps.ranking_list` / 应用排行 | 8×5 / 8×5、8×4、12×5、12×4、6×2、3×2 | AppTotals / 否 | A-app：按应用/窗口汇总 `ActiveSeconds/Keys/Clicks/Wheel/KeyGroups` | list（排行列表）、treemap（应用矩形树图）、bubbles（图标气泡图） | `AppSnapshot` 缓存三种排序、时长/击键/点击份额与展示上限“其他”；面积和气泡仅按布局做几何投影，图标从 `AppIconCacheService` 读取。 |
| `apps.category_summary` / 时长构成 | 4×2 / 4×2、4×3、6×2、3×2 | AppTotals / 否 | A-app：`AppCategoryService` 分类及 `ActiveSeconds/Keys/Clicks/Wheel` | ring（环形图）、bars（条形图）、treemap（矩形树图） | `CategorySnapshot` 已完成归属汇总；建议分类 × 时段面积图。 |
| `apps.key_composition` / 应用 × 键位组 | 4×3 / 4×3、4×2、6×3、6×2 | AppTotals / 否 | A-app：精确 `AppInputGroups[ProcessPath][6]` VK 语义组与应用击键数 | stacked（堆叠构成）、matrix（应用×键位组矩阵） | `AppSnapshot.KeyMatrix` 缓存 Top 应用、六组原始计数和行归一比例；旧 `KeyGroups` 是游戏语义，不冒充办公指纹，缺失 VK 桶明确标记。 |
| `apps.kpi.count` / 活跃应用数 | 3×1 / 3×1、3×2 | AppTotals / 否 | A-app：`AppSnapshot.Apps.Count` | value（数值卡） | 计数可在模型快照输出；建议小型分布 sparkline。 |
| `apps.kpi.top_app` / 主力专注应用 | 3×1 / 3×1、3×2 | AppTotals / 否 | A-app：`Apps` 按 `Seconds` 最大项及 `Name` | value | 最高项选择在工厂；建议主应用占比仪表。 |
| `apps.kpi.focus_share` / 主力占比 | 3×1 / 3×1、3×2 | AppTotals / 否 | A-app：头部应用 `Seconds` / 归因总时长 | value | 占比可沉入 `AppSnapshot`；建议微型甜甜圈。 |
| `apps.kpi.switches` / 应用切换 | 3×1 / 3×1、3×2 | AppTotals / 否 | A-app：`DayRecord.AppSwitches` 或 `AppProfileSnapshot.Totals.Switches` | value | 切换汇总在模型；建议逐日 sparkline。 |

### 使用洞察（8）

| ModuleId / 中文名 | 默认 / 允许跨度 | 能力门控 | 输入 | 现有变体 | 架构状态与优先扩展方向 |
|---|---|---|---|---|---|
| `insights.summary_strip` / 心流摘要 | 12×1 / 12×1、12×2 | Focus / 否 | I-focus：活跃/空闲、深度/常规/碎片时长、最长专注、评分 | strip（横向摘要） | `InsightsAnalysis` 已生成强类型分析；活跃率在工厂层，建议活跃率环。 |
| `insights.focus_pulse` / 24 小时心流时间线 | 8×3 / 8×3、8×4、12×3 | Focus / 否；允许总览 | I-focus：细节日、`FlowReport` 分段和起止时间 | timeline（时间线） | 分段与细节投影已在 `InsightsAnalysis`；建议深度/常规带状时间图。 |
| `insights.focus_sessions` / 专注段排行 | 4×3 / 4×3、4×2 | Focus / 否 | I-focus：`FocusSegments(LengthMs,State,StartMs,EndMs)` | list（排行列表） | 排序已由分析结果供给；KPI 平均时长仍在工厂层。**优先**增加时段散点分布。 |
| `insights.year_calendar` / 作息矩阵 | 7×2 / 7×2、7×1、12×2 | Focus / 否 | I-focus：日期 × 小时活跃分钟矩阵 | matrix（日历矩阵） | 矩阵数据已有分析投影；建议日历热图强度/工作日分面。 |
| `insights.rhythm_profile` / 节奏摘要 | 5×2 / 5×2、5×1、12×2 | Focus / 否 | I-focus：心流分段、切换、峰值和活跃分布 | list（排行列表） | 主要统计由 `InsightsAnalysis` 计算；建议雷达图对比节奏维度。 |
| `insights.kpi.focus_time` / 深度专注 | 3×1 / 3×1、3×2 | Focus / 否 | I-focus：`DeepMs/NormalMs` | value（数值卡） | 使用分析模型；建议深度/常规堆叠微条。 |
| `insights.kpi.sessions` / 有效专注段 | 3×1 / 3×1、3×2 | Focus / 否 | I-focus：`FocusSegments.LengthMs` 的数量和平均值 | value | 平均值仍在工厂计算；建议中位数/分位数标记。 |
| `insights.kpi.flow_score` / 心流节律 | 3×1 / 3×1、3×2 | Focus / 否 | I-focus：`FocusScore` | value | 评分由分析模型计算；建议 3×2 半圆仪表。 |

### 字符内容（9）

| ModuleId / 中文名 | 默认 / 允许跨度 | 能力门控 | 输入 | 现有变体 | 架构状态与优先扩展方向 |
|---|---|---|---|---|---|
| `chars.input_summary` / 输入摘要 | 12×1 / 12×1、12×2 | Chars / 否 | C-rime：`Commits/Composition[0]/CodeSamples/AverageCodeLength/ActiveDays/PagedCandidateRate` | strip（横向摘要） | 六列复用 `MicroKpiCard` 主题文字色与等宽数字，侧重输入过程/码效，与四张产出 KPI 互补；平均码长按键/汉字，候选翻页率沿用非首选占已知候选样本的口径。 |
| `chars.char_cloud` / 高频字 | 7×5 / 7×5、7×4、12×5 | Chars / 否 | C-rime：`CharCounts` | cloud（词云） | 切片已聚合字符频次；大小/分页在视图层。建议字符频率矩形树图。 |
| `chars.word_ranking` / 高频词组 | 5×5 / 5×5、5×4、12×5 | Chars / 否 | C-rime：`PhraseCounts` | list（排行列表） | 词频在 `RimeSlice`；建议词长 × 频次气泡图。 |
| `chars.chart_board` / 字符图表 | 12×5 / 12×5、12×4 | Chars / 否 | C-rime：`Composition/HourChars/HourCommits/WordLen/Candidate*` | board（分析图板） | 原始聚合来自 Rime 切片，视图派生多个序列；建议候选效率桑基/漏斗图。 |
| `chars.privacy_card` / 数据来源与隐私 | 12×5 / 12×5、12×4 | None / 是 | C-rime：`Source/Missing/Truncated/Error/RecordLines/LastCommit` 等来源状态；不展示明文内容 | privacy（隐私说明） | 状态字段来自 `RimeLogStats`；UI 为展示逻辑。建议来源质量状态面板。 |
| `chars.kpi.total` / 上屏字数 | 3×1 / 3×1、3×2 | Chars / 否 | C-rime：`Chars/Commits` | value（数值卡） | 从切片读取；建议微型逐日面积线。 |
| `chars.kpi.avg_len` / 平均上屏长度 | 3×1 / 3×1、3×2 | Chars / 否 | C-rime：`Chars/Commits` | value | 比率在工厂层；建议分位数小徽标。 |
| `chars.kpi.distinct` / 去重汉字 | 3×1 / 3×1、3×2 | Chars / 否 | C-rime：`DistinctHan` | value | 从切片读取；建议累计 sparkline。 |
| `chars.kpi.first_rate` / 候选首选率 | 3×1 / 3×1、3×2 | Chars / 否 | C-rime：`CandidateFirst/CandidateKnown` | value | 比率在工厂层；建议紧凑进度环。 |

### 日报（6）

| ModuleId / 中文名 | 默认 / 允许跨度 | 能力门控 | 输入 | 现有变体 | 架构状态与优先扩展方向 |
|---|---|---|---|---|---|
| `daily.briefing_card` / 日报概览 | 12×2 / 12×2、12×1 | AppTotals / 否 | D-day：当日或区间 `Keys/Clicks/Wheel/MoveMeters/ActiveSeconds`、应用和会话 | hero（主视觉摘要） | `DailyWidgetModel` 提供范围/日记录；Hero 仍内含少量应用归并与摘要计算。建议日目标进度/仪表。 |
| `daily.timeline` / 会话时间线 | 7×2 / 7×2、7×1、12×2 | Focus / 否 | D-day：`Sessions/IdlePeriods(Start,End,Seconds)` | day（日内时间线） | 时间点绘制与范围数据分开；建议压缩日历迷你热图。 |
| `daily.period_trend` / 区间每日趋势 | 7×2 / 7×2、7×1、12×2 | AppTotals / 否 | D-day：时间范围内每日 `Keys` | line（折线图） | 序列由模型范围提供，图表绘制分离；建议面积曲线及均值带。 |
| `daily.app_list` / 应用排行 | 5×2 / 5×2、5×1、12×2 | AppTotals / 否 | D-day：预计算 `AppSnapshot` 的应用 `Name/Seconds/Keys/Clicks` 与比例 | list（排行列表）、treemap（应用矩形树图）、bubbles（图标气泡图） | 单日和周期统一复用排序、占比、Top 展示与“其他”缓存；切换图形不再调用视图期 `AggregateApps`。 |
| `daily.highlights_grid` / 当日高光 | 6×2 / 6×2、6×1、12×2 | AppTotals / 否 | D-day：范围/单日 totals、会话和应用汇总 | grid（空间网格） | 高光指标仍由视图从日模型提取；建议迷你仪表盘/峰值徽章。 |
| `daily.key_list` / 按键排行 | 6×2 / 6×2、6×1、12×2 | KeyDetail / 否 | D-day：`KeyCounts`（当日或 `StatsRange`） | list（排行列表） | 按键数据已在模型范围；排序分页留在视图。建议键位组条带。 |

### 点击热区（9）

| ModuleId / 中文名 | 默认 / 允许跨度 | 能力门控 | 输入 | 现有变体 | 架构状态与优先扩展方向 |
|---|---|---|---|---|---|
| `heatmap.summary_strip` / 热区摘要 | 12×1 / 12×1、12×2 | Heatmap / 否 | HM-click：总点击、显示器数、区域/单格极值、通道 | strip（横向摘要） | `HeatMatrix` 提供统计；摘要拼装在工厂。建议加入屏幕覆盖率微型热带。 |
| `heatmap.screen_canvas` / 点击位置 | 8×3 / 8×3、8×4、8×5、12×4 | Heatmap / 否 | HM-click：`ClickCells/ClickCellsV1`、屏幕边界与缩放 | grid（空间网格） | 空间归一和矩阵已在 `HeatMatrix`；建议等值线/热点气泡图。 |
| `heatmap.zone_stats` / 屏幕分区 | 4×3 / 4×3、4×4、4×5、12×4、6×2、3×2 | Heatmap / 否 | HM-click：`HeatMatrix.Values` 按三等分区域统计 | zones（区域九宫格） | 区域统计属于矩阵投影，尺寸自适应在视图。建议区域气泡分布。 |
| `heatmap.top_cells` / Top 采样格 | 6×2 / 6×2、6×1、12×1 | Heatmap / 否 | HM-click：采样格坐标、次数，按次数排序 | list（排行列表） | TopCells 投影在 `HeatMatrix`；分页展示在视图。建议二维气泡坐标图。 |
| `heatmap.channel_mix` / 通道构成 | 6×2 / 6×2、6×1、12×1 | Heatmap / 否 | HM-click：通道计数与采样摘要 | legend（通道构成） | 通道累加在 `HeatMatrix`，占比标签在视图。建议小型环图。 |
| `heatmap.kpi.clicks` / 总点击量 | 3×1 / 3×1、3×2 | Heatmap / 否 | HM-click：`HeatMatrix.Total/Cells` | value（数值卡） | 直接读取投影；建议日变化 sparkline。 |
| `heatmap.kpi.channel` / 主力点击通道 | 3×1 / 3×1、3×2 | Heatmap / 否 | HM-click：`Channels[5]` 最大值和总量 | value | 最大通道/占比在工厂层；建议微型比例条。 |
| `heatmap.kpi.top_zone` / 最热区域 | 3×1 / 3×1、3×2 | Heatmap / 否 | HM-click：九宫格 `Zones()[9]` 最大值 | value | 区域极值在工厂层；建议小型九宫格热度徽标。 |
| `heatmap.kpi.coverage` / 热区覆盖 | 3×1 / 3×1、3×2 | Heatmap / 否 | HM-click：`HeatMatrix.Cells` | value | 直接读取投影；建议覆盖率进度环。 |

## 变体展示契约与架构结论

- `WidgetDescriptor.SupportedVariants` 保留稳定序列化标识；`DefaultVariantId` 指向默认项；`Variants` 对每个标识提供中文 `DisplayName`、`Description` 和可用跨度中的 `RecommendedMinSpan`。
- 变体标识统一为小写 kebab-case，单模块内无重复；默认项必须属于支持列表。静态显式注册、委托渲染，不使用程序集扫描或运行时反射，维持 NativeAOT/Trim 兼容路径。
- `IWidgetVariantRenderer` 接收已解析变体的 `WidgetContext` 并返回 `WidgetView`。新 renderer 应只从上下文的强类型页面模型读取数据并渲染 UI；复杂范围聚合/排序投影属于 `Snapshot` / `WidgetPageModel`。现有注册项由编译期委托适配器过渡，原有工厂仍可正常路由。
- Wave 1 后共 **108 个变体选项**：17 个多变体模块（包含 7 个三变体模块、1 个四变体小时图、8 个双变体总览 KPI 和 1 个双变体应用键位图），其余 65 个模块各 1 个变体。多变体模块覆盖率 **17/82 = 20.7%**；模块元数据与显式/兼容渲染器映射覆盖率 **82/82 = 100%**。所有新增标识均显式注册并提供中文名、描述、推荐跨度，配置仍使用稳定小写 kebab-case。
- 已落地强类型统计投影：趋势页逐指标序列、总量/均值/峰值/活跃点/对比期由 `TrendMetricProjection` 缓存；外设磨损/健康卡共享 `PeripheralSnapshot`；应用排名/份额/“其他”与六维精确键位矩阵在 `AppSnapshot` 冻结；星期 × 小时数据在 `HourlyWidgetModel` 冻结。渲染器不扫历史、不重排应用、不重算统计比例。

## 新变体优先级

| 优先级 | 模块 | 建议变体 | 价值 / 前置数据投影 |
|---:|---|---|---|
| 1 | `apps.ranking_list`、`daily.app_list` | ✅ treemap、bubbles | 已完成：排序、占比、“其他”和时长面积缓存；按面积显示应用图标/名称/时长，图标气泡按平方根面积缩放。 |
| 2 | `hourly.distribution_chart` | ✅ matrix（星期 × 小时） | 已完成：强类型 7×24 投影含三种精确通道、全局最大值、单日星期高亮；未来小时不计入峰值。 |
| 3 | `apps.key_composition` | ✅ matrix（应用 × 键位组） | 已完成：从 VK 桶构建六类办公室输入指纹；按行归一，旧采集分组不混用，缺失样本不造零。 |
| 4 | `keys.combo_list` | 组合键网络图或树图 | 揭示常见修饰键与快捷键组合；在 `KeysAggregate` 中预计算节点、边和频次。 |
| 5 | `heatmap.screen_canvas`、`heatmap.top_cells` | 热点气泡/等值线叠加 | 使密集热区和屏幕热点更易比较；复用 `HeatMatrix` 坐标，不在 renderer 内重新聚合。 |
| 6 | `insights.focus_sessions` | 时段散点/分布带 | 比较专注段长度、开始时刻与状态；从 `InsightsAnalysis.FocusSegments` 输出稳定的绘图点投影。 |
