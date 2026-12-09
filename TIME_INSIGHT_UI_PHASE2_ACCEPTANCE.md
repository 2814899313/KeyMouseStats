# 时间洞察 UI 2.0 · 第二阶段性能清理与验收报告（Phase 2.1）

- 项目：`C:\YaoYao\game\键鼠统计`
- 版本：`3.5.0`（未修改）
- 日期：2026-12-03
- 依据：`TIME_INSIGHT_FRONTEND_RESEARCH.md`、`TIME_INSIGHT_UI_PHASE1_ACCEPTANCE.md`、`TIME_INSIGHT_UI_PHASE2_IMPLEMENTATION.md`
- 结论：**功能与视觉验收通过；Phase 2.1 的局部重绘和高频交互有明显改善；全量/2K 性能预算仍有未通过项。按阶段边界停止，不进入 Phase 3，不升版本，不打包发布。**

---

## 1. 验收结论摘要

| 维度 | 结果 |
|---|---|
| 四态时间轴、当前线、选择、联动、分页、心流、滚动、主题 | 通过 |
| 1072×724 全量与缓存预算 | 通过（Midnight / Gujian 共 4/4） |
| 1600×954 缓存预算 | 通过（2/2） |
| 1600×954 全量预算 | 未通过（Midnight 16.672ms > 15ms；Gujian 28.584ms > 27ms） |
| 2560×1440 全量与缓存预算 | 未通过（全量与缓存均超出） |
| 高频交互 ≤16.67ms（1600） | Midnight 6/6 通过；Gujian 4/6 通过（空档行、心流游标略超） |
| 1000 次资源压力 | 通过，GDI/USER 0 增长，托管内存无增长 |
| 标准版 / 清爽版构建 | 通过 |
| 全量逻辑测试 | 97 个测试二进制全部通过，0 失败 |
| 10 张 Phase 2.1 交付截图 | 全部由真实渲染生成 |

一句话判定：**Phase 2.1 可以按“功能/视觉完成、性能部分达标”验收；不把未达标项伪装成通过，也不以全站缓存重写换取表面数字。**

---

## 2. 阶段边界与未做事项

Phase 2.1 只处理 Phase 2 已确认范围内的性能清理和验收，不扩大产品范围：

- 未修改统计公式、活跃/空闲阈值、`FlowAnalyzer`、`ContextCost`、SQLite schema、历史记录定义或 CSV 内容。
- 未修改版本号、打包流程、安装包或 V4 产物。
- 未修改全局字体规格、主题原始调色板或主题原画。
- 未做全站缓存架构重写，只做局部失效、区域合并和绘制裁剪。
- 未进入 Phase 3；未实现按选中区间导出、时间区间拖拽、全天轨道独立缩放、SQLite 异步化。
- 未做真实 Windows 100/125/200% DPI 桌面切换验证；只有 150% 的离屏缩放渲染。
- 未做真实 DST 机器验证；继续沿用项目既有的本地墙钟口径。
- 本报告中的性能均为离屏真实绘制入口采样，不等同于真实鼠标硬件、真实显示器刷新或真实桌面 DPI 验收。

---

## 3. 统计口径与导出保护

以下内容在 Phase 2.1 中保持只读：

- `ActivityTime` 采集、会话分段、活跃/空闲判定。
- `FlowAnalyzer`、`ContextCost`、`TimeInsights` 的公式和阈值。
- SQLite schema、历史日记录、归档和保留策略。
- CSV 导出的字段、格式、时间范围和触发入口。
- 全局 `_fH2` / `_fNum2` 字体规格。
- 内置主题原始调色板和主题图片。
- `3.5.0` 版本号。

选择状态只影响显示、定位和联动，不进入统计，不改变 KPI、历史记录或导出。Phase 2.1 未实现“按选中区间导出”。

验收 fixture 的数字仍由同一份 `DayRecord` 生成，没有为截图手改统计结果：

- 活跃 245 分钟（4 时 5 分），4 段会话。
- 观测空闲 120 分钟，3 段 ≥15 分钟长空档。
- 观测活跃占比 67%。
- Deep 67 / Normal 125 / Fragmented 53，专注分 58。
- 30 段数据的分页场景：10 小时活跃、30 段、20 分钟/段，第 4/4 页显示 6 行。

---

## 4. 交付截图

全部位于 `artifacts/time-insight-phase2.1/`，均为实际 `OnPaint` 渲染，不是手工设计图。

| 文件 | 尺寸 | 内容 |
|---|---:|---|
| [phase2.1-midnight-normal.png](artifacts/time-insight-phase2.1/phase2.1-midnight-normal.png) | 1600×954 | Midnight 四态与完整时间洞察 |
| [phase2.1-gujian-normal.png](artifacts/time-insight-phase2.1/phase2.1-gujian-normal.png) | 1600×954 | Gujian 四态与艺术背景 |
| [phase2.1-cream-normal.png](artifacts/time-insight-phase2.1/phase2.1-cream-normal.png) | 1600×954 | Cream 浅色主题 |
| [phase2.1-future-selected.png](artifacts/time-insight-phase2.1/phase2.1-future-selected.png) | 1600×954 | 未来区间选中，无“心流中查看” |
| [phase2.1-history.png](artifacts/time-insight-phase2.1/phase2.1-history.png) | 1600×954 | 历史日期：无当前线、无 Future、无“今日累积中” |
| [phase2.1-auto-pagination.png](artifacts/time-insight-phase2.1/phase2.1-auto-pagination.png) | 1600×954 | 30 段数据自动定位到第 4/4 页 |
| [phase2.1-compact.png](artifacts/time-insight-phase2.1/phase2.1-compact.png) | 1366×728 | 紧凑窗口滚动后的时间轴与选中行 |
| [phase2.1-midnight-2k.png](artifacts/time-insight-phase2.1/phase2.1-midnight-2k.png) | 2560×1440 | Midnight 2K 布局 |
| [phase2.1-gujian-2k.png](artifacts/time-insight-phase2.1/phase2.1-gujian-2k.png) | 2560×1440 | Gujian 2K 布局 |
| [phase2.1-clean-edition.png](artifacts/time-insight-phase2.1/phase2.1-clean-edition.png) | 1600×954 | 真实 `CLEAN_EDITION` 清爽版 |

Phase 2 的 14 张旧交付图仍保留在 `artifacts/time-insight-phase2/`，没有删除或覆盖。Phase 2.1 的 10 张图是本次验收的主证据。

---

## 5. 四态语义

| 状态 | 语义 | 视觉 |
|---|---|---|
| `Active` | 有可定位活跃区间记录 | 主题 Green，实色 |
| `ObservedIdle` | 有可定位观测空闲区间记录 | 主题 Orange，实色 |
| `Unrecorded` | 已发生时间内没有可定位活跃/空闲记录 | 中性底色 + 稀疏斜纹 |
| `Future` | 今天当前时刻之后尚未发生 | 安静底色平铺 |

- 所有区间使用半开区间 `[start, end)`，裁剪到 `[0, 86400)`；今天裁剪到 `[0, now)`。
- 历史日期不生成 `Future`；今天 `Future` 从当前时刻到 24:00。
- 没有任何区间时，历史日整天为 `Unrecorded`；今天到 `now` 为 `Unrecorded`，之后为 `Future`。
- `Unrecorded` 明确不推断离开、休息、锁屏、关机或睡眠，也不会把历史缺失区间补成 Idle。
- 重叠区间保留原始数据，命中时 Active 优先于 Idle，并记录异常。
- Phase 2.1 把原来的高密度斜纹改成 22px 稀疏斜纹，减少大面积填充成本，同时保持“无区间记录”可辨识。
- 极短区间仍保留真实秒数；绘制最小 1px 只存在于矩形，不进入统计。

---

## 6. 当前时间线与实时刷新

- `InsightNow()` 统一提供当前时刻；生产回退到 `DateTime.Now`，测试注入固定时钟。
- 头部时钟和轨道“现在 HH:mm”使用同一时钟，避免截图和交互测试出现时间不一致。
- 当前线使用主题 Cyan 细虚线 + 标签；标签在轨道边缘夹取，不出界。
- 心流视口包含当前时刻时，心流轨道绘制同色当前线；不自动移动视口。
- 历史日期不绘制当前线。
- `RefreshFromTimer` 仍由现有 1 秒定时器驱动，但只失效当前线/标签和心流视口内的当前线，不读 SQLite、不重算 FlowReport、不重解码主题。
- 当前线不是数据区间，命中测试始终走 `RhythmDaySemantics`。
- 局部失效同时收集旧/新当前线秒数，避免秒变化后留下旧竖线或标签残影。

---

## 7. 选择状态与生命周期

`RhythmSelection` 继续区分四个独立状态：

- `_rhythmHover`：临时悬停，不升级为持久选择。
- `_rhythmSelection`：持久选择，来源可为 Timeline / SessionRow / GapRow / Keyboard。
- `_timelineDrag.CursorSec` + `_flowCursorInterval`：心流分钟游标，独立于 Selection。
- `_chipFocus`：键盘焦点；全天轨道是单一复合 Tab 停靠点（id 1091）。

稳定身份：

- Active / ObservedIdle 使用 `Date + Kind + AnchorTicks`，不用列表下标或对象引用。
- 实时会话延长时按开始 ticks 重绑定并更新 End。
- 记录消失时安全清除。
- Future 选择按 Kind 重绑定：Start 随当前时刻移动，End 固定为当日 24:00；跨午夜后旧日期选择不再重绑定。
- Unrecorded 选择按开始秒重绑定，终点随当前时刻更新。

生命周期：

| 事件 | 行为 |
|---|---|
| 切换查询日期 | 清除选择、hover、FlowCursor |
| 切换主题 | 保留选择 |
| 窗口缩放 | 保留选择并重算几何 |
| 分页容量变化 | 重新定位选中记录所在页 |
| 实时会话延长 | 重绑定并更新 End |
| 记录消失 | 安全清除 |
| 离开单日时间轴 | 清除，不泄漏到其他子视图 |

Phase 2.1 的关键修正是：失效区域不再折叠成一个跨越整页的包围矩形，而是保留 `Region` 的并集；旧选择、新选择、旧/新游标、旧/新当前线都分别进入区域。

---

## 8. 双向联动与自动分页

- 轨道点击：先检查滚动视口，再转成文档内容坐标；优先命中当前页明细行，其次 Top 3 空档行，最后全天轨道。
- 轨道命中使用真实时间，不用最后绘制的矩形；极短区间只在 2px 对应时间内确定性吸附。
- 明细行点击选择 Active；空档行点击选择对应 ObservedIdle；轨道范围同步高亮。
- 不在当前页的选中记录会自动翻页；用户手动翻页后不会被每帧强行拉回。
- 常规窗口每页最多 8 行；宽布局（`cw >= 1600`）最多 12 行。
- 无长空档时右卡使用 `GapsEmptyHeight=150` 的紧凑高度，避免右卡用空白撑满整列。
- 自动分页截图使用 30 段数据，选中 20:00 后定位到第 4/4 页，显示 6 行，页码与选中行一致。
- 分页只改变显示页，不改变统计、历史或导出范围。

---

## 9. 心流关联

- 选中区间与心流视口相交时，绘制低透明度 Cyan 洗色和两侧虚线，不改变状态柱颜色。
- 部分相交会裁剪到轨道；完全不相交时，心流详情提示“可点「心流中查看」显式聚焦”。
- 显式聚焦调用既有 `TimelineDrag.FocusRange`，保留首次自动聚焦、滚轮锚点缩放、拖拽平移、单击分钟游标、全天复位、双击复位和键盘步进。
- 只有存在可用 Flow 数据且存在选择时才显示“心流中查看”。
- Future 选择不显示、也不执行心流聚焦；`CanFocusRhythmSelectionInFlow` 同时检查独立 Flow 数据和选择状态。
- 历史日期无 Flow 数据时显示“该历史日期没有可用的心流事件记录（不会补生成过去数据）”，不承诺回填过去数据。
- 心流轨道单击得到 `CursorSec` 后反标到日轨道：画蓝色游标线/标签，属于 Active 时定位并高亮明细行，属于 Top 3 空档时高亮空档行；不设置 `_rhythmSelection`。
- 绘制方法不反写选择，不存在两轨互相触发的事件循环。

---

## 10. 鼠标、键盘、滚动与 Tooltip

- `OnMouseDown` 优先级：滚动条 → 时间轴/明细/空档选择 → 心流轨道 → 标题栏/普通 Chip。
- 悬停命中使用屏幕内容点判断视口，使用文档内容点命中轨道/行；滚动后自动加 `_insightScroll`。
- `ChipLedger` 继续处理内容偏移、视口裁剪、点击和焦点。
- 轨道获得焦点后左右方向键遍历语义区间；Enter/Space 应用首个区间；Flow 聚焦按钮是独立 Chip。
- Esc 先清 Selection，再按原逻辑清 FlowCursor / 返回 / 关闭。
- 1–9、Ctrl+C 等全局键位未改。
- Tooltip 继续使用原生 `ToolTip` + `_hoverDetail`；Ctrl+C 复制完整详情。
- 当前线、选择线、FlowCursor 都不进入数据统计。

---

## 11. 多主题与多尺寸

Phase 2.1 交付图覆盖：

- Midnight 1600 / 2560。
- Gujian 1600 / 2560。
- Cream 1600。
- 紧凑窗口 1366×728（150% 逻辑渲染路径）。

补充验证仍覆盖 1072、1920、150% 缩放、Blueprint、Nikki 和自定义壁纸，但按交付要求只保留 10 张 Phase 2.1 主图；补充图不作为本次交付清单。

结论：

- 四态在深色、浅色、艺术主题中均可辨识；稀疏斜纹与 Future 平铺不混淆。
- 选择边框在 Green / Orange / 斜纹 / Future 上可读。
- 2K 无新增不必要滚动条；1600/1920/2560 布局测试通过。
- 1366×728 紧凑窗口使用纵向滚动，滚动后选中状态与轨道几何仍对齐。
- 真实 Windows 100/125/150/200% DPI 切换未验证，不能把离屏 150% 当作真实 DPI 验收。

---

## 12. 清爽版

清爽版由真实 `CLEAN_EDITION` 编译，不是标准版模拟：

```text
build-clean.bat --verify
→ BUILD OK: artifacts\medal-verify\KeyMouseStats.Clean.exe

tools\render-time-insight-phase2-clean.bat
→ BUILD OK: artifacts\medal-verify\KeyMouseStats.Clean.exe
→ PHASE2 CLEAN RENDER OK: artifacts\time-insight-phase2\phase2-clean-edition.png
→ artifacts\time-insight-phase2.1\phase2.1-clean-edition.png
```

清爽版截图特征：

- 侧栏“外观 · 清爽版”。
- 无 ShadowPipeline，心流卡显示紧凑胶囊。
- 不显示“心流中查看”。
- 四态和选择仍可用。
- 清爽版 harness 为 37 checks；不覆盖 9 张标准版 Phase 2.1 截图。

---

## 13. 性能预算与测量方法

预算：

| 主题 | 1072 全量 P95 | 1600 全量 P95 | 2560 全量 P95 | 缓存上限 |
|---|---:|---:|---:|---:|
| Midnight | 9ms | 15ms | 40ms | 1 / 2 / 4ms |
| Gujian | 16ms | 27ms | 65ms | 1 / 2 / 4ms |

高频交互目标：1600×954 下 ≤16.67ms。

测量分三层：

1. **全量/缓存可靠采样**：`tools\render-time-insight-phase2-fullcache.bat`，40 次全量预热 + 30 次缓存预热，3 轮 × 320 样本，取 aggregate P50/P95/P99；缓存路径是强制有效缓存帧，不是“空绘制”。
2. **真实交互路径**：`TimeInsightPhase2Render` 通过 `UpdateRhythmHover`、`HandleRhythmSelectionClick`、`SyncRhythmFlowCursorFromDrag`、`TimelineDrag.Wheel`、`SetInsightScroll`、`InvalidateInsightLiveRegions` 等实际入口触发，再调用真实 `OnPaint`；选择路径使用真实 `Region` 裁剪，不是包围矩形裁剪。
3. **根因分层计时**：新增 `phase2.1-paint-stages.txt`，在同一 1600×954 fixture 上分别测量整页、主题纹理、KPI、时间轴、明细、空档、心流卡。所有阶段计时只用于解释成本，不作为预算通过依据。

环境说明：所有数字来自同一台开发机的离屏 GDI+ 采样；相邻轮次可差 5–15%，不能把单次最好值当成预算通过。

---

## 14. 根因分层计时

最终一次 60 样本分层计时（1600×954）：

| 阶段 | Midnight P50 / P95 | Gujian P50 / P95 |
|---|---:|---:|
| 整页 `full_page` | 12.676 / 15.720 | 24.368 / 26.954 |
| 主题纹理整页 | 0.002 / 0.002 | 9.712 / 10.960 |
| 主题纹理按选择包围盒（671,840px²） | 0.002 / 0.003 | 4.260 / 4.994 |
| KPI 卡 | 0.945 / 1.020 | 1.170 / 1.366 |
| 时间轴卡 | 1.720 / 1.875 | 2.015 / 2.232 |
| 明细卡 | 1.580 / 2.349 | 1.766 / 1.949 |
| 空档卡 | 1.244 / 1.806 | 1.561 / 1.699 |
| 心流卡 | 2.811 / 3.485 | 3.528 / 3.786 |

根因结论：

- **Gujian 的主要成本是艺术背景纹理**：整页纹理 P50 9.7ms、P95 11.0ms；即使只重绘选择包围盒，也要 4.3–5.0ms。Midnight 是纯色/轻纹理，纹理成本接近 0。
- 五张卡片的直接绘制在 Gujian 上合计约 10ms P50；整页 24.4ms 的其余部分来自头部、标签、主题纹理、页面底色和 GDI 裁剪/状态切换。
- 选择路径 14.2ms P50 / 16.25ms P95（Gujian）由“主题纹理包围盒 + 时间轴卡 + 心流卡 + 裁剪与状态开销”组成；不是 SQLite 查询或 FlowReport 重算。
- 2K 缓存路径的 3.6ms P50 / 4.8ms P95 主要是 2560×1440 场景位图的缩放/呈现，而不是数据计算。
- 因此 Phase 2.1 优先削减无效脏区、跳过被裁剪卡片、压缩斜纹和明细/空档区域；没有用全站缓存重写掩盖主题纹理的固有成本。

---

## 15. 脏区域与局部失效

最终选择路径的脏区指标：

```text
timeline_click p50=8.795 p95=11.018 p99=12.520
dirty_px2=217,534
bbox_px2=671,840
dirty_ratio=0.143   (217,534 / (1600×954))
```

对比 Phase 2.1 优化前：

| 指标 | 优化前 | 优化后 | 变化 |
|---|---:|---:|---:|
| 实际脏区面积 | 562,558 px² | 217,534 px² | **−61.3%** |
| 包围盒面积 | 791,520 px² | 671,840 px² | **−15.1%** |
| 脏区 / 整页 | 36.9% | 14.3% | **−22.6 个百分点** |
| 实际脏区 / 包围盒 | 71.1% | 32.4% | 区域合并避免约 67.6% 包围盒空画 |

实现要点：

- `CollectRhythmSelectionRects` 收集轨道、选中行、空档行、心流范围、条件性页头/边框，而不是返回一个总包围矩形。
- 旧选择和新选择分别收集；旧/新心流游标、旧/新当前线也分别进入区域。
- `PaintRhythmTimeline` 在绘制前用 `ClipIntersects` 跳过与真实裁剪不相交的卡片，避免“GDI 裁剪省了像素但代码仍完整执行”。
- 时间轴卡把头、轨道、刻度分开判断可见性；明细、空档、心流卡分别判断卡片、轨道、详情是否可见。
- 选择/游标/当前线不会整页失效；只有自动分页改变行集合时才允许整页刷新。
- 主题纹理仍按真实裁剪区域绘制，但不再因为一个跨页包围盒而重绘大片无关背景。

---

## 16. 全量/缓存前后对比

### 16.1 优化后完整分位数

可靠采样（3 轮 × 320 样本，单位 ms）：

| 主题 / 尺寸 | 全量 P50 / P95 / P99 | 缓存 P50 / P95 / P99 |
|---|---:|---:|
| Midnight 1072 | 7.263 / 8.739 / 9.995 | 0.630 / 0.899 / 1.554 |
| Midnight 1600 | 14.024 / 16.672 / 18.944 | 1.331 / 1.683 / 2.471 |
| Midnight 2560 | 39.522 / 46.287 / 50.110 | 3.538 / 4.387 / 5.518 |
| Gujian 1072 | 13.264 / 15.990 / 17.350 | 0.624 / 0.653 / 0.710 |
| Gujian 1600 | 25.266 / 28.584 / 30.815 | 1.284 / 1.586 / 1.870 |
| Gujian 2560 | 66.552 / 76.850 / 83.540 | 3.633 / 4.818 / 6.239 |

### 16.2 前后对比与判定

| 主题 / 尺寸 | 优化前全量 P95 | 优化后全量 P95 | 预算 | 判定 | 优化前缓存 P95 | 优化后缓存 P95 | 缓存预算 | 判定 |
|---|---:|---:|---:|---|---:|---:|---:|---|
| Midnight 1072 | 9.004 | **8.739** | 9 | 通过 | 0.697 | 0.899 | 1 | 通过 |
| Midnight 1600 | 16.192 | 16.672 | 15 | 未通过 | 1.305 | 1.683 | 2 | 通过 |
| Midnight 2560 | 44.339 | 46.287 | 40 | 未通过 | 4.379 | 4.387 | 4 | 未通过 |
| Gujian 1072 | 15.798 | 15.990 | 16 | 通过 | 0.846 | 0.653 | 1 | 通过 |
| Gujian 1600 | 32.303 | **28.584** | 27 | 未通过 | 1.788 | 1.586 | 2 | 通过 |
| Gujian 2560 | 80.603 | **76.850** | 65 | 未通过 | 4.894 | 4.818 | 4 | 未通过 |

结果统计：

- 全量：2/6 通过（两个 1072）。
- 缓存：4/6 通过（除两个 2K）。
- 合计：6/12。

解释：

- 1072 的两个主题全量、缓存全部达标；Gujian 1072 全量为 15.990ms，与优化前 15.798ms 基本持平（+1.2%），仍低于 16ms。
- 1600 的全量仍超：Midnight 16.672（超 11.1%），Gujian 28.584（超 5.9%）。Gujian 1600 从 32.303 降到 28.584，改善 11.5%。
- 2K 全量仍超：Midnight 46.287（超 15.7%），Gujian 76.850（超 18.2%）；Gujian 2K 从 80.603 降到 76.850，改善 4.7%。
- 2K 缓存仍超 4ms：Midnight 4.387，Gujian 4.818。缓存增量主要来自 2560×1440 场景位图呈现，不是统计数据重算。
- 优化前后全量/缓存有升有降，部分差异在 5–15% 的环境波动内；不把 Midnight 1600 的轻微回退解释成“优化成功”。Phase 2.1 明确改善的是脏区和高频局部路径。

---

## 17. 高频交互前后对比

1600×954，P95，单位 ms。优化前数据来自 Phase 2 记录，优化后来自最终 acceptance 运行。

| 路径 | Midnight 前 | Midnight 后 | 变化 | Gujian 前 | Gujian 后 | 变化 | ≤16.67 |
|---|---:|---:|---:|---:|---:|---:|---|
| 悬停切换 | 4.918 | **2.943** | −40.2% | 6.293 | **5.494** | −12.7% | 通过 |
| 时间轴点击 | 12.994 | **11.018** | −15.2% | 19.397 | **16.248** | −16.2% | 通过 |
| 明细行点击 | 12.029 | **10.471** | −13.0% | 19.772 | **16.502** | −16.5% | 通过（Gujian 压线） |
| 空档行点击 | 12.736 | **10.495** | −17.6% | 20.305 | 17.415 | −14.2% | Gujian 未通过（+4.5%） |
| 心流游标 | 12.511 | **11.963** | −4.4% | 21.468 | 18.717 | −12.8% | Gujian 未通过（+12.3%） |
| 当前线刷新 | 4.656 | **3.758** | −19.3% | 6.286 | **5.313** | −15.5% | 通过 |
| 心流滚轮（整页） | 16.553 | **15.239** | −7.9% | 28.957 | 27.729 | −4.2% | 非高频目标 |
| 页面滚动（整页） | 16.964 | **15.184** | −10.5% | 30.523 | 28.772 | −5.7% | 非高频目标 |
| 自动分页（整页） | 18.037 | **14.785** | −18.0% | 18.037 | **14.785** | −18.0% | 通过 |

判定：

- Midnight：6/6 高频路径通过，且全部低于 12ms；整页滚动和心流滚轮也压到 15.2–15.3ms。
- Gujian：4/6 高频路径通过。时间轴点击 16.248ms、明细行 16.502ms 已压到目标附近；空档行 17.415ms、心流游标 18.717ms 仍超出 4.5% / 12.3%。
- 自动分页在两种主题下均为 14.785ms，通过 16.67ms。
- Gujian 的剩余差距与主题纹理成本一致：空档行和游标需要额外刷新心流范围/详情，主题纹理包围盒成本无法继续靠“少画几行”消除。
- Phase 2.1 没有通过减少图例、字体、真实数据或主题来换取这些数字。

---

## 18. 资源生命周期压力

`TIME_INSIGHT_STRESS=1`，1000 次操作：

```text
operations=1000
gdi_before=17 gdi_after=17 delta=0
user_before=16 user_after=16 delta=0
managed_before=2243704 managed_after=2242984 delta=-720
```

操作包含：三尺寸 resize、页面滚动、时间轴选中、悬停、FlowCursor、心流滚轮和重绘。

结论：

- GDI 对象 0 增长。
- USER 对象 0 增长。
- 托管内存无增长（−720 字节，属于采样噪声）。
- 未发现 Region、Brush、Pen、Bitmap 或 Graphics 的持续泄漏。

---

## 19. 构建与测试结果

### 19.1 构建

```text
build.bat --verify
→ BUILD OK: artifacts\medal-verify\KeyMouseStats.exe

build-clean.bat --verify
→ BUILD OK: artifacts\medal-verify\KeyMouseStats.Clean.exe
```

### 19.2 全量逻辑

```text
test.bat --logic-only
→ 97 test binaries
→ ALL TESTS PASSED
→ 0 failures
```

关键计数：

- `RhythmSemanticsTests`: **40** 项通过。
- `RhythmTimelineLayoutTests`: **273** 项通过（Phase 2.1 新增 4 项：8 行上限、12 行宽布局、150px 空档卡、左右不等高）。
- `TimelineInteractionTests`: **99** 项通过。
- `DashboardPresentationTests`: **641** 项通过。
- 其余 93 个逻辑测试二进制全部通过。

### 19.3 Phase 2 视觉/交互 harness

| 运行方式 | checks | 结果 |
|---|---:|---|
| 标准视觉渲染 | 39 | PASS |
| 仅分层计时（`TIME_INSIGHT_STAGES=1`） | 43 | PASS |
| 完整 acceptance（分层 + 交互 + 压力） | 46 | PASS |
| 清爽版 | 37 | PASS |

完整 acceptance 覆盖：

- 四态点击、Active/Idle/Unrecorded/Future 选择。
- 主题切换/尺寸变化保留选择。
- 明细行/空档行点击、方向键、Esc。
- 历史无 Future、历史心流空态、未来不显示心流聚焦。
- 自动分页、Flow 聚焦、FlowCursor 反标、记录消失安全清除。
- 选择区域真实 `Region` 裁剪与脏区统计。
- 1000 次资源压力。

### 19.4 证据日志

- `artifacts/time-insight-phase2.1/phase2.1-interactions.txt`
- `artifacts/time-insight-phase2.1/phase2.1-stress.txt`
- `artifacts/time-insight-phase2.1/phase2.1-paint-stages.txt`
- `artifacts/time-insight-phase2.1/phase2.1-fullcache.txt`
- `artifacts/time-insight-phase2.1/final-logic.txt`
- 优化前对照：`artifacts/time-insight-phase2.1-before/phase2-interactions-before.txt`
- 原始全量截图和旧日志：`artifacts/time-insight-phase2/`、`artifacts/time-insight-phase2/fullcache/`

---

## 20. 已知风险、未验证项与最终判定

### 20.1 未通过项

1. **1600 全量**
   - Midnight 16.672ms > 15ms（超 11.1%）。
   - Gujian 28.584ms > 27ms（超 5.9%）。
2. **2K 全量**
   - Midnight 46.287ms > 40ms（超 15.7%）。
   - Gujian 76.850ms > 65ms（超 18.2%）。
3. **2K 缓存**
   - Midnight 4.387ms > 4ms；Gujian 4.818ms > 4ms。
4. **Gujian 高频局部路径**
   - 空档行 17.415ms > 16.67ms（+4.5%）。
   - 心流游标 18.717ms > 16.67ms（+12.3%）。

这些未通过项已定位到主题纹理、整页位图呈现和跨卡片局部绘制成本，不是统计公式、SQLite 或 FlowReport 重算导致。没有通过删图例、缩字体、改主题或伪造缓存命中来掩盖。

### 20.2 其他风险与未验证项

- 真实 Windows 100/125/150/200% DPI 切换未验证；只有 150% 离屏缩放。
- 时区/DST 未在真实 DST 机器验证。
- Tooltip 使用原生 `ToolTip`，不同 Windows 主题下外观可能不同。
- 2K 心流卡仍有高度上限，数据较少时底部可能出现留白；不是功能错误。
- 性能数字对开发机热负载敏感，跨机器复测可能有差异。
- 所有改动仍未提交；本轮没有 commit、push、打包或发布。

### 20.3 最终判定

- **功能/视觉：通过。** 四态、当前线、选择、联动、分页、心流、滚动、主题、清爽版和统计数据均按 Phase 2 定义工作。
- **性能：部分通过。** 1072 全部达标；1600 缓存达标、全量未达标；2K 全量和缓存均未达标；高频路径 Midnight 全过、Gujian 4/6 过。
- **工程质量：通过。** 构建、全量逻辑、视觉 harness、资源压力全部通过，无新增依赖、无统计口径变化。
- **阶段动作：停止。** 完成 Phase 2.1 验收后不进入 Phase 3，不升版本，不打包发布。
