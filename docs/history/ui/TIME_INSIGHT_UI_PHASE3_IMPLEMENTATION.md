# 时间洞察 UI 2.0 · 第三阶段实施报告（Phase 3：多主题语义设计系统）

- 项目：`C:\YaoYao\game\键鼠统计`
- 版本：`3.5.0`（未修改）
- 日期：2026-12-03
- 依据：`TIME_INSIGHT_FRONTEND_RESEARCH.md`、Phase 1 / 2 / 2.1 报告
- 结论：**语义颜色层、三主题精修、全主题兼容、时间洞察接入、对比度与交互状态验收完成；静态纹理缓存经评估不追加；性能保持 Phase 2.1 量级，但 1600/2K 预算仍未全部通过。按阶段边界停止，不进入 Phase 4。**

---

## 1. 本轮改造摘要

Phase 3 完成了：

1. 建立 `ColorContrast` 与 `InsightSemanticColors` 语义颜色解析层，带主题缓存与安全失效。
2. 定义全天轨道、心流、交互、图表四组语义令牌；数据状态与主题 Accent 分离。
3. 为午夜蓝、琴心剑魄、奶油手账提供显式心流/黄金时段覆盖。
4. 其余 10 个内置主题使用派生规则，自定义壁纸使用同一套安全回退。
5. 时间洞察的单日轨道、图例、KPI、明细、空档、心流卡、当前线、游标、选中、焦点、分页禁用全部接入。
6. 用实际截图采样验证文字/图形对比度，并修复 Nikki 空闲色与奶油手账黄金时段文字。
7. 补齐 Future 选择的旧/新起点失效区域，确认不可聚焦区间的显示/命中/键盘/执行/文案一致。
8. 增强 1000 次混合资源压力：Private Bytes、Working Set、托管内存、GDI/USER、窗口位图缓存、自定义合成缓存、关闭/重开趋势。
9. 生成 58 张真实渲染图（前后对比、13 主题、30 状态、5 尺寸、3 自定义壁纸、清爽版、调色板审计）。
10. 没有修改统计公式、数据库、CSV、FlowAnalyzer、全局字体或版本号。

---

## 2. Phase 2.1 遗留疑点处理结果

### 2.1 Future 生命周期

Phase 2 验收报告中的“终点随当前时刻移动”是**报告笔误**。实际实现与四态定义一致：

- `RhythmDaySemantics.Build`：今天 `Future = [now, 24:00)`，历史日不生成 Future，未来日 `[0,86400)`。
- `RhythmDaySemantics.Find` 对 Future 按 Kind 重绑定；`Bind` 更新 Start 与 End。
- `RhythmSemanticsTests` 新增 2 项：重绑定后 End 仍为 `86400`；跨午夜旧 Future 不再重绑定到新日期。

发现并修复的最小问题是**实时失效**：当前时间推进时，Future 的 Start 右移，但原 `InvalidateInsightLiveRegions` 只失效当前线，旧起点的选中描边可能残留。现在 `AddFutureSelectionEdgeRects` 把旧/新起点之间的窄条、旧起点边界一起加入 Region；只失效窄条，不整段 Future 失效。

验证：
- `phase3-midnight-future.png`、`phase3-gujian-future.png`、`phase3-cream-future.png`：Future 平铺、选中描边、无“心流中查看”。
- `TimeInsightPhase2Render` 42/49/80 checks 中包含 Future 终点、可聚焦性、旧/新起点失效区域检查。

### 2.2 不可聚焦区间文案与命中

`CanFocusRhythmSelectionInFlow()` 同时约束：

- 按钮显示：只有返回 true 才调用 `PaintStepChip("心流中查看")` 并登记 Chip。
- 鼠标命中：未绘制的 Chip 不进入 `ChipLedger`。
- 键盘激活：未登记就没有 Tab 焦点。
- 执行入口：`FocusRhythmSelectionInFlow` 首行再次检查。
- 详情文案：Future 显示“选中区间尚未发生 · 不提供心流聚焦”；无数据时显示“没有可用的心流记录”，不会提示点击不可用按钮。

测试新增：
- `CanFocusRhythmSelectionInFlow` 对 Future 为 false。
- Future 不登记 Chip，执行入口不改变视窗。
- 历史无 Flow 文案保持“不会补生成过去数据”。

### 2.3 资源压力证据

最终 `phase3-stress.txt` 已记录：

- 1000 次混合操作（主题切换、自定义壁纸、尺寸、页面切换、选中、游标、重绘）。
- Private Bytes / Working Set 起点、压力后、峰值、关闭后、重开后、重开后再 200 次。
- 托管内存、GDI、USER。
- 窗口级位图缓存数量/估算字节。
- 自定义壁纸合成缓存数量/估算字节/峰值/释放。
- 关闭/重开趋势。

结论：GDI/USER 稳定，托管内存稳定，自定义合成缓存峰值 6.1MB 后释放；Private/Working Set 的保留主要是进程级主题图片和系统分配器保留，200 次复压后仅 +32KB/+82KB，不构成持续泄漏证据。

---

## 3. 实际主题架构

### 3.1 内置主题

13 个内置主题（`ArtTheme.All`）：

1. 午夜蓝（0，普通深色）
2. 奶油手账（1，普通浅色）
3. 奥日 · 灵光森林（2，美术深色）
4. 霓虹夜航（3，普通深色）
5. 蓝图工坊（4，普通浅色）
6. 暖暖 · 星愿织梦（5，美术浅色）
7. 士官长 · 战术终端（6，美术深色）
8. 生化危机 · 档案（7，美术深色）
9. 我的世界 · 方块（8，美术深色）
10. 小丑牌 · 幻彩牌桌（9，美术深色）
11. 大侠立志传 · 碧血丹心（10，美术深色）
12. 欧洲卡车 · 长途之路（11，美术深色）
13. 古剑奇谭 · 琴心剑魄（12，美术深色）

美术主题由 `ThemeArt.Active` / `ThemeArt.Dark` 控制；原画、角饰、导航图标和卡片半透明渐变全部保留。

源码核对：工作区没有独立的 `ThemeArt.cs`；`ThemeArt` 实际定义在 `HaloTheme.cs`，主题注册与调色板在 `Themes.cs` 的 `ArtTheme.All`，自定义壁纸在 `CustomTheme.cs`。本报告按实际源码路径描述，不引用早期报告行号。

### 3.2 自定义壁纸

`CustomThemeStore` 从壁纸背景、强调色和文字色构建派生 `ArtTheme`；不是第 14 个内置主题。合成缓存上限 3，键包含 skin、尺寸、dim、DPI；`DrawWallpaper` 保留 0.86 基础压暗和 50–85% 保护遮罩。

### 3.3 清爽版

`CLEAN_EDITION` 下 `ArtTheme.Validate` 返回 0，内置美术资源不参与；可回退 Midnight 语义，不伪造 Flow 数据。清爽版真实构建与截图验证通过。

---

## 4. 颜色解析层结构

### 4.1 `ColorContrast`

新增纯静态工具：

- `LinearChannel` / `RelativeLuminance`：sRGB 线性化 + WCAG 相对亮度。
- `ContrastRatio`：1–21。
- `Composite`：alpha 前景叠到不透明背景。
- `Ensure`：按目标对比度朝安全方向逐步混合，最多 24 步。
- `IsLight`、`Distance`（颜色区分度）。

### 4.2 `InsightSemanticColors`

轻量颜色集合，不持有 Bitmap/Graphics/Brush：

- `Current`：按 `ArtTheme` 对象引用 + `Store.ThemeId` 缓存。
- `Invalidate`：主题表面刷新时清空。
- `Build(theme,id)`：纯解析入口，供测试。
- `DataColor(RhythmIntervalKind)`、`FlowColor(FlowState)`：保证图例、轨道、比例条共用同一取色函数。
- `BuildCount`：测试缓存重建次数。
- `UseLegacyColorsForTests`：仅 harness 生成 Phase 2.1 前后对比图，生产不调用。

### 4.3 性能与确定性

- 解析结果只在主题对象/ThemeId 变化时重建，不在 MouseMove/Paint 中重算。
- 每次绘制只读取已缓存字段。
- 不创建新 Brush/Pen 之外的新 GDI 资源；原有绘制仍自行 using 释放。
- 颜色值由同一输入确定，可独立测试。

---

## 5. 语义令牌定义

### 5.1 全天时间轴

`DataActive`、`DataObservedIdle`、`DataUnrecorded`、`DataUnrecordedHatch`、`DataFuture`。

### 5.2 心流轨道

`FlowDeep`、`FlowNormal`、`FlowFragmented`、`FlowIdle`、`FlowDeepHighlight`。

### 5.3 交互状态

`InteractionHover`、`InteractionSelected`、`InteractionSelectedFill`、`InteractionFocus`、`TimelineNow`、`TimelineCursor`、`DisabledText`。

### 5.4 图表及信息

`ChartTrack`、`ChartGrid`、`ChartText`、`InsightHighlight`、`InsightMuted`。

### 5.5 边界

- `DataObservedIdle` 与 `FlowIdle` 保持独立；前者是轨道观测空闲，后者是心流挂机底带。
- `TimelineNow` 与 `TimelineCursor` 使用不同色相/线型：当前线 Cyan 虚线，游标 Purple 点线。
- `DataFuture` 是平铺底色，`DataUnrecorded` 是中性底 + 稀疏斜纹；不只依赖颜色。
- 主题 `Accent` 只用于交互强调，不自动改写数据状态语义。

---

## 6. 主题覆盖及回退规则

优先级：

1. 显式覆盖：午夜蓝、琴心剑魄、奶油手账的心流/黄金时段。
2. 现有主题字段派生：Green、Orange、Cyan、Purple、Muted、Card、Background。
3. 明暗安全回退：`Ensure` 朝黑/白微调。
4. 空主题回退到 `ArtTheme.All[0]`。

美术主题使用 `Surface = Composite(Card, alpha, Background)`（深色 216/236，Nikki 176/195）作为对比度承载面。显式覆盖后仍过一次安全线；Nikki 空闲色从 `#B78945` 调整为 `#A37B40`，实际截图抽样从 2.83:1 提升到 3.46:1。

完整色值见 `TIME_INSIGHT_THEME_SEMANTIC_PALETTE.md` 与 `phase3-palette-audit.csv`。

---

## 7. 三种重点主题配色调整

| 令牌 | 午夜蓝 | 琴心剑魄 | 奶油手账 |
|---|---|---|---|
| FlowDeep | `#648DE6` | `#779ACB` | `#4C6DA5` |
| FlowNormal | `#40BEBB` | `#5FBCA9` | `#327E70` |
| FlowFragmented | `#E3A24C` | `#D5A657` | `#AD741F` |
| InsightHighlight | `#F0C46A` | `#E2B86A` | `#8A5A12` |
| DataActive | `#4BD2A8`（保留） | `#68A98D`（保留） | `#357258`（保留） |
| DataObservedIdle | `#F1BB6F`（保留） | `#D5AA58`（保留） | `#93651B`（保留） |

- 午夜蓝保留冷静专业底色，只把心流从旧亮青/蓝调整为更克制的蓝/青/琥珀。
- 琴心剑魄保留青金原画、角饰、导航与按钮风格；心流由高饱和科技色改为可融入青金背景的蓝/青/金。
- 奶油手账的心流改为深蓝/深青/深琥珀；黄金时段文字由浅金改为深琥珀 `#8A5A12`，避免浅底不可读。

前后对比图：
- `phase3-before-midnight-normal.png` / `phase3-midnight-normal.png`
- `phase3-before-gujian-normal.png` / `phase3-gujian-normal.png`
- `phase3-before-cream-normal.png` / `phase3-cream-normal.png`

“before”由 harness 的 `UseLegacyColorsForTests` 按 Phase 2.1 旧常量重绘，布局和数据相同；不是手工改色。

---

## 8. 全部主题兼容情况

13 个内置主题全部解析成功并满足对比度目标：

| 主题 | 类型 | 正文 | 辅助 | Active | Idle | 心流最低 | 判定 |
|---|---|---:|---:|---:|---:|---:|---|
| 午夜蓝 | 深色 | 13.94 | 7.04 | 8.63 | 9.40 | 5.05 | 通过 |
| 奶油手账 | 浅色 | 12.78 | 5.56 | 5.54 | 4.98 | 3.87 | 通过 |
| 奥日 · 灵光森林 | 美术深色 | 16.68 | 8.67 | 9.83 | 10.86 | 7.78 | 通过 |
| 霓虹夜航 | 深色 | 15.00 | 8.41 | 10.84 | 11.52 | 7.00 | 通过 |
| 蓝图工坊 | 浅色 | 14.03 | 5.98 | 5.54 | 5.25 | 5.07 | 通过 |
| 暖暖 · 星愿织梦 | 美术浅色 | 9.87 | 5.72 | 3.54 | 3.68 | 3.56 | 通过 |
| 士官长 · 战术终端 | 美术深色 | 13.98 | 8.36 | 7.46 | 8.10 | 5.66 | 通过 |
| 生化危机 · 档案 | 美术深色 | 14.10 | 9.04 | 7.49 | 7.98 | 5.29 | 通过 |
| 我的世界 · 方块 | 美术深色 | 13.10 | 8.39 | 6.91 | 7.74 | 5.59 | 通过 |
| 小丑牌 · 幻彩牌桌 | 美术深色 | 11.92 | 7.93 | 7.10 | 7.87 | 5.62 | 通过 |
| 大侠立志传 · 碧血丹心 | 美术深色 | 13.73 | 8.19 | 5.56 | 7.24 | 5.43 | 通过 |
| 欧洲卡车 · 长途之路 | 美术深色 | 15.81 | 7.19 | 7.66 | 8.68 | 6.42 | 通过 |
| 古剑奇谭 · 琴心剑魄 | 美术深色 | 13.68 | 8.02 | 6.08 | 7.72 | 5.77 | 通过 |

自定义壁纸：
- `custom-light`（50% 遮罩）：正文 9.93、辅助 4.56、Active 4.88、Idle 4.94。
- `custom-dark`：正文 12.26、辅助 5.20、Active 6.34、Idle 7.05。
- `custom-complex`：正文 10.18、辅助 4.63、Active 5.10、Idle 6.17。

清爽版固定回退 Midnight，不依赖艺术资源；标准版不因自定义主题缺失而崩溃。

---

## 9. 时间洞察各模块接入情况

- KPI 四卡：标签 `InsightMuted`，活跃/最长时间 `DataActive`，长空档 `DataObservedIdle`。
- 全天轨道：Active / ObservedIdle / Unrecorded / Future 全部走 `DataColor`；斜纹走 `DataUnrecordedHatch`。
- 四态图例：与轨道共用 `DataColor`；Future 虚线边框、Unrecorded 斜纹。
- 当前线：`TimelineNow`；标签 pill 使用 `Background` 合成。
- 游标：`TimelineCursor` 点线 + 圆点 + 标签。
- 选中区间：`InteractionSelected` 描边/顶部条；hover 用 `InteractionHover`。
- 活跃明细选中行：选中用 `InteractionSelected`，FlowCursor 用 `TimelineCursor`。
- 最长空档行/比例条：`DataObservedIdle`；选中背景用 `InteractionSelected`，不把数据色当交互色。
- 观测活跃占比：`DataActive`；长空闲次数：`DataObservedIdle`。
- 心流比例条/柱形/图例：`FlowDeep` / `FlowNormal` / `FlowFragmented`，同一 `FlowColor`。
- 心流游标/范围提示：`TimelineCursor` / `InteractionSelected`。
- 黄金时段：`InsightHighlight`。
- 打断损耗：第一条 `FlowFragmented`，其余 `InsightMuted`。
- 空数据说明：更不透明的卡片色胶囊 + `InsightMuted`。
- 键盘焦点：时间洞察内容区使用 `InteractionFocus`。
- 禁用分页：`DisabledText`，且不登记命中。
- 段长分布：`ChartTrack` / `ChartGrid` / `InsightHighlight` / `InteractionSelected`。

其他三个时间洞察子视图（24h 分布、作息矩阵、活跃日历）只在已有共享颜色入口安全复用；没有结构性重构。`RhythmLayout.cs` 的 8/12 行分页、150px 空档卡和紧凑高度在 Phase 3 未改。

---

## 10. 文本及图形对比度实测

方法：

1. 对 13 个内置主题与 3 张自定义壁纸渲染 1600×954 实际 PNG。
2. 在 KPI 卡/时间轴卡的实际像素上采样卡片承载面（包含半透明合成）。
3. 用 `ColorContrast` 计算语义色对采样面的对比度。
4. 计算值在 `phase3-contrast-samples.txt`。

结果：

- 正文最低 9.07（Nikki），全部 ≥4.5。
- 辅助文字最低 4.56（custom-light），全部 ≥4.5。
- Active 最低 3.25（Nikki），全部 ≥3。
- ObservedIdle 最低 3.46（Nikki），全部 ≥3。
- 心流深/常规/碎片最低 3.76/3.56/3.68（Nikki），全部 ≥3。
- 黄金时段最低 5.29（Nikki），全部 ≥4.5。
- 禁用文字低于普通辅助文字，属于刻意禁用态；不纳入 4.5 正文目标。

`Future` 与卡片的填充对比度约 1.04–1.58，是安静底色，不是文字；它与 Unrecorded 通过平铺/斜纹、边框和图例区分。

---

## 11. 艺术背景实际合成测试

- 深夜艺术主题卡片按 216/236 alpha 合成；Nikki 按 176/195 alpha。
- `Surface` 由卡片色与背景色合成，比直接使用 `Card` 更接近实际承载面。
- 实际截图抽样覆盖 Gujian（Text 11.09 / Muted 6.49 / Active 4.92 / Idle 5.15）、Nikki（9.07 / 5.25 / 3.25 / 3.46）、Ori、Halo、Resident、Minecraft、Balatro、Wuxia、EuroTruck。
- 未对原画全图逐像素证明；报告明确这是抽样与合成近似，不宣称全像素 WCAG 合规。
- 没有整体加厚黑色蒙版；保留原画、角饰、卡片半透明和主题按钮风格。

---

## 12. 自定义壁纸兼容情况

测试壁纸：

- 亮色渐变（50% 保护遮罩）。
- 暗色渐变（75%）。
- 高复杂度彩色纹理（65%）。

结果：

- `phase3-custom-light-normal.png`、`phase3-custom-dark-normal.png`、`phase3-custom-complex-normal.png`、`phase3-custom-complex-active.png`。
- 三张实际截图抽样均达到正文/辅助/数据目标；custom-light 的辅助 4.56 只有约 0.06 余量，列为风险。
- 自定义合成缓存峰值 1 张 / 6,105,600 字节，清理后回到 0。
- 任意壁纸全像素仍不能静态保证；当前依赖 0.86 基础压暗 + 50–85% 遮罩 + 卡片 alpha + 语义安全线。

---

## 13. 交互状态测试

| 状态 | 时间洞察表现 |
|---|---|
| Normal | 数据色、ChartText、默认边框 |
| Hover | `InteractionHover` 细边，不改变持久选择 |
| Pressed | 沿用既有鼠标按下/Chip 反馈；不新增持续动画 |
| Selected | `InteractionSelected` 背景/描边，文字仍保留数据语义 |
| Focus | `InteractionFocus` 焦点环；不依赖 Hover |
| Disabled | `DisabledText`，不登记命中，分页/日期控件灰显 |
| FlowCursor | `TimelineCursor` 点线/圆点/标签，与 Selection 独立 |
| Now | `TimelineNow` Cyan 虚线/标签，与 Cursor 可区分 |
| Unrecorded / Future | 斜纹 vs 平铺 + 图例/选中边框；不只靠颜色 |
| 心流状态 | 图例色 + 详情明确状态名称（深度心流/常规活跃/碎片切换/空闲挂机） |

保留 Phase 2.1 的 Region 失效；新增状态没有触发统计重算、数据读取或整页重建。没有新增呼吸/发光/高频渐变动画。

---

## 14. 静态纹理缓存实验结果

### 现有缓存

- `_sceneCache` + `_sceneBackBuffer`：窗口级完整场景缓存；1600 时约 2 张 / 12.2MB，2K 峰值约 29.5MB。
- `CustomThemeStore.Composites`：进程级自定义壁纸合成缓存，上限 3；1600 峰值 1 张 / 6.1MB。
- 主题图片/原画资源由 `ThemeImages` 静态缓存，生命周期独立于单个 Dashboard。

### 测量

- Gujian 主题纹理整页 P95 12.234ms；选择包围盒（671,840px²）P95 7.064ms。
- 整页 Gujian 29.779ms P95；Midnight 15.789ms。
- 现有场景缓存已覆盖整页重建；局部绘制仍需要在 `_sceneCacheGraphics` 中重画主题纹理。

### 决策

**不追加第二套全尺寸背景纹理缓存。** 原因：

- 每套主题/尺寸/DPI/页面需要独立键；2K 单张 BGRA 约 14.7MB，会与现有 29.5MB 场景缓存叠加。
- 主题淡入、自定义壁纸合成、分页壁纸、DPI 和尺寸变化都要求同步失效；错误会直接产生残影/过期背景。
- 局部重绘的承载面是半透明卡片；只缓存背景仍需正确恢复旧动态区域，改动范围超出“低风险复用”。
- 现有 `_sceneCache` 已承担整页复用，额外缓存收益不足以证明内存与失效复杂度。

保留测量与压力证据，作为后续技术债，不在 Phase 3 强行实现。

---

## 15. 性能前后对比

### 15.1 全量/缓存可靠采样

Phase 2.1 基线 vs Phase 3 最终（P95，ms）：

| 场景 | Phase 2.1 全量 | Phase 3 全量 | 预算 | 判定 | Phase 2.1 缓存 | Phase 3 缓存 | 缓存预算 | 判定 |
|---|---:|---:|---:|---|---:|---:|---:|---|
| Midnight 1072 | 8.739 | 9.146 | 9 | 未通过（+1.6%） | 0.899 | 0.899 | 1 | 通过 |
| Midnight 1600 | 16.672 | 16.761 | 15 | 未通过 | 1.683 | 1.600 | 2 | 通过 |
| Midnight 2560 | 46.287 | 44.150 | 40 | 未通过 | 4.387 | 4.561 | 4 | 未通过 |
| Gujian 1072 | 15.990 | 16.253 | 16 | 未通过（+1.6%） | 0.653 | 0.690 | 1 | 通过 |
| Gujian 1600 | 28.584 | 29.845 | 27 | 未通过 | 1.586 | 1.620 | 2 | 通过 |
| Gujian 2560 | 76.850 | 74.501 | 65 | 未通过 | 4.818 | 4.461 | 4 | 未通过 |

结果：

- 全量 0/6 通过（Phase 2.1 为 2/6；1072 的两个主题分别差 1.6%）。
- 缓存 4/6 通过（两个 2K 仍超）。
- 最大相对变化：Midnight 1072 +4.7%，Gujian 1072 +1.6%，Gujian 1600 +4.4%，Gujian 2560 −3.1%，缓存 Gujian 2560 −7.4%。
- 只有 Gujian 1072 缓存 +5.7%（0.690 vs 0.653）超过 5%，但仍远低于 1ms 预算；同构建 A/B 中 legacy 为 1.149ms，说明该差异包含环境噪声。

### 15.2 同构建 A/B

`tools/render-time-insight-phase3-fullcache-legacy.bat` 用同一构建、同一夹具、同一批次，仅切换 Phase 2.1 legacy 语义色：

- Midnight 1600：legacy 16.595 vs 新 16.761（+1.0%）。
- Gujian 1600：legacy 31.441 vs 新 29.845（新更快）。
- Midnight 2560：legacy 42.795 vs 新 44.150（+3.2%）。
- Gujian 2560：legacy 87.892 vs 新 74.501（新更快）。
- 结论：同构建 A/B 只把 +1.0%～+3.2% 归因于语义色；Gujian 1600/2K 新构建反而更快。Phase 3 与 Phase 2.1 的绝对值差异不能全部归因于语义层，仍有运行批次/热负载因素；但“最终绝对值”仍按预算判定，不把同构建 A/B 当作预算通过。

### 15.3 高频交互

1600×954，P95（ms）。M 2.1 / G 2.1 取 `TIME_INSIGHT_UI_PHASE2_ACCEPTANCE.md` 第 17 节及原始日志；此前误用了 Phase 2 优化前数据，现更正。

| 路径 | M 2.1 | M 3 | M Δ | G 2.1 | G 3 | G Δ | 判定 |
|---|---:|---:|---:|---:|---:|---:|---|
| Hover | 2.943 | 3.301 | +12.2% | 5.494 | 4.863 | −11.5% | 两者均通过 |
| Timeline click | 11.018 | 12.242 | +11.1% | 16.248 | 16.724 | +2.9% | M 通过；G 差 0.3% |
| Session row | 10.471 | 12.014 | +14.7% | 16.502 | 16.562 | +0.4% | M 通过；G 通过 |
| Gap row | 10.495 | 11.489 | +9.5% | 17.415 | 16.927 | −2.8% | M 通过；G 超 1.5% |
| Flow cursor | 11.963 | 12.603 | +5.4% | 18.717 | 20.335 | +8.6% | M 通过；G 超 22% |
| Now line | 3.758 | 3.753 | −0.1% | 5.313 | 5.180 | −2.5% | 两者均通过 |
| Auto page | 14.785 | 15.995 | +8.2% | 14.785 | 15.995 | +8.2% | 两者均通过 ≤16.67 |
| Flow wheel | 15.239 | 16.985 | +11.5% | 27.729 | 28.424 | +2.5% | 整页；非高频目标 |
| Page scroll | 15.184 | 15.564 | +2.5% | 28.772 | 29.643 | +3.0% | 整页；非高频目标 |

- Midnight：6/6 高频路径仍低于 16.67ms，但相对正确 Phase 2.1 基线，hover/timeline/session/gap/cursor 有 5.4%–14.7% 的绝对值回退；不能再用“全部改善”描述。
- Gujian：最终运行 3/6 高频路径通过；session 16.562、hover 4.863、now 5.180 通过；timeline 16.724（差 0.3%）、gap 16.927、cursor 20.335 未过。三次运行 timeline 16.7–18.2、session 16.6–18.5、gap 16.9–19.8、cursor 18.7–24.2，波动明显；不能把单次结果当作稳定通过。
- 自动分页 15.995ms，通过 16.67；但比 Phase 2.1 的 14.785ms 慢 8.2%，按“超过 5% 必须复测”记录为待解释差异。
- 跨批次对照（Phase 2.1 日志 vs Phase 3 最终日志）、同构建 legacy A/B（16.595 vs 16.761 等）必须分开看：前者包含环境差异，后者只说明语义层本身的小幅影响；两者都不掩盖最终绝对值。

### 15.4 根因

- Gujian 主题纹理整页 P95 12.234ms、选择包围盒 7.064ms；Midnight 纹理接近 0。
- Gujian 整页 29.779ms，卡片直接绘制约 10ms P50；剩余为头部、主题纹理、GDI 裁剪/状态切换。
- 2K 缓存 4.461ms 主要来自 2560×1440 场景位图呈现，不是数据重算。
- 语义缓存命中后每次绘制只读字段；没有 SQLite/FlowReport 重算。

---

## 16. 原生资源及内存趋势

最终 `phase3-stress.txt`：

```text
operations=1000
gdi_start=13 gdi_stress=16 user_start=11 user_stress=18
private_start=50233344 private_stress=132280320 private_peak=169017344
working_set_start=76402688 working_set_stress=135557120 working_set_peak=184061952
managed_start=3617328 managed_stress=3736368
custom_composite_count_start=0 peak=1 stress_end=0
custom_composite_bytes_start=0 peak=6105600 stress_end=0
window_bitmap_start=2:12211200 peak=2:29491200 stress=2:12211200
after_close gdi=10 user=12 private=113700864 working_set=117346304
after_reopen gdi=16 user=18 private=126595072 working_set=130408448
after_reopen_200 gdi=16 user=18 private=126627840 working_set=130490368
private_delta=32768 working_set_delta=81920
```

解释：

- GDI 13→16（+3），USER 11→18（+7）；关闭后回到 10/12，重开 16/18，稳定。
- 托管内存 +119KB，重开后再 200 次仅 +0.3KB，属于采样/运行噪声。
- 窗口级位图缓存 2 张 / 12.2MB（1600），2K 峰值 29.5MB。
- 自定义壁纸合成峰值 1 张 / 6.1MB，清理后 0。
- Private/Working Set 在压力后保留约 82MB/59MB 增量，关闭后回落，重开后再 200 次只 +32KB/+82KB；判定为进程级静态图片缓存 + 系统分配器保留，不是持续泄漏。
- 没有以“GDI 不增长”单独证明所有原生资源安全；结论同时参考 Private/Working Set、托管内存和缓存字节。

---

## 17. 标准版与清爽版结果

标准版：

```text
build.bat --verify
→ BUILD OK: artifacts\medal-verify\KeyMouseStats.exe
```

清爽版：

```text
build-clean.bat --verify
→ BUILD OK: artifacts\medal-verify\KeyMouseStats.Clean.exe

tools\render-time-insight-phase3-clean.bat
→ PHASE3 CLEAN RENDER OK
→ artifacts\time-insight-phase3\phase3-clean-edition.png
```

清爽版：

- 真实 `CLEAN_EDITION` 编译，不是标准版模拟。
- 40 checks 通过。
- 无内置 Flow 事件库时显示紧凑胶囊，不显示“心流中查看”。
- 四态、选择、图例、对比度、焦点、禁用分页可用。
- 不依赖艺术资源；固定回退 Midnight 语义。

---

## 18. 全部测试结果

### 18.1 构建

- `build.bat --verify`：通过。
- `build-clean.bat --verify`：通过。

### 18.2 全量逻辑

```text
test.bat --logic-only --rebuild
→ 98 test binaries
→ ALL TESTS PASSED
→ 0 failures
```

关键：

- `RhythmSemanticsTests`: 42。
- `RhythmTimelineLayoutTests`: 273。
- `ThemeSemanticPaletteTests`: 392。
- `TimelineInteractionTests`: 99。
- `DashboardPresentationTests`: 641。
- 其余 93 个逻辑二进制全部通过。

### 18.3 渲染/交互

| 运行 | checks | 结果 |
|---|---:|---|
| 标准 Phase 2 渲染 | 42 | PASS |
| Phase 2 acceptance | 49 | PASS |
| Phase 3 截图/审计 | 80 | PASS |
| 清爽版 | 40 | PASS |
| Phase 3 压力 | 44 | PASS |
| Legacy A/B acceptance | 46 | PASS |
| Phase 1 fullcache | 13 | PASS |

### 18.4 覆盖

- 四态、当前线、历史无 Future、未来不可聚焦。
- Active/Idle/Unrecorded/Future 选择、自动分页、键盘焦点、Esc。
- 13 主题、3 自定义壁纸、清爽版。
- 10 状态 × 3 重点主题；5 尺寸；2K。
- 1000 次混合资源压力 + 关闭/重开 + 200 次复压。
- 语义缓存失效、图例/轨道一致、Future/Unrecorded 可区分、对比度。

---

## 19. 完整改动文件清单及统计

### 19.1 Phase 3 新增

| 文件 | 行数/说明 |
|---|---:|
| `InsightSemanticColors.cs` | 330 行：`ColorContrast` + 语义令牌 + 缓存 |
| `tests/ThemeSemanticPaletteTests.cs` | 148 行：392 项纯逻辑断言 |
| `tools/render-time-insight-phase3.bat` | Phase 3 截图/审计 |
| `tools/render-time-insight-phase3-clean.bat` | 真实清爽版截图 |
| `tools/render-time-insight-phase3-stress.bat` | 1000 次资源压力 |
| `tools/render-time-insight-phase3-acceptance-legacy.bat` | 同构建交互 A/B |
| `tools/render-time-insight-phase3-fullcache-legacy.bat` | 同构建全量 A/B |
| `TIME_INSIGHT_UI_PHASE3_IMPLEMENTATION.md` | 本报告 |
| `TIME_INSIGHT_THEME_SEMANTIC_PALETTE.md` | 调色板报告 |

### 19.2 Phase 3 修改

- `Rhythm.cs`：语义色接入、Future 旧/新起点失效、KPI/轨道/图例/明细/空档/当前线/游标/焦点/分页。
- `InsightsFlow.cs`：删除固定 Flow 颜色，接入语义色；空数据胶囊可读性；范围提示/游标/黄金时段/详情。
- `Dashboard.cs`：时间洞察焦点环语义色；`PaintStepChip` 可选禁用字色。
- `Themes.cs`：主题表面刷新时失效语义缓存。
- `CustomTheme.cs`：新增 `CompositeCacheBytes` 诊断。
- `build.bat`、`build-clean.bat`、`test.bat`：加入新源码/测试。
- `tests/TimeInsightPhase2Render.cs`：Phase 3 截图、审计、对比度抽样、压力、before 快照、Future/聚焦检查。
- `tests/TimeInsightPhase1Render.cs`：legacy palette A/B 开关。
- `tests/RhythmSemanticsTests.cs`：Future 终点/跨午夜 2 项断言。

### 19.3 累计工作区统计

实施前状态已保存到 `artifacts/time-insight-phase3/baseline-status.txt`、`baseline-tracked.diff`、`baseline-diffstat.txt`（包含未跟踪清单）。

当前工作区包含 Phase 1–3 的未提交修改；`git diff --stat`：

```text
ChipLedger.cs                    26
CustomTheme.cs                   19
Dashboard.cs                    155
InsightsFlow.cs                 417
Rhythm.cs                      1618
Themes.cs                        21
build-clean.bat                   2
build.bat                         2
test.bat                          6
tests/HoursRender.cs              3
tests/TimelineInteractionTests.cs 4
合计 1986 insertions / 287 deletions
```

新增未跟踪文件包括：`InsightSemanticColors.cs`、`RhythmLayout.cs`、`RhythmSemantics.cs`、`tests/ThemeSemanticPaletteTests.cs`、`tests/RhythmSemanticsTests.cs`、`tests/RhythmTimelineLayoutTests.cs`、`tests/TimeInsightPhase1Render.cs`、`tests/TimeInsightPhase2Render.cs`、Phase 1/2/3 报告与工具。`_fixtures/`、`m[1]` 未被覆盖。

未修改：`Version.cs`、`FlowAnalyzer.cs`、`ContextCost.cs`、`ActivityTime.cs`、`KmsSchema.cs`、CSV 导出、全局字体规格、主题原始调色板字段。

---

## 20. 尚未解决的问题及技术债务

1. **性能预算未全部通过**：1600/2K 全量仍超；2K 缓存仍超 4ms；1072 全量从 Phase 2.1 的通过变为差 1.6%。
2. **Gujian 高频路径仍不稳定**：timeline/gap/cursor 在 16.7–24.2ms 波动，不能宣称稳定 ≤16.67ms；根因仍是主题纹理 + 半透明卡片 + 跨卡片局部绘制。
3. **静态纹理缓存未落地**：评估认为第二套全尺寸背景缓存的内存/失效复杂度高于收益；保留测量和建议。
4. **自定义壁纸全像素不可保证**：任意壁纸极端亮部仍可能局部低于 4.5:1；当前依赖遮罩、卡片 alpha 和 5.0 辅助安全线。
5. **真实 DPI 未验证**：只有 150% 离屏缩放；100/125/200% 桌面切换仍未做。
6. **时区/DST 未验证**：继续沿用本地墙钟口径。
7. **Tooltip 原生外观**：不同 Windows 主题下仍可能不同。
8. **2K 心流卡留白**：数据少时仍有高度上限，不是功能错误。
9. **Phase 边界**：未实现全站语义色、其他子视图结构重构、SQLite 异步、框选、按选区导出、全站缓存重写、Direct2D。
10. **停止**：完成 Phase 3 后停止，不进入 Phase 4，不升版本，不打包发布，不提交/推送。

---

## 附录：Phase 3 截图与日志

截图目录：`artifacts/time-insight-phase3/`（58 张 PNG）

- 13 主题正常：`phase3-theme-00-midnight.png` … `phase3-theme-12-gujian.png`
- 前后对比：`phase3-before-{midnight|gujian|cream}-normal.png`
- 三主题 10 状态：`phase3-{midnight|gujian|cream}-{normal|active|idle|unrecorded|future|cursor|focus|noflow|norecord|pagination-disabled}.png`
- 尺寸：`phase3-size-{1072x724|1600x954|1920x1080|2560x1440|911x485-150}.png`
- 2K：`phase3-gujian-2k.png`
- 自定义：`phase3-custom-{light|dark|complex}-normal.png`、`phase3-custom-complex-active.png`
- 清爽版：`phase3-clean-edition.png`
- 审计：`phase3-palette-audit.png`

日志：

- `phase3-interactions.txt`
- `phase3-paint-stages.txt`
- `phase3-fullcache.txt`
- `phase3-fullcache-legacy.txt`
- `phase3-legacy-interactions.txt`
- `phase3-stress.txt`
- `phase3-palette-audit.csv`
- `phase3-theme-color-matrix.csv`
- `phase3-contrast-samples.txt`
- `phase3-logic-tests.txt`
