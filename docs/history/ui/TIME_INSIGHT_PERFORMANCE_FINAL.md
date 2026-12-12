# Phase 5 最终性能报告

- 项目：`C:\YaoYao\game\键鼠统计`
- 版本：`3.5.0`（未修改）
- 环境：同一开发机、同一构建配置、固定时钟 2026-12-03 18:00、365 天合成历史、Midnight、1600×954、DPI 1.0
- 原始日志：`artifacts/time-insight-phase5/phase5-performance-rep1.txt`–`rep3.txt`、`phase5-performance-summary.txt`、`phase5-ab-rep1.txt`–`rep3.txt`、`phase5-timeline-fullcache.txt`、`phase5-timeline-interactions.txt`、`phase5-paint-stages.txt`、`phase5-subview-perf.txt`

---

## 1. 统一测量口径

Phase 5 统一基准：

- 全量预热 40 次。
- 缓存预热 30 次。
- 每轮 320 有效样本，共 3 轮；最终重复 3 次，共 9 个 P95 观测。
- 记录 P50/P95/P99，不删除异常值；报告中同时给中位数与最大值。
- 同一构建、固定时钟、同一 365 天夹具、同一主题/资源状态、同一逻辑尺寸和 DPI。

单日时间轴继续使用原 `fullcache` 3 轮 × 320 方法；三个子视图新增 Phase 5 3 轮 × 320 专项。Phase 4 的 60 样本数字仅作为历史专项，不再冒充 960 样本可靠采样。

区分：

1. `full`：`PaintFull` 真实整页 OnPaint。
2. `cache_blit`：场景缓存已完整，直接 `BlitScene`，不执行 `PaintScene`。
3. `partial_update`：在场景缓存内按视口裁剪重绘脏区。
4. `hover` / `focus`：真实鼠标位置/复合焦点移动后局部更新。
5. `view_switch`：切换子视图后完整绘制。
6. `range/metric switch`：范围/指标切换后的完整绘制。

---

## 2. 三子视图 3 次重复 × 3 轮 × 320（P95，ms）

为排除单批次偶然性，最终数据由 **3 次独立重复 × 每轮 320 样本** 组成，共 9 个 P95 观测值；下表为 `中位数 / 最大值`。原始日志：`phase5-performance-rep1.txt`–`rep3.txt`，汇总：`phase5-performance-summary.txt`。

| 视图 | full | pure cache | partial update | hover | focus | view switch |
|---|---:|---:|---:|---:|---:|---:|
| 24h | 10.493 / 13.396 | 1.390 / 2.454 | 9.582 / 10.337 | 9.560 / 12.184 | 10.077 / 11.252 | 11.489 / 14.076 |
| 矩阵 | 11.418 / 12.677 | 1.273 / 1.651 | 9.515 / 10.886 | 9.838 / 10.421 | 10.550 / 11.951 | 11.146 / 13.175 |
| 日历 | 11.051 / 12.914 | 1.235 / 1.596 | 9.940 / 10.625 | 9.706 / 11.597 | 10.739 / 12.858 | 11.085 / 13.363 |

结论：

- 24h 完整重绘中位 P95 10.493ms，最差观测 13.396ms；Phase 4 的 60 样本 13.46ms 只能作跨批次参考，不能与 9×P95 直接等同。
- 24h Focus 中位 10.077ms、最差 11.252ms；Phase 4 为 12.73ms（60 样本），方向改善但跨方法。
- 24h 纯缓存中位 1.390ms；9 个观测中有 1 个 2.454ms，严格 2ms 预算下属于 **PARTIAL**，不是稳定全过。
- 24h partial update 中位 9.582ms、最差 10.337ms；Phase 4 的“cache”实际是 partial update（11.87ms），本次已分开。
- 矩阵 full 中位 11.418ms、最差 12.677ms；日历 full 中位 11.051ms、最差 12.914ms。
- 所有高频与切换 P95 最大值 14.076ms，均低于 16.67ms；但 24h 最差轮仍高于 legacy 11.57ms（跨批次），不能宣称完全回到 legacy。

---

## 3. 24h 完整重绘根因与同一构建 A/B

Phase 4 24h P95 13.46（60 样本）的回退根因：

- `HourChartRect()` 每次调用都重新 `ComputeChart`，而一次完整绘制中会被标题、柱图、摘要卡等多个函数重复调用。
- 每次 `ComputeChart` 创建新的 `RhythmSubviewLayout`，重复计算 viewport/stats/scrollbar。
- Phase 4 60 样本性能批次 `layout_builds=2820`，大量布局对象和临时分配放大 P95/尾部。

Phase 5 修复：

- 增加 `EnsureHoursLayout` / `EnsureMatrixLayout`，按 `Cw + content top + page bottom` 缓存布局。
- 滚动只调用 `UpdateScroll` 更新 layout.Scroll/Thumb，不重新计算卡片几何。
- 60 样本快速批次从 2820 降至 345；最终单次 3×320 批次 `layout_builds=5018`（含 9 个 view-round 与切换路径）。

同一构建 A/B（`RhythmSubviewLayout.CacheEnabled` 运行时开关，24h full，320 样本/次）：

| 重复 | cache on P95 | cache off P95 | on P99 | off P99 | 布局构建 on/off |
|---|---:|---:|---:|---:|---:|
| 1 | 10.288 | 11.773 | 12.072 | 12.723 | 0 / 960 |
| 2 | 11.332 | 10.904 | 12.731 | 11.712 | 0 / 960 |
| 3 | 13.065 | 12.986 | 14.641 | 14.508 | 0 / 960 |
| 中位 | 11.332 | 11.773 | 12.731 | 12.723 | 0 / 960 |

结论：

- 布局缓存把稳态 320 次 full paint 的布局构建从 960 次（3 次/帧）降到 0；分配层面修复是确定的。
- 端到端 P95 中位仅从 11.773 降到 11.332（约 3.7%），低于 5% 复测门槛；P99 中位基本不变（12.731 vs 12.723）。
- 因此 **不能宣称 24h 完整重绘已稳定修复或已获得 >5% 的端到端收益**；Phase 4 13.46 → Phase 5 中位 10.49 只是跨批次参考。
- A/B 在同一进程内先 on 后 off，存在 JIT/系统噪声/顺序偏差；3 次重复仍出现方向反转（第 2 次 off 更快），只能作为“无稳定 >5% 收益”的证据，不能当作精确因果效应。
- 24h 高频 P95 最大值 14.076ms，仍低于 16.67ms；发布判断以高频预算为准，同时保留完整重绘尾部风险。

## 4. 三子视图切换

9 个 P95 观测（中位–最大）：

| 路径 | P95 范围（ms） | 判定 |
|---|---:|---|
| 24h view switch | 11.489–14.076 | PASS（<16.67） |
| 矩阵 view switch | 11.146–13.175 | PASS |
| 日历 view switch | 11.085–13.363 | PASS |
| 日历跳转单日（Phase 4 60 样本） | 12.026 | 历史参考；p99 55.3ms 尾部未复现 |
| 24h range switch（Phase 4 60 样本） | 12.872 | 历史参考 |
| 矩阵 range switch（Phase 4 60 样本） | 10.511–14.598 | 历史参考 |
| 日历 range switch（Phase 4 60 样本） | 11.113 | 历史参考 |

切换仍包含完整场景重建与焦点重置；没有通过“延迟显示内容”制造短耗时。Phase 4 的 19.70ms 在 9×P95 中未复现，判断为 30 样本冷切换尾部放大。

P99 尾部仍需观察：24h switch 最高 17.022ms（rep1 round2）、24h pure cache 最高 3.157ms（rep3 round2）。P95 预算通过，但不能据此宣称 P99 也已达标。

---

## 5. 单日时间轴 3 轮 × 320

来自 `phase5-timeline-fullcache.txt`，P95：

| 场景 | 全量 | 缓存 | 预算 |
|---|---:|---:|---|
| Midnight 1072 | 8.787 | 0.801 | 9 / 1 |
| Midnight 1600 | 17.317 | 1.546 | 15 / 2 |
| Midnight 2560 | 44.568 | 4.389 | 40 / 4 |
| Gujian 1072 | 16.449 | 0.708 | 16 / 1 |
| Gujian 1600 | 30.603 | 1.714 | 27 / 2 |
| Gujian 2560 | 75.279 | 4.468 | 65 / 4 |

高频交互（1600×954，P95）：

- Midnight：timeline 11.115、session 12.100、gap 11.357、cursor 12.141、hover 3.619、now 3.808。
- Gujian：timeline 17.207、session 18.604、gap 19.056、cursor 21.171、hover 5.017、now 5.631。

结论：

- Midnight 6/6 high-frequency 通过；Gujian 仅 hover/now 稳定通过，timeline/session 与 gap/cursor 仍超 16.67。
- 单日完整/缓存预算未全部通过；本轮没有通过降低采集或隐藏内容改变结论。
- 2K 全量与缓存仍未达标，高风险项单独列出。

---

## 6. 艺术纹理与 2K

- Gujian 主题纹理阶段仍约 12.2ms 整页 / 7.1ms 选择包围盒（Phase 4 日志）。
- Phase 5 未新增第二套全尺寸纹理缓存：额外 14.7MB/2K + 失效复杂度不优于现有场景缓存；保留测量。
- Phase 5 通过布局缓存消除了重复布局对象分配；同一构建 A/B 证明布局构建 960→0，但端到端 P95 只小幅变化，未证明 CPU 总量显著下降。Gujian 艺术纹理本身未降低。
- 2K 场景位图复制仍是缓存 4.389/4.468ms 的主要成本，超过 4ms 预算。

---

## 7. 数据聚合与缓存计数

Phase 5 子视图批次：

```text
hours_builds=1
matrix_builds=1
calendar_builds=1
layout_builds=5018
database_reads=0 (paint uses Store snapshot / Analysis cache)
```

- 每个子视图 960 次 full paint 中，小时/矩阵/日历统计缓存各只构建 1 次；Hover/局部/滚动路径命中缓存。
- 切换视图只重建场景绘制缓存，不重建统计聚合。
- 绘制没有新增 SQLite 读取；缓存键为 `StatsRevision + metric + range + span/first/last`。
- 不保留已失效历史数据；不创建全尺寸永久位图。

---

## 8. 最终预算判定

| 项目 | 结果 |
|---|---|
| 1072 Midnight 全量 | PASS（8.787 ≤ 9） |
| 1072 Gujian 全量 | FAIL（16.449 > 16） |
| 1600 Midnight/Gujian 全量 | FAIL（17.317 / 30.603） |
| 2560 Midnight/Gujian 全量 | FAIL（44.568 / 75.279） |
| 1072 缓存 | PASS（0.801 / 0.708） |
| 1600 缓存 | PASS（1.546 / 1.714） |
| 2560 缓存 | FAIL（4.389 / 4.468） |
| 24h/matrix/calendar 1600 high-frequency | PASS（最大 14.076 <16.67） |
| 24h/matrix/calendar view switch | PASS（最大 14.076 / 13.175 / 13.363） |
| 1600 pure cache（子视图） | PARTIAL（中位 1.24–1.39；24h 一个观测 2.454 >2） |
| 24h 同一构建布局缓存 A/B | PARTIAL（P95 中位 −3.7%，P99 不变；低于 5% 门槛） |
| 单日 Gujian high-frequency | PARTIAL（hover/now PASS；timeline/session/gap/cursor FAIL） |
| 后台 CPU 30min | NOT RUN |
| 真实 DPI | NOT RUN |

未通过项不伪装通过；性能未达项的豁免需上级代理明确批准。

---

## 9. 结论

Phase 5 的确定性修复是 **消除同一次绘制内的重复布局计算**：60 样本快速批次布局构建从 2820 降到 345；同一构建 A/B 中稳态布局构建从 960 降到 0。但端到端 A/B 的 P95 中位只从 11.773 降到 11.332（约 3.7%），P99 不变，**没有达到 5% 的复测门槛**；24h 完整重绘最差轮仍为 13.396ms，跨批次高于 legacy 11.57ms。24h 高频 P95 最大 14.076ms，仍低于 16.67ms，但不应把跨批次中位数当作稳定修复。

子视图 pure cache 中位 1.24–1.39ms，但 24h 出现一个 2.454ms 观测，严格 2ms 预算下为 PARTIAL。partial update 中位 9.52–9.94ms，Phase 4 的“cache”实际是 partial update，已分开测量。

单日 Gujian、2K、子视图纯缓存尾部、真实后台 CPU 和真实 DPI 仍是发布前未完成项。建议把 Gujian/2K 作为 WAIVER REQUESTED，把后台/DPI 作为 NOT RUN，由上级代理决定是否接受或继续投入；24h 子视图切换已不再是阻塞项。
