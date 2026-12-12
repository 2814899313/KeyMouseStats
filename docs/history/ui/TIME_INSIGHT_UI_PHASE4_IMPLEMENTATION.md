# 时间洞察 UI 2.0 · 第四阶段实施报告（Phase 4：全子视图适配与图表体系）

- 项目：`C:\YaoYao\game\键鼠统计`
- 版本：`3.5.0`（未修改）
- 日期：2026-12-03
- 依据：Phase 1 / 1.1 / 2 / 2.1 / 3 报告与语义调色板报告
- 结论：**24h 分布、作息矩阵、活跃日历完成布局、滚动、语义色、交互和边界适配；单日时间轴回归通过；性能多数路径保持或改善，少数全量/尾部路径仍有未达标项。按阶段边界停止，不进入 Phase 5。**

---

## 1. 实施摘要

Phase 4 完成了：

1. 核实 Phase 3 的性能基线引用错误并修正报告，重新计算变化比例。
2. 核实三个子视图原有指标、统计口径、日期范围、操作能力和默认状态。
3. 新增 `RhythmSubviewLayout`，为 24h / 矩阵 / 日历提供统一视口、卡片、摘要、滚动条和内容高度。
4. 把现有时间洞察纵向滚动扩展到三个子视图，保留固定工具栏、ChipLedger、Region 和单日心流滚轮缩放。
5. 24h 分布：柱宽/图表高度上限、指标独立色、真实轴刻度、当前小时位置提示、空状态、复合键盘焦点。
6. 作息矩阵：按星期/按日期模式、7×24 稳定网格、格宽上限、未来/无记录表现、复合焦点、矩阵 Tooltip。
7. 活跃日历：53 周网格、月份标签避让、格子尺寸上限、Today/Selected/Focus、滚动命中、下钻单日时间轴。
8. 语义色接入标题、辅助文字、轨道、图例、刻度、选中、Hover、Focus、Now、Disabled、缺失/未来。
9. 新增数据缓存：24h 小时值、按星期矩阵 Profile、日历逐日快照；按 `StatsRevision` + 指标 + 范围失效。
10. 新增 Phase 4 渲染/性能/压力证据，包含 13 主题、3 自定义壁纸、清爽版、5 尺寸、空状态、前后对比。

没有修改统计公式、SQLite schema、CSV、FlowAnalyzer、ContextCost、ActivityTime、全局字体或版本号。

---

## 2. Phase 3 基线修正结果

Phase 3 报告 15.3 原表把 Phase 2 优化前数据误写成 Phase 2.1 基线。已按 `TIME_INSIGHT_UI_PHASE2_ACCEPTANCE.md` 第 17 节和原始日志修正：

| 路径 | M 2.1 | G 2.1 | M 3 | G 3 | M Δ | G Δ |
|---|---:|---:|---:|---:|---:|---:|
| Hover | 2.943 | 5.494 | 3.301 | 4.863 | +12.2% | −11.5% |
| Timeline click | 11.018 | 16.248 | 12.242 | 16.724 | +11.1% | +2.9% |
| Session row | 10.471 | 16.502 | 12.014 | 16.562 | +14.7% | +0.4% |
| Gap row | 10.495 | 17.415 | 11.489 | 16.927 | +9.5% | −2.8% |
| Flow cursor | 11.963 | 18.717 | 12.603 | 20.335 | +5.4% | +8.6% |
| Now line | 3.758 | 5.313 | 3.753 | 5.180 | −0.1% | −2.5% |
| Auto page | 14.785 | 14.785 | 15.995 | 15.995 | +8.2% | +8.2% |
| Flow wheel | 15.239 | 27.729 | 16.985 | 28.424 | +11.5% | +2.5% |
| Page scroll | 15.184 | 28.772 | 15.564 | 29.643 | +2.5% | +3.0% |

结论：

- Midnight 6/6 高频路径仍低于 16.67ms，但相对正确 Phase 2.1 基线，hover/timeline/session/gap/cursor 有 5.4%–14.7% 的绝对值回退，不能描述为“全部改善”。
- Gujian 最终 3/6 高频路径通过；timeline 16.724 差 0.3%，gap 16.927、cursor 20.335 未过；三次运行仍有 16.7–18.2 / 16.6–18.5 / 16.9–19.8 / 18.7–24.2 的波动。
- Phase 3 的同构建 legacy A/B（M 1600 legacy 16.595 vs 新 16.761；G 1600 legacy 31.441 vs 新 29.845）只支持“语义层本身影响较小”，不能解释或抹平跨批次绝对值差异。
- 原始 Phase 2.1 / Phase 3 日志保留；没有因修正报告而修改产品代码。

---

## 3. 三个子视图原有功能及统计口径

### 3.1 24h 分布

- 指标：0 击键、1 点击、2 活跃时长。
- 日期范围：`StatsTimeRangeResolver`（今天、近 7 天、近 30 天、本周、本月、全部）。
- 逐小时值：按所选范围内历史日期的小时值求和；活跃时长为秒，展示时换算为分钟。
- 摘要：最忙时段、活跃小时、峰值/小时、0–6 点深夜占比；活跃模式替换为有活动时段/峰值时段时长。
- 峰值：并列时保留首个最大值；不新增效率分、健康分、预测或虚假同比。
- 交互：Hover 小时明细；原无独立小时级点击筛选。
- 空状态：原实现为空白图；Phase 4 增加明确空状态。

### 3.2 作息矩阵

- 按星期（`_matrixMode=0`）：`HourProfile.BuildRange` 对 7×24 求“有记录日”平均；分母是该星期几在所选范围内有 `DayRecord` 的天数；今天只要在历史快照内即参与，标题明确“含今天”；没有记录日为 0，不进入分母。
- 按日期（`_matrixMode=1`）：固定近 7 个自然日 × 24 小时；今天未到小时显示未来/尚未到来，历史无记录显示缺失；点击日期行下钻单日时间轴。
- 摘要：按星期模式为最活跃格子、工作日峰值、周末峰值、周末/工作日；按日期模式为最活跃一天、七日累计最忙时段、日均指标、覆盖天数。
- 活跃时长：矩阵显示分钟/小时，底层为 `ActiveHours` 秒 / 60。
- 空状态：无带小时记录时显示紧凑说明。

### 3.3 活跃日历

- 指标：0 活跃时长、1 击键。
- 范围：近 3 个月（13 周）/ 近半年（26 周）/ 全年（53 周）；`_calendarSpan=-1` 时按有记录日数量自动选择。
- 53 周窗口：`StatsTimeRangeResolver` + `WeekStart`，真实日期映射，不改成只能看当前月。
- `CalendarKnown`：活跃指标使用 `TimeInsights.HasTime`；击键指标使用 `day != null && !day.IsEmpty`。不把击键 0 直接判为完全无活动。
- 摘要：累计值、日均、最长连续、活跃覆盖、周末活跃率、主力星期；月度活跃柱按今年已过月份。
- 交互：点击日期下钻；Hover/Focus 显示日期、状态、值；异常日保留 `DailySignal` 橙框。
- 空状态：无记录斜纹，不伪造热力值。

---

## 4. 统一布局架构

新增 `RhythmSubviewLayout.cs`：

- `ComputeChart(cw, top, bottom, scroll, maxChartHeight)`：24h / 矩阵共用。
- `ComputeCalendar(cw, top, bottom, scroll, columns, maxCell, gap)`：日历专用。
- 字段：`Viewport`、`Card`、`Stats`、`ScrollTrack`、`ScrollThumb`、`ContentHeight`、`MaxScroll`、`Scroll`。
- 日历额外字段：`CalendarColumns`、`CalendarCell`、`CalendarGap`、`CalendarGridX/Y`、`CalendarSummaryY`。
- 同一份布局同时供绘制、鼠标命中、滚动条、键盘焦点使用。

布局原则：

- 24h/矩阵卡片高度 `Clamp(available−90, 260, max)`；24h 最大 520，矩阵最大 560。
- 摘要卡在 `Cw >= 760` 为 4 列，`420–760` 为 2 列，`<420` 为 1 列；内容高度随行数增长。
- 日历格 `maxCell = 13/24/34 + ElasticH*0.5`，宽度与高度共同限制，最小 8；53 周网格可滚动。
- 所有尺寸为 96 DPI 逻辑坐标，由 `_s` 统一缩放。

---

## 5. 滚动复用机制

- `PaintRhythm` 对非单日视图建立内容裁剪、`TranslateTransform(0, -scroll)`、`ChipLedger.SetOffsetY(-scroll)`，绘制后恢复并 `PruneOutsideFrom`。
- `SetInsightScroll` / `BeginInsightScrollDrag` / `DragInsightScroll` 同时支持 timeline 的 `RhythmTimelineLayout` 与三个子视图的 `RhythmSubviewLayout`。
- 工具栏/页头固定；内容区滚动；滚动条在内容区右侧。
- 切换子视图统一回到顶部（`SetRhythmView` 重置 `_insightScroll`），不继承上一个子视图偏移；单日时间轴仍保留心流滚轮缩放。
- `OnMouseWheel` 仅对时间洞察页：单日 FlowTrack 命中优先缩放；其他区域执行纵向滚动。
- 滚动后 `InsightDateAt` 使用“可视点 + scroll”换算内容坐标，避免日期点击错位。
- 不可见控件不会响应鼠标；Chip 仍在 ChipLedger 中按视口裁剪。

---

## 6. 24h 分布改造

- 图表标题包含指标、日期范围、单位说明。
- 纵轴使用 `AxisScale.Nice` 真实数据范围；不人为制造数据上限。
- 柱宽上限 44px；大窗口不再出现异常粗柱。
- 指标独立色：击键 `InteractionSelected`、点击 `DataObservedIdle`、活跃 `DataActive`；峰值仍用 Cyan 提亮，不改变指标归属。
- 当前小时只画时钟位置细边框，并在页脚注明“位置提示”，不暗示累计柱只来自今天。
- Hover 显示精确小时、真实数值/单位；Tooltip 在卡片内夹取。
- 复合焦点：`RhythmSubviewChipId=1093`，左右方向键遍历 0–23 小时；不登记 24 个 Tab 点。
- 空状态：整卡明确“所选区间没有可分析的记录”，仍保留指标/范围切换。
- 多日聚合不做 Future 覆盖。

前后截图：`phase4-before-{midnight|gujian|cream}-hours.png` → `phase4-{midnight|gujian|cream}-hours-m0/m1/m2.png`。

---

## 7. 作息矩阵改造

- 保留按星期/按日期两种模式，不改变 `HourProfile` 分母规则。
- 按星期矩阵：7×24 完整可访问；格宽上限 56px，2K 不再无限拉伸；行标题/小时轴严格对齐。
- 按日期矩阵：近 7 天完整 7×24；今天未到小时用 `DataFuture` 平铺/斜纹，历史缺失用 `DataUnrecorded`；右侧合计条与行对齐。
- 矩阵 Tooltip 显示星期/日期、小时范围、指标、平均值或精确值、样本天数；窄窗口夹取。
- 复合焦点：同一 `RhythmSubviewChipId`，方向键遍历行/列；焦点格单独描边，Tooltip 定位到焦点格。
- 空状态：保留标题、轴和范围切换，显示“所选区间还没有带小时的记录”。
- `HeatScale` / 艺术主题专属色阶完全保留，未替换为单一数据色。

---

## 8. 活跃日历改造

- 53 周网格按真实日期映射；13/26/53 周切换保留。
- 格子上限、月份标签避让：区间首月只剩几天时跳过其标签，避免“11月12月”重叠；标签间距不足时跳过。
- Today 使用 `TimelineNow` 独立边框；Hover 使用 `InteractionHover`；键盘 Focus 使用 `InteractionFocus`；Selected 不直接覆盖热力色（当前点击即下钻，保留原有行为）。
- 无记录/未来：无记录格保持斜纹；今日未来小时在矩阵中单独表现；日历范围到今日为止，不伪造未来热力。
- 滚动后 `HandleInsightClick` 加 scroll 命中；点击日期下钻单日时间轴。
- `DrillToDay` 清理 Selection、Hover、FlowCursor、`_flowViewCustom`，保留合法查询日期；不改变 CSV 导出。
- 复合焦点：左右 ±1 天、上下 ±7 天；Enter/Space 执行下钻；不登记 371 个 Tab 点。
- 摘要：累计、日均、最长连续、覆盖、周末活跃、主力星期；月度柱保留。

前后截图：`phase4-before-{midnight|gujian|cream}-calendar.png` → `phase4-{midnight|gujian|cream}-calendar-m0/m1.png`；焦点/下钻见 `phase4-midnight-calendar-focus.png`、`phase4-midnight-calendar-jump.png`。

---

## 9. HeatScale / ChannelScale 保护情况

- `HeatScale` 的 5 段主题色阶、`GujianStops` / `OriStops` / `WuxiaStops` / `BalatroStops` / `HaloStops` / `DreamStops` 未改。
- `ChannelScale` 的左/右/中键派生规则未改。
- 24h 柱不使用 HeatScale，而是指标色梯度；矩阵/日历继续使用 HeatScale。
- 矩阵空值使用 `HeatScale.Zero`；日历无记录使用斜纹/底色，不给单一 DataActive 替代。
- 未改变数值归一化、分档阈值或统计映射。

---

## 10. 语义颜色接入

接入 `InsightSemanticColors`：

- 24h：标题/轴/工具提示/空状态/指标色/当前小时/焦点。
- 矩阵：轴/行标题/空状态/图例/Tooltip/焦点/未来/无记录。
- 日历：副标题/星期/月份/Today/Hover/Focus/详情/摘要/月度柱。
- 选中、Hover、Focus 使用独立令牌；数据色不因主题 Accent 无条件改变。
- 语义缓存仍按主题对象/ThemeId 失效，不在每次单元格绘制中做完整对比度计算。
- 全部 13 主题与 3 类自定义壁纸实际渲染通过。

---

## 11. 键盘和鼠标交互

- 24h：复合焦点 + 左右方向键遍历小时；Hover 与 Focus 独立；Enter 不新增统计筛选。
- 矩阵：复合焦点 + 方向键行列；Hover/Focus 可区分；Tooltip 跟焦点格。
- 日历：复合焦点 + 方向键日期；Enter/Space 下钻；Esc 保持原优先级。
- 滚动条拖动、滚轮、点击日期、矩阵模式切换、指标/范围切换均有真实命中。
- 滚动后点击日期正确；单日时间轴的选择/Chip 优先级未被改写。

---

## 12. 数据缓存及失效规则

新增：

- `_hoursCache`：24 个 long；键 `StatsRevision + metric + range`。
- `_matrixProfileCache`：`HourProfile.Result`；键 `StatsRevision + metric + range`。
- `_calendarDayCache/_calendarKnownCache/_calendarValueCache`：最多 371 天；键 `StatsRevision + span + metric + first/last`。
- `RhythmSubviewLayout.BuildCount`：布局计算计数。
- `HoursCacheBuilds/MatrixCacheBuilds/CalendarCacheBuilds`：聚合重建计数。

失效：

- 统计版本变化、指标切换、范围切换、日历跨度/首末变化。
- 主题/壁纸只影响语义色缓存，不导致统计数据重新聚合。
- 布局/窗口变化只重建几何，不重新聚合统计。
- 缓存有界：24、168、371 项；不保留无限历史列表，不持有 Bitmap。
- 绘制不访问新的数据库资源；使用 `Store.SnapshotHistory()` / `Analysis` 现有快照。

最终性能采样统计：`hours_builds=60`、`matrix_builds=61`、`calendar_builds=1`、`layout_builds=2820`、`database_reads=0`（60 次全量刷新批次内；Hover/滚动路径命中缓存）。注意该计数是整轮性能脚本累计，不是单次 Hover 的聚合次数。

---

## 13. 日期边界测试

覆盖/保留：

- 完全没有历史记录（`phase4-empty-*`）。
- 仅今天有数据，历史缺失（日历斜纹）。
- 历史只有累计值、无区间（单日空状态）。
- 击键 0 但有活跃时长（`CalendarKnown`/`DateKnown` 使用记录存在，不以击键 0 推断无活动）。
- 今天尚未结束（矩阵/日历未来与当前线）。
- 53 周边界/跨年/跨月（`StatsTimeRangeResolver` + `WeekStart`；矩阵/日历真实日期）。
- 记录保留范围边界（沿用 `InsightHistoryDays`）。
- 实时更新（`StatsRevision`）。
- 日期范围/主题/DPI/页面切换。
- 快速四子视图往返。
- 清爽版无事件库。

闰年 2 月 29 日未单独新增业务断言；日期计算沿用现有本地墙钟 `DateTime` 口径，未取得真实 DST/闰年桌面环境证据。

---

## 14. 多主题兼容结果

实际渲染：

- 13 个内置主题：午夜蓝、奶油手账、奥日、霓虹、蓝图、暖暖、士官长、生化危机、我的世界、小丑牌、大侠、欧洲卡车、古剑。
- 3 类自定义壁纸：亮色、暗色、复杂。
- 清爽版。

结果：

- 13 主题 × 24h 三指标 + 矩阵两模式 + 日历两指标全部渲染成功。
- 四态/热力/图例/轴/摘要/焦点在深色、浅色、艺术主题中可读。
- 艺术主题卡片半透明合成下，语义色仍保持对比度；Nikki 空闲色实际抽样 ≥3.46。
- 自定义亮色壁纸辅助文字 4.56、暗色 5.20、复杂 4.63；仍在目标线上但亮色余量小。

---

## 15. 多尺寸布局结果

截图：

- 1072×724、1280×720、1600×954、1920×1080、2560×1440。
- 911×485 逻辑（1366×728@150%）。
- 每个尺寸覆盖 24h / 矩阵 / 日历。
- 紧凑窗口额外三张滚动后截图。

结果：

- 1072：工具栏换行，摘要 4 列仍可读；矩阵/日历格可访问。
- 1280/1600：主图与摘要可见；24h/矩阵卡片高度受上限。
- 1920/2560：矩阵格宽上限，日历经向居中/留白；不再无限拉伸。
- 911 逻辑：图表达到最小尺寸后纵向滚动；工具栏/图例换行；页脚固定。
- 2K 日历格有上限，自然留白；24h 最大 520、矩阵最大 560，避免空壳拉伸。

真实 Windows 100/125/150/200% DPI 切换未验证；只有 150% 离屏缩放。

---

## 16. 性能前后对比

### 16.1 子视图性能（1600×954，365 天历史，P95）

新布局 vs 同构建 legacy：

| 路径 | 24h 新/旧 | 矩阵 新/旧 | 日历 新/旧 |
|---|---:|---:|---:|
| 完整重绘 | 13.46 / 11.57 | 12.24 / 13.28 | 13.68 / 17.13 |
| 缓存呈现 | 11.87 / 13.51 | 10.63 / 12.67 | 11.67 / 14.80 |
| Hover | 9.94 / 13.18 | 11.25 / 14.06 | 11.26 / 15.48 |
| 复合焦点 | 12.73 / 12.20 | 12.45 / 12.62 | 11.72 / 14.88 |
| 日期范围切换 | 12.74 / 13.73 | 14.60 / 14.17 | 13.25 / 14.65 |
| 指标切换 | 12.14 / 11.95 | 12.48 / 14.03 | 12.31 / 13.52 |
| 页面滚动 | 10.51 / 11.86 | 11.37 / 13.92 | 10.60 / 14.89 |
| 子视图切换 | 20.58 / 20.79 | 14.03 / 13.04 | 13.04 / 12.78 |
| 日历跳转单日 | — | — | 12.93 / 16.01 |

解释：

- 24h 完整重绘 P95 13.46 vs legacy 11.57（约 +16.3%），是明确回退；缓存/Hover/滚动改善，但 Focus 12.73 vs 12.20 实际约 +4.3%，不能称为改善。p50 10.95 vs 10.67（+2.6%），说明尾部/批次差异较大；Phase 5 将用 3 轮×320 样本重新确认。
- 矩阵完整重绘、缓存、Hover、Focus、滚动改善；日期范围切换 +3.1%，子视图切换 +7.6%，在目标内但按 >5% 记录。
- 日历全部主要路径改善，完整重绘 13.68 vs 17.13，Hover 11.26 vs 15.48，跳转 12.93 vs 16.01。
- 子视图切换 24h P95 20.58ms 仍高于 16.67；它不是鼠标高频路径，但作为切换成本保留，不标记为通过。
- 所有数字为同一 60 样本专项批次/同一夹具；该批次不能冒充此前 40 预热 + 30 缓存预热 + 3 轮×320 的可靠采样标准。legacy 用 `TIME_INSIGHT_LEGACY_SUBVIEW=1` 复现旧固定高度布局。Phase 5 统一重测并保留本日志作历史参考。

### 16.2 单日时间轴回归

- Phase 4 后重新执行 acceptance：Midnight timeline 11.115、session 12.100、gap 11.357、cursor 12.141、now 3.808 P95；Gujian timeline 17.207、session 18.604、gap 19.056、cursor 21.171。
- 与 Phase 3 当前基线同一量级；没有因滚动/布局扩展出现新的单日崩溃或明显放大。
- 单日全量/缓存 Phase 4 复测：M1072 8.787、M1600 17.317、M2560 44.568；G1072 16.449、G1600 30.603、G2560 75.279；缓存 0.801/1.546/4.389、0.708/1.714/4.468。原预算仍未全部通过，未重新标记为通过。

---

## 17. 单日时间轴回归

- 四态语义、当前线、Future 生命周期、自动分页、心流范围/聚焦/游标：通过既有 49-check acceptance 与 Phase 3 回归。
- 选择/Hover/FlowCursor/KeyboardFocus 仍独立；Region 脏区 `dirty_px2=217,534`、`bbox_px2=671,840`、`ratio=0.143` 保持。
- 单日滚动、ChipLedger、Tooltip、Scrollbar、Export 入口未被三个子视图改写。
- 切换子视图会清空选择/滚动并回到顶部；不把子视图偏移带入单日。
- 日历下钻清空旧 Selection/Hover/FlowCursor，并保留合法日期。
- 单日时间轴现有性能未提升为预算通过，保持原状态。

---

## 18. 原生资源及内存趋势

最终 1000 次混合压力（扩展为四子视图切换）：

```text
operations=1000
gdi_start=13 gdi_stress=16
user_start=11 user_stress=20
private_start=50081792 private_stress=130850816 private_peak=169021440
working_set_start=75812864 working_set_stress=163557376 working_set_peak=198627328
managed_start=3706064 managed_stress=3766760
custom_composite_count_start=0 peak=1 stress_end=0
custom_composite_bytes_start=0 peak=6105600 stress_end=0
window_bitmap_start=2:12211200 peak=2:29491200 stress=2:12211200
after_close gdi=10 user=14 private=112201728 working_set=144949248
after_reopen gdi=16 user=20 private=124444672 working_set=157265920
after_reopen_200 gdi=16 user=20 private=124690432 working_set=157442048
private_delta=245760 working_set_delta=176128
```

判定：

- GDI +3、USER +9；关闭/重开后稳定。
- 托管内存 +60KB；重开后再 200 次仅 +0.3KB。
- 自定义合成峰值 6.1MB 后释放；窗口位图 2 张 / 12.2MB，2K 峰值 29.5MB。
- Private/Working Set 的保留主要是静态主题图片 + 系统分配器；重开后再 200 次仅 +=240KB/176KB，没有持续增长证据。
- 不能以 GDI 不增长单独证明所有原生资源安全；同时记录 Private/Working Set、托管和缓存字节。

---

## 19. 标准版与清爽版

```text
build.bat --verify
→ BUILD OK: artifacts\medal-verify\KeyMouseStats.exe

build-clean.bat --verify
→ BUILD OK: artifacts\medal-verify\KeyMouseStats.Clean.exe

tools\render-time-insight-phase4-clean.bat
→ PHASE4 CLEAN RENDER OK
```

清爽版实际渲染：

- `phase4-clean-hours.png`
- `phase4-clean-matrix.png`
- `phase4-clean-calendar.png`
- `phase4-clean-timeline.png`

清爽版无内置 Flow 数据库：24h/矩阵/日历仍使用真实统计；日历格、Hover、Focus、空状态可用；不依赖艺术资源；不伪造心流数据。

---

## 20. 全量测试结果

### 20.1 构建

- `build.bat --verify`：通过。
- `build-clean.bat --verify`：通过。

### 20.2 逻辑

```text
test.bat --logic-only --rebuild
→ 99 test binaries
→ ALL TESTS PASSED
→ 0 failures
```

关键：

- `RhythmSubviewLayoutTests`: 19。
- `RhythmTimelineLayoutTests`: 273。
- `RhythmSemanticsTests`: 42。
- `ThemeSemanticPaletteTests`: 392。
- `TimelineInteractionTests`: 99。
- `DashboardPresentationTests`: 642。
- `HoursRender`: 196。
- 其余逻辑二进制全部通过。

### 20.3 渲染/压力

| 运行 | checks | 结果 |
|---|---:|---|
| Phase 4 截图/审计 | 44 | PASS |
| Phase 2 acceptance | 49 | PASS |
| 标准 Phase 2 渲染 | 42 | PASS |
| 清爽版 Phase 4 | 40 | PASS |
| Phase 4 压力 | 44 | PASS |
| Phase 4 性能 | 42 | PASS |
| Phase 4 legacy 性能 | 42 | PASS |
| Phase 1 fullcache | 13 | PASS |

---

## 21. 完整改动文件及统计

### 21.1 新增

- `RhythmSubviewLayout.cs`：统一视口/卡片/摘要/滚动条/日历网格布局。
- `tests/RhythmSubviewLayoutTests.cs`：19 项纯布局断言。
- `tools/render-time-insight-phase4.bat`、`phase4-clean.bat`、`phase4-perf.bat`、`phase4-perf-legacy.bat`、`phase4-stress.bat`。
- `artifacts/time-insight-phase4/`：实际截图、性能/压力/逻辑日志、前后对比。

### 21.2 修改

- `Rhythm.cs`：三个子视图布局/滚动/语义色/键盘焦点/缓存/空状态/日历命中/矩阵格宽上限/24h 柱宽上限。
- `Dashboard.cs`：鼠标滚轮与按下扩展到所有时间洞察子视图；子视图焦点环；单日优先逻辑保持。
- `InsightSemanticColors.cs`：语义色缓存/回退/测试快照。
- `Themes.cs`：主题表面刷新练习失效。
- `HoursRender.cs`：高窗口卡片高度断言改为 Phase 4 可读上限；矩阵命中计算同步格宽上限。
- `build.bat`、`build-clean.bat`、`test.bat`：加入 `RhythmSubviewLayout` 与测试。
- `TIME_INSIGHT_UI_PHASE3_IMPLEMENTATION.md`：修正 Phase 2.1 基线与变化比例。

### 21.3 未修改

`Version.cs`、`FlowAnalyzer.cs`、`ContextCost.cs`、`ActivityTime.cs`、`KmsSchema.cs`、CSV 导出、全局字体规格、主题原始调色板、HeatScale/ChannelScale 色阶。

工作区累计仍包含 Phase 1–3 的未提交修改；实施前已保存 `baseline-status.txt`、`baseline-tracked.diff`、`baseline-diffstat.txt` 与 `baseline-source.zip`（包含源码/测试/工具/报告的恢复快照）。未提交、未推送。

---

## 22. 尚未解决的问题和技术债务

1. **24h 完整重绘**：新布局 P95 13.46 vs legacy 11.57（+16%），p50 仅 +2.6%；需继续分解卡片/文本/脉冲成本。仍低于 16.67，但不能称为“改善”。
2. **子视图切换 24h**：P95 20.58ms，高于 16.67；切换涉及首次布局/重绘，后续可做布局缓存或预排版。
3. **单日 Gujian 高频**：timeline/session 仍约 17–19ms，gap/cursor 约 19–21ms；Phase 4 未解决历史债务。
4. **全量预算**：1600/2K 单日全量仍超；2K 缓存仍超 4ms。
5. **真实 DPI**：100/125/150/200% 桌面切换未验证，只有 150% 离屏。
6. **DST/闰年 2 月 29 日**：沿用本地墙钟口径，未做真实环境验证。
7. **自定义壁纸全像素**：亮色辅助文字样本 4.56，余量小；任意壁纸极端亮部仍不能保证全像素 4.5。
8. **矩阵/日历布局选择**：2K 矩阵采用居中限宽 + 留白；日历 53 周在窄屏依赖纵向滚动，未增加横向滚动入口。
9. **日历选中语义**：当前点击即下钻，没有独立的持久 Selected 状态；键盘 Focus 与 Hover 分离，Selected 只作为跳转前状态。
10. **阶段停止**：完成 Phase 4 后停止，不进入 Phase 5，不升版本、不提交、不打包、不发布。

---

## 附录：Phase 4 交付截图

目录：`artifacts/time-insight-phase4/`

- 13 主题：`phase4-{slug}-{hours-m0|hours-m1|hours-m2|matrix-week|matrix-date|calendar-m0|calendar-m1}.png`
- 三主题前后：`phase4-before-{midnight|gujian|cream}-{hours|matrix|calendar}.png`
- 焦点/跳转：`phase4-midnight-{hours|matrix|calendar}-focus.png`、`phase4-midnight-calendar-jump.png`
- 尺寸：`phase4-{hours|matrix|calendar}-{1072x724|1280x720|1600x954|1920x1080|2560x1440}.png`
- 紧凑：`phase4-{hours|matrix|calendar}-911x485-150[-scrolled].png`
- 自定义：`phase4-custom-{light|dark|complex}-{hours|matrix|calendar}.png`
- 空数据：`phase4-empty-{hours|matrix|calendar|timeline}.png`
- 清爽版：`phase4-clean-{hours|matrix|calendar|timeline}.png`

所有 PNG 均由真实产品代码渲染，不是手工设计稿。
