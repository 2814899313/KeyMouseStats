# Golden 基线

由 `GoldenHarness.AssertMatches` 生成/比较，headless + Skia 渲染。

## 当前基线

- **整页 9 张**：`page-overview/trend/hours/keys/apps/insights/text/day/heat.png`（928×730 DIP，96 DPI）。
- **Hours 三档 DPI**：`page-hours-96.png`、`page-hours-144.png`、`page-hours-192.png`（1392×1095 / 1856×1460 px）。
- **桌面浮窗 12 张**：`widget-m{0..3}-t{0,4,12}.png`（今日/目标/累计/存储 × 默认/浅色/末尾深色主题，292×248 DIP）。四页共享标题、副标、细线与居中分页圆点；固定时钟和注入占用快照，不读取本机磁盘大小或依赖当天日期。
- **存储页 DPI 3 张**：`widget-storage-t0-96.png`、`widget-storage-t4-144.png`、`widget-storage-t12-192.png`，覆盖四色条、等宽明细、增量与外部只读备注。2026-11-30 更新并审阅后，完整测试在正常比较模式通过。
- **紧凑视口 2 张**：`page-text-compact.png`、`page-keys-compact.png`（928×650），用于验证短窗口下字词/图表与按键子视图不产生整页滚动。
- **报表 5 张**：`report-tab-0..4.png`（940×640，个人指标/区间/分布/交叉/按住趋势）。
- **整窗外壳 4 张**：`shell-overview.png`、`shell-window.png`、`shell-gujian.png`（古剑美术皮肤）、`shell-custom.png`（自定义壁纸）。
- **悬浮组 8 张**：`overlay-hud-t{0,4}.png`、`overlay-toast-t{0,4}.png`、`overlay-pill-t{0,4}.png`、`overlay-pill-expanded-t{0,4}.png`。
- **原语 2 张**：`primitives-card-96.png`、`primitives-heat-96.png`。
- **v4.3.0-pre 微指标材质**：`material-micro-kpis.png`（720×140），同时覆盖数字/单位字号对比、P50/P90 水位与分段能量格。
- **字符摘要与 KPI 混搭 2 张**：`chars-summary-mixed-96.png`、`chars-summary-mixed-144.png`，分别覆盖 12×1 / 12×2 摘要条与四张 3×1 KPI 的统一文字色、等宽数字与互补指标；另有深浅主题、96/144/192 DPI 与紧凑视口边界断言。
- **Wave 1 新变体 8 张**：应用矩形树图/气泡图、星期×小时矩阵、应用×键位组矩阵各覆盖 96/144 DPI；配套单元测试校验面积/气泡与矩阵命中区域不重叠。
- v4.3.0-pre 重生成九页、整窗外壳与共享图表的报表基线；报表测试显式应用默认主题，避免测试顺序污染色板。紧凑布局与多 DPI 的防重叠/零滚动断言继续保留。
- 整页基线必须通过 `Window` + `CaptureRenderedFrame` 捕获；直接 `RenderTargetBitmap.Render(control)` 不会应用 `UserControl`/`ScrollViewer` 模板，只会得到空白背景。
- 捕获前会先做一次 CJK 字体预热，避免冷启动合成字重造成假失败。
- TextPage 使用 `tests/Fixtures/rime-log-sample.csv` 合成日志；其余页面不读真实 Rime 日志。

## 规则

- 命名：`<page>[-<dpi>].png`，例如 `page-hours-144.png`。
- 比对：灰度 SSIM ≥ 0.98；几何/色板断言另测。
- **基线变更必须走 PR review**，防止悄悄改外观。
- 缺失基线时测试会生成文件并故意失败；人工确认后提交 PNG，再重跑。
- 只有确认外观变更是有意为之，才允许用 `KMS_UPDATE_GOLDEN=1` 重写：

```bat
set KMS_UPDATE_GOLDEN=1
dotnet test tests\Kms.Golden.Tests\Kms.Golden.Tests.csproj -c Release --filter "FullyQualifiedName~PageGoldenTests"
set KMS_UPDATE_GOLDEN=
```

M3/M4 仍待补：悬浮组更多状态（FocusPill/Toast/HUD）的基线。真机跨屏 DPI 与 120fps 见 `docs/v4-acceptance.md`。
