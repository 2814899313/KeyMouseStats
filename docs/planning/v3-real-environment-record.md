# V3 真实环境验收记录（待填写）

运行编号：`__RUN_ID__`。源码提交：`__SOURCE_COMMIT__`（有本地改动时以本次 `source-manifest.csv` 为准）。输出目录：`__OUTPUT_DIRECTORY__`。

自动检查以同目录的 `summary.json`、`logs/` 为准。**本模板所有真实桌面项初始为 NOT RUN，自动脚本退出 0 不会改变这些状态。** 使用说明见仓库 `docs/planning/v3-release-acceptance.md`。

## 测试环境

| 字段 | 记录 |
|---|---|
| 验收人 / 日期 / 环境编号 | 待填 |
| 测试 VM 或专用 Windows 账户 | 待填；不得使用真实用户存档 |
| Windows 版本 / build / 远程或本地会话 | 待填 |
| CPU / 内存 / GPU / 驱动 / 电源模式 | 待填 |
| 标准版 / 清爽版版本、EXE SHA-256 | 待填；引用 `build-sha256.csv` |
| 夹具来源 / 数据目录 / DB 根目录 / Rime 路径 | 待填；均为测试账户空目录或合成夹具 |
| 屏幕编号 / 主屏 / 物理分辨率 / 缩放 / 刷新率 | 每屏一行；附 Bounds 和 WorkingArea（含负坐标） |
| 起止时间与时区 / 壁纸或主题 / 动效 | 待填 |
| 自动检查结果 / 已知失败 / 性能预算来源 | 待填；附 `summary.json`、日志与预算版本 |

环境证据保存到 `evidence/`。可以在测试账户执行以下只读命令；它们不能替代每个显示器的真实 DPI 记录：

```powershell
Get-CimInstance Win32_OperatingSystem | Select-Object Caption, Version, BuildNumber
Get-CimInstance Win32_VideoController | Select-Object Name, DriverVersion
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.Screen]::AllScreens | Select-Object DeviceName, Primary, Bounds, WorkingArea
```

## 桌面矩阵

每一项分别记录标准版和清爽版，填写同目录 `manual-checks.csv`；必要时复制一行区分显示器、版本、主题或操作。状态仅用 `PASS / FAIL / PARTIAL / NOT RUN / WAIVER`。`PASS` 必须附测试人、起止时间、环境编号和证据路径；缺设备留 `NOT RUN` 并说明缺口。

| 用例 ID | 操作与判据 | 初始状态 |
|---|---|---|
| DPI-100 / DPI-125 / DPI-150 / DPI-200 | 在真实 Windows 设置中分别使用 100/125/150/200%（96/120/144/192 DPI），按系统提示重登；重开面板，检查 8 分析页、时间洞察四子视图、偏好设置、托盘、小组件、勋章/汉字墙。标题图例/日期格/滚动条无裁切，焦点可见，悬停与点击命中一致。每档截图带窗口尺寸、主题和目标位置 | NOT RUN |
| NARROW-53W | 100% 和 150% 下以 911×485 逻辑窗口查看 53 周，日期格宽 ≥8，无裁切，首尾日期可点；附实际物理窗口尺寸 | NOT RUN |
| MONITOR-MIXED | 两屏不同 DPI/分辨率，副屏放左侧或上方产生负坐标。普通/最大化/全屏双向拖动，各重复 10 次；窗口边界、热区屏幕选择、命中、提示框与重开位置一致 | NOT RUN |
| SNAP-FULLSCREEN | 最大化/全屏/还原、贴四边触发 Aero Snap，跨屏拖动与贴边各重复 10 次；记录黑屏、闪烁、旧帧、越界或不可恢复窗口 | NOT RUN |
| DISPLAY-CHANGE | 测试账户中切主屏、断开/重连副屏、锁屏/恢复；窗口仍可见可操作，输入继续计数，不误归属另一屏 | NOT RUN |
| KEYBOARD | 用 Tab/方向键/Enter/Esc 走查筛选、菜单与偏好设置；焦点框、滚动和鼠标命中一致，关键操作可达 | NOT RUN |
| FULL-CLEAN | 同机同尺寸同合成夹具：标准/清爽版各静置 5 分钟，再交互 5 分钟；记录 CPU、Private、Working、线程/句柄、GDI/USER，截图清爽版真实空状态 | NOT RUN |

问题条目格式：`用例 ID / 版本 / 环境 / 操作序列 / 预期 / 实际 / 发生次数/尝试次数 / 截图或录像 / 复测结果`。不能用离屏截图、模拟 DPI 消息或基准数字将上述项目直接标成 PASS。

## 长测与采集

运行前确认当前账户/VM 无个人数据、真实 Rime 日志、自启任务或旧版驻留进程。使用本次原样构建 EXE；长测一次只运行一种版本。不要把测试数据复制回个人账户。

| 用例 ID | 时长与操作 | 检查与证据 | 初始状态 |
|---|---|---|---|
| SOAK-IDLE-30 | 30 分钟后台空闲，托盘正常，面板关闭 | 每 60 秒采样；观察异常 CPU、资源持续增长、退出或死锁；附原始 CSV 与进程 PID | NOT RUN |
| SOAK-INPUT-30 | 30 分钟受控键鼠输入；事先写明节奏、设备/轮询率、预计按键/按钮/滚轮次数与生成器 | 对照预计/实际增量，检查钩子中断、重复/丢失、刷新与落盘；不能用 1000 次短循环替代 | NOT RUN |
| SOAK-MIXED-120 | 2 小时：四子视图、13 主题、3 张合成壁纸，滚动/选择/游标/导出/重开 | 每 60 秒采样、每小时记录资源与日志；标出切换、最小化、恢复时间，检查卡顿与持续增长 | NOT RUN |
| DST-MIDNIGHT | 仅 VM：跨午夜、春秋 DST 切换，正常退出后重开 | 日期/自然周/月无重复或缺失，统计与 DB/CSV 逐值一致；记录时区、时钟推进与原始增量 | NOT RUN |

资源 CSV 建议列：`timestampUtc,elapsedSeconds,scenario,edition,pid,privateBytes,workingSetBytes,cpuMs,threads,handles,gdiObjects,userObjects,notes`。CPU 累计量 `cpuMs` 不能直接当百分比；以相邻采样差除以墙钟差和逻辑 CPU 数。记录首/末/峰值、稳态斜率及操作时间线，资源高水位本身不等于泄漏。

现有 `tools/phase5-soak-30m.ps1` 的 CSV 只有 `t,private,working,cpuMs,threads,handles`，**没有数据隔离、GDI/USER、完整性比较或正常退出保证，结束时强制停止它新建的进程**。如在专用测试账户使用该脚本，分别保存每次 `samples.csv` 和命令、起止时间、版本/PID，不要把强制停止后的结果当作正常退出持久化验收。另做托盘正常退出 → 重开 → 核对隔离数据增量，记录 `Store.Flush`/DB 检查或相关日志证据。

| 统计/持久化项 | 预计 | 实际 | 差异 / 证据 |
|---|---|---|---|
| 输入次数：按键/各鼠标按钮/滚轮 | 待填 | 待填 | 待填 |
| 正常退出前后 DB/文本/导出 CSV 增量 | 待填 | 待填 | 待填 |
| 重开后数据一致、无丢失/重复 | 待填 | 待填 | 待填 |
| 异常退出/死锁/资源持续增长 | 待填 | 待填 | 待填 |

## 发布结论

整体状态：**NOT RUN / 待验收**。

| 必填字段 | 记录 |
|---|---|
| 自动构建 / 逻辑 / 渲染 / 基准证据 | 待填 |
| 真实桌面完成项 / 未完成项 | 待填 |
| FAIL / PARTIAL / NOT RUN 与阻塞原因 | 待填 |
| 性能预算未达项、影响、WAIVER 负责人/理由/日期 | 待填；没有签署不得自动豁免 |
| 数据完整性结论 | 待填 |
| 最终发布决定 / 负责人 / 日期 | 待填 |

只有所需用例全部执行且通过，或发布负责人对每个缺口作出可追溯决定，才可以填写发布结论。历史 Phase 5 报告、脚本退出 0 或短时压力通过不替代本次证据。
