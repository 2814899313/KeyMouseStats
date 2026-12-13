# 参与开发

本项目面向 Windows 桌面环境，使用系统自带的 .NET Framework C# 编译器构建。

1. Fork 仓库并从 `main` 创建分支。
2. 在 Windows 10/11 上运行 `build.bat`。
3. 运行 `test.bat`，确认统计、主题和渲染检查通过。
4. 提交 Pull Request，并说明行为变化和验证方法。

提交中不要包含个人统计数据、测试截图、编译产物或 `.opensquilla` 本地附件。

测试应通过 `test.bat` 运行。它用父进程为每个用例分配独立 TEMP，在退出后删除沙盒；逻辑用例限时 120 秒，渲染和基准限时 180 秒，临时文件限额为 10,000 个条目、1 GiB。超时、遗留子进程或清理失败都不能算通过。手工重跑已编译用例时使用 `"%TEMP%\kms_test_cache\kms_test_runner.exe" "<用例.exe>" 120`，避免绕过进程回收与 DLL 解锁后的清理。

旧版本的已知临时目录可用 `python tools\cleanup-test-residue.py --report-directory artifacts\temp-cleanup-preview` 预览；增加 `--apply` 才删除，并为每次运行选择新的报告目录。先停止测试，工具会拒绝在测试进程仍存活时执行清理。目标仅为 Temp 顶层、`opencode` 顶层和 preflight 临时区内有已知前缀及 GUID 的测试目录；源码副本、截图、缓存和取证材料保留。

## 版本号

版本号只有一个来源：`src/V3/App/Version.cs` 里的 `BuildInfo.Version` 与 `BuildInfo.FileVersion`。日常提交把用户可见的改动追加到 `CHANGELOG.md` 的「未发布」部分，准备正式发布时再确定版本号。

| 改动 | 升哪一位 | 例子 |
|---|---|---|
| 修 bug、兼容性修复、界面微调 | 补丁位 | 3.7.1 → 3.7.2 |
| 新增兼容功能、显著扩展能力 | 次版本位 | 3.7 → 3.8 |
| 不兼容的大改 | 主版本位 | 2.x → 3.0 |

`CHANGELOG.md` 记录用户可感知的摘要；`docs/releases/v<版本>.md` 保存升级限制、实现细节和验证信息。不要把每次源码提交都当成一次正式发布，历史阶段记录与下载版的对应关系见 [版本索引](docs/releases/README.md)。

## 源码与构建清单

V3 源码统一放在 `src/V3/`，按 `App`、`Input`、`Statistics`、`Storage`、`UI`、`Themes`、`Reports` 的主要职责归类；仍使用原来的命名空间和单程序集构建。现有文件可能包含多种职责，移动目录不代表已完成类拆分。

- 完整版、清爽版、测试和清爽版渲染工具共用 `tools/build/v3-sources.rsp`，递归编译 `src/V3/*.cs`。不要把实验脚本、测试或生成文件放进此目录。
- 完整版和测试共用 `tools/build/v3-resources.rsp`，新增内嵌资源只需在此登记一次；清爽版不读取资源清单。
- 测试缓存检查整个 V3 源码树、构建清单与资源的路径、修改时间和大小，新增、移动或删除文件会触发重编译。
- 构建入口继续从仓库根目录运行；版本文件位于 `src/V3/App/Version.cs`，应用 manifest 位于同目录。

## 发布

按 [发布指南](docs/releasing.md) 整理未发布摘要、版本号、技术说明与版本索引。`tools/prepare-release.ps1 -Preview` 可在本地预览即将生成的发布页；正式标签要求已有带日期的版本摘要，缺少说明会阻止发布。

Release 工作流先验证元数据，再运行逻辑测试、构建两种版本并验证程序集，最后上传两个 EXE 和 `SHA256SUMS.txt`。普通 Windows build 产物以 `KeyMouseStats-ci-<提交>` 命名，供开发验证；用户下载统一使用 GitHub Releases。

