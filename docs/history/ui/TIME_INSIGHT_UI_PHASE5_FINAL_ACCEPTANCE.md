# 时间洞察 UI 2.0 · Phase 5 最终验收报告

- 项目：`C:\YaoYao\game\键鼠统计`
- 版本：`3.5.0`（未修改）
- 日期：2026-12-03
- 结论：**功能、构建、统计保护、四子视图、全站渲染回归通过；24h/矩阵/日历高频与切换 P95 全部低于 16.67ms（P99 尾部另记）；但同一构建 A/B 仅证明布局构建 960→0，端到端 P95 中位改善约 3.7%，未达 5% 门槛，24h 完整重绘最差 13.40ms 仍高于 legacy；单日 Gujian/2K 仍有性能未达标；后台长时、真实 DPI、DST 桌面验证未执行。发布建议为“有条件”，需上级接受 Waiver 或继续投入。**

---

## 1. 完整实施摘要

Phase 5 是最终工程收口，不新增功能：

1. 建立 Phase 5 最终源码快照与 SHA-256 清单；明确 pre-Phase5 快照缺口。
2. 修正 Phase 4 的性能基线引用和方法论：60 样本不能冒充 960 样本；24h Focus +4.3% 不是改善。
3. 建立统一 3 轮 × 320 子视图基准，并区分 full / pure cache / partial update / hover / focus。
4. 核查缓存路径：Phase 4 的“cache”实际是 partial update；Phase 5 增加真正 `BlitScene` pure cache 测量。
5. 消除 24h 重复布局计算：60 样本快速批次 `layout_builds` 2820→345；同一构建 A/B 稳态布局构建 960→0，但端到端 P95 中位仅 11.773→11.332（约 3.7%），未达 5% 复测门槛。24h full 中位 10.493、最差 13.396。
6. 24h Pure cache 中位 1.390ms、最大 2.454ms（9 个观测中 1 个 >2ms）；partial update 中位 9.582ms；Focus 中位 10.077、最大 11.252。
7. 矩阵/日历 full 中位 11.418/11.051、最大 12.677/12.914；三视图切换最大 14.076/13.175/13.363，均 <16.67；日历 53 周窄屏容纳验证。
8. 审查统计缓存键、StatsRevision、主题切换、日期/范围/指标失效。
9. 增加 Phase5DateTests（17 项）：53 周、闰年 2024/2028、2100 非闰、跨年周、午夜、DST 偏移。
10. 完成全站 100 个测试二进制、全部渲染二进制和标准/清爽构建回归。

---

## 2. Phase 1–5 累计改动概览

- Phase 1：时间洞察布局/视觉基础。
- Phase 2：四态语义、当前线、选择/联动、心流关联、自动分页。
- Phase 2.1：Region 脏区、局部重绘、性能清理。
- Phase 3：语义颜色层、13 主题/自定义壁纸、对比度与交互状态。
- Phase 4：24h/矩阵/日历统一布局、滚动、语义接入、全主题截图。
- Phase 5：最终性能、缓存口径、24h 布局缓存、资源审计、日期边界、发布前验收。

累计未提交工作区含 Phase 1–5 变化；没有版本号、数据库 schema、CSV 或统计公式改动。

---

## 3. 可恢复快照及验证

- 最终源码快照：`artifacts/time-insight-phase5/phase5-final-source.zip`（455 个源码/测试/脚本/资源文件；报告与 `_recovery` 用户数据不进入源码快照）。
- 文件级 SHA-256：`phase5-final-source-sha256.txt`。
- ZIP SHA-256：`fb4e228d9cd171e117401ac558926db1e0194fdf9b45e07154a70bcd423563e3`。
- 解压后 `build.bat --verify` 通过（`BUILD OK`）。
- 快照不含数据库、真实输入、私人壁纸或 `_recovery` 日报；仅源码/测试/构建/产品资源。
- **缺口：** Phase 4 的 `baseline-source.zip` 早于 Phase 4，不是 pre-Phase5 源码；Phase 5 未能在修改前建立 pre-Phase5 源码快照。最终源码可恢复，但不能独立回退到 Phase 5 前状态。
- 未创建 Git 提交；未覆盖用户未提交修改。

---

## 4. Phase 4 测量口径核实

- Phase 4 子视图 60 样本不等于原定 40 全量预热 + 30 缓存预热 + 3 轮 × 320；已在 Phase 5 重测。
- Phase 4 24h 完整重绘 P95 13.46 vs legacy 11.57，约 +16.3% 回退，不是“改善”。
- Phase 4 24h Focus 12.73 vs legacy 12.20，实际约 +4.3%，不是改善。
- Phase 4 “缓存呈现”实际执行 viewport 局部更新，不是纯 `BlitScene`；Phase 5 已分开 full / pure cache / partial update。
- 旧日志保留，不回改原始测量；只在报告中注明方法差异。

---

## 5. 三子视图缓存根因

- Phase 4 的“cache” = `PaintPartial` + viewport clip，仍执行业务绘制；不是纯缓存呈现。
- Phase 5 用 `BlitScene` direct 测量 pure cache（9 个 P95 观测）：24h 中位 1.390、最大 2.454；矩阵 1.273/1.651；日历 1.235/1.596ms。
- 三子视图都接入现有 `_sceneCache`；中位数均低于 2ms，但 24h 有 1 个观测 2.454ms，严格预算下为 PARTIAL。
- partial update 中位 9.515–9.940ms；仍执行绘制，不应命名为“缓存呈现”。
- 没有新增全尺寸缓存。

---

## 6. 单日高频交互优化

- 单日全量/缓存仍为原预算；Phase 5 未改变统计/绘制口径。
- 1600 P95：Midnight timeline 11.115、session 12.100、gap 11.357、cursor 12.141、hover 3.619、now 3.808。
- Gujian：timeline 17.207、session 18.604、gap 19.056、cursor 21.171、hover 5.017、now 5.631。
- Midnight 6/6 高频通过；Gujian 仅 hover/now 稳定通过，其余仍超 16.67。
- 未通过减少数据、字体、图例或裁剪内容来换性能。

---

## 7. 艺术纹理优化

- Gujian 静态纹理仍是单日主要瓶颈：整页约 12.2ms、选择包围盒约 7.1ms（Phase 4 阶段日志）。
- Phase 5 尝试的方向：现有背景资源/局部裁剪/布局缓存；**没有新增第二套全尺寸纹理缓存**。
- 原因：2K 额外约 14.7MB/当前主题，叠加现有 29.5MB 场景缓存，且主题淡入/自定义壁纸/DPI/页面失效复杂；收益不足。
- 保留原画分辨率、角饰、圆角和动画；没有用降低画质换性能。

---

## 8. 2K 全量与缓存性能

最终 Phase 5 单日 3×320：

| 场景 | 全量 P95 | 缓存 P95 | 预算 | 结果 |
|---|---:|---:|---|---|
| Midnight 2560 | 44.568 | 4.389 | 40 / 4 | FAIL |
| Gujian 2560 | 75.279 | 4.468 | 65 / 4 | FAIL |

2K 的主要成本是主题纹理放大和 2560×1440 场景位图呈现；没有证据指向 SQLite/FlowReport。未新增“2K 专用缓存”。

---

## 9. 24h 回退及切换优化

- 根因：`HourChartRect()` 每次调用重新 `ComputeChart`，同一次绘制多次分配；60 样本快速批次 `layout_builds` 从 2820 降至 345。
- 同一构建 A/B：稳态 320 次 full paint 的布局构建 960→0；P95 中位 11.773→11.332（约 3.7%），P99 中位 12.723→12.731（不变）。端到端收益低于 5% 门槛，不能宣称完整重绘已稳定修复。
- A/B 同进程先 on 后 off，存在 JIT/系统噪声/顺序偏差；3 次重复中第 2 次方向反转，只能证明“无稳定 >5% 收益”，不是精确因果效应。
- 3 次重复 ×3 轮 ×320：24h full 中位 10.493、最差 13.396；Focus 中位 10.077、最差 11.252。
- 24h pure cache 中位 1.390、最大 2.454；partial update 中位 9.582；hover 中位 9.560、最大 12.184。
- 24h view switch 中位 11.489、最大 14.076，低于 16.67；Phase 4 的 19.70 是 30 样本冷切换尾部放大，不再视为持续回退。
- P99 尾部未达标：24h switch 最高 17.022ms、24h pure cache 最高 3.157ms；P95 判断通过，但 P99 单独记录为风险。
- 矩阵/日历 full 最大 12.677/12.914；hover/focus/switch 最大 12.858。

---

## 10. 数据缓存失效验证

- `_hoursCache`：StatsRevision + metric + range。
- `_matrixProfileCache`：StatsRevision + metric + range。
- `_calendarDay/known/value`：StatsRevision + span + metric + first/last；≤371 天。
- 主题切换只影响语义色，不重建统计缓存。
- Hover/Focus/Scroll 使用同日缓存，不新增 SQLite 读取。
- 每个子视图 960 次 full paint 中，`hours_builds=1`、`matrix_builds=1`、`calendar_builds=1`；hover/局部/滚动命中缓存。切换视图只重建绘制缓存，不重建统计聚合。
- 直接写 Store.History 的测试路径显式 `StatsRevision.Bump()`；生产数据变化仍走原版本机制。
- 不保留失效历史数据；缓存有界。

---

## 11. 同环境 before/after

- 24h：Phase 4 60 样本 full 13.46 → Phase 5 9×P95 中位 10.493、最差 13.396；跨批次参考，不能当作同方法 A/B。
- 同一构建 A/B：P95 中位 11.773（cache off）→11.332（cache on），约 −3.7%；P99 不变；布局构建 960→0。
- 24h Focus：Phase 4 12.73（60）→ Phase 5 中位 10.077、最差 11.252。
- 24h pure cache：Phase 4 11.87（partial）→ Phase 5 中位 1.390、最大 2.454（pure）；partial update 中位 9.582。
- 矩阵 full：Phase 4 12.24（60）→ Phase 5 中位 11.418、最大 12.677。
- 日历 full：13.68（60）→ 中位 11.051、最大 12.914。
- 单日全量/缓存与 Phase 4 同量级；预算判定未变。
- 跨 60/9×P95 方法对照已标注，不将不同方法混成单一“改善”。

---

## 12. 后台 CPU 及磁盘占用

- 源码审计确认：Dashboard 1s 刷新在 `!Visible`/最小化/拖动时直接 return；加载 80ms、悬停 40ms 定时器有隐藏保护；隐藏窗口不主动绘制。
- Widget 250ms tick 仍运行，用于 LiveRate/ActivityMonitor/焦点/托盘状态；这是后台 CPU 的已知代价，未做墙钟采样。
- `DbWriter` 为 BelowNormal 后台线程，200ms 唤醒、512/批、WAL + FULL；钩子回调只入环，不做磁盘 I/O。
- 文本快照实际为每日 + 退出 + 跨日，不是每 30 秒；源码旧注释仍写“30 秒”，是文档债务。
- 存储页 30s 只读 `StorageUsage.Measure()` 在隐藏时仍可能运行；只读，但列入长测观察。
- Phase 5 未修改钩子、采集、DB schema 或持久化频率；没有降低采集换性能。
- 30 分钟托盘空闲、30 分钟模拟输入：**NOT RUN**。
- 未启动真实托盘进程、未写入真实输入库；脚本 `tools/phase5-soak-30m.ps1` 提供手工执行。
- 未执行 CPU 平均/P95/峰值、磁盘读写字节对比；不伪造后台 CPU 结论。手工步骤见 `TIME_INSIGHT_RELEASE_CHECKLIST.md` §3.1。

---

## 13. 标准版与清爽版资源差异

- 标准版/清爽版构建均 PASS；清爽版四子视图截图 PASS。
- 标准版 vs 清爽版的 CPU/Private/Working Set 对照 **NOT RUN**；不能宣称清爽版一定更省内存。
- 清爽版无内置 Flow 事件库，截图不伪造心流数据。

---

## 14. 主题资源归属及驻留

详见 `TIME_INSIGHT_RESOURCE_AUDIT.md`：

- `ThemeImages` 只保留当前主题，切主题 Dispose/Clear；预算 96MB。
- `NikkiArt.Cache` 4MB/128 项 LRU。
- `CustomThemeStore.Composites` 上限 3，1600 峰值 6.1MB。
- Dashboard scene cache 2 张；1600 12.2MB，2K 峰值 29.5MB。
- 没有启动时加载全部 13 套原画的证据。

---

## 15. 内存压力及关闭/重开

1000 次四子视图混合：

- GDI 13→16；USER 11→18；关闭 10/12，重开 16/18。
- Private 50.0→130.3MB（峰值166.5）；关闭118.0，重开130.2；再200次 +4KiB。
- Working Set 76.0→162.7MB（峰值196.0）；关闭150.5，重开162.8；再200次 +164KiB。
- Managed 3.68→3.74MB；再200次几乎不变（3.737MB）。
- 结论：短时无持续泄漏；所有驻留资源必要性未证明。

---

## 16. 真实长时间测试结果

- 1000 次混合操作：PASS（短时）。
- 30 分钟后台空闲：NOT RUN。
- 30 分钟持续模拟输入：NOT RUN。
- 2 小时混合：NOT RUN。
- 不把几秒/几分钟循环称为 30 分钟长测；需真实托盘+隔离数据库手工执行。

---

## 17. 真实 DPI 验证

- 100%：NOT RUN（真实桌面）。
- 125%：NOT RUN。
- 150%：PARTIAL，仅离屏 1366×728@1.5。
- 200%：NOT RUN。
- 多显示器/跨屏/动态 DPI：NOT RUN。
- 未用离屏缩放冒充真实 DPI；手工矩阵与步骤见 `TIME_INSIGHT_RELEASE_CHECKLIST.md` §3.1。

---

## 18. 日期、DST、闰日测试

`Phase5DateTests` 17 项 PASS：

- 53 周 371 天、首末日期 2025-11-28—2026-12-03。
- 跨年周从周一开始，包含今天。
- 2024/2028 闰日可包含；2100 非闰。
- 闰日 23:59:59 → 3 月 1 日；午夜日期切换。
- Pacific Time 春季/冬季 UTC 偏移不同（仅固定时区偏移，不修改系统时间）。
- 本地墙钟 24 小时口径未改；DST 真实系统切换 NOT RUN。

---

## 19. 对比度补充审计

- 沿用 Phase 3 语义色与实际截图采样：正文最低9.07、辅助4.56、Active3.25、Idle3.46；13主题达标。
- 小字数据色未直接复用仅3:1图形色；Phase 3 已有 `InsightMuted` 专用文字变体。
- Selected/Focus 同时存在：Phase 4 焦点截图可区分；当前线/游标颜色+线型不同。
- 暖暖相邻心流色：Phase 3 调色板审计通过。
- 亮色自定义壁纸辅助 4.56，余量小；不宣称任意壁纸全像素合规。
- 热力零值/无记录/未来：矩阵/日历截图与斜纹/平铺表现保留。

---

## 20. 全站功能及业务数据回归

- `test.bat` 全量：所有逻辑 + 所有渲染二进制通过；没有只跑时间洞察。
- 覆盖总览、趋势、时间洞察四视图、按键、应用、字符、日报、热区、设置/主题、托盘/窗口生命周期、快捷键、CSV、数据库、清爽版。
- 业务数据：未修改统计公式/阈值/DB/CSV；Phase 5 仅显示/布局/缓存。
- **业务数据逐值 equality：PARTIAL。** 源码层保证未改统计链路，`MigrationTests` 等数据一致性测试通过；但没有 pre-Phase5 二进制/生产数据快照做同一批数据的逐值对比，不能宣称已完成真实业务数据 equality 实测。
- 100 个测试二进制全部通过；全站渲染 191s 全部 PASS。

---

## 21. 全部测试结果

| 项目 | 结果 |
|---|---|
| `build.bat --verify` | PASS |
| `build-clean.bat --verify` | PASS |
| `test.bat --logic-only --rebuild` | 100 binaries PASS |
| `test.bat` 全量（逻辑+渲染） | PASS，191s |
| `HoursRender` | 196 checks PASS |
| `TimeInsightPhase2Render` | 42 checks PASS |
| Phase 2 acceptance | 49 checks PASS |
| Phase 4 render | 44 checks PASS |
| Phase 4 clean | 40 checks PASS |
| Phase 4 perf | 42 checks PASS |
| Phase 5 perf（3 次重复 ×3 轮×320） | 42 checks PASS/次；A/B 已记录 |
| 1000 ops stress | PASS |
| Phase5DateTests | 17 PASS |
| RhythmSubviewLayoutTests | 19 PASS |
| RhythmTimelineLayoutTests | 273 PASS |
| RhythmSemanticsTests | 42 PASS |
| ThemeSemanticPaletteTests | 392 PASS |
| TimelineInteractionTests | 99 PASS |
| DashboardPresentationTests | 642 PASS |

---

## 22. 完整改动文件及统计

Phase 5 新增：

- `RhythmSubviewLayout.cs`（布局基础 + Phase 5 滚动更新/计数；新增仅测试用 `CacheEnabled` A/B 开关，默认 true）。
- `tests/Phase5DateTests.cs`（17）。
- `tools/render-time-insight-phase5-perf.bat`、`phase5-perf-reps.bat`、`summarize-phase5-perf.ps1`、`phase5-soak-30m.ps1`。
- 报告：`TIME_INSIGHT_UI_PHASE5_FINAL_ACCEPTANCE.md`、`TIME_INSIGHT_PERFORMANCE_FINAL.md`、`TIME_INSIGHT_RESOURCE_AUDIT.md`、`TIME_INSIGHT_RELEASE_CHECKLIST.md`。
- 证据：`artifacts/time-insight-phase5/`。

Phase 5 修改：

- `Rhythm.cs`：布局缓存（EnsureHours/Matrix、UpdateScroll、日历缓存已有）、24h/矩阵/日历滚动与性能；缓存条件接入 `CacheEnabled` 测试开关。
- `tests/TimeInsightPhase2Render.cs`：Phase5 3 次重复 ×3 轮×320、同一构建 A/B、计数、快照/渲染复用。
- `test.bat`：加入 Phase5DateTests。
- `TIME_INSIGHT_UI_PHASE4_IMPLEMENTATION.md`：修正 60 样本和 Focus 表述。

未修改：`Version.cs`、统计/DB/CSV/FlowAnalyzer/ContextCost/ActivityTime、主题原始调色板、版本号。

---

## 23. 仍未解决的问题

1. Gujian 单日 1600 高频 timeline/session 17–19ms、gap/cursor 19–21ms。
2. 单日 2K 全量/缓存未达标。
3. 24h 完整重绘最差 13.396ms，跨批次仍高于 legacy 11.57ms；同一构建 A/B 端到端 P95 中位仅 −3.7%，未达 5% 门槛，不能宣称已稳定修复。
4. 1600 子视图 pure cache 中位 1.24–1.39ms，但 24h 有 1 个 2.454ms 观测，严格 2ms 预算下为 PARTIAL。
5. P99 尾部：24h switch 最高 17.022ms、24h pure cache 最高 3.157ms；Phase 4 的 55.3ms 日历跳转尾部未复现，但 P99 仍应继续观察。
6. 30 分钟后台/持续输入长测未执行。
7. 真实 100/125/200% DPI、多屏/动态 DPI 未执行。
8. 标准版/清爽版资源差异未对照。
9. DST 真实系统切换未执行。
10. pre-Phase5 源码快照缺失（报告已明确）。
11. 亮色自定义壁纸辅助文字余量仅约 0.06。

## 24. 发布阻塞项与需豁免事项

- 无业务统计错误、无数据损坏、构建/逻辑/渲染 PASS。
- 性能 Waiver：单日 Gujian 高频、2K 全量/缓存。
- PARTIAL/观察：24h 完整重绘最差 13.396ms 与 A/B 仅 3.7%；1600 子视图 pure cache 一个 2.454ms 观测。
- NOT RUN：30min 后台/输入、真实 DPI、标准/清爽资源对照、DST 真实切换。
- PARTIAL：pre-Phase5 源码快照；无 pre-Phase5 数据快照做业务数据逐值 equality。

## 25. 最终是否建议进入发布准备

**暂不建议直接进入正式发布。** 建议先：
1. 上级代理明确接受 Gujian/2K 性能 Waiver，并决定是否接受 24h 完整重绘 A/B 仅 3.7%、一个 pure-cache 2.454ms 观测；
2. 执行真实 DPI 与 30 分钟后台/持续输入；
3. 补标准版/清爽版资源对照；
4. 确认 pre-Phase5 回退方案。

功能/视觉可以冻结；工程收口建议为“有条件通过”。完成 Phase 5 后停止，不进入 Phase 6，不修改版本号，不提交、推送、打包或发布。
