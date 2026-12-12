# Phase 5 资源审计报告

- 项目：`C:\YaoYao\game\键鼠统计`
- 版本：`3.5.0`（未修改）
- 原始压力日志：`artifacts/time-insight-phase5/phase5-stress.txt`
- 长时测试：`phase5-longrun-notrun.txt`（NOT RUN）

---

## 1. 结论摘要

- 1000 次混合压力（含四子视图切换、主题、壁纸、尺寸、选择、游标）后 GDI 13→16、USER 11→18；关闭后 10/12，重开 16/18，句柄计数稳定。
- 托管内存 3.68MB → 3.74MB；重开后再 200 次几乎不变（3.737MB）。
- Private Bytes 50.0MB → 130.3MB，峰值 166.5MB；关闭后 118.0MB，重开 130.2MB；再 200 次仅 +4KiB。
- Working Set 76.0MB → 162.7MB，峰值 196.0MB；关闭后 150.5MB，重开 162.8MB；再 200 次 +164KiB。
- 未发现持续泄漏；仍不能证明所有驻留资源都是必要的。
- 30 分钟后台空闲/持续输入真实墙钟测试：NOT RUN。

---

## 2. 资源归属表

| 资源 | 所有者 | 作用域 | 数量/上限 | 估算字节 | 加载/失效/释放 |
|---|---|---|---|---|---|
| `_sceneCache` | Dashboard | 窗口级 | 1 张 | 1600: 6.1MB；2K: 14.7MB | 完整场景重建；尺寸/主题/页面变化失效；窗口释放 |
| `_sceneBackBuffer` | Dashboard | 窗口级 | 1 张 | 同上 | 双缓冲；场景交换时保留旧帧 |
| `_detailCache` | Dashboard | 窗口级 | 0–1 张 | 视内容尺寸 | 详情视图缓存；窗口关闭释放 |
| `ThemeImages.Ready/Completed` | ThemeImages | 进程静态 | 仅当前主题资源 | 预算 96MB，当前主题实际按资源解码 | `EnsureTheme` 切主题时全部 Dispose/Clear；不保留全部 13 主题 |
| `NikkiArt.Cache` | 主题绘制 | 进程静态 | 128 项 / 4MB | 约 ≤4MB + 1 张背景 | LRU 淘汰；主题切换/重置释放 |
| `CustomThemeStore.Composites` | 自定义壁纸 | 进程静态 | 3 项 | 1600 峰值 6.1MB | 键含 skin/size/dim/DPI；LRU；ClearActive 释放 |
| `_hoursCache` | Rhythm | 窗口级 | 24 long | 约 192 B | StatsRevision/metric/range；窗口释放 |
| `_matrixProfileCache` | Rhythm | 窗口级 | 7×24 double + days | 约 1.5KB | 同上 |
| `_calendarDayCache/known/value` | Rhythm | 窗口级 | ≤371 × 3 数组 | 约 20KB | StatsRevision/span/metric/first/last |
| `RhythmSubviewLayout` | Rhythm | 窗口级 | 1–3 个对象 | 几百 B | 尺寸/顶部/底部变化；无位图 |
| Font/Brush/Pen/Region | 绘制局部 | 单次/方法 | using 释放 | 临时 | 不跨绘制长期持有 |
| 原生 Tooltip | WinForms | 窗口级 | 1 | 系统资源 | 随窗口释放 |
| 主题动画 scrim | Dashboard | 窗口级 | 1 Color/短时 | 可忽略 | 动画结束清除 |

### 2.1 后台/托盘/定时器/磁盘源码审计

本节是源码级审计，不是 30 分钟墙钟采样。真实 CPU/磁盘数据仍标记 NOT RUN。

| 路径 | 周期/触发 | 隐藏/最小化行为 | 磁盘/CPU 影响 |
|---|---|---|---|
| Widget `_timer` | 250ms | 仍运行；用于 LiveRate/ActivityMonitor/焦点/托盘状态 | 4Hz UI 线程 tick；不直接写盘；未做墙钟 CPU 采样 |
| Dashboard `_timer` | 1000ms | `!Visible` 或最小化直接 return | 隐藏时不采样/不重绘；仍保留 1Hz tick |
| `_loadingTimer` | 80ms | 隐藏/最小化直接 return | 主题加载轮询只在可见时进行 |
| `_hoverPaintTimer` | 40ms 起，自停 | `!Visible` 直接 return | 只在悬停/动效期间运行；结束停表 |
| `_mouseMoveTimer` | 尾沿门控 | 尺寸拖动时跳过 | 合并高频鼠标移动，不排队逐条重绘 |
| Dashboard `RefreshFromTimer` | 1s | `!Visible`/最小化/拖动直接 return | 无隐藏窗口绘制；采集线程不受影响 |
| `_storageTimer` | 30s | 仅 `_mode==3` 时调用 | 只读 `StorageUsage.Measure()`；可能枚举文件，是后续优化候选 |
| `ForegroundApp` 采样 | 250ms | 独立后台线程 | 只读前台窗口快照；不阻塞 UI/钩子 |
| HookWatchdog | 5s 检查 | 始终运行 | 只做钩子存活/延迟日志，不写高频磁盘 |
| `DbWriter` | 200ms 唤醒 | 始终运行 | 有事件才 drain；512/批；WAL + FULL；写线程 BelowNormal |
| 文本快照 `SaveAsync` | 每日 + 退出 + 跨日 | 与窗口可见性无关 | 整份历史 + `.bak`；不是每 30 秒；旧注释仍写“30 秒” |
| 低级钩子线程 | 事件驱动 | 始终采集 | 回调内只拷贝事件/入环，不做磁盘 I/O |

结论：

- 隐藏/最小化时没有 Dashboard 主动绘制；`Motion.Live = Visible`，悬停/加载定时器有隐藏保护。
- 托盘小组件 250ms tick 仍在运行，这是实时统计/托盘状态的代价；没有墙钟数据，不能宣称后台 CPU 已达标。
- 存储页 30 秒只读枚举在隐藏时仍可能发生；未观察到写库，但应纳入真实长测。
- 文本快照实际为每日/退出/跨日，不是 30 秒；注释与常量不一致，属于文档债务。
- Phase 5 未修改钩子、采集、数据库 schema 或持久化频率；没有通过降低采集换取性能。

---

## 3. 主题资源驻留审计

- `ThemeImages` 不是“全部主题永久驻留”：`EnsureTheme` 切换主题时清空 Ready/Completed 并重新排队，只保留当前主题。
- 解码预算 96MB；资源解码受 `Budget-reserved` 限制。
- `NikkiArt.Cache` 有 4MB/128 项上限，大背景只保留 1 张当前 key。
- `CustomThemeStore` 合成缓存上限 3；当前 1600 峰值 1 张 6.1MB，清理后 0。
- 未发现启动时一次性加载全部 13 套原画的新证据；主题图片按当前主题按需加载。
- 未修改主题图片分辨率、角饰、圆角或动画。

---

## 4. 窗口生命周期

| 阶段 | GDI | USER | Private | Working Set | Managed |
|---|---:|---:|---:|---:|---:|
| 初始 | 13 | 11 | 50.0MB | 76.0MB | 3.68MB |
| 1000 次后 | 16 | 18 | 130.3MB | 162.7MB | 3.74MB |
| 峰值 | — | — | 166.5MB | 196.0MB | — |
| 关闭后 | 10 | 12 | 118.0MB | 150.5MB | 3.71MB |
| 重开后 | 16 | 18 | 130.2MB | 162.8MB | 3.74MB |
| 重开再 200 次 | 16 | 18 | 130.2MB | 162.9MB | 3.74MB |

解释：

- 关闭后 GDI/USER 下降，窗口级位图释放；Private/Working Set 没有立即回到初始值，符合进程级图片缓存和系统分配器保留。
- 重开后再 200 次只增加 4KiB/164KiB，未见持续增长。
- 未使用强制 GC、清空系统工作集或反复销毁全部资源来“做低”数字。

---

## 5. 标准版与清爽版

- 标准版：包含 FlowBoard 事件库和艺术资源；资源压力数据来自标准版。
- 清爽版：真实 `CLEAN_EDITION` 构建，不加载内置事件库；截图 `phase4-clean-*` 通过。
- **标准版 vs 清爽版的 CPU/Private/Working Set 对照未单独采集**：NOT RUN。发布前应补测。

---

## 6. 长时运行

- 1000 次混合操作：PASS（内存/句柄趋势稳定）。
- 30 分钟后台空闲：NOT RUN。
- 30 分钟持续模拟输入：NOT RUN。
- 2 小时混合：NOT RUN。

手工脚本：`tools/phase5-soak-30m.ps1`。该脚本需要真实桌面/托盘环境，并会启动标准版进程、每 60 秒采样 Private/Working Set/CPU/线程/句柄，结束后停止进程；未由代理自动执行。

不能把 1000 次几秒/几分钟循环称为“30 分钟长时间测试”。

---

## 7. 风险和建议

1. Private/Working Set 仍受主题图片与系统分配器影响；不要为单次数字强制回收。
2. `ThemeImages` 96MB 预算下，极端大图/多主题快速切换仍需真实长时验证。
3. 自定义壁纸 3 项合成缓存与 2K 场景缓存叠加时，建议在发布前用真实桌面监控 30 分钟。
4. 标准版/清爽版资源差异未测量；不要宣称清爽版一定更省内存。
5. 未发现泄漏不等于所有驻留资源必要；保留本审计作为后续证据。
