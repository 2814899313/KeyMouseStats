# 时间洞察 UI 2.0 · 第一阶段验收报告（Phase 1.1）

- 验收日期：2026-12-03
- 范围：`时间洞察 / 单日时间轴` 的布局、视觉、滚动、主题适配、清爽版渲染与验收证据
- 结论：**Phase 1.1 可以验收；未进入 Phase 2。**
- 本报告只记录本轮实际执行过的命令、结果和证据状态，不把推断写成实测。

---

## 1. 验收结论摘要

| 验收项 | 结果 | 证据 |
|---|---|---|
| 1600×954 主视图无多余滚动条，顶部留白收紧 | 通过 | 截图、`RhythmTimelineLayoutTests` |
| 1072×724 可滚动、可滚到底、分页正确 | 通过 | 两张截图、布局断言 |
| 2560×1440 不再出现“心流卡内部大空壳” | 通过 | 截图、2K 布局断言 |
| 明细表 / 段长分档在宽屏不越界、不挤在一起 | 通过 | 截图、源码几何 |
| 空档卡提示、胶囊标签在窄屏不横向截断 | 通过 | 1072 截图 |
| 心流图例圆点与轨道颜色一一对应 | 通过 | 三主题截图、源码 |
| 滚动条 hover/drag、焦点环裁剪 | 通过 | 源码、交互回归测试 |
| 主题（午夜蓝 / 古剑 / 奶油）可读 | 通过 | 三张主题截图 |
| 真实清爽版构建与截图 | 通过 | `build-clean.bat --verify`、CLEAN_EDITION harness、SHA-256 |
| 统计公式 / 阈值 / DB / CSV / 流算法未改动 | 通过 | `git diff` 范围 |
| 全量逻辑测试 | 通过 | 95 个测试二进制，0 失败 |
| 可靠性能采样 | 完成 | 3 轮 × 320 样本 × 6 场景，全量/缓存分开 |
| 资源生命周期压力 | 通过 | 1000 次混合操作，GDI/USER 0 增长 |
| 旧 12-sample 的 `P95 ≤ +10%` 目标 | **未证明** | 新旧测量方法不可直接比较，见第 7 节 |

**未发现需要修改产品统计逻辑的真实回归。** 642→641 的断言计数差异是测试条件分支导致的 641/642 波动，不是产品回归，详见第 6.3 节。

---

## 2. 约束与未做事项

本轮明确没有做：

- 没有改统计公式、阈值、采集逻辑、数据库 schema、CSV 格式、`FlowAnalyzer` 算法。
- 没有改主题调色板（`ArtTheme` 的色值）和全局 `_fH2/_fNum2` 字号。
- 没有实现 Phase 2 的时间轴选区联动、语义化心流颜色、SQLite 异步层、其他子视图重写。
- 没有改版本号、没有打包/发布、没有覆盖用户文件。
- 没有削弱测试；没有修改 `tests/DashboardPresentationTests.cs`。

本轮只改时间洞察的表现层几何、绘制顺序、测试 fixture、验收工具与构建脚本的源文件清单。

---

## 3. 最终截图

### 3.1 六张主验收截图

| 文件 | 尺寸 / 主题 | 本轮检查点 |
|---|---|---|
| `artifacts/time-insight-phase1/after-midnight-1600x954.png` | 1600×954 / 午夜蓝 | 工具栏单行、KPI 1×4、无滚动条、明细 4 行、空档 3 行、心流卡完整 |
| `artifacts/time-insight-phase1/after-midnight-1072x724.png` | 1072×724 / 午夜蓝 | 顶部状态、滚动条出现、明细分页 1/2 |
| `artifacts/time-insight-phase1/after-midnight-1072x724-scrolled.png` | 1072×724 / 午夜蓝 | 滚到底、空档卡提示完整、心流卡完整 |
| `artifacts/time-insight-phase1/after-midnight-2560x1440.png` | 2560×1440 / 午夜蓝 | 2K 无滚动条、表格宽度受限、心流主图吸收剩余高度 |
| `artifacts/time-insight-phase1/after-gujian-1600x954.png` | 1600×954 / 古剑 | 艺术背景上的文字、卡片、轨道可读 |
| `artifacts/time-insight-phase1/after-cream-1600x954.png` | 1600×954 / 奶油 | 浅色主题下的对比度、图例、表格 |

辅助截图：

- `after-midnight-1920x1080.png`：1080p 高度下的连续高度过渡。
- `after-midnight-1366x768-150.png`：1366×768 逻辑尺寸、150% 渲染。
- `after-midnight-911x485-150.png`：紧凑高度下的工具栏换行与滚动。
- `after-flow-empty-1600x954.png`：无心流数据状态。
- `after-flow-clean-simulated.png`：标准版中的清爽版胶囊预演，**不作为验收证据**。

### 3.2 真实清爽版截图

| 文件 | 说明 |
|---|---|
| `artifacts/time-insight-phase1/clean-midnight-1600x954.png` | 由 `CLEAN_EDITION` 真编译的 harness 生成 |
| `artifacts/time-insight-phase1/clean-flow-clean-edition.png` | 上述文件的同内容副本，供验收引用 |

SHA-256：

```text
clean-midnight-1600x954.png       2321d5f349a5e5d87a67f3ee5a706792abc14308034a801aa9182915fc2a397a
clean-flow-clean-edition.png      2321d5f349a5e5d87a67f3ee5a706792abc14308034a801aa9182915fc2a397a
```

清爽版截图中侧栏为「外观 · 清爽版 / 轻量基础界面」，心流卡只显示“当前为清爽版（不含内置事件数据库），使用标准版可解锁深度心流与分钟级轨迹时光机”的 34px 胶囊，不是标准版模拟出来的假胶囊。

---

## 4. 本轮视觉修正

### 4.1 顶部留白与内容起点

文件：`Rhythm.cs`

- `RhythmToolbarTop`：`98f → 78f`
- `RhythmToolbarContentGap`：`8f → 16f`
- `RhythmContentTop` 改为使用 `RhythmToolbarContentGap`，不再硬编码 `20f`
- 日历子视图的 `cardTop / gridY` 同步减去 20px，避免日历与页头脱节

结果：

- 1600×954 首屏工具栏到 KPI 的距离明显收紧，同时没有压到标题。
- 1600×954 的内容高度刚好落在视口内，**无滚动条**。
- 1072×724 仍保留滚动条，说明不是简单把所有间距压扁。

### 4.2 明细表与段长分档

文件：`Rhythm.cs`、`RhythmLayout.cs`

- 明细表宽从“固定测量宽”改为：
  - 宽卡：`card.Width * 0.42`，上限 560px，且保留至少 8px 的结束/时长安全间距；
  - 窄卡：占满卡片内宽。
- 时间列按表宽比例定位，`持续时长` 始终右对齐。
- 段长分档在 `BinsRight` 时占满明细卡右侧剩余宽度，不再硬截 420px：
  - 标签左对齐；
  - 次数右对齐；
  - 进度条按剩余宽度铺满；
  - 2K 上不再出现明细卡右侧一大块空背景。
- 段长分档行高上限从 32px 放到 46px，明细卡因会话多而长高时四条分档会自然铺开。

证据：

- `after-midnight-1600x954.png`：表格、分隔线、分档三条轨道对齐。
- `after-midnight-2560x1440.png`：表格宽度受限，分档区域填满剩余宽度。
- `RhythmTimelineLayoutTests` 269 项断言通过。

### 4.3 空档卡与胶囊标签

文件：`Rhythm.cs`

- 空档卡底部说明不再固定用长句：
  - 用 `MeasureString` 判断完整句是否能放进卡片内宽；
  - 能放下就显示完整句；
  - 放不下就退化为“锁屏不计空闲；空白可能未采集。”
- 窄屏第二个胶囊标签从「长空闲次数 · ≥15 分钟」退化为「长空闲 · ≥15 分钟」，避免横向截断。

结果：

- 1072×724 滚动到底部时，空档卡说明和两个胶囊都完整可见。
- 1600×954 / 2K 仍显示完整说明“活跃占比不含未观测时间”。

### 4.4 2K 高度再平衡

文件：`RhythmLayout.cs`

```text
FlowMinDataHeight = 204
FlowEmptyHeight   = 96
FlowMaxHeight     = 600   （原 340）
FlowTrackMaxHeight= 420   （原 160）
```

- 1600×954 心流卡仍约 212px，轨道约 56px，不改变常规桌面观感。
- 1920×1080 心流卡约 338px，轨道约 182px。
- 2560×1440 心流卡约 600px，轨道约 420px；剩余高度主要给分钟级心流主图，而不是页尾空白。
- 清爽版无数据时 `flowMax = FlowEmptyHeight = 96`，心流卡收成紧凑的 96px 卡片，不为了填满而拉成空壳。

量化结果：

| 视口 | 心流卡高度 | 轨道高度 | MaxScroll |
|---|---:|---:|---:|
| 1072×724 | 204 | 48 | 222 |
| 1600×954 | 212 | 56 | 0 |
| 1920×1080 | 338 | 182 | 0 |
| 2560×1440 | 600 | 420 | 0 |

> 2K 页尾仍有约 108px 的底部留白（低于旧实现的数百像素空壳），这是 600px 心流卡上限 + 数据只有 4 段会话的结果；没有滚动条，也没有卡片内部空壳。若后续希望完全填满，可继续提高 `FlowMaxHeight`，但本轮不再扩大改动面。

### 4.5 心流图例、轨道与深段高光

文件：`InsightsFlow.cs`

- 图例不再用「● 深度心流」这种文字圆点，而是独立色点 + 文字：
  - 色点直接取 `FlowDeep / FlowNormal / FlowFragmented`；
  - 与轨道、比例条颜色严格一致，避免图例颜色和实际段颜色脱节。
- 2K 轨道变高后，深段顶部高光从“实线横线”降为低透明度 2px 光带；轨道高度 ≤200px 时才画亮边，避免大轨道上出现一条与脉冲柱脱节的横线。
- 时间刻度：
  - 20 小时以上视窗标签步长改为 2 小时，避免 2K 上标签过密；
  - 视窗内仍保留 2 小时 / 1 小时 / 30 分钟 / 15 分钟的分级刻度。

### 4.6 滚动条与焦点环

文件：`Rhythm.cs`、`Dashboard.cs`

- 滚动条在 hover / dragging 时提高滑块透明度；
- 滚动内容顶部增加 7px 渐隐压边，避免滚动后卡片标题贴住视口上沿；
- 滑块拖动时 `Capture = true`，拖动结束释放，避免鼠标移出窗口后丢状态；
- 内容 chip 的焦点环只在内容视口内绘制，滚动后不会在工具栏/页脚上留下错位环形。

回归：`TimelineInteractionTests` 99 项通过。

---

## 5. 测试数据一致性

文件：`tests/TimeInsightPhase1Render.cs`（只改 fixture，不改产品统计）

### 5.1 会话、KPI、空档

| 字段 | 值 | 计算 |
|---|---|---|
| 会话 1 | 09:05–11:42 | 157 分钟 |
| 会话 2 | 13:12–16:38 | 206 分钟 |
| 会话 3 | 19:20–21:55 | 155 分钟 |
| 会话 4 | 22:05–22:48 | 43 分钟 |
| 活跃合计 | 561 分钟 = 9 时 21 分 | 157+206+155+43 |
| KPI 活跃时长 | 9 时 21 分 | `day.ActiveSeconds` |
| 平均活跃段 | 2 时 20 分 | 561 / 4 = 140.25 分钟 |
| 最长活跃段 | 3 时 26 分 | 206 分钟 |
| 长空闲 ≥15 分钟 | 3 段 | 90 + 162 + 52 分钟 |
| 短空闲 | 10 分钟 | 21:55–22:05，计入 Idle，不计入 Top 3 |
| 全部空闲 | 314 分钟 = 5 时 14 分 | 90+162+10+52 |
| 观测活跃占比 | 64% | 561 / (561+314) = 64.1% |
| 明细分档 | 0 / 0 / 1 / 3 | <5、5–30、30–60、≥60 分钟 |

### 5.2 心流段

| 段 | 时间 | 时长 | 状态 |
|---|---|---|---|
| early | 09:05–09:30 | 25 分 | Normal |
| deep | 09:30–10:55 | 85 分 | Deep |
| normal1 | 10:55–11:42 | 47 分 | Normal |
| idle1 | 11:42–13:12 | 90 分 | Idle |
| frag | 13:12–13:40 | 28 分 | Fragmented |
| normal2 | 13:40–16:38 | 178 分 | Normal |
| idle2 | 16:38–19:20 | 162 分 | Idle |
| deep2 | 19:20–20:45 | 85 分 | Deep |
| normal3 | 20:45–21:55 | 70 分 | Normal |
| idle3 | 21:55–22:05 | 10 分 | Idle |
| normal4 | 22:05–22:48 | 43 分 | Normal |
| idle4 | 22:48–23:40 | 52 分 | Idle |

- 活跃合计 = 25+85+47+28+178+85+70+43 = 561 分，与 KPI 一致。
- 空闲合计 = 90+162+10+52 = 314 分。
- Deep = 170 分 = 30.3%，fixture 的 `DeepShare = 0.30` 一致。
- Normal = 363 分 = 64.7%，fixture 的 `NormalShare` 从 0.60 修正为 **0.65**。
- Fragmented = 28 分 = 5.0%。
- 最长深度心流 = 85 分 = 1 时 25 分。
- 最长专注 = 178 分 = 2 时 58 分。
- 黄金时段：13:40–16:38（Normal，178 分）与 09:30–10:55（Deep，85 分），按开始时间显示为 `09:30–10:55 / 13:40–16:38`。
- 聚焦视图：首个活跃 09:05、最后活跃 22:48，前后各留 30 分钟 → 08:35–23:18；截图标签一致。

> 结论：fixture 的 KPI、明细、空档、占比、分档、心流段、黄金时段和聚焦视图已经互相闭合。原先把 `NormalShare` 设为 0.60 是 fixture 内部不一致，已改为 0.65；产品侧没有改任何计算。

---

## 6. 构建、测试与 642→641 调查

### 6.1 构建

```text
build.bat --verify
→ BUILD OK: artifacts\medal-verify\KeyMouseStats.exe

build-clean.bat --verify
→ BUILD OK: artifacts\medal-verify\KeyMouseStats.Clean.exe
```

`build.bat`、`build-clean.bat`、`test.bat` 都只新增了 `RhythmLayout.cs` 到源文件清单；`test.bat` 另外登记了 `RhythmTimelineLayoutTests` 与 `TimeInsightPhase1Render`。没有改版本号。

### 6.2 全量逻辑测试

```text
test.bat --logic-only
→ 95 test binaries
→ ALL TESTS PASSED
→ 0 failures
→ Total elapsed: 118s（最终一次）
```

关键结果：

- `RhythmTimelineLayoutTests: 269 项断言通过`
- `TimelineInteractionTests: 99 项通过`
- `DashboardPresentationTests: 641 assertions passed`（最终全量运行；同一源文件在另一次全量运行中为 642）
- `HanziCollectionTests: 571486`、`MedalGeometryTests: 166798` 等大断言测试均通过，无全局回归。

### 6.3 642→641 的结论

- `tests/DashboardPresentationTests.cs` 在 `git status` 中**未修改**。
- 最终全量运行输出 **641**；此前一次全量运行输出 **642**；单独运行也出现过 641/642 两种结果。
- 测试源文件中存在 `if (maximized) Check(...)`、DPI/显示器循环、异步首帧等条件分支，断言数会随运行时窗口状态和加载时序变化。
- 在隔离的 HEAD / v3.5.0 tag 副本中曾得到 641；当前工作树也得到 641/642。**没有找到产品代码导致断言减少的证据。**
- 结论：642 不是稳定契约，641 也不是回归；不修改测试、不削弱测试。该项关闭为“测试计数非确定性”，证据状态【实测 + 合理推断】。

---

## 7. 可靠性能测量

### 7.1 方法

文件：`tests/TimeInsightPhase1Render.cs`，入口：

```text
tools\render-time-insight-acceptance.bat after TimeInsightPhase1Render
```

该方法在 `TIME_INSIGHT_PERF=1` 时执行：

- 每个场景：40 次全量重绘预热 + 30 次缓存呈现预热；
- 3 轮 × 每轮 320 个样本；
- 每个场景共 960 个全量样本 + 960 个缓存样本；
- 全量重绘：`_sceneCacheValid=false`，走完整 `RebuildSceneCacheSynchronously + BlitScene`；
- 缓存呈现：`_sceneCacheValid=true`、`_inSizeMove=true`，只走缓存 blit；
- 每次样本只计 `OnPaint` 时间，不计反射准备；
- 复用目标位图，避免每样本分配噪声；
- 输出 P50 / P95 / P99（nearest-rank）；
- 主题：Midnight、Gujian；尺寸：1072×724、1600×954、2560×1440。

原始输出：`artifacts/time-insight-phase1/after-perf-reliable.txt`

### 7.2 结果（毫秒）

| 主题 | 尺寸 | 全量 P50 / P95 / P99 | 缓存 P50 / P95 / P99 | GDI |
|---|---|---:|---:|---:|
| Midnight | 1072×724 | 5.942 / 7.117 / 7.855 | 0.574 / 0.756 / 0.914 | 16→16 |
| Midnight | 1600×954 | 11.078 / 12.394 / 14.811 | 1.085 / 1.410 / 1.614 | 16→16 |
| Midnight | 2560×1440 | 30.906 / 35.310 / 38.549 | 2.878 / 3.288 / 3.636 | 16→16 |
| Gujian | 1072×724 | 11.279 / 13.548 / 14.680 | 0.546 / 0.763 / 0.915 | 16→16 |
| Gujian | 1600×954 | 20.300 / 22.591 / 23.943 | 1.086 / 1.350 / 1.548 | 16→16 |
| Gujian | 2560×1440 | 52.967 / 58.993 / 62.563 | 2.826 / 3.117 / 3.781 | 16→16 |

### 7.3 解释

- 1600×954 Midnight 全量 P95 = **12.39ms**，低于 60Hz 的 16.67ms；缓存呈现 P95 = **1.41ms**。
- 1600×954 Gujian 全量 P95 = **22.59ms**，主要成本是艺术背景合成；缓存呈现 P95 = **1.35ms**。
- 2K 全量重绘 35.3ms（Midnight）/ 59.0ms（Gujian），不是 60fps；但缓存呈现 3.29ms / 3.12ms，滚动、hover 等缓存路径仍可用。
- 1072×724 全量 7.12ms / 13.55ms，缓存 0.76ms / 0.76ms。
- 6 个场景 GDI 均为 16→16。

### 7.4 关于旧 `P95 ≤ +10%` 目标

- 旧实现报告中的 9.289/10.012ms 与本轮的 11.078/12.394ms 不是同一次运行、同一测量方法的结果；旧数据是 12 个样本的快速演示，噪声很大。
- 12-sample 快速冒烟仍会随运行顺序、主题加载状态和系统负载波动，本轮保留 `after-perf.txt` / `after-perf-baseline.txt` 仅作冒烟记录，**不作为比较依据**。
- 因此：
  - **不能诚实地声称旧 12-sample 口径下的 ≤+10% 已证明；**
  - 可以确认的是：1600×954 的可靠全量 P95 为 12.39ms，缓存路径为 1.41ms；没有发现本轮视觉修正造成可重复的性能回退；
  - 若验收要求严格的同运行 before/after 比值，需要保留旧版二进制再跑一次同样的 320×3 采样；本轮没有为 Phase 2 伪造这个对照。

证据状态：P50/P95/P99、GDI 为【实测】；旧/新口径不可比是【实测 + 方法说明】。

---

## 8. 资源生命周期压力

文件：`tests/TimeInsightPhase1Render.cs`，入口：

```text
tools\render-time-insight-stress.bat after TimeInsightPhase1Render
```

（验收脚本 `tools\render-time-insight-acceptance.bat` 也会同时执行）

最终 1000 次混合操作：

```text
operations=1000
resizes=200
scrolls=200
theme_switches=4
full_repaints=600
cache_presents=400
partial_paints=200

gdi_before=16  gdi_after=16  delta=0
user_before=17 user_after=17 delta=0
managed_before=2192128 managed_after=2191144 delta=-984
gdi_form_start=0 user_form_start=1
after_close_gdi=13 after_close_user=12
gdi_from_form_start=13 user_from_form_start=11
```

判定：

- 1000 次混合操作期间 **GDI 0 增长、USER 0 增长**，managed 内存没有增长（-984 B）。
- `OnFormClosed` + `Form.Dispose` 后 GDI 16→13、USER 17→12。
- 关闭后仍有 13 个 GDI / 11 个 USER 相对进程启动残留；它们来自进程级静态主题/字体/图标缓存，不随 1000 次操作增长，窗口级资源已释放。证据状态【实测】。

原始输出：`artifacts/time-insight-phase1/after-stress.txt`

---

## 9. 清爽版真实构建路径

### 9.1 命令

```text
build-clean.bat --verify
tools\render-time-insight-clean.bat
```

`tools\render-time-insight-clean.bat` 做三件事：

1. 调用 `build-clean.bat --verify`，确认真实清爽版产品可编译；
2. 用 `%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe` 和 `/define:CLEAN_EDITION` 编译 `tests\TimeInsightPhase1Render.cs`，源文件清单为本目录 `*.cs` + harness；
3. 运行该 CLEAN_EDITION 二进制，输出 `TIME_INSIGHT_PHASE=clean` 截图。

### 9.2 结果

```text
BUILD OK: artifacts\medal-verify\KeyMouseStats.Clean.exe
clean edition: simulated capsule skipped; true clean screenshot is clean-midnight-1600x954.png
CLEAN RENDER OK: artifacts\time-insight-phase1\clean-midnight-1600x954.png
```

- 侧栏文字：`外观 · 清爽版 / 轻量基础界面`。
- 心流卡：34px 胶囊“当前为清爽版（不含内置事件数据库），使用标准版可解锁深度心流与分钟级轨迹时光机”。
- 没有 ShadowPipeline / DB 轨迹；不是标准构建模拟。
- 截图 SHA-256 见第 3.2 节；`clean-flow-clean-edition.png` 与主截图字节一致。

---

## 10. 已知限制与 Phase 2 边界

1. **2K 页尾仍有约 108px 空白**：心流卡上限 600px、数据只有 4 段会话，拒绝用空壳卡片填满；无滚动条。
2. **2K 全量重绘不是 60fps**：Midnight 35.3ms、Gujian 59.0ms；缓存呈现 3.1–3.3ms。全量重绘主要发生在换页/换主题，滚动/悬停走缓存。
3. **Gujian 全量重绘成本高**：22.59ms @1600、59.0ms @2K，来自艺术背景；缓存路径 1.35ms/3.12ms。
4. **极矮窗口**：911×485 逻辑高度下工具栏换行、KPI 先出现，单日时间轴需要滚动；其他子视图没有统一滚动，属于 Phase 2 范围。
5. **未做**：时间轴选区联动、心流语义色、SQLite 异步层、其他子视图重写。
6. **清空数据状态**：清爽版/无心流数据时心流卡收为 96px 胶囊，不伪造轨道。

---

## 11. 证据清单

| 证据 | 路径 / 命令 | 状态 |
|---|---|---|
| 标准构建 | `build.bat --verify` | 通过 |
| 清爽构建 | `build-clean.bat --verify` | 通过 |
| 全量逻辑 | `test.bat --logic-only` | 95 binaries / 0 fail |
| 布局回归 | `test.bat --logic-only RhythmTimelineLayoutTests` | 269 assertions |
| 交互回归 | `test.bat --logic-only TimelineInteractionTests` | 99 assertions |
| 表现层回归 | `test.bat --logic-only DashboardPresentationTests` | 641/642，均 PASS |
| 六张主截图 | `artifacts/time-insight-phase1/after-*.png` | 2026-12-03 最终渲染 |
| 清爽截图 | `clean-midnight-1600x954.png` + `/clean-flow-clean-edition.png` | SHA-256 相同 |
| 可靠性能 | `artifacts/time-insight-phase1/after-perf-reliable.txt` | 3×320×6 场景 |
| 快速冒烟 | `after-perf.txt` / `after-perf-baseline.txt` | 12 samples，仅参考 |
| 资源压力 | `artifacts/time-insight-phase1/after-stress.txt` | 1000 ops，GDI/USER 0 增长 |
| 渲染检查 | `TimeInsightPhase1Render: 25 checks, phase=after` | PASS |
| 清爽渲染检查 | `TimeInsightPhase1Render: 1 checks, phase=clean` | PASS |
| 642→641 调查 | 未修改 `tests/DashboardPresentationTests.cs`；641/642 均 PASS | 非产品回归 |

---

## 12. 最终判定

- **Phase 1.1 验收通过**：布局、视觉、滚动、主题、清爽版和资源压力均有实测证据。
- **不进入 Phase 2**：本轮没有实现选区联动、语义心流色、SQLite 异步或其他子视图重写。
- **不发布**：没有改版本号、没有打包、没有覆盖用户文件。
- 唯一保留的量化争议是旧 12-sample 的 `P95 ≤ +10%` 目标；本轮已用 320×3 可靠采样给出绝对数据和缓存/全量拆分，但没有伪造同运行旧版对照。这项应在 Phase 2 开始前由产品/性能负责人确认是否接受当前绝对预算。
