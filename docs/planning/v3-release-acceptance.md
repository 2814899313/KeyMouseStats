# V3 发布前 preflight 与真实环境验收

适用范围：`src/V3/` 中的 WinForms V3。新入口把构建、逻辑测试、可选离屏渲染/基准和真实桌面记录放进同一个独立运行目录。脚本不会启动产品 EXE、采集真实输入或运行长测，退出 0 只表示本次请求的自动步骤完成，不表示可发布。

## 运行

在仓库根目录使用 Windows PowerShell 5.1+；需要 Windows 自带 .NET Framework `csc.exe`，不要求安装 SDK。复制当前工作区文件，因此包含尚未提交的源码修改。

```powershell
# 默认：原样源码构建两种版本，再运行隔离副本的全部逻辑测试
powershell -NoProfile -ExecutionPolicy Bypass -File tools\v3-preflight.ps1

# 附加离屏渲染和信息性基准（可用的 Windows 桌面环境）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\v3-preflight.ps1 -IncludeRender -IncludeBenchmarks

# 只生成隔离副本与人工验收记录；所有自动/人工项目仍未运行
powershell -NoProfile -ExecutionPolicy Bypass -File tools\v3-preflight.ps1 -PrepareOnly

# 自选本次新目录；已有目录会被拒绝，不覆盖旧证据
powershell -NoProfile -ExecutionPolicy Bypass -File tools\v3-preflight.ps1 -OutputDirectory artifacts\v3-preflight\release-candidate-01
```

参数：`-OutputDirectory` 指定本次独立目录；`-IncludeRender` 追加全部匹配 `Render` 的现有检查；`-IncludeBenchmarks` 追加两项基准与全屏离屏回放；`-PrepareOnly` 不编译或执行测试，不能与两项追加开关组合。各次运行使用新目录，不共用测试缓存，也不自动删除证据。

## 自动步骤与隔离边界

| 步骤 | 实际入口 | 通过含义 |
|---|---|---|
| 标准版 | 副本内 `build.bat --verify` | 原样源码、资源、编译参数构建成功；warning/error 为 0 |
| 清爽版 | 副本内 `build-clean.bat --verify` | 真实 `CLEAN_EDITION` 构建成功；复制 EXE 到副本根目录，让 `DbBootTests` 实际检查 ≤2 MiB、资源数为 0，避免跳过 |
| 逻辑 | 副本内 `test.bat --logic-only --rebuild` | 全部现有逻辑测试通过，缓存为本次新目录 |
| 渲染（显式开关） | 副本内 `test.bat Render` | 现有渲染断言通过，保存合成夹具预览；不等于真实显示器/DWM 验收 |
| 基准（显式开关） | 用现有测试核心分别编译、执行 `ThemePerf`、`PerfBaselineBench`，再执行 `PerfBaselineBench --fullscreen` | 每个进程退出码为 0，信息性数据供比较；不自动判性能预算通过 |
| 人工记录 | `manual-record.md` 与 `manual-checks.csv` | 初始全部 `NOT RUN`，人工填写，有证据才可改状态 |

仅复制根目录 `.bat`、`src/V3/` 下的 `.cs/.manifest`、`tools/build/*.rsp`、`tests/*.cs` 与 `assets/`，保留相对目录；不复制 V4 的 `src/Kms.*`、历史输出、预览、DB、用户统计目录或真实 Rime 日志。构建与测试都在副本内，不替换仓库 EXE，不停止驻留进程。源码及资源 SHA-256 记入 `source-manifest.csv`。

**原样构建的两个 EXE 只用于构建/程序集检查，绝不由 preflight 启动。** 构建后仅对测试副本中 `Environment.GetFolderPath` 的 ApplicationData、LocalApplicationData、Desktop/DesktopDirectory 查找改成该次 TEMP 下的伪用户目录，产品源码工作区不变。持久化护栏测试中的预期目录同步使用这条替换规则，`_redirected`、armed 和保存流程不变，仍检查未授权写入是否被阻止。缺少 Store、NativeBoot、Rime 或护栏测试的已知路径匹配即拒绝继续。

仅设置 `APPDATA` 并不能保证隔离：.NET Framework `GetFolderPath` 使用 Windows 已知文件夹。因此还需要上述测试副本替换，并将 `TEMP/TMP` 与预览环境变量全部指向本次目录。继承的 `TIME_INSIGHT_*`、`CLICKHEAT_*`、`KMS_TEST_*` 开关会先清除，避免误用旧实验、旧输出或意外启动压力模式；结束时恢复调用进程环境。

默认运行目录为 `%LOCALAPPDATA%\Temp\opencode\kms-v3-preflight-<时间>-<随机编号>`。也可指定全新目录；仓库内只允许 `artifacts/v3-preflight/` 下输出，拒绝真实 Roaming、桌面、Local 的 KeyMouseStats/Rime 目录与 junction/symlink。这个机制用于现有测试工具的路径隔离，不是操作系统安全沙箱；新增测试若引入其他个人路径或系统副作用，需要先审查隔离规则。当前 `AutoStartTests` 只读查询计划任务，不登记或删除任务。

每个测试/基准由 `kms_test_runner.exe` 分配独立 TEMP，并在 Windows Job 中执行，最多 8 个同时存活进程。逻辑用例限时 120 秒，渲染和基准限时 180 秒；TEMP 最多 10,000 个条目、1 GiB 文件长度。超限、遗留子进程或退出后的递归清理失败都返回非零，不能记为 PASS。源码、构建产物、截图和日志保留，单个用例的临时数据在进程退出、DLL 解锁后删除。

## 输出与失败码

```text
<run>/
  summary.json            请求参数、环境、提交/工作区状态、逐步命令/退出码/状态
  source-manifest.csv     本次原始输入 SHA-256（当前工作区，而非仅 HEAD）
  sandbox-changes.csv     仅测试副本的个人路径替换数量与修改后 SHA-256
  build-sha256.csv        原样构建的两种 EXE 指纹（PrepareOnly 无此文件）
  v3-preflight.ps1        本次入口脚本副本
  logs/                  分步骤 stdout/stderr、编译诊断
  source/                一次性源码与 build --verify 输出；部分预览使用相对路径
  temp/kms_test_cache/    本次测试核心、测试二进制、单项编译日志与失败诊断
  previews/              支持环境变量的合成预览
  manual-record.md        本次真实环境记录模板
  manual-checks.csv       可按版本/显示器扩展的结构化记录
  evidence/              人工截图、资源采样、操作录像与隔离数据比较
```

| 退出码 | 含义 |
|---|---|
| 0 | 请求的自动步骤完成；或 PrepareOnly 准备完成。人工状态仍为 NOT RUN |
| 2 | 依赖、输出目录、复制或隔离规则失败 |
| 10 / 11 | 标准版 / 清爽版构建失败 |
| 20 | 逻辑测试失败 |
| 30 | 渲染检查失败 |
| 40 | 基准编译或进程失败 |
| 50 | 自动步骤日志中出现 C# 编译 warning/error |

PowerShell 参数绑定错误发生在脚本开始前，由 PowerShell 返回非零码。输出目录创建前的失败只打印原因，不写新证据；之后的失败尽量保留 `summary.json` 与日志，停止后续步骤。基准逐项执行并检查退出码，`test.bat` 的信息性基准块也会传播失败与进程隔离错误。

## 真实桌面与长测

使用本次生成的 `manual-record.md`（源模板见 [v3-real-environment-record.md](v3-real-environment-record.md)）。填写版本/哈希、环境、显示器拓扑、每例实际操作与证据。按标准版和清爽版分别验收：

1. Windows 真实 100/125/150/200% 缩放、窄窗 53 周、8 分析页和附属窗口。
2. 不同 DPI/分辨率的双屏双向拖动、最大化/全屏/还原、Aero Snap、负坐标、副屏重连与主屏切换。
3. 30 分钟后台空闲、30 分钟受控持续输入、2 小时混合，采样资源并检查丢失/重复、正常退出后重开数据一致。
4. 标准/清爽版同场景资源比较；仅在 VM 做跨午夜/DST 真实切换。

这些步骤必须在**无个人数据的专用测试账户或 VM**中执行；用空数据或合成夹具，不能从个人账户复制存档/Rime 日志。仓库程序没有已审计的产品级 `--data-dir` 启动参数；自选输出目录、从 `artifacts/` 启动 EXE 或设置 APPDATA 均不构成真实产品进程隔离。preflight 不生成托盘启动/长测快捷命令，也不把原样构建的 EXE 当作已隔离程序。

现有 [verify-v3-fullscreen.ps1](../../tools/verify-v3-fullscreen.ps1) 可复现旧的全量测试/离屏全屏基准，`-BenchOnly` 为旧基准入口；它对数据路径的覆盖比本入口窄，历史通过记录见 [全屏性能文档](../v3-fullscreen-performance.md)。

现有 [phase5-soak-30m.ps1](../../tools/phase5-soak-30m.ps1) 会启动指定 EXE，固定写 `artifacts/time-insight-phase5/soak-30m/samples.csv`，每 60 秒采样，最后强制停止该进程；**它没有用户数据隔离、每次独立输出或正常退出验收**。只有先在专用账户/VM 建立环境后，才可作为原始采样工具手动使用；每轮另存 CSV，补 GDI/USER 与持久化比较。不要在日常账户直接照旧报告中的长测命令运行。新入口不会调用它。

历史 [Phase 5 发布清单](../history/ui/TIME_INSIGHT_RELEASE_CHECKLIST.md) 与 [最终验收报告](../history/ui/TIME_INSIGHT_UI_PHASE5_FINAL_ACCEPTANCE.md) 只反映当时版本，不把旧 PASS/WAIVER 带入本次。基准超预算、真实桌面未测、数据完整性证据不足必须在新记录中保持可见，由发布负责人逐项决定。
