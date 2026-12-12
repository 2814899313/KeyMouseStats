# Phase 5 发布前检查清单

> 历史记录：仅描述 Phase 5 / V3 3.5.0 当时的验收状态，不是当前版本的自动验收结果。当前请使用 [V3 发布前 preflight 与真实环境验收](../../planning/v3-release-acceptance.md)，它会为每次运行创建隔离输出并生成独立桌面记录。下文旧版长测命令会启动产品进程并写入固定输出目录；不要在日常用户账户照抄。

- 项目：`C:\YaoYao\game\键鼠统计`
- 版本：`3.5.0`（未修改）
- 结论：**功能/构建/统计保护 PASS；性能与真实环境项目存在 FAIL / PARTIAL / NOT RUN / WAIVER。当前不建议直接进入正式发布，需上级代理审阅并明确接受或继续投入。**

---

## 1. 硬性阻塞检查

| 项目 | 状态 | 证据/说明 |
|---|---|---|
| 业务统计错误 | PASS | 未修改公式/阈值；100 个测试二进制通过 |
| 业务数据逐值 equality | PARTIAL | 未改统计/DB/CSV；无 pre-Phase5 二进制/生产数据快照做逐值对比 |
| 数据损坏/丢失 | PASS | 未修改 schema/持久化；压力后数据完整 |
| 标准版构建 | PASS | `build.bat --verify` |
| 清爽版构建 | PASS | `build-clean.bat --verify` |
| 有效逻辑测试失败 | PASS | 100 binaries，0 failures |
| 可复现崩溃/死锁 | PASS | 1000 ops + 渲染/压力通过 |
| 持续资源泄漏 | PASS（短时） | 1000 ops + 重开 200 次稳定；30min NOT RUN |
| 后台采集异常 | NOT RUN | 未启动真实托盘长测 |
| 关键操作不可访问 | PASS | 四视图/键盘/滚动/导出入口回归 |
| 严重 DPI 命中错误 | NOT RUN | 真实 100/125/150/200% 未执行 |
| 未授权统计/DB/CSV 修改 | PASS | 未修改 |

---

## 2. 性能检查

| 项目 | 状态 | 实测 |
|---|---|---|
| 1072 Midnight 全量 | PASS | 8.787ms ≤9 |
| 1072 Gujian 全量 | FAIL | 16.449ms >16 |
| 1072 缓存 | PASS | 0.801 / 0.708ms |
| 1600 Midnight 全量 | FAIL | 17.317ms >15 |
| 1600 Gujian 全量 | FAIL | 30.603ms >27 |
| 1600 缓存 | PASS | 1.546 / 1.714ms |
| 2560 Midnight 全量 | FAIL | 44.568ms >40 |
| 2560 Gujian 全量 | FAIL | 75.279ms >65 |
| 2560 缓存 | FAIL | 4.389 / 4.468ms >4 |
| Midnight 高频 6 路径 | PASS | 3.6–12.1ms |
| Gujian 高频 | PARTIAL | timeline/session/gap/cursor 17.2–21.2ms；hover/now PASS |
| 24h 全量 1600 | PASS（高频预算） | 9×P95 中位 10.493 / 最差 13.396ms <16.67；仍高于 legacy 11.57 |
| 24h pure cache | PARTIAL | 中位 1.390ms；9 个观测中 1 个 2.454ms >2 |
| 24h partial update | PASS | 中位 9.582 / 最差 10.337ms |
| 24h Focus | PASS | 中位 10.077 / 最差 11.252ms |
| 24h/矩阵/日历 view switch | PASS | 最差 14.076 / 13.175 / 13.363ms |
| 矩阵/日历高频 | PASS | full 最差 12.677 / 12.914ms |
| 24h 同一构建布局 A/B | PARTIAL | 布局构建 960→0；P95 中位 −3.7%，P99 不变，低于 5% 门槛 |
| P99 尾部 | PARTIAL | 24h switch 17.022ms、pure cache 3.157ms；P95 通过，P99 单独记录 |
| 单日 2K 连续交互 | PARTIAL | 全量/缓存均超；可感知风险需真实桌面评估 |

---

## 3. 真实环境

| 项目 | 状态 | 说明 |
|---|---|---|
| 真实 Windows 100% DPI | NOT RUN | 仅离屏 1.0 |
| 真实 125% DPI | NOT RUN | 无桌面控制 |
| 真实 150% DPI | PARTIAL | 仅离屏 1366×728@1.5 |
| 真实 200% DPI | NOT RUN | 无桌面控制 |
| 多显示器/跨屏/动态 DPI | NOT RUN | 需手工 |
| 30 分钟后台空闲 | NOT RUN | 脚本 `phase5-soak-30m.ps1` |
| 30 分钟持续输入 | NOT RUN | 需隔离测试数据/真实托盘 |
| 2 小时混合 | NOT RUN | 未执行 |
| DST 真实系统切换 | NOT RUN | 仅固定时区偏移纯逻辑检查 |
| 2024/2028 闰日 | PASS | `Phase5DateTests` 17 项 |
| 2100 非闰年 | PASS | 纯逻辑 |
| 53 周首末边界 | PASS | 371 天/首末日期断言 |

### 3.1 手工复测步骤（NOT RUN 项）

1. **真实 DPI 100/125/150/200%**：在 Windows 显示设置逐个切换缩放并注销/重启应用；打开时间洞察四子视图，检查标题、图例、日期格、选中框、焦点框、滚动条、命中位置；跨 2 台不同 DPI 显示器拖动后重复点击/键盘操作。保存截图、`Screen.AllScreens` 工作区和 `Get-CimInstance Win32_VideoController` 输出。
2. **30 分钟后台空闲/持续输入**（历史步骤，未执行）：只能在无个人数据的专用 Windows 测试账户或 VM 使用 `tools/phase5-soak-30m.ps1`。该脚本固定写入 `artifacts/time-insight-phase5/soak-30m/`，启动指定程序并在结束时强制终止；它本身不隔离程序数据目录，也不验证正常退出持久化。运行前先按当前验收指南准备合成数据目录，另外记录受控输入增量、DB/CSV 完整性和正常退出后重开结果。不得在个人账户运行，也不得用 1000 次短循环替代长测。
3. **DST 真实切换**：在测试机/测试账户把时区设为大西洋或太平洋 DST 时区，跨春季/秋季切换点推进时钟；验证自然周、自然月、53 周窗口无重复/缺失日期，跨午夜统计不丢。不要修改生产数据或用户系统时间。
4. **标准版 vs 清爽版资源对照**：同一机器、同一窗口尺寸/主题/夹具，分别启动两个构建，静置 5 分钟与交互 5 分钟，记录 CPU/Private/Working Set/GDI/USER/句柄；清爽版不得用假心流数据。
5. **2 小时混合**：在隔离数据库上循环四子视图、13 主题、3 自定义壁纸、滚动/选择/游标/导出；每小时记录资源与日志，检查是否持续增长或卡顿。
6. **53 周最小窗宽**：在真实 100% 和 150% 下用 911×485 逻辑窗口（物理 911/1366 宽）打开全年 53 周，确认列宽 ≥8、无横向裁切、日期可点击；保留截图。

---

## 4. 视觉/可读性

| 项目 | 状态 |
|---|---|
| 13 主题 × 4 子视图实际渲染 | PASS（`artifacts/time-insight-phase5/`） |
| 三主题前后对比 | PASS |
| 自定义亮/暗/复杂壁纸 | PASS（截图） |
| 清爽版四子视图 | PASS（截图） |
| 53 周窄窗横向容纳 | PASS（911 逻辑下 53 列可容纳，格≥8） |
| 小字 4.5:1 / 图形 3:1 | PASS（Phase3 抽样 + Phase5 复用） |
| 选中/Focus 同时存在 | PASS（键盘焦点截图） |
| 当前线 vs 心流游标 | PASS（颜色/线型区分） |
| 暖暖相邻心流色 | PASS（Phase3 调色板/截图） |
| 热力零值/无记录/未来 | PASS（矩阵/日历截图） |

---

## 5. 快照与版本

| 项目 | 状态 |
|---|---|
| 最终源码快照 | PASS：`artifacts/time-insight-phase5/phase5-final-source.zip`（455 files，含产品资源；排除 `_recovery`） |
| 快照 SHA-256 | `fb4e228d9cd171e117401ac558926db1e0194fdf9b45e07154a70bcd423563e3` |
| 解压恢复构建 | PASS：解压后 `build.bat --verify` |
| 文件级 SHA-256 清单 | PASS：`phase5-final-source-sha256.txt` |
| 完整 pre-Phase5 源码快照 | **PARTIAL/NOT RUN**：Phase 4 的 `baseline-source.zip` 早于 Phase 4，不能冒充 pre-Phase5；本阶段未能在修改前建立 pre-Phase5 源码快照 |
| 用户隐私 | PASS：快照仅源码/测试/脚本/报告，不含数据库、真实输入或私人壁纸 |
| 版本号 | PASS：3.5.0 未变 |
| Git 提交/推送 | PASS：未提交、未推送 |
| 安装包/发布 | PASS：未打包、未发布 |

---

## 6. 需上级决策

1. **WAIVER REQUESTED：单日 Gujian 全量/高频、2K 全量与缓存。** 未通过预算，根因已定位为艺术纹理/场景位图呈现；不是统计引擎。
2. **PARTIAL/观察：24h 完整重绘 A/B 仅 3.7%、最差 13.396ms；1600 pure cache 一个 2.454ms 观测。** 高频预算仍通过，但未达到严格 2ms/5% 复测目标。
3. **NOT RUN：30 分钟后台/持续输入长测。** 需真实托盘、隔离数据库和桌面环境。
4. **NOT RUN：真实 100/125/200% DPI、多屏/跨屏/动态 DPI。** 需手工或可控制桌面。
5. **PARTIAL：pre-Phase5 源码快照与业务数据逐值 equality。** Phase 4 baseline 不是 pre-Phase5；Phase 5 final source 可恢复最终状态，但不能独立回退到 Phase 5 前状态；也没有 pre-Phase5 数据快照做逐值对比。
6. **NOT RUN：标准版 vs 清爽版资源对照、2 小时混合运行、DST 真实系统切换。**

---

## 7. 最终建议

- **功能、构建、统计保护：建议 PASS。**
- **性能：有条件通过/Waiver。** 三子视图高频与切换 P95 全部低于 16.67ms（P99 尾部另记）；24h 布局构建 960→0，但端到端 A/B 仅 −3.7%，完整重绘最差 13.396ms；单日 Gujian/2K 仍旧债。
- **发布：暂不建议直接进入正式发布。** 先完成真实 DPI、30 分钟后台、标准/清爽资源对照，并由上级代理明确接受性能 Waiver。
- 完成 Phase 5 后立即停止；不进入 Phase 6，不修改版本号，不提交、推送、打包或发布。
