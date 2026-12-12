# 时间洞察 UI 2.0 · 第二阶段实施报告（Phase 2）

- 项目：`C:\YaoYao\game\键鼠统计`
- 版本：`3.5.0`（未修改）
- 日期：2026-12-03
- 依据：`TIME_INSIGHT_FRONTEND_RESEARCH.md`、`TIME_INSIGHT_UI_PHASE1_IMPLEMENTATION.md`、`TIME_INSIGHT_UI_PHASE1_ACCEPTANCE.md`
- 结论：**功能与视觉验收完成；性能预算未全部通过，已如实记录，不进入 Phase 3。**

---

## 1. 实施摘要

Phase 2 完成了：

1. 全天时间轴的四态语义：活跃 / 观测空闲 / 无区间记录 / 尚未发生。
2. 今天的当前时间线与午夜晚间刻线；历史日期不显示。
3. 页面级统一选择状态，区分 Hover / Selection / FlowCursor / KeyboardFocus / ExportRange。
4. 时间轴、活跃段明细、最长空档 Top 3 的双向联动。
5. 自动分页定位、选择重绑定、实时会话延长、记录消失安全清理。
6. 心流轨道的被动范围提示、显式“心流中查看”聚焦、心流游标反标。
7. 鼠标、键盘、Tooltip、滚动视口命中。
8. 选择/悬停/当前时间线的局部失效路径。
9. 真实事件路径的离屏交互基准和 1000 次资源压力。
10. 标准版与清爽版真实截图。

Phase 2 **没有**改变统计口径、采集、FlowAnalyzer、ContextCost、SQLite schema、CSV、主题原始调色板或全局字体，也没有版本号、安装包或 V4 产物改动。

---

## 2. 实际修改文件及新增文件

### 2.1 修改

- `Rhythm.cs`：四态轨道、选择状态、命中、当前线、键盘、局部失效、详情。
- `RhythmLayout.cs`：保留 Phase 1 布局模型；Phase 2 未改布局语义。
- `InsightsFlow.cs`：选择范围提示、心流当前线、显式聚焦按钮、心流游标提示。
- `Dashboard.cs`：鼠标事件优先级、Tab/方向键/Esc、当前线局部刷新、Tooltip 生命周期、悬停脏矩形。
- `ChipLedger.cs`：Phase 1 的滚动偏移、裁剪与合并命中基础继续复用。
- `Themes.cs`：Phase 1 的紧凑高度主题选择器位置继续保留。
- `build.bat`、`build-clean.bat`、`test.bat`：源文件清单与 Phase 2 harness。
- `tests/HoursRender.cs`、`tests/TimelineInteractionTests.cs`：Phase 1 兼容修正。
- `TIME_INSIGHT_UI_PHASE1_IMPLEMENTATION.md`：追加 Phase 1.1 说明。

### 2.2 新增

- `RhythmSemantics.cs`：纯表现层四态区间与选择模型。
- `tests/RhythmSemanticsTests.cs`：40 项纯逻辑断言。
- `tests/TimeInsightPhase2Render.cs`：Phase 2 视觉、交互基准、资源压力。
- `tools/render-time-insight-phase2.bat`：标准版视觉渲染。
- `tools/render-time-insight-phase2-acceptance.bat`：视觉 + 交互性能 + 资源压力。
- `tools/render-time-insight-phase2-clean.bat`：真实 CLEAN_EDITION 截图。
- `tools/render-time-insight-phase2-fullcache.bat`：Phase 2 代码下的全量/缓存可靠采样。

未跟踪的 Phase 1 报告、`_fixtures/`、`m[1]` 未被覆盖。

---

## 3. 四态语义定义及区间生成

### 3.1 定义

| 状态 | 语义 | 视觉 |
|---|---|---|
| `Active` | 存在可定位活跃区间记录 | 主题 Green，实色 |
| `ObservedIdle` | 存在可定位观测空闲区间记录 | 主题 Orange，实色 |
| `Unrecorded` | 已发生时间内没有可定位活跃/空闲记录 | 中性底色 + 稀疏斜纹 |
| `Future` | 今天当前时刻之后尚未发生 | 安静底色的平铺块 |

`Unrecorded` 只表示“无法定位区间”，**不推断**离开、休息、锁屏、关机或睡眠；也不把历史缺失区间补成 Idle。

### 3.2 纯逻辑模型

`RhythmSemantics.cs`：

- `RhythmIntervalKind`
- `RhythmInterval`：`Date / StartSecond / EndSecond / Kind / SourceKey / AnchorTicks / Anomaly`
- `RhythmSelection`
- `RhythmDaySemantics.Build(day, active, idle, now)`

规则：

- 全部使用半开区间 `[start, end)`，秒为双精度。
- 裁剪到 `[0, 86400)`；今天裁剪到 `[0, now)`，历史整日有效。
- 历史日期不生成 `Future`。
- 今天 `Future` 从当前时刻开始，到 24:00。
- 没有任何区间时，整天为 `Unrecorded`（今天则到 now，之后 Future）。
- 不修改传入的 `ActiveSession` 列表。
- 绘制时的 1px 最小宽度只存在于绘制矩形，不进入 `RhythmInterval.Seconds`。
- 异常记录写入 `Anomalies`：越界、未来记录、负区间、裁剪为空、重叠。
- 重叠不静默丢弃：保留原始区间，命中时 Active 优先于 Idle，并在 `Anomalies` 记录。

### 3.3 边界

- 跨午夜记录会裁剪到当天；未来部分被记录为异常。
- 当前时刻 00:00：整天 Future。
- 当前时刻 23:59：最后一分钟 Future。
- 历史日期整天无数据：一个 `Unrecorded [0,86400)`，无 Future。
- 有累计统计但无完整区间：同样显示 `Unrecorded`，不会伪造 Idle。
- 时区/DST：沿用项目现有本地日期 + `DateTime` 墙钟口径；本轮没有另建时区模型，也没有在真实 DST 机器上验证（见已知问题）。

---

## 4. 当前时间线

### 4.1 绘制

- `Rhythm.InsightNow()`：允许测试注入固定时钟；生产使用 `DateTime.Now`。
- `PaintInsightNowLine`：主题 Cyan，细虚线 + “现在 HH:mm”标签；标签在轨道左右边缘夹取。
- `PaintFlowNowLine`：心流视口包含当前时刻时画同色细虚线；不移动视口。
- 历史日期不画当前线。
- 当前线不是数据区间：命中测试始终走 `RhythmDaySemantics`，不会把当前线识别为 Active/Idle。

### 4.2 刷新路径

`RefreshFromTimer` 仍由现有 1 秒定时器驱动：

1. 现有 `DashboardRefreshPlanner` 决定 Clock/局部刷新。
2. Phase 2 在 `IsTimelineView` 且非 `Full` 时调用 `InvalidateInsightLiveRegions()`。
3. 只失效日轨道当前线、标签和心流视口内的当前线。
4. 不读 SQLite、不重算 FlowReport、不重新解码主题、不整窗重建缓存。

替代方案（每秒整窗 Invalidate）被明确禁止。

---

## 5. 统一选择状态

`RhythmSelection`：

```text
Date
StartSecond
EndSecond
Kind
Source
AnchorTicks
```

`Kind`：Active / ObservedIdle / Unrecorded / Future。

`Source`：Timeline / SessionRow / GapRow / FlowCursor / Keyboard / None。

状态分离：

- `_rhythmHover`：临时 hover，不升级为持久选择。
- `_rhythmSelection`：持久选择。
- `_timelineDrag.CursorSec` + `_flowCursorInterval`：心流分钟游标，独立于 Selection。
- `_chipFocus`：键盘焦点；轨道复合焦点 id = 1091。
- CSV 导出仍使用既有 `_hourRange/_insightDay`，没有被选择状态改写。

稳定身份：

- Active/ObservedIdle 使用 `Date + Kind + AnchorTicks`；`AnchorTicks` 是原始记录开始时间。
- 不使用列表下标，不依赖对象引用。
- 实时会话延长时按开始 ticks 重绑定，并更新 End。
- 记录消失时 `Find` 返回 null，调用方清除。
- Future 的选择在时间推进后按 Kind 重绑定（Start 随当前时刻移动，End 固定 24:00）。
- Unrecorded 选择按开始秒重绑定，终点随当前时刻更新。

---

## 6. 选择状态生命周期

| 事件 | 行为 |
|---|---|
| 切换查询日期 | 清除选择、hover、FlowCursor |
| 切换主题 | 保留选择 |
| 窗口缩放 | 保留选择并重算几何 |
| DPI 变化 | 保留选择（本轮未做真实桌面 DPI 验证） |
| 分页容量变化 | 重新定位选中记录所在页 |
| 实时会话延长 | 按 `AnchorTicks` 重绑定，更新 End |
| 记录消失 | `SyncRhythmSelection` 安全清除 |
| 离开单日时间轴 | `SetRhythmView` / `NavigateTo` 清除，不泄漏到其他子视图 |
| 点击明细/空档/轨道 | 设置 Selection，并刷新相关局部区域 |

分页：

- 选择设置时 `EnsureRhythmSessionPage` 立即定位。
- 绘制前若容量变化（窗口/DPI）再次定位。
- 用户手动翻页后不会每帧被强行拉回。
- 自动分页测试：30 段数据，1600 下选中 20:00，页面变为第 2 页，明细第 2 页显示，截图 `phase2-auto-pagination.png`。

---

## 7. 时间轴与明细联动

### 7.1 轨道点击

`HandleRhythmSelectionClick`：

1. 先检查滚动视口（屏幕内容坐标）。
2. 将点击点转成文档内容坐标。
3. 优先命中当前页明细行，其次 Top 3 空档行，最后全天轨道。
4. 轨道命中用真实时间，不用最后绘制的矩形；短区间边缘允许 2px 对应时间内的确定性吸附。

### 7.2 活跃段明细

- 行单击选择 Active。
- 行 Hover / Selected / FlowCursor 三种背景可区分。
- 选中不在当前页时自动分页。
- 选中行使用 Cyan 背景和边框；FlowCursor 使用蓝色调，不混淆。

### 7.3 最长空档 Top 3

- 行单击选择对应 ObservedIdle。
- 轨道区间高亮，Top 3 行同步高亮。
- 比例条长度仍按原始 `gaps[i].Seconds / maxGap`，选择不改变长度。
- 不属于 Top 3 的空闲区间仍可以通过轨道选择，详情正常显示。

### 7.4 极短区间

- 语义区间保留真实秒数。
- 绘制最小 1px 仅存在于 `RectangleF`。
- 命中先按真实时间；极短区间边界在 2px 内才吸附到相邻 Active/Idle。
- 明显的 Unrecorded 空白不会被吸附吞掉。
- 统计时长、KPI、CSV 均不读取绘制宽度。

---

## 8. 心流关联

### 8.1 被动范围提示

- `PaintFlowSelectionHint` 在选中区间与当前视口相交时绘制：
  - 低透明度 Cyan 洗色；
  - 两侧虚线边界；
  - 不改变心流状态颜色，不遮挡状态柱。
- 部分相交会裁剪到轨道。
- 完全不相交：`PaintFlowDetail` 显示“选中区间不在当前心流视口 · 可点「心流中查看」显式聚焦”。

### 8.2 显式聚焦

- 只有存在可用 Flow 数据且存在选择时，心流卡右上出现“心流中查看”按钮（id 1092）。
- 点击调用现有 `TimelineDrag.FocusRange(selection.Start, selection.End)`，设置 `_flowViewCustom=true`。
- 保留原有：
  - 首次自动聚焦；
  - 滚轮锚点缩放；
  - 拖拽平移；
  - 单击分钟游标；
  - 全天复位；
  - 双击复位；
  - 键盘步进。
- 清爽版 / Flow 不可用时不绘制按钮，不伪造聚焦结果。

### 8.3 反向游标

- 心流轨道单击得到 `CursorSec` 后，`SyncRhythmFlowCursorFromDrag`：
  - 在日轨道画蓝色游标线/标签；
  - 若该时刻属于 Active，自动定位并高亮明细行；
  - 若属于 ObservedIdle 且是 Top 3，可高亮空档行；
  - 不设置 `_rhythmSelection`。
- 鼠标 hover 不会升级成持久选择；绘制方法不反写选择。
- 不存在两轨相互触发的事件循环：所有更新来自明确鼠标/键盘事件或数据刷新入口。

---

## 9. 详情、Tooltip 与键盘

### 9.1 详情

时间轴底部复用现有详情行，不新增大卡片，显示：

- 状态；
- 开始/结束；
- 持续时长；
- 语义说明（Unrecorded 明确“不能推断为离开/空闲”；Future 显示“尚未发生/剩余”）。

Hover 优先显示临时详情，鼠标移开恢复 Selection 详情；没有选择时显示操作提示或 FlowCursor。

`_hoverDetail` 继续供 Ctrl+C 复制完整文本；`_insightToolTip` 提供原生 Tooltip 兜底。

### 9.2 键盘

- `RhythmTimelineChipId=1091`：全天轨道一个复合 Tab 停靠点，不按分钟/短区间拆点。
- Tab/Shift+Tab 仍走现有 ChipLedger。
- 轨道获得焦点后左右方向键遍历语义区间。
- Enter/Space 通过 `ApplyRhythmChip(1091)` 选择首个区间；Flow 聚焦按钮本身是独立 Chip，可 Tab + Enter。
- Esc：先清 Selection，再按原有逻辑清 FlowCursor / 返回 / 关闭。
- 心流游标左右步进、Shift 加速保持。
- 1–9、Ctrl+C 等全局键位未改。
- 焦点环继续在内容视口内裁剪；滚动后不会错位。

---

## 10. 缓存失效策略

- Hover：`HoverSignature` 加入 RhythmHover token；`HoverDirtyRect` 在单日时间轴只覆盖时间轴卡、相关明细行、空档行，不再整块正文。
- Selection：`InvalidateRhythmSelection` 只失效时间轴卡、对应明细/空档行、心流卡顶部、选中范围对应心流轨道段、心流详情。
- FlowCursor：只失效时间轴卡、对应明细行、心流详情。
- 当前时间：`InvalidateInsightLiveRegions` 只失效当前线/标签和视口内的心流当前线。
- 选择自动分页：页码变化时允许一次整页刷新，因为行集合整体改变。
- 不读取 SQLite，不重算 FlowReport，不重建主题原图。
- 仍可能存在旧高亮/旧 Tooltip 残影风险，已通过先失效旧选择区域和旧 Flow 范围处理。

---

## 11. 鼠标、键盘与滚动命中

- `OnMouseDown` 优先级：滚动条 → 时间轴/明细/空档选择 → 心流轨道 → 标题栏/普通 Chip。
- `UpdateRhythmHover` 修正了滚动坐标：屏幕内容点用于 Viewport 判断，文档内容点用于轨道/行命中。
- 行命中矩形由绘制同源登记；滚动后自动加 `_insightScroll`。
- `ChipLedger` 继续处理内容偏移、视口裁剪、点击与焦点。
- 当前线、选择线、FlowCursor 均不进入数据统计。

---

## 12. 真实交互事件路径性能

### 12.1 测量方法

`tests/TimeInsightPhase2Render.cs`：

- 1600×954，Midnight / Gujian。
- 120–200 个真实路径样本/类。
- 通过 `UpdateRhythmHover`、`HandleRhythmSelectionClick`、`SyncRhythmFlowCursorFromDrag`、`TimelineDrag.Wheel`、`SetInsightScroll`、`InvalidateInsightLiveRegions` 等实际入口触发。
- 之后调用 `OnPaint`：
  - Hover/当前线：局部时间轴区域；
  - 选择：时间轴 + 心流范围；
  - FlowCursor：时间轴 + 详情；
  - Wheel/Scroll：整页；
  - 自动分页：整页。
- 不使用“强制缓存有效 blit”替代真实绘制。
- 这是离屏调用真实事件处理入口，不是把真实鼠标消息送入窗口；不能冒充真实桌面 DPI/鼠标硬件验收。

### 12.2 结果（ms）

| 路径 | Midnight P50/P95/P99 | Gujian P50/P95/P99 | 预算判定 |
|---|---:|---:|---|
| Hover 区间切换（局部） | 3.665 / 4.918 / 5.354 | 5.197 / 6.293 / 6.755 | 通过 ≤16.67 |
| 时间轴点击（局部） | 10.504 / 12.994 / 13.190 | 16.240 / 19.397 / 20.384 | Midnight 通过；Gujian 未通过 |
| 明细行点击（局部） | 10.262 / 12.029 / 13.022 | 16.679 / 19.772 / 20.615 | Midnight 通过；Gujian 未通过 |
| 空档行点击（局部） | 10.962 / 12.736 / 13.641 | 17.251 / 20.305 / 23.573 | Midnight 通过；Gujian 未通过 |
| 心流游标（局部） | 10.851 / 12.511 / 14.514 | 17.729 / 21.468 / 23.557 | Midnight 通过；Gujian 未通过 |
| 心流滚轮（整页） | 13.447 / 16.553 / 18.085 | 24.877 / 28.957 / 30.325 | 非高频目标；Gujian 高于 16.67 |
| 页面滚动（整页） | 14.667 / 16.964 / 18.285 | 24.949 / 30.523 / 33.250 | 接近/超出 16.67 |
| 当前线刷新（局部） | 3.731 / 4.656 / 5.170 | 5.191 / 6.286 / 6.755 | 通过 |
| 自动分页（整页） | — | 14.205 / 18.037 / 23.467 | 未达到 16.67 |

结论：

- Midnight 的时间轴/明细/空档/心流游标均低于 16.67ms；Gujian 为 19.4–21.5ms，超过目标约 16–29%。
- Gujian 的瓶颈是：选择/游标需要同时更新时间轴卡、明细行、心流范围/详情，局部失效区域的包围矩形跨越艺术主题背景；Gujian 主题纹理在小区域重绘中仍占主要成本。没有发现数据层、SQLite 或 FlowReport 重算导致的额外成本。
- 不通过“全站缓存架构重写”来强行达标；该结论作为 Phase 2 的已知性能缺口保留。

---

## 13. 全量/缓存可靠性能

`tools\render-time-insight-phase2-fullcache.bat` 用 Phase 1 的 40 次全量 + 30 次缓存预热、3 轮 × 320 样本方法，在 Phase 2 代码上重测。

| 主题 / 尺寸 | 全量 P50/P95/P99 | 缓存 P50/P95/P99 | 预算 |
|---|---:|---:|---|
| Midnight 1072 | 7.369 / 9.004 / 10.166 | 0.612 / 0.697 / 0.899 | 全量 9ms：略超 |
| Midnight 1600 | 13.303 / 16.192 / 18.240 | 1.199 / 1.305 / 1.540 | 全量 15ms：超 |
| Midnight 2560 | 38.137 / 44.339 / 48.878 | 3.529 / 4.379 / 4.904 | 全量 40ms / 缓存 4ms：超 |
| Gujian 1072 | 13.353 / 15.798 / 17.889 | 0.609 / 0.846 / 1.004 | 全量 16ms：通过 |
| Gujian 1600 | 25.612 / 32.303 / 36.633 | 1.314 / 1.788 / 2.396 | 全量 27ms：超 |
| Gujian 2560 | 67.787 / 80.603 / 87.993 | 3.646 / 4.894 / 5.999 | 全量 65ms / 缓存 4ms：超 |

说明：

- 这些数字来自同一轮离屏采样，但运行环境存在热负载波动（同一构建的相邻轮次可差 5–15%）；不把单次最好值当成预算通过。
- 全量 P95 的主要组成仍是整页绘制 + Gujian 艺术背景纹理；Phase 2 新增的四态轨道、当前线、选择提示和 Flow 范围提示增加了局部绘制量。
- 缓存路径在 1600 全部低于 2ms；2K 在 4ms 附近，Midnight/Gujian 都有轻微超出。
- 本轮没有伪造“预算通过”，也没有用全量值掩盖缓存路径。

---

## 14. 资源生命周期压力

`TIME_INSIGHT_STRESS=1`：

```text
operations=1000
gdi_before=17 gdi_after=17 delta=0
user_before=16 user_after=16 delta=0
managed_before=2205464 managed_after=2204832 delta=-632
```

操作包含：resize、页面滚动、时间轴选中、hover、FlowCursor、心流滚轮和重绘。GDI/USER 0 增长，managed 无增长。

---

## 15. 多主题及窗口尺寸

验证时已渲染：

- Midnight 1600、1072、1920、2560、911×485 逻辑（150% 渲染）。
- Gujian 1600。
- Cream 1600。
- Blueprint 1600。
- Nikki 1600（等待主题图片加载完成，避免 loading 胶囊）。
- 自定义壁纸 1600。

按最终交付要求，文件夹中只保留 14 张必需截图；补充主题/尺寸验证图已清理，不改变上面的验证结论。

结果：

- 四态在深色、浅色、艺术主题中均可区分；Unrecorded 是稀疏斜纹，Future 是安静平铺。
- 选择边框在绿色/橙色/斜纹/未来上可读。
- 2K 无新增不必要滚动条（1600/1920/2560 的布局测试仍通过）。
- 911×485 逻辑高度仍使用纵向滚动；截图 `phase2-compact-scrolled.png` 展示滚到时间轴后的选中状态。
- 真实 Windows 100/125/150/200% DPI 桌面切换未测试；只有 150% 的离屏缩放渲染，不能当作真实 DPI 验收。

---

## 16. 标准版与清爽版

### 16.1 标准版

```text
build.bat --verify
→ BUILD OK: artifacts\medal-verify\KeyMouseStats.exe
```

### 16.2 清爽版

```text
build-clean.bat --verify
tools\render-time-insight-phase2-clean.bat
→ BUILD OK: artifacts\medal-verify\KeyMouseStats.Clean.exe
→ PHASE2 CLEAN RENDER OK: artifacts\time-insight-phase2\phase2-clean-edition.png
```

清爽版截图由 `CLEAN_EDITION` 真编译的 Phase 2 harness 生成：

- 侧栏“外观 · 清爽版”；
- 无 ShadowPipeline；
- 心流卡只显示 96px 紧凑胶囊；
- 不显示“心流中查看”；
- 四态和选择仍可用。

不是标准版模拟。

---

## 17. 测试与数据

### 17.1 全量逻辑

```text
test.bat --logic-only
→ 97 test binaries
→ ALL TESTS PASSED
→ 0 failures
```

关键：

- `RhythmSemanticsTests: 40`
- `RhythmTimelineLayoutTests: 269`
- `TimelineInteractionTests: 99`
- `DashboardPresentationTests: 641`（条件分支计数可能 641/642，均 PASS）
- 其余 93 个逻辑二进制全部通过。

### 17.2 Phase 2 视觉/交互检查

`TimeInsightPhase2Render` 标准版：**35 checks**。
清爽版：**33 checks**。
覆盖：

- 四态点击；
- Active/Idle/Unrecorded/Future 选择；
- 主题切换/尺寸变化保留选择；
- 明细行/空档行点击；
- 方向键 + Esc；
- 历史无 Future；
- 自动分页；
- Flow 聚焦；
- FlowCursor 反标；
- 记录消失安全清除。

### 17.3 数据

Phase 1 的 561/314/64.1% fixture 仍在 Phase 1 测试中保留。Phase 2 视觉 harness 使用一个 `now=18:00` 的日内一致 fixture：

- Active 245 分钟；
- Idle 120 分钟；
- 观测活跃占比 67%；
- Deep 67 / Normal 125 / Fragmented 53；
- 最长深度 67 分、最长专注 142 分。

所有数字由同一份 `DayRecord` 生成，没有为截图手动修统计结果。

---

## 18. 代码变更统计

已跟踪修改（`git diff --stat`）：

```text
ChipLedger.cs       26
Dashboard.cs       144
InsightsFlow.cs    280
Rhythm.cs         1470
Themes.cs           20
build.bat            2
build-clean.bat      2
test.bat             6
tests/HoursRender.cs 3
tests/TimelineInteractionTests.cs 4
合计               1718 insertions / 239 deletions
```

新增未跟踪：

```text
RhythmSemantics.cs                          388 行
tests/RhythmSemanticsTests.cs               180 行
tests/TimeInsightPhase2Render.cs            937 行
tools/render-time-insight-phase2.bat           5 行
tools/render-time-insight-phase2-acceptance.bat 7 行
tools/render-time-insight-phase2-clean.bat    42 行
tools/render-time-insight-phase2-fullcache.bat
```

`_fixtures/`、`m[1]`、Phase 1 报告未被覆盖。

---

## 19. 统计逻辑及导出保护

没有修改：

- ActivityTime 采集 / 会话分段。
- 活跃/空闲判定阈值。
- FlowAnalyzer / ContextCost / TimeInsights 公式。
- SQLite schema、历史记录定义。
- CSV 导出内容/格式/范围。
- 全局 `_fH2/_fNum2` 字体规格。
- 内置主题原始调色板。
- 版本号。

选择只影响显示、定位和联动，不影响统计范围、历史记录或导出。Phase 2 明确没有实现“按选中区间导出”。

---

## 20. 已知问题与待验证事项

1. **性能预算未全部通过**：
   - Gujian 1600/2K 全量 P95 分别约 32.3/80.6ms，高于 27/65ms 预算。
   - Gujian 选择/游标局部路径约 19–21ms，高于 16.67ms 目标。
   - 2K 缓存约 4.4–4.9ms，高于 4ms。
   - 已定位为艺术背景 + 跨卡片局部包围矩形重绘成本；未用全站缓存重写掩盖。
2. **2K 仍有底部留白**：心流卡 600px 上限、数据只有 4 段会话；无滚动条，但不是完全填满。
3. **真实 DPI**：只做了 150% 离屏缩放；100/125/200% 真实桌面切换未验证。
4. **时区/DST**：沿用本地墙钟口径；没有真实 DST 机器测试。
5. **Tooltip**：使用原生 `ToolTip` + `_hoverDetail`；不同 Windows 主题下外观可能不同。
6. **相位 2 边界**：未实现全站语义色、其他子视图重构、SQLite 异步、时间区间拖拽、按选区导出、全天轨道独立缩放。
7. **停止**：完成 Phase 2 后停止，不进入 Phase 3，不打包发布。

---

## 附录：交付截图

必需：

- `artifacts/time-insight-phase2/phase2-four-states-midnight.png`
- `phase2-four-states-gujian.png`
- `phase2-four-states-cream.png`
- `phase2-active-selected.png`
- `phase2-idle-selected.png`
- `phase2-unrecorded-selected.png`
- `phase2-future-selected.png`
- `phase2-history-no-future.png`
- `phase2-flow-linked.png`
- `phase2-flow-focused.png`
- `phase2-auto-pagination.png`
- `phase2-compact-scrolled.png`
- `phase2-clean-edition.png`
- `phase2-midnight-2k.png`

目录中仅保留上述 14 张 PNG；验证日志保留：

- `phase2-interactions.txt`
- `phase2-stress.txt`
- `fullcache/fullcache-perf-reliable.txt`

额外的 intensity、1072、1920、flow-current、flow-cursor、Blueprint/Nikki/自定义主题验证图已按“只要 14 张图”的要求清理。
