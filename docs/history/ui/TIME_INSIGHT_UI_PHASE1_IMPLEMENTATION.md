# 时间洞察 UI 2.0 第一阶段实施报告

> 项目：`C:\YaoYao\game\键鼠统计`（根目录 WinForms V3）
> 版本：`3.5.0`
> 日期：2026-12-02
> 依据：`TIME_INSIGHT_FRONTEND_RESEARCH.md` 及当前源码
> 阶段：仅第一阶段视觉、布局、心流模块重构；未进入第二阶段。

> **Phase 1.1 追加说明（2026-12-03）**：验收阶段把 2K 心流卡上限从 340 调到 600、轨道上限从 160 调到 420，并收紧了顶部留白、明细表宽度、空档卡文案和滚动条状态。本文第 5.3 / 5.5 节的 340 / 160 是 Phase 1 原值；最终几何、测试与性能证据以 `TIME_INSIGHT_UI_PHASE1_ACCEPTANCE.md` 为准。

---

## 1. 本轮修改摘要

本轮完成了「时间洞察 · 单日时间轴」的第一阶段基础重构：

1. 新增 `RhythmToolbarLayout` / `RhythmTimelineLayout` 两个纯布局对象，统一工具栏、KPI、时间轴、明细、空档、心流卡、心流轨道、滚动条的几何与分页。
2. 移除「心流卡外壳跟随 `ElasticH` 拉伸、内部内容固定 y」的空壳结构；心流卡改为内容驱动高度，常规 204px、最大 340px，轨道 48–160px 自适应，不再因空间不足整卡消失。
3. 新增时间洞察专用字体（28/24/13/15/13/12/13px），不修改全局 `_fH2`/`_fNum2`；KPI 改为大数字 + 小单位基线对齐，支持 `--`、`无时间记录`、`未定位`、`0`、`段` 等状态。
4. 单日时间轴增加仅本页的内容视口、纵向滚动和自绘滚动条；工具栏固定，KPI/时间轴/明细/空档/心流统一裁剪、统一滚动偏移、统一命中坐标。
5. 明细改为「开始 / 结束 / 持续时长」三列 + 表头 + 固定时间列 + 右对齐时长；行数由 `LayoutFrame.CalcVisibleRows` 按高度计算，分页保留；段长分档在宽卡放右侧、窄卡放底部。
6. 最长空档增加 Top 3 横向时长条；`专注占比（活跃/观测）` 仅改名为 `观测活跃占比`，公式未变；`工间休息` 改为 `长空闲次数 · ≥15 分钟`，公式未变。
7. 心流卡增加「专注分 41 / 100」、评分说明、视口状态（聚焦/自定义/全天）、「全天」复位按钮；黄金时段按日期显示「今日/当日」；`深度连击` 改为 `最长深度心流`，时长改用中文分钟精度。
8. 工具栏按实际文字宽度装箱，`Cw` 不足时换行；紧凑高度下侧栏压缩导航并隐藏非必要快捷键说明，避免与主题选择器重叠。
9. 增加纯布局测试、离屏多主题渲染脚本和滚动/紧凑高度 assertion。

**未做**：未改统计公式、数据库结构、采集逻辑、专注分/四态算法、CSV 格式；未改全局主题调色板；未进入第二阶段。

---

## 2. 修改前基线

### 2.1 工作区状态（修改前）

```text
?? TIME_INSIGHT_FRONTEND_RESEARCH.md
?? _fixtures/
?? m[1]
```

`_fixtures/`、`m[1]` 是本次之前已存在的未跟踪文件，未触碰。

### 2.2 基线环境

- Windows，.NET Framework 4.x，系统自带 `csc.exe` 4.0.30319。
- 无 `.csproj/.sln`，根目录平铺源码，`build.bat` 显式列出源文件。
- 测试运行环境屏幕：`1707×1067`（`DashboardPresentationTests` 输出）。
- 未启动真实桌面面板；基线截图由离屏渲染生成，见 2.3。

### 2.3 基线截图（改造前）

输出目录：`artifacts/time-insight-phase1/`

| 文件 | 内容 |
|---|---|
| `before-midnight-1600x954.png` | 午夜蓝 · 1600×954 · 单日时间轴 · 有数据 |
| `before-gujian-1600x954.png` | 琴心剑魄 · 1600×954 · 单日时间轴 · 有数据 |
| `before-midnight-1072x724.png` | 午夜蓝 · 1072×724 · 心流卡未出现 |
| `before-midnight-1920x1080.png` | 午夜蓝 · 1920×1080 |
| `before-midnight-2560x1440.png` | 午夜蓝 · 2560×1440 · 心流卡底部大空白 |
| `before-midnight-1366x768-150.png` | 2049×1152 物理 / 1366×768 逻辑 @150% |
| `before-midnight-911x485-150.png` | 1366×728 物理 / 约 911×485 逻辑 @150% |
| `before-flow-empty-1600x954.png` | 标准版无数据 |

基线截图均为**离屏渲染**，不是真实 DPI 桌面验收。

---

## 3. 实际改动文件清单

### 3.1 修改（tracked）

| 文件 | 改动 |
|---|---|
| `ChipLedger.cs` | 增加 `Count`、`SetOffsetY`、`PruneOutsideFrom`；支持滚动后的内容 chip 偏移与裁剪。 |
| `Dashboard.cs` | 新增时间洞察专用字体字段/初始化/释放；`PaintTabs` 紧凑高度；`ContentMouse` 滚动感知；鼠标滚轮/按下/移动/抬起接入页面滚动；Tab 后 `EnsureInsightChipVisible`。 |
| `InsightsFlow.cs` | 心流卡改为由 `RhythmTimelineLayout` 驱动；评分/说明/视口/复位/成本/轨道/详情重排；`FlowDurationCn`；历史「当日黄金时段」；`FlowTrackHit` 滚动感知。 |
| `Rhythm.cs` | 工具栏响应式；`PaintRhythmTimeline` 重写；KPI/时间轴/明细/空档/滚动条绘制；页面滚动状态与拖拽；`HourChartRect`/日历偏移；`RhythmFlowResetChipId`。 |
| `Themes.cs` | 主题选择器标签/色点在紧凑高度下上移。 |
| `build.bat` | 源文件列表加入 `RhythmLayout.cs`。 |
| `build-clean.bat` | 同上。 |
| `test.bat` | 核心源加入 `RhythmLayout.cs`；测试/渲染列表加入新增测试。 |
| `tests/HoursRender.cs` | 适配动态工具栏高度；卡片几何在切换视图后重新取。 |
| `tests/TimelineInteractionTests.cs` | 黄金时段前缀改为「今日/当日」两支断言。 |

### 3.2 新增

| 文件 | 作用 |
|---|---|
| `RhythmLayout.cs` | `RhythmToolbarSlot`、`RhythmToolbarLayout`、`RhythmTimelineLayout` 纯布局。 |
| `tests/RhythmTimelineLayoutTests.cs` | 261 项布局/滚动/分页/工具栏断言。 |
| `tests/TimeInsightPhase1Render.cs` | 离屏多尺寸/多主题/心流有数据/无数据/空数据截图、滚动截图、性能采样。 |
| `tools/render-time-insight-phase1.bat` | 把渲染输出固定到 `artifacts/time-insight-phase1`，避免写 `previews/`。 |

### 3.3 `git diff --stat`

```text
 ChipLedger.cs                     |  26 +-
 Dashboard.cs                      |  61 +++-
 InsightsFlow.cs                   | 200 +++++++------
 Rhythm.cs                         | 573 ++++++++++++++++++++++++++++++++------
 Themes.cs                         |  20 +-
 build-clean.bat                   |   2 +-
 build.bat                         |   2 +-
 test.bat                          |   6 +-
 tests/HoursRender.cs              |   3 +-
 tests/TimelineInteractionTests.cs |   4 +-
 10 files changed, 699 insertions(+), 198 deletions(-)
```

以上不含 4 个未跟踪新增源/测试/脚本文件。

---

## 4. 新增与修改的类、方法、字段

### 4.1 `RhythmLayout.cs`

- `RhythmToolbarSlot`：`Width`、`RightAligned`、`Rect`。
- `RhythmToolbarLayout`：`Slots`、`Rows`、`Height`；`Pack(cw, gap, rowGap, rowHeight, widths, rightAligned)`。
- `RhythmTimelineLayout`：
  - 常量：`PageX`、`SectionGap`、`KpiGap`、`DetailHeaderHeight`、`DetailFooterBinsRight/Bottom`、`SessionRowHeight=26`、`DetailMinHeight=232`、`DetailMinHeightBinsRight=192`、`DetailMaxHeight=560`、`GapsHeight=210`、`FlowMinDataHeight=204`、`FlowEmptyHeight=96`、`FlowMaxHeight=340`、`FlowTrackTopOffset=116`、`FlowTrackBottomReserve=40`、`FlowTrackMinHeight=48`、`FlowTrackMaxHeight=160`、`BottomPad=12`、`ScrollBarWidth=6`。
  - 字段：`Viewport`、`KpiCards[4]`、`Timeline`、`Sessions`、`Gaps`、`Flow`、`FlowTrack`、`FlowDetail`、`ScrollTrack`、`ScrollThumb`、`ContentHeight`、`MaxScroll`、`Scroll`、`KpiColumns/Rows`、`StackedDetails`、`BinsRight`、`SessionPageSize/Pages/Page/Rows`。
  - `Compute(...)`：纯函数，无 Graphics/窗体依赖。

### 4.2 `Rhythm.cs`

新增/修改：

- 字段：`_rhythmToolbar`、`_rhythmToolbarHeight`、`_rhythmToolbarHeightView`、`_insightLayout`、`_insightScroll`、`_insightScrollDragging`、`_insightScrollDragOffset`、`_insightScrolledContent`、`_insightContentChipStart/End`。
- 常量：`RhythmFlowResetChipId=1090`、工具栏几何常量。
- 方法：`PaintRhythmBar`（重写）、`MeasureSegmentGroupWidth`、`StatsRangeChipsWidth`、`RhythmContentTop`、`RhythmToolbarOffset`、`RhythmToolbarHeightForCurrentView`、`HourChartRect`（动态）、`PaintRhythmTimeline`（重写）、`MeasureInsightKpiHeight`、`PaintInsightKpis`、`PaintInsightDayTrack`、`PaintInsightSessions`、`PaintInsightGaps`、`PaintInsightScrollbar`、`PaintInsightMetricValue`、`FontAscent`、`InsightMouse`、`SetInsightScroll`、`BeginInsightScrollDrag`、`DragInsightScroll`、`EndInsightScrollDrag`、`EnsureInsightChipVisible`。
- `ApplyRhythmChip` 增加 `1090` 全天复位。
- `SetRhythmView`、`StepInsightDay`、`DrillToDay` 重置滚动。

### 4.3 `InsightsFlow.cs`

- `_flowViewCustom`：区分「聚焦视图」/「自定义视图」。
- `PaintFlowBoard(Graphics, RhythmTimelineLayout)`：新签名；卡片、标题、视口、复位、评分、说明、成本、比例条、轨道、详情。
- `PaintFlowScore`、`FlowViewportLabel`、`FlowClockText`、`FlowDurationCn`。
- `FlowGoldenLine`：历史日期用「当日黄金时段」。
- `PaintFlowCosts`：改为接收 `costX/costW/maxLines`，文字省略；不再越界画。
- `PaintFlowBar`：去掉外部 `out legendEnd`，图例用 `_fInsightSmall`。
- `PaintFlowTrack(RectangleF, FlowBoardData)`：使用传入动态轨道；刻度 `_fInsightSmall`。
- `FlowTrackHit`：加滚动偏移与视口判断。

### 4.4 `Dashboard.cs`

- 新字体字段：`_fInsightMetric`（Segoe UI 28 Bold）、`_fInsightMetricCompact`（24 Bold）、`_fInsightUnit`（YaHei 13）、`_fInsightHeading`（YaHei 15 Bold）、`_fInsightBody`（YaHei 13）、`_fInsightSmall`（YaHei 12）、`_fInsightTime`（Consolas 13）、`_fInsightAxis`（Segoe UI 11）。
- `RebuildFonts`/置空/Dispose 均纳入生命周期；不修改全局字体。
- `PaintTabs`：`FrameH<600` 时导航起点 126、行距 32，隐藏快捷键提示，仅保留版本行。
- `ContentMouse`：`_insightScrolledContent` 为真时加 `_insightScroll`。
- 鼠标：滚轮优先心流缩放，否则页面滚动；滚动条按下/拖动/抬起；Tab 后确保内容 chip 可见。
- `PaintRhythmCalendar` 使用工具栏偏移后的 `cardTop/gridY/summaryTop`。
- `HourChartRect` 使用 `RhythmContentTop` 与 `PageBottom`，不再固定 150/350；24h/矩阵统计卡改取 `HourChartRect().Bottom + 14`。

### 4.5 `Themes.cs`

- `ThemePickerLabelTop`、`ThemePickerDotTop`：`FrameH<600` 时上移到 `FrameH-100` / `FrameH-68`，避免与压缩侧栏导航重叠。

### 4.6 `ChipLedger.cs`

- `Count`、`SetOffsetY`、`Add` 应用偏移、`PruneOutsideFrom` 删除不可见内容 chip；默认偏移 0，其他页面行为不变。

---

## 5. 新布局模型与空间分配公式

### 5.1 内容坐标系

- 页面内容原点仍为 `(Cx=24, Cy=98)`，窗口整体由 `g.ScaleTransform(_s,_s)` 缩放。
- 工具栏固定在 `y=98`，高度由 `RhythmToolbarLayout` 计算（32 或 70 等）。
- 内容视口：
  ```text
  viewportTop    = 98 + toolbarHeight + 20
  viewportBottom = PageBottom
  viewport       = (24, viewportTop, Cw, PageBottom - viewportTop)
  ```
- 基准 1072×724、工具栏 32 时：`viewportTop=150`，与旧版内容起点一致。

### 5.2 KPI

```text
columns = Cw >= 800 ? 4 : Cw >= 420 ? 2 : 1
kpiHeight = max(84, 10 + labelHeight + 7 + metricHeight + 10)
kpiWidth  = (Cw - 12*(columns-1)) / columns
```

`kpiHeight` 由实际 `_fInsightBody` 标签和 `_fInsightMetric` 数字测量得出；本轮实测约 84px。

### 5.3 纵向分配

```text
timelineHeight = 140（区间） / 190（强度）
detailMin = BinsRight ? 192 : 232
detailNeeded = 62 + footer + 8 + min(sessionCount,20)*26
detailHeight = BinsRight ? clamp(max(detailMin, detailNeeded),192,560) : 232
flowHeight = flowHasData ? 204 : 96
baseBottom = timeline.Bottom + 12 + detailBlock + 12 + flowHeight
extra = max(0, viewportBottom - 12 - baseBottom)

若明细仍有未显示完的会话：
    detailHeight += min(extra, 560 - detailHeight)
    extra -= ...
flowHeight += min(extra, 340 - flowHeight)
```

- 明细优先增长，其次心流；明细在数据不足时收敛，不为了填满而无限拉高。
- 1600×954 基准：KPI 84 + 时间轴 140 + 明细 198 + 空档 210 + 心流 204 + 间距 → 约 674 内容高，视口 670，仅约 4px 滚动。
- 2560×1440：内容约 810–910，视口 1208；在仅有 4 条合成会话时页面下方仍会有数据驱动的空白，这是本轮有意不再用空壳卡片填满的结果。

### 5.4 明细/空档双列

```text
StackedDetails = Cw < 760
side-by-side: Sessions = 7/12 * (Cw-12), Gaps = 5/12 * (Cw-12)
stacked:     Sessions = Cw, Gaps 在下方，高 210
BinsRight = Sessions.Width >= 620
```

- `BinsRight` 时表格占左 56%，四档段长卡放右侧；否则放表格底部。
- 空档卡固定 210 高，与明细同行时取两者较大高度，避免空档卡被明细拉高后出现大块内部空白。

### 5.5 心流内部

```text
FlowTrackTop = Flow.Y + 116
FlowTrackHeight = clamp(Flow.Height - 116 - 40, 48, 160)
FlowDetail = FlowTrack.Bottom + 20
```

- 顶部 116px 容纳：标题/视口/复位 22、评分 34、说明 18、比例条+图例 26、间距。
- 轨道下方 20px 给时间刻度/详情，剩余为卡片底部留白。
- 204px 卡片 → 48px 轨道；340px 卡片 → 160px 轨道。

---

## 6. 页面滚动与坐标转换

### 6.1 绘制

```text
g.SetClip(new RectangleF(0, viewport.Top, Cx + Cw + 28, viewport.Height))
g.TranslateTransform(0, -scroll)
_chipLedger.SetOffsetY(-scroll)
... 绘制 KPI / 时间轴 / 明细 / 空档 / 心流 ...
_chipLedger.PruneOutsideFrom(contentStart, viewport)
_chipLedger.SetOffsetY(0)
g.Restore(state)
PaintInsightScrollbar(...)
```

- 工具栏、页头、侧栏、底部导出不在裁剪/平移范围内。
- 内容 chip 以滚动后的屏幕矩形登记；完全离开视口的 chip 被移除，不会响应点击。
- `ContentMouse()` 在内容绘制期间加 `scroll`，因此 `PaintStepChip`/`PaintSegmentGroup` 的 hover 与点击使用同一坐标。
- `_timelineDrag.Track` 保持未滚动内容坐标；`FlowTrackHit(cx,cy)` 在内部加 `scroll` 并检查视口。

### 6.2 滚动条

- 只在 `MaxScroll > 0` 时出现，位于内容右边界外 `Cx+Cw+8`，宽 6px。
- 轨道 18 alpha `Ctext`，滑块 105 alpha `Csub`。
- 支持拖动滑块、点击轨道翻页（0.85 视口高）；滚轮在非心流轨道区域滚动 48px/格。
- 心流轨道内滚轮仍执行 `TimelineDrag.Wheel` 缩放，不抢图表操作。

### 6.3 键盘/焦点

- `Tab/Shift+Tab` 改变 `_chipFocus` 后调用 `EnsureInsightChipVisible()`。
- 仅当焦点在内容 chip 区间内才调整滚动，工具栏/页脚固定元素不会被滚走。
- 隐藏内容 chip 被 `PruneOutsideFrom` 移除，Tab 不会落到视口外不可见控件。

### 6.4 失效与残影

- 滚动调用 `Invalidate()`，整窗场景缓存重建；没有保留旧滚动位置的局部残影。
- `_insightScroll` 在切子视图、切日期、下钻时归零；窗口缩放后由布局 `Clamp` 到新 `MaxScroll`。
- 场景缓存生命周期未改。

---

## 7. 新字体规格与资源生命周期

| 字段 | 字体 | 字号 | 用途 |
|---|---|---:|---|
| `_fInsightMetric` | Segoe UI Bold | 28 | KPI 数字、专注分 |
| `_fInsightMetricCompact` | Segoe UI Bold | 24 | 窄卡/长数字回退、空档小卡数值 |
| `_fInsightUnit` | Microsoft YaHei UI | 13 | 时/分/秒/段/% 单位 |
| `_fInsightHeading` | Microsoft YaHei UI Bold | 15 | 模块标题 |
| `_fInsightBody` | Microsoft YaHei UI | 13 | 标签/正文 |
| `_fInsightSmall` | Microsoft YaHei UI | 12 | 图例/辅助/表头 |
| `_fInsightTime` | Consolas | 13 | 开始/结束/时长列 |
| `_fInsightAxis` | Segoe UI | 11 | 备用轴标签 |

- 全部在 `RebuildFonts()` 创建；加入 `previous` 数组和 `OnFormClosed` Dispose 数组。
- DPI 改变时 `ApplyScale → RebuildFonts` 重建；字体仍是逻辑像素，由唯一 `ScaleTransform(_s)` 缩放。
- 未修改全局 `_fH2`、`_fNum2` 尺寸；未在 `Paint` 内创建新 Font。
- GDI+ 无 tabular figures，时间列用 `Consolas` + 固定矩形 + 右对齐，而非伪造 CSS 能力。

---

## 8. KPI 改造结果

- 四张卡仍取现有数据：
  - `ActiveSeconds`
  - `MeanSession`
  - `max(Session.Seconds)`
  - `LongGaps(day, 900).Count`
- 数值字符串仍来自 `ActivityMonitor.FormatDuration` 或 `count + " 段"`，精度/舍入未改。
- 数字与单位分段绘制：数字 28px 颜色（绿/橙），单位 13px `Csub`，按 `FontAscent` 基线对齐。
- 例：`8 时 21 分`、`2 时 20 分`、`3 时 26 分`、`2 段`。
- `--`、`无时间记录`、`未定位` 使用 `_fInsightHeading`，不拆分。
- 超长数值自动降为 24px；仍超宽时 `TextFit.Ellipsis` 截断，不重叠。
- 宽度 `<800` 自动 2×2；`<420` 单列；卡片高度由字体测量得 84，不再固定 73。
- 由于使用页面专用字体，未影响其他页面。

---

## 9. 心流卡改造结果

### 9.1 结构

`FlowBoardRect` 已删除；`PaintFlowBoard(Graphics, RhythmTimelineLayout)` 使用统一 `Flow`/`FlowTrack`/`FlowDetail`：

1. 标题 + 视口状态 + 「全天」复位（chip id 1090）。
2. 专注分 `41 / 100` + 产品说明。
3. 黄金时段 + 对应应用平均打断损耗（最多 2 行，宽度不足时省略）。
4. 三态比例条 + 图例。
5. 动态高度分钟轨道。
6. 时间刻度 + 游标详情/操作提示。

### 9.2 结果

- 有数据常规高度 204px，2K 最大 340px；轨道 48–160px，不再固定 22px。
- 1072×724 不再整卡消失；位于内容下方，可通过滚动条/滚轮访问（`after-midnight-1072x724-scrolled.png`）。
- 无数据/清爽版使用内容驱动的 96px 小卡 + 胶囊，不再生成数百像素空壳。
- 专注分显示真实 0–100 的整数；72/15/15 权重、Idle 排除、取整方式未改。
- 「深度连击」→「最长深度心流」；时长 `0 分 / 1 时 25 分`，分钟精度与旧 `FlowDuration` 一致。
- 黄金时段：今天「今日黄金时段」，历史「当日黄金时段」；应用名来自原 `PrimaryProcess`/`SessionAt`。
- 视口：`聚焦视图 · 09:20—18:20` / `自定义视图` / `全天 · 00:00—24:00`；「全天」调用 `ResetView`。
- 空数据/不可用不再伪造柱/数据。

---

## 10. 自适应明细结果

- 表头：开始 / 结束 / 持续时长。
- 行高 26px；时间列 `Consolas` 固定宽，时长列右对齐。
- 每页行数由 `LayoutFrame.CalcVisibleRows` 计算，不再固定 3；分页仍保留。
- 当前页越界自动夹取；日期/视图切换重置。
- 段长分档：
  - 宽卡（会话区 ≥620）放右侧，表格占左 56%。
  - 窄卡放底部，仍复用 `ReportDesign.SegmentBins` 与 `ShortShare`。
  - 0 次仍画空进度条。
- 最长空档：
  - 保留 `TimeInsights.LongGaps(day,900)` 与降序 Top 3。
  - 每条增加同比例横向时长条；时间左对齐、时长右对齐。
- 文案：
  - `专注占比（活跃/观测）` → `观测活跃占比`。
  - `工间休息 · ≥15 分钟` → `长空闲次数 · ≥15 分钟`。
  - 说明补充「活跃占比不含未观测时间」。
- 公式未改：`ActiveSeconds/(ActiveSeconds+IdleSeconds)`。

---

## 11. 多主题兼容结果

生成/检查主题：

| 文件 | 主题 | 结果 |
|---|---|---|
| `after-midnight-1600x954.png` | 午夜蓝 | 深色层级、KPI、明细、心流正常 |
| `after-gujian-1600x954.png` | 琴心剑魄 | 青金原画、半透明大卡、角饰保留；文字可读 |
| `after-cream-1600x954.png` | 奶油手账 | 浅色底、深色数字、段长卡正常 |
| `after-blueprint-1600x954.png` | 蓝图工坊 | 直角卡片、蓝色强调正常 |
| `after-nikki-1600x954.png` | 暖暖 | 浅色半透明卡、主题圆角正常 |
| `after-custom-1600x954.png` | 自定义测试壁纸 | 调色板/圆角/分页面合成路径生效；测试壁纸本身较暗，原画显示较克制 |

- 所有颜色来自 `ArtTheme.Current`；未写死午夜蓝覆盖。
- 卡片的 `PaintCardBase` 宽高阈值仍生效：1600 下 KPI 卡宽 331 <400，保持纯色；大卡 1360 宽进入半透明 glass。1600 截图检查无材质突变。
- 主题选择器在紧凑高度上移，未与导航重叠。
- 未改 13 套调色板、9 套美术、自定义壁纸资源或缓存机制。
- `after-flow-clean-edition.png` 是**离屏模拟**：用标准版构建的 `PaintCardBase + DrawFlowCapsule(CleanHint)` 组合，不是 clean 编译运行；原因见 17。

---

## 12. 各窗口尺寸实际布局结果（离屏/几何）

| 逻辑客户区 | Cw | KPI | 工具栏 | 滚动 | 心流 | 证据 |
|---|---:|---|---|---|---|---|
| 1072×724 | 832 | 1×4 | 1 行 | 需要（约 270） | 下方可滚动访问 | `after-midnight-1072x724.png`、`-scrolled.png` |
| 1280×693 | 1040 | 1×4 | 1 行 | 需要 | 可滚动 | `RhythmTimelineLayoutTests` |
| 1366×768 @150% | 1126 | 1×4 | 1 行 | 需要 | 可滚动 | `after-midnight-1366x768-150.png` |
| 1600×954 | 1360 | 1×4 | 1 行 | 约 4px | 完整可见 | `after-midnight-1600x954.png` |
| 1920×1080 | 1680 | 1×4 | 1 行 | 小 | 完整可见 | `after-midnight-1920x1080.png` |
| 2560×1440 | 2320 | 1×4 | 1 行 | 无 | 完整可见；数据少时页面下方有空余 | `after-midnight-2560x1440.png` |
| 911×485 @150% | 671 | 2×2 | 2 行 | 需要 | 下方可滚动；侧栏压缩 | `after-midnight-compact.png` |
| 320/419/799/800 | - | 1/1/2/4 列 | 装箱 | 由布局测试覆盖 | 正尺寸 | `RhythmTimelineLayoutTests` |

- 工具栏换行阈值由实际文字宽度装箱，不以物理分辨率判断。
- 1072 下四卡仍 1×4；911 下 2×2；800/799 断点由测试钉住。
- 1072/911 的心流卡未消失，位于内容以下，滚动可达。
- 2K 的页面下方空白是「仅 4 条合成会话 + 明细收敛」的数据驱动结果；不是卡片内部空壳。

---

## 13. 测试命令及完整通过/失败统计

### 13.1 构建

```text
build.bat --verify        → BUILD OK: artifacts\medal-verify\KeyMouseStats.exe
build-clean.bat --verify  → BUILD OK: artifacts\medal-verify\KeyMouseStats.Clean.exe
```

两条均使用 `warnaserror+`，无 warning/error。

### 13.2 逻辑测试

```text
test.bat --logic-only
```

结果：**95 个测试二进制全部 PASS，139 秒，0 failures**。

关键项：

| 测试 | 结果 |
|---|---|
| `FlowAnalyzerTests` | 88 checks PASS |
| `TimelineWindowTests` | 83 checks PASS |
| `TimelineInteractionTests` | 99 checks PASS |
| `LayoutMetricsTests` | 499 checks PASS |
| `RhythmTimelineLayoutTests` | 261 checks PASS |
| `DashboardPresentationTests` | 641 checks PASS（96–192 DPI 窗口/缓存） |

### 13.3 渲染测试

```text
tools\render-time-insight-phase1.bat regression InsightsRender
→ Insights render: 101 checks PASS

tools\render-time-insight-phase1.bat regression HoursRender
→ Hours render: 196 checks PASS

tools\render-time-insight-phase1.bat after TimeInsightPhase1Render
→ TimeInsightPhase1Render: 10 checks PASS
```

`InsightsRender`/`HoursRender` 输出写入 `artifacts/time-insight-phase1/regression`，未写 `previews/`。<br>
（注：在加入 wrapper 之前的一次 `InsightsRender` 曾按默认路径写入被 `.gitignore` 忽略的 `previews/`；未触碰任何 tracked 源码/资源。最终证据均来自 `artifacts/`。）

### 13.4 新增断言覆盖

- 7 组窗口尺寸 + 小笔记本 + 极窄/断点；
- KPI 列数 1/2/4；矩形正尺寸、无重叠；
- 心流卡始终存在；轨道最小高度；轨道/详情位于卡内；
- 滚动范围、滚动条、滚动位置夹取；
- 明细分页容量/当前页/本页行数；
- 工具栏 832 单行、671 两行、超宽夹取、槽位不重叠。

---

## 14. 性能对比结果

测量方式：离屏 `OnPaint`，1600×954，午夜蓝，合成会话/心流数据，每次强制失效场景缓存，12 个有效样本；与改造前同一代码路径（非真实桌面 DWM）。

| 阶段 | P50 | P95 | GDI 对象 |
|---|---:|---:|---|
| 改造前初始基线（console 记录） | 9.289 ms | 10.012 ms | 未采样 |
| 改造后（early，`after-perf-baseline.txt`） | 10.888 ms | 11.719 ms | 16 → 16 |
| 改造后（final，`after-perf.txt`） | 10.698 ms | 11.199 ms | 16 → 16 |

- 相对初始基线，P95 约 **+11.9%**（final）/ +17.1%（early）；P50 约 +15%。
- 目标「P95 增幅 ≤10%」**未稳定达成**；后续重复运行 P95 在 11.2–13.8 ms 间波动，改造前只有一次基线样本，测量噪声较大。
- GDI 对象 16→16，未见持续增长；无每次绘制新建 Font；无绘制内数据库读取；无主题资源每秒解码。
- 增量主要来自更大的数字字体/更多表格文字/更长的动态心流轨道；不是统计重算或资源解码。
- 该结果作为风险记录，不作为“已达标”声明。

---

## 15. 是否影响其他页面

- **未修改**全局 `_fH2`/`_fNum2` 尺寸；新增字体只在时间洞察使用。
- `PaintCardBase`、`PaintSegmentGroup`、`PaintStepChip`、`PaintStatsRangeChips` 的签名/默认行为未改；仅时间洞察传新几何。
- `ChipLedger` 默认 offset=0，其他页面行为不变；新增裁剪只在时间洞察内容段调用。
- `ContentMouse` 仅当 `_insightScrolledContent=true` 时加滚动；其他页面为 false。
- `PaintTabs` 与 `PaintThemePicker` 的紧凑分支在 `FrameH<600` 时对所有页面生效；这是共享侧栏改动，可能影响其他页面的小屏视觉，需在下一轮做其他页 911×485 冒烟。
- `HourChartRect` 动态化影响 24h/作息矩阵；`HoursRender` 196 checks 通过。
- `InsightsRender` 101 checks 通过；时间洞察其他子视图正常渲染。
- 完整逻辑测试 95 个二进制通过。

---

## 16. 是否修改业务统计逻辑

**没有。**

未修改：

- `ActivityTracker` 活跃/空闲阈值、会话分段、锁屏/休眠/断连规则。
- `TimeInsights.HasTime/MeanSession/LongGaps`。
- `FlowAnalyzer` 四态判定、70/15/15 专注分、Deep 10 分钟降级、Idle 排除。
- `ContextCost` 干扰源/恢复判据。
- `ReportDesign.SegmentBins/ShortShare`。
- `StatsTimeRangeResolver`。
- CSV 导出格式/内容（`TimeInsights.Export`、`ExportCsv` 未改）。

只改了展示层名称/字号/布局/顺序：

- `深度连击` → `最长深度心流`（同一 `LongestDeepMs`）。
- `今日黄金时段` → 历史日期 `当日黄金时段`。
- `专注占比（活跃/观测）` → `观测活跃占比`（同一公式）。
- `工间休息` → `长空闲次数 · ≥15 分钟`（同一 `gaps.Count`）。
- 心流时长 `0m/1h30m` → `0 分/1 时 30 分`（同一分钟精度）。

---

## 17. 当前风险和未解决问题

1. **24h/作息矩阵/活跃日历在约 911×485 逻辑高度仍没有页面滚动**：本轮滚动只接入单日时间轴；这三个子视图在极矮窗口仍可能裁切。需要第二阶段统一或明确降级。
2. **2K + 少量会话时页面下方仍有空白**：明细/空档按内容收敛，不再用空壳卡片填满；这是有意的，但“大窗口空间利用率”仍可继续优化（如增加有效行/轨道/间距策略）。
3. **性能目标未稳定达成**：P95 +11.9%（final）至 +17%（early），高于 10% 目标；GDI 稳定。需后续做更严格的同进程/多次采样或精简文本绘制。
4. **无真实 DPI 桌面视觉验收**：所有截图均为离屏；`DashboardPresentationTests` 只验证窗口/缓存逻辑，不代表 150%/200% 实际观感。
5. **`after-flow-clean-edition.png` 是模拟组合**，不是 clean 编译运行；clean 版实际提示路径由 `#if CLEAN_EDITION` 控制，源码未改。
6. **自定义主题截图使用生成的测试壁纸**，只验证路径/令牌/合成，不代表用户真实壁纸效果。
7. **心流四态颜色仍为固定色**，未做全局语义令牌；古剑/碧血下仍有色系差异（第二阶段）。
8. **时间轴仍未增加当前时间线、未采集/未来纹理、选中联动**；按任务边界暂缓。
9. **FlowBoard SQLite 读取/标签回写仍在 UI 线程**；未改，属后续性能项。
10. **紧凑侧栏隐藏快捷键说明**（`FrameH<600`），键盘提示可发现性下降；核心导航与主题入口保留。
11. **`PaintFlowCosts` 在极窄宽度可能省略干扰源**（只保留不重叠的内容），未做换行扩展。
12. **`PaintInsightGaps` 的底部说明与胶囊间距较紧**，浅色主题下需要继续目视微调。

---

## 18. 与初始方案的差异

| 初始要求 | 实际 |
|---|---|
| 新增时间洞察布局模型 | 完成 `RhythmToolbarLayout` + `RhythmTimelineLayout` |
| 消除绝对纵坐标耦合 | 时间轴/KPI/明细/空档/心流均由布局对象驱动；`FlowBoardRect` 删除 |
| KPI 80–88 | 实测 84 |
| 时间轴 130–150 | 区间 140；强度 190 |
| 明细 180–240 | 232（窄/底部 bins）/192–560（宽/右侧 bins） |
| 心流 200–280、上限 340 | 204–340；轨道 48–160 |
| 明细行数自适应 | 完成，分页保留 |
| 滚动 | 完成于单日时间轴；24h/矩阵/日历未接入 |
| 工具栏响应式 | 完成，按实测文字宽度换行 |
| 侧栏极端高度 | 压缩导航 + 隐藏非必要提示 |
| 多主题 | 午夜蓝/古剑/奶油/蓝图/暖暖/自定义截图 |
| 心流四态/当前线/选中联动 | 按边界暂缓，未做 |
| 性能 ≤10% | 未稳定达成，已记录实际数据 |

---

## 19. 后续建议（不进入实施）

1. 第二阶段统一「时间洞察」四个子视图的滚动/视口，避免 24h/矩阵/日历在 911×485 仍裁切。
2. 为心流增加当前时间线、未采集/未来区分、轨道与明细选中联动；复用现有 `TimelineWindow/FlowBoardData`。
3. 把心流四态色、活跃/空闲语义色抽成页面级语义令牌；保持主题强调色可派生。
4. 对时间洞察做同进程多轮性能采样，拆分文本/轨道/背景耗时；目标 P95 回到 ≤10%。
5. 将 `FlowBoard` SQLite 读取/标签回写移出 UI 线程（需保留 generation/cancellation）。
6. 在真实 100%/125%/150%/200% 桌面上补验收，尤其是艺术主题半透明卡片的实际对比度。
7. 评估紧凑侧栏隐藏快捷键说明的可发现性，必要时改为可展开提示。

---

## 20. 截图索引

目录：`artifacts/time-insight-phase1/`

### 改造前

- `before-midnight-1600x954.png`
- `before-gujian-1600x954.png`
- `before-midnight-1072x724.png`
- `before-midnight-1920x1080.png`
- `before-midnight-2560x1440.png`
- `before-midnight-1366x768-150.png`
- `before-midnight-911x485-150.png`
- `before-flow-empty-1600x954.png`

### 改造后

- `after-midnight-1600x954.png`
- `after-gujian-1600x954.png`
- `after-midnight-1072x724.png`
- `after-midnight-1072x724-scrolled.png`
- `after-midnight-1920x1080.png`
- `after-midnight-2560x1440.png`
- `after-midnight-1366x768-150.png`
- `after-midnight-compact.png`（911×485 逻辑，1366×728 物理 @150%）
- `after-cream-1600x954.png`
- `after-blueprint-1600x954.png`
- `after-nikki-1600x954.png`
- `after-custom-1600x954.png`
- `after-flow-empty.png`
- `after-flow-clean-edition.png`（模拟胶囊，不是 clean 构建运行）

所有截图均为离屏 GDI+ 渲染；未在真实桌面 DWM 下声称通过 DPI 视觉验收。

---

**第一阶段实施结束。未进入第二阶段，未打包发布，未修改版本号。**
