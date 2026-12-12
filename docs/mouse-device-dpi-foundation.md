# 每只鼠标独立 DPI：模型基础与接入边界

本切片只加入设备 DPI 模型、向后兼容的持久化和回归测试。当前用户界面、实时距离换算与电量采样仍使用 `Store.MouseDpi`，尚未启用每设备换算；不能把它描述成已经可以在偏好设置中分别校准鼠标。

## 已实现

`MouseProfile.Dpi` 保存设备自己的校准值，支持原有的 1–1,000,000 范围和小数 DPI。`PeripheralMouseWear.SetDpi(id, dpi)` 提供按档案 ID 编辑的入口：非法值拒绝且保留原值，0 表示明确未设置；识别中、未知聚合、旧版单鼠标聚合和默认占位档案不能通过此入口校准。

旧档案缺少 DPI 字段与新设备未设置 DPI 必须区分，否则旧的全局设置会悄悄变成每只鼠标的独立校准。模型使用以下编码：

| `mouse_v1` 第 14 字段 | `Dpi` | `UsesLegacyDpi` | `EffectiveDpi(legacyDpi)` |
| --- | --- | --- | --- |
| 缺失（旧 12 / 13 字段头）或 `-1` | 0 | true | 有效的旧全局 DPI，否则 0 |
| `0` | 0 | false | 0，不借用全局值 |
| 有效 DPI | 原值 | false | 设备 DPI |
| 其它非法或非有限值 | 0 | false | 0，不借用全局值 |

`-1` 只表示兼容模式，不是硬件 DPI。读入旧档案再保存时显式写出此标记，保留原来的全局语义；新设备默认写 `0`。修改设备 DPI 会结束兼容模式。全局 `mouse_dpi` 的解析和保存保持原义，不被迁移到任意设备。

第 1–12 字段与第 13 字段累计米数的位置保持不变，`format=13` 不变。现有 `Store.Parse` → `PeripheralWear.LoadRaw` → `PeripheralMouseWear.LoadProfiles` 和 `Store.Serialize` → `PeripheralMouseWear.Append` 自然携带新字段，无需额外存储文件。旧版本的头解析器忽略第 14 字段；若再由旧版本保存，新字段会丢失，之后只能恢复为旧全局兼容模式。

设备 DPI 的读取、设置使用 `Interlocked`，可供 UI 编辑和电量后台线程读取。改变 DPI 不修改已保存的米数，不从光标像素或全局累计米数反推距离。设备重连沿用已有目标档案的 DPI；统计重置保留校准；归并旧版聚合计数不覆盖目标校准。跨机器替换导入现有的 `applyHardware=false` 仍保留本机设备 DPI。

## 调查到的调用链

| 路径 | 当前行为 | 后续接入要求 |
| --- | --- | --- |
| `MouseDeviceIdentity.cs` → `MouseDeviceRegistry` | 首次按钮或已换算米数创建 pending，后台解析后合并 | 未设置 DPI 时也要能仅凭移动发现设备；身份未解析时不可借用另一设备的校准 |
| `KeyMouseWidget.cs` 的 `WM_INPUT` | `_mouseVectors.Move` 和米数换算均读全局 DPI，然后把米数按句柄分配 | 同一个输入包应解析一次设备 DPI，矢量、设备距离、今日与总累计共用此值 |
| `MouseDistance.cs` 的 `DistanceSettings` | 只编辑全局 DPI，`Collect(counts)` 不识别来源鼠标 | 增加设备选择和显示来源，F8/F9 校准只接收目标设备计数，保存后沿用现有宿主落盘链路 |
| `PreferencesCenter.cs` → `PreferencesHooks.OpenDistance` | 打开同一个全局对话框，摘要读全局 DPI | 摘要与编辑入口应区分旧兼容模式、未校准和独立校准 |
| `PeripheralBattery.CaptureUsage` | 按绑定鼠标取累计米数，但给样本写入当前全局 DPI | 实时采集接通后再改为绑定设备的采样时 DPI，不能提前给旧全局换算距离贴上设备 DPI |
| `BatteryHistoryStore` / `BatteryAnalysis.Csv` | 历史与 CSV 已保存每个样本的米数和 DPI，不在导出时重算 | 继续使用样本快照，不读取导出时的当前 DPI |
| `BatteryAnalysis.SameScale` | DPI 不同则距离轴分段，缺少 DPI 的旧样本按可比较处理 | 新旧来源交界应有明确分段，避免把未知换算比例接到设备独立校准上 |
| `Dashboard.cs` 的 `Analysis.FmtDistance` 等 | 以全局 DPI 判定距离能否展示 | 需要改成依据已有距离或设备校准状态的判定，否则全局未设置时独立距离会被遮住 |

`PeripheralBatteryView.cs` 的距离空态、`RangeReport.cs`、`StatisticsReport.cs` 和宿主启动提示也有全局 DPI 判定。Dashboard.cs 与 DataSettingsDialog.cs 未在本切片修改。

## 后续仍需完成

1. 接通按设备的实时换算和矢量分析；明确 pending 阶段的计数是否暂存或跳过，并防止重复归并、设备拔出和异步回调导致错误归属。现有按唯一 `HardwareKey` 合并身份的策略也可能混淆同型号设备，需结合场景验证。
2. 在距离校准对话框加入设备选择、单设备计数过滤、独立保存与清除校准，并更新偏好摘要和距离展示判定。
3. 电量采样使用绑定设备的同一换算语义；保存校准来源或变更纪元，保证两个轮询之间发生 A → B → A 的 DPI 切换也能分段。仅比较两个样本的 DPI 数字不足以识别这种情况。
4. 处理没有 DPI 的旧电量距离快照与新独立校准的交界，保留原始 CSV，不重算或重贴旧样本的 DPI。
5. 接通上述路径后补多设备 RawInput、定向校准、电量快照/CSV、UI 和完整构建验证。

基础回归集中在 `tests/MouseWearMultiTests.cs`：覆盖三种状态、12 / 13 / 14 字段、非法值与精度、非英语区域、两设备隔离、旧米数保持、重连与重置、Store 实际保存/加载以及跨机器导入隔离。

## 本次验证

- `test.bat --logic-only Mouse`：`MouseWearMultiTests` 96 项、`MouseIdentityTests` 20 项通过。
- `test.bat --logic-only Peripheral`：`PeripheralWearTests` 73 项、`PeripheralWearMultiTests` 28 项、`PeripheralBatteryTests` 114 项通过。
- `test.bat --logic-only DistanceTests`：39 项通过；以上六组共 370 项断言。
- `build.bat --verify`、`build-clean.bat --verify`：均通过，产物写入隔离的 `artifacts/medal-verify`，未覆盖根目录 EXE。

本次没有修改产品 UI，不涉及页面渲染检查；未运行完整测试集或实机多设备 DPI 校准。
