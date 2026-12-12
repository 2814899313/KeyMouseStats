# 键鼠统计「时间洞察」页面前端架构与 UI/UX 专项调研

> 调研对象：`C:\YaoYao\game\键鼠统计`（根目录 WinForms V3，版本 `3.5.0`）
> 调研日期：2026-12-02
> 调研性质：只读源码审计 + 非破坏性逻辑/几何测试；未修改任何业务代码、样式、配置、依赖或资源。
> 说明：本文中的“前端”指桌面程序的 GDI+ 自绘界面层，不是 Web 前端；“组件”指绘制函数/矩形区域/状态对象，不是 WinForms 控件树。

**证据标记**

- 【源码确认】：已直接阅读源码验证。
- 【运行确认】：本次实际执行了对应测试或命令。
- 【合理推断】：依据源码/几何计算推断，尚未做视觉或运行验证。
- 【待验证】：现有证据不足。
- 【未发现】：在已检查范围内没有找到相关实现。

---

## 1. 调研摘要

### 1.1 一句话结论

「时间洞察」不是 Web 页面，也不是由 WinForms 控件树组成的页面，而是 `Dashboard : Form` 内部用 GDI+ **立即模式自绘**的一整块画布：页面没有 DOM、没有 CSS、没有布局容器、没有可复用的业务组件类，只有 `PaintXxx` 方法、固定坐标、`Cw/ElasticH/PageBottom` 三个弹性变量，以及 `ArtTheme` 这套颜色令牌。

当前页面最突出的矛盾不是“配色不好看”，而是：

1. **排版系统仍是 1072×724 时代的固定逻辑像素**：标题 25px、模块标题 13px、正文 12px、辅助 11px；核心指标数值直接复用 13px 的 `_fH2`，只比 12px 标签大 1px。
2. **弹性布局只做了一半**：24h 卡片、矩阵、日历会随 `ElasticH` 长高，但「单日时间轴」的指标卡、明细卡、空档卡保持固定高度；多出来的高度几乎全部给了底部心流卡。
3. **心流卡“外壳拉伸、内容不拉伸”**：卡片高度是 `96 + ElasticH`，内部内容却全部用 `y + 26 / barY / barY + 30` 这类固定偏移绘制，绘制高度只有约 115px；2K 下卡片可高达 700px，因此下半部出现大面积空白。
4. **心流轨道默认只显示活跃区间**：首次加载会把视口聚焦到当日首末非 Idle 段，前后各留 30 分钟、最小 2 小时；这不是“画错了”，但页面没有明显的“当前视口/缩放级别/复位”提示。
5. **全天时间轴没有把“未采集”和“未来”画出来**：数据层能通过“没有区间”区分，渲染层二者都是同一种底色；区间模式也没有当前时间线，只有强度模式有。
6. **空间适配在小屏/高缩放下会失效**：没有滚动容器，1080p@150% 的逻辑高度约 693px，而明细卡底边固定在 586px、心流卡从 598px 起；底部会被裁掉，心流卡被整卡隐藏。顶栏胶囊在 `Cw` 小于约 794px 时还会互相重叠（留 8px 余量约 802px）。
7. **主题系统有颜色令牌，但没有完整的语义令牌**：`ArtTheme` 只有 14 个颜色 + 圆角；字体、间距、状态、图表语义色都没有令牌。心流的四态色还是硬编码的固定 RGB，不随主题变化；活跃/空闲又直接绑定主题的 Green/Orange，导致跨主题语义漂移。

### 1.2 必须回答的核心问题（速答）

| # | 问题 | 结论 |
|---|---|---|
| 1 | 当前页面的真实前端架构是什么？ | 单进程 WinForms + GDI+ 立即模式自绘；`Dashboard : Form` 是唯一壳，`PaintScene → PaintPageBody → PaintRhythm → PaintRhythmTimeline/PaintFlowBoard` 是页面绘制链；数据来自 `Store/ Analysis` 与 SQLite 阴影库，不存在前后端分离或路由框架。 |
| 2 | 哪些视觉问题由主题造成，哪些由共享布局造成？ | 主题造成：卡片半透明底与艺术背景的对比、心流固定色与古剑青金色系冲突、活跃/空闲语义色随主题 Green/Orange 漂移。共享布局造成：固定 13px 字号、四张卡固定 73px、明细固定 3 行、心流卡外壳拉伸、顶栏固定宽度、无滚动、1080p@150% 裁切。 |
| 3 | 核心指标字号偏小的直接原因是什么？ | `Rhythm.cs:799-800` 标签用 `_fBody`（12px），数值用 `_fH2`（13px Bold）；`_fH2` 同时是全局模块标题字体（`Dashboard.cs:1530`）。这不是 DPI 问题，而是字体令牌选错 + 固定逻辑像素。 |
| 4 | 底部心流卡片大量空白的直接原因是什么？ | `FlowBoardRect` 把高度设为 `96 + ElasticH`，并允许长到 `PageBottom - y - 8`；`PaintFlowBoard` 内部所有元素仍从 `y + 26` 开始、轨道固定在 `barY + 30`、轨道高度固定 22px，`h` 算出来后没有再参与内容布局。外壳被拉高，内容没有。 |
| 5 | 为什么心流图表只显示部分时间范围？ | `ApplyFlowFocus` 在首次有数据时调用 `_timelineDrag.FocusRange(first, last)`；`FocusRange` 前后各加 30 分钟、最小跨度 2 小时。另有数据层原因：`FlowAnalyzer` 的段只覆盖首条到最后一条有效会话之间，不是完整 24 小时。两者叠加，视觉上就是“只画了中间一段”。 |
| 6 | 现有时间轴是否真正区分未采集与未来时间？ | 数据层：是。`Sessions`、`IdlePeriods` 之外的时间就是未采集/未运行；今天 `now` 之后是未来。渲染层：区间模式没有区分，二者都画成 `Cbg` 底色；矩阵的“按具体日期”模式会给今天未来小时画斜线，但单日时间轴没有。 |
| 7 | 当前主题系统能否支持统一设计令牌？ | 颜色和圆角：可以，`ArtTheme` 已是事实上的颜色令牌。字体、间距、状态、图表语义色：目前没有令牌；心流色是硬编码。要“一次修改、多主题受益”，需要新增语义令牌层，并保留现有 `ThemeArt`/主题美术覆盖钩子。 |
| 8 | 调整共享组件会影响哪些其他页面？ | `PaintCardBase/PaintCard`、`_fH2`、`_fNum2`、`RebuildFonts/Dispose` 字体生命周期、`PaintSegmentGroup/PaintToggleChip/PaintStepChip`、`PaintStatsRangeChips`、`PaintFooter`、`LayoutFrame/PageBottom/ElasticH`、`PaintHeader/PaintTabs`、`ArtTheme/ThemeArt/HeatScale` 都是跨页共享的。 |
| 9 | 哪些优化仅涉及样式层？ | 新建/调整页面专用字体令牌、数值与单位分色、字号/字重/颜色、行内列对齐、减少卡片内边距、当前时间线、视觉状态色、主题语义色映射，均可在表现层完成。 |
| 10 | 哪些优化需要调整布局或组件结构？ | 四张 KPI 卡组件化、明细行数随高度自适应、心流卡内容按 `h` 分区布局、顶栏响应式重排、增加滚动/折叠、时间轴选中态与明细联动、Flow 轨道与全天轨道统一交互，均需要布局/状态结构变化。 |
| 11 | 哪些优化可能涉及业务逻辑？ | 改变“专注占比”的分子分母、改变专注分权重、改变 Deep 最小分钟数、改变 15 分钟长空闲阈值、改变活跃段合并/分段规则、改变未采集判定，都会触及统计口径，必须单独立项并回归；纯 UI 重构不应改这些。 |
| 12 | 当前项目有哪些不可忽略的技术限制？ | C# 5 / .NET Framework 4.x / 无 csproj 的 csc 批量编译；无组件库；GDI+ 无 tabular figures；主题美术大量 `if (XxxArt.Active)` 分支；无滚动；最小窗口 1072×724 逻辑像素；场景缓存整窗重建；测试通过反射访问私有字段；`src/` 是未纳入构建的 V4 Avalonia 产物。 |
| 13 | 是否已有可复用组件，避免重复实现？ | 有：`LayoutFlow.Flow/RowLayout/TextFit`、`LayoutFrame.CalcVisibleRows/CalcRowHeight`、`TimelineWindow/TimelineDrag`、`TimeInsights`、`FlowBoardData`、`ChipLedger`、`PaintCardBase`、`PaintSegmentGroup/PaintStepChip`、`HeatScale`。问题不是“没有”，而是“时间洞察没有用上”。 |
| 14 | 哪些问题已经有相关实现，只是未正确展示或未充分利用？ | `LayoutFlow` 没用于心流卡；`CalcVisibleRows` 没用于明细列表；`TimelineWindow` 没用于全天时间轴；`FlowBoardData.SessionAt/StateAt/DensityAt` 已支持联动但明细列表没接；`FlowReport.Parts` 已算专注分分解但没展示；`PaintTrackIntensity` 已有当前时间线但区间模式没有；`TextFit` 没用于 KPI 卡。 |
| 15 | 哪些现象仍缺少足够证据，需要进一步验证？ | 真实 2K/1080p@150%/200% 的视觉结果；艺术背景上半透明卡片的实际对比度；屏幕阅读器行为；时间洞察在大历史数据下的帧耗时；SQLite 读取/标签回写造成的 UI 卡顿；快速切换主题的残留；矩阵“含今天”的统计分母与真实数据的一致性。 |

### 1.3 本次实际执行的验证

- `test.bat --logic-only FlowAnalyzerTests` → **88 项断言通过**（【运行确认】）。
- `test.bat --logic-only TimelineWindowTests` → **83 项断言通过**（【运行确认】）。
- `test.bat --logic-only TimelineInteractionTests` → **98 项断言通过**（【运行确认】）。
- `test.bat --rebuild --logic-only LayoutMetricsTests` → **499 项断言通过**（【运行确认】；首次直接运行时因 `%TEMP%` 共享测试缓存未包含该测试的 `InternalsVisibleTo` 而编译失败，`--rebuild` 后通过；属于测试缓存问题，不是产品断言失败）。
- `test.bat --logic-only DashboardPresentationTests` → **642 项断言通过，覆盖 96–192 DPI / 首开 / 重开 / 拖拽 DPI 缓存**（【运行确认】；只验证窗口与缓存逻辑，不是视觉验收）。

没有运行 `InsightsRender/HoursRender` 等渲染测试，因为它们会写入 `previews/`，属于对项目资源的修改；本次只读取了仓库中已有的预览图作为旁证。

---

## 2. 项目技术栈与运行环境

| 项目 | 实际实现 | 证据 |
|---|---|---|
| 语言 | C# 5 风格（源码注释明确禁止 `$""`、`?.`、`=>` 成员、`out var`、元组） | 【源码确认】`LayoutFrame.cs:17`、`FlowBoard.cs:17` 等 |
| GUI 框架 | WinForms（`System.Windows.Forms`），GDI+ 自绘 | 【源码确认】`Dashboard.cs:447`、`Dashboard.cs:804-818` |
| 目标运行时 | .NET Framework 4.x；用系统自带 `csc.exe` 4.0.30319 编译 | 【源码确认】`build.bat:4-9`、`build.bat:29-37` |
| 工程形式 | 无 `.csproj/.sln`；根目录平铺源码，`build.bat` 显式列出所有 `.cs` | 【源码确认】`build.bat:29-37`；`glob` 未发现 csproj/sln |
| 图表 | 全部 GDI+ 自绘：柱、矩阵、日历、轨道、折线、环、热力 | 【源码确认】`Rhythm.cs`、`Dashboard.cs`、`ClickHeatmap.cs` 等；无第三方图表引用 |
| 数据层 | 同进程静态 `Store` + `Analysis`；标准版另有 SQLite 阴影库 `ShadowPipeline/KmsDb` | 【源码确认】`KeyMouseWidget.cs:1056-1071`、`FlowBoard.cs:202-262` |
| 主题 | 13 套内置 `ArtTheme` + 自定义壁纸皮肤；9 套带完整页面美术 | 【源码确认】`Themes.cs:160-181`、`NikkiTheme.cs:15-25` |
| DPI | `PerMonitorV2` + `SetProcessDPIAware()`；`_s` 统一缩放；`AutoScaleMode.None` | 【源码确认】`app.manifest:27-31`、`KeyMouseWidget.cs:34`、`Dashboard.cs:809-810`、`Dashboard.cs:3046-3057` |
| 权限 | `requireAdministrator`（为捕获高完整性游戏输入） | 【源码确认】`app.manifest:7-15` |
| 构建 | `build.bat` 完整版 / `build-clean.bat` 清爽版；构建前检测 `KeyMouseStats.exe` 是否运行 | 【源码确认】`build.bat:18-24`、`README.md` |
| 测试 | `test.bat --logic-only` 逻辑测试；`test.bat` 渲染测试；测试动态编译到 `%TEMP%\kms_test_cache` | 【源码确认】`test.bat:37-70`、`test.bat:208-247` |
| 版本 | `3.5.0` | 【源码确认】`Version.cs:19-21` |
| `src/` | 只有被 `.gitignore` 忽略的 V4 Avalonia/.NET 10 构建产物，无源码/工程文件；`docs/v3-fullscreen-performance.md` 明确 V4 不参与根目录 V3 的修改与测试 | 【源码确认】`docs/v3-fullscreen-performance.md:3`、`git check-ignore`、`git ls-files src` 为空 |

**运行环境判断**：当前可执行产品是根目录的 WinForms V3。`src/Kms.App` 的 Avalonia 产物不是当前 `build.bat` 的产物，也没有可审计源码，不能作为「时间洞察」当前实现的依据。

---

## 3. 关键文件与目录结构

```
键鼠统计/
├─ KeyMouseWidget.cs       程序入口、托盘/悬浮窗、全局钩子、Store、统计采集、窗口宿主
├─ Dashboard.cs            详细面板 Form：窗口壳、页头/侧栏/页脚、场景缓存、命中、字体、导出
├─ Rhythm.cs               「时间洞察」页：4 个子视图、单日时间轴、明细、空档、日历
├─ InsightsFlow.cs         深度心流卡 + 分钟级轨迹 + 缩放/平移/游标交互入口
├─ FlowBoard.cs            心流数据层：SQLite 读取、按日缓存、能力探测、语义标签回写
├─ FlowAnalyzer.cs         心流四态、专注分、黄金时段、最长专注/深度连击
├─ ContextCost.cs          切窗干扰源与平均打断损耗
├─ TimelineWindow.cs       视口数学：秒↔像素、缩放、平移、聚焦
├─ TimelineDrag.cs         时光机鼠标状态机：拖拽/滚轮/点选/键盘步进
├─ Themes.cs               ArtTheme 调色板、HeatScale、主题选择器、主题切换
├─ GujianTheme.cs          「古剑奇谭 · 琴心剑魄」页面美术、图标、卡片装饰、按钮
├─ WuxiaTheme.cs           「大侠立志传 · 碧血丹心」页面美术、UI 图集、卡片装饰
├─ NikkiTheme.cs           ThemeAssets/ThemeImages 异步解码与有界缓存、Nikki 美术
├─ CustomTheme.cs          自定义壁纸皮肤、调色板提取、分页面壁纸、合成缓存
├─ HaloTheme.cs            ThemeArt 分发器；Halo 美术
├─ LayoutFrame.cs          纯布局数学：Cw/Cb/ContentBottom/Split/CalcVisibleRows
├─ LayoutFlow.cs           Flow 垂直游标 / RowLayout / TextFit（本次未用于心流卡）
├─ UiPrimitives.cs         RoundedRect 原语
├─ ChipLedger.cs           绘制时登记 chip 命中区，Tab 顺序 = 绘制顺序
├─ StatsTimeRangeResolver.cs 全站统一时间范围解析
├─ HourProfile.cs          周×24h 矩阵聚合
├─ ActivityTime.cs         活跃/空闲区间采集、会话分段、空闲阈值
├─ Insights.cs             TimeInsights：HasTime/MeanSession/LongGaps/CSV
├─ ReportDesign.cs         段长分档阈值、短段占比、报告页设计
├─ assets/                 主题与图标资源（构建时嵌入 EXE）
├─ tests/                  逻辑测试与离屏渲染脚本
├─ previews/               既有预览图（不是本次生成）
├─ docs/                   统计口径、主题资源、性能专项等
├─ build.bat / build-clean.bat / test.bat
└─ src/                    被忽略的 V4 构建产物（无源码，不参与 V3 构建）
```

---

## 4. 页面组件树与布局机制

### 4.1 真实结构：虚拟绘制树，不是控件树

`Dashboard` 只创建了少量 WinForms 控件（如健康编辑宿主），「时间洞察」的主体全部是 `Graphics` 绘制。因此下面的树是**绘制调用树/矩形层级**，不是 `Controls` 集合。

```mermaid
flowchart TD
  A["Dashboard : Form<br/>Dashboard.cs"] --> B["OnPaint → PaintScene<br/>Dashboard.cs:2953-3094"]
  B --> C["PaintThemeTexture<br/>Themes.cs:426-481"]
  B --> D["PaintHeader<br/>侧栏底/品牌/页面标题/描述/时钟/关闭/最大化"]
  B --> E["PaintTabs<br/>8 项导航 + 快捷键提示 + 版本"]
  B --> F["PaintThemePicker<br/>主题色点 + 自定义皮肤"]
  B --> G["内容坐标系<br/>TranslateTransform(176,64)"]
  G --> H["PaintRhythm<br/>Rhythm.cs:214-223"]
  H --> H0["PaintRhythmBar<br/>y=98 单行筛选栏"]
  H --> H1["PaintRhythmHours<br/>24h 分布"]
  H --> H2["PaintRhythmMatrix<br/>作息矩阵"]
  H --> H3["PaintRhythmTimeline<br/>单日时间轴"]
  H --> H4["PaintRhythmCalendar<br/>活跃日历"]
  H3 --> K1["4×核心指标卡<br/>y=145 h=73"]
  H3 --> K2["全天时间轴卡<br/>y=232 h=151"]
  H3 --> K3["活跃段明细卡<br/>y=397 h=189 左"]
  H3 --> K4["最长空档卡<br/>y=397 h=189 右"]
  H3 --> K5["PaintFlowBoard<br/>y=Cy+500=598 h=96+ElasticH"]
  K5 --> K5a["专注分/深度连击/最长专注"]
  K5 --> K5b["黄金时段 + 干扰源 Top2"]
  K5 --> K5c["三态比例条 + 图例 + 联动详情"]
  K5 --> K5d["分钟级轨迹 track<br/>固定 22px 高"]
  K1 --> K1a["PaintCardBase + InsightText<br/>标签 _fBody 12px / 数值 _fH2 13px"]
  K2 --> K2a["PaintPeriods 或 PaintTrackIntensity<br/>固定 24h 轨道 + 刻度 + 底部说明"]
  K3 --> K3a["3 行会话 + PaintSegmentBins 四档"]
  K4 --> K4a["Top3 空档 + 专注占比/工间休息两枚小卡"]
  B --> L["PaintFooter<br/>状态行 + 导出 CSV"]
```

### 4.2 布局机制

| 层级 | 机制 | 关键实现 |
|---|---|---|
| 窗口壳 | 无边框 Form，自绘标题栏/侧栏；手动处理 `WM_NCHITTEST` 四边/四角缩放 | `Dashboard.cs:804-818`、`1723-1745` |
| 全局缩放 | `g.ScaleTransform(_s,_s)`；所有几何使用 96dpi 逻辑像素 | `Dashboard.cs:3046-3057`、`LayoutFrame.cs:5-16` |
| 内容原点 | `g.TranslateTransform(ContentX, ContentY)` = `(176,64)` | `Dashboard.cs:3078` |
| 水平布局 | `Cw = ClientWidth/_s - 176 - 24 - 40`；页面内 `Cx=24` | `Dashboard.cs:471`、`LayoutFrame.cs:52-57` |
| 垂直布局 | `PageBottom = Height/_s - 64 - 58 - 12`；`ElasticH = PageBottom - 590` | `Dashboard.cs:488-493`、`LayoutFrame.cs:59-71` |
| 卡片 | 绝对坐标 + 固定宽高；仅部分卡片加 `ElasticH` | `Rhythm.cs:261-264`、`794-804`、`835-872` |
| 文本 | `Graphics.DrawString` + `StringFormat.NoWrap`；`AppText` 统一省略号 | `AppPanel.cs:191-198` |
| 胶囊 | 固定高 30/32，固定宽；绘制时登记命中区 | `Dashboard.cs:5251-5284`、`4904-4917` |
| 滚动 | **没有**页面级滚动容器；内容超出 `PageBottom` 即裁切/隐藏 | 【源码确认】`Dashboard` 无 `AutoScroll`；`FlowBoardRect` 主动返回 false |
| 响应式 | 只有 24h/矩阵/日历使用 `ElasticH`；时间轴明细固定；顶栏不重排 | 见第 4.4 节 |

### 4.3 关键尺寸（画布单位，96dpi 基准）

| 元素 | 位置/尺寸 | 证据 |
|---|---|---|
| 侧栏 | 宽 176，通高；导航行 `(14,146+i*36,148,32)` | `Dashboard.cs:3299-3300`、`3436` |
| 页头 | 标题 `(198,61)`，描述 `(200,104)`，时钟 `(FrameRight-204,72,204,42)` | `Dashboard.cs:3322-3342` |
| 内容原点 | `(24,98)` | `Dashboard.cs:467` |
| 筛选栏 | 视图胶囊 316×32；指标 192×32；轨道模式 264×32；日步进 64×30；日历跨度 84×30 | `Rhythm.cs:228-257`、`Dashboard.cs:569-573` |
| 四张核心卡 | y=145，h=73，`tileW=(Cw-36)/4`，gap=12 | `Rhythm.cs:794-801` |
| 全天时间轴卡 | y=232，h=151；轨道 34px（区间）/58px（强度） | `Rhythm.cs:804-809` |
| 明细卡 | y=397，h=189，左半 `(Cw-12)/2` | `Rhythm.cs:834-835` |
| 空档卡 | y=397，h=189，右半 | `Rhythm.cs:856` |
| 空档卡内两枚小卡 | y=520，h=46，宽各 `(halfW-42)/2` | `Rhythm.cs:865-871` |
| 心流卡 | y=598，h=`96+ElasticH`，上限 `PageBottom-y-8` | `InsightsFlow.cs:99-112` |
| 心流轨道 | 固定 22px 高，起点 `barY+30` | `InsightsFlow.cs:342-345` |
| 页脚 | 分割线 `FrameH-58`；导出按钮 `(FrameRight-120,FrameH-44,120,28)` | `Dashboard.cs:3534-3599` |
| 24h 主卡 | y=150，h=`350+ElasticH` | `Rhythm.cs:261-264` |
| 24h 统计小卡 | y=`514+ElasticH`，h=62 | `Rhythm.cs:355`、`408-420` |
| 日历卡 | 基准高 340/380/430，格边长 8..34+`ElasticH*0.5` | `Rhythm.cs:1084-1092` |

### 4.4 实际布局行为与问题

1. **基准窗口 1072×724**：`Cw=832`，`PageBottom=590`，`ElasticH=0`。四张卡、时间轴、明细卡刚好排到 586；心流卡 `y=598`，`limit=590-598-8=-16`，`FlowBoardRect` 返回 false，整卡隐藏。仓库中的 `previews/insights-timeline.png`（3.5.0）也显示 1072 下没有心流卡，只有 4 个视图胶囊、4 张指标卡、时间轴、明细与空档。
2. **2K / 2560×1440 / 100%**：`PageBottom=1306`，`ElasticH=716`；心流卡 `h=min(812,700)=700`，从 y=598 到 y=1298；内容仍只占顶部约 115px，下面约 585px 空白。24h 页则会把主卡拉到 1066px，柱状图跟着 `rect.Height` 长高，说明“同一页内存在正确的弹性实现”，只是心流/明细没有采用。
3. **1080p / 150%**：客户区约 1920×1040 物理 → 逻辑 1280×693；`PageBottom=693-64-58-12=559`。明细卡仍从 397 画到 586，底部 27px 被裁；心流卡从 598 起，`limit=559-598-8=-47`，整卡隐藏。项目没有滚动条，用户无法看到被裁掉的内容。
4. **1366×768 / 150%**：逻辑约 911×485（工作区夹紧后更小）；`Cw≈671`。顶栏左侧视图 316 + 指标 192 固定，右侧范围胶囊（compact）约 276 宽，需要 `Cw≥794` 才不重叠；实际会在 671 宽时重叠约 123px。侧栏导航到 y=430，而快捷键提示从 `FrameH-142=343` 开始，也会重叠。
5. **顶栏没有响应式重排**：只有“右对齐/夹取”逻辑，没有“换行/折叠/更多”逻辑；`PaintStatsRangeChips` 在 `x<left` 时把 x 夹到 left，后续芯片仍按固定宽度排，可能压住指标组。
6. **没有滚动/折叠**：`FlowBoardRect` 在空间不足时选择整卡隐藏，而不是压缩内容或提供滚动；明细卡固定 189，不随 `PageBottom` 收缩。
7. **嵌套卡片较多**：空档卡内又放两枚 `PaintCardBase` 小卡；明细卡内又放四枚段长小卡；心流卡内是比例条+轨道+图例+详情。视觉层级靠“卡片套卡片”，不是靠字号/留白，容易显得碎。

---

## 5. 字体及视觉层级现状

### 5.1 字体缓存与字号

全部字体在 `Dashboard.RebuildFonts()` 中硬编码创建，使用 `GraphicsUnit.Pixel`，不做 `× _s`（DPI 由 `ScaleTransform` 承担）：

| 令牌 | 字体族 | 字号 | 字重 | 实际用途 |
|---|---|---:|---|---|
| `_fTitle` | Microsoft YaHei UI | 25px | Bold | 页面标题「时间洞察」 |
| `_fTab` | Microsoft YaHei UI | 14px | Regular | 左侧 8 项导航 |
| `_fH2` | Microsoft YaHei UI | 13px | Bold | 模块标题、卡片标题；**也是四张核心指标数值** |
| `_fBody` | Microsoft YaHei UI | 12px | Regular | 正文、卡片标签、明细行 |
| `_fSmall` | Microsoft YaHei UI | 11px | Regular | 辅助说明、图例、页脚提示 |
| `_fAxis` | Segoe UI | 11px | Regular | 坐标轴刻度、极简说明 |
| `_fNum` | Segoe UI | 29px | Bold | 大数字（部分页面） |
| `_fNum2` | Segoe UI | 19px | Bold | 统计卡数值、日历摘要、心流专注分 |
| `_fChip` | Microsoft YaHei UI | 12px | Regular | 胶囊/按钮文字 |
| `_fKey` | Cascadia Mono | 12px | Regular | 键帽标签（不是时间数字） |
| `_fHero` | Segoe UI | 38px | Bold | 报告/海报大字 |
| `_fDevice` | Microsoft YaHei UI | 18px | Bold | 外设健康设备名 |
| `_fHealthLabel/Count/Pill` | YaHei/Segoe | 9/10/10px | Regular | 外设健康小字 |

证据：【源码确认】`Dashboard.cs:1528-1544`。

### 5.2 层级比例

- 页面标题 25px → 模块标题 13px：**1.92×**。
- 模块标题 13px → 正文 12px：**1.08×**。
- 核心指标数值 13px → 标签 12px：**1.08×**。
- 24h 统计数值 19px → 标签 11px：1.73×（这一页另一套统计卡反而更清楚）。
- 心流专注分 19px → 标签 11px：1.73×。
- 结论：页面只有“标题”和“其他”两个明显层级；模块标题、正文、核心数值、辅助文字挤在 11–13px 的窄带里。待验证现象 1（数值偏小）和 2（层级不足）**成立**，根因是字体令牌选择 + 固定像素，而不是主题。

### 5.3 字体回退、DPI、主题

- 字体族只写 `"Microsoft YaHei UI"`、`"Segoe UI"`、`"Cascadia Mono"`，没有显式回退列表；缺失时由 GDI+ 静默替换。【源码确认】
- 字号是固定逻辑像素；DPI 变化时 `RebuildFonts` 重新创建同字号字体，再由 `ScaleTransform(_s)` 放大物理像素。窗口变大不会放大字体。【源码确认】`Dashboard.cs:991-1033`、`3046-3057`。
- 主题不会改变字体；`ArtTheme` 没有字体字段。【源码确认】`Themes.cs:155-181`。
- 字号唯一入口是 `RebuildFonts()`，但不是“配置入口”，而是硬编码；新增字体必须同时加入 `Dispose` 和 `RebuildFonts` 的 `previous` 数组，否则泄漏。【源码确认】`Dashboard.cs:1507-1509`、`1526-1545`。

### 5.4 数字与时间对齐

- 时间/时长没有使用等宽数字或 tabular figures；`_fBody` 是 Microsoft YaHei UI 比例字体。`Cascadia Mono` 只用于键帽 `_fKey*`。
- 明细行是一整条字符串：`HH:mm:ss + " — " + HH:mm:ss + "    " + FormatDuration(seconds)`；用空格而不是列/右对齐；时长位数变化时列不齐。【源码确认】`Rhythm.cs:845`。
- 空档行用 `HH:mm — HH:mm`（无秒），与明细的 `HH:mm:ss` 不一致；时长同样用 `FormatDuration`，但颜色/列宽没有独立控制。【源码确认】`Rhythm.cs:859`。
- 心流时长使用 `FlowDuration`，输出 `0m`、`1h30m` 这类中英混排；同一页顶部 KPI 使用 `ActivityMonitor.FormatDuration`（`7 时 16 分`）。【源码确认】`InsightsFlow.cs:91-97`、`ActivityTime.cs:235-241`。
- 结论：待验证现象 4（时间与时长对齐不规整）**成立**；根因是比例字体 + 字符串拼接 + 无列模型，不是数据问题。

### 5.5 辅助文字偏暗？

- 午夜蓝：`Muted/Card = 7.04:1`，按 WCAG AA 正文阈值 4.5:1 是通过的；古剑 `Muted/Card = 7.76:1`，也通过。
- 但辅助文字常用 11px + `_fSmall`，且部分场景用 `Color.FromArgb(150, Csub)` 或 `84, Csub`（禁用态）；`84/255 Csub` 在午夜蓝卡片上只有 **1.95:1**，古剑 **2.03:1**。这是“看起来暗”的主要来源之一。
- 艺术主题卡片是半透明底板（暗色美术 216–236 alpha，浅色美术 176–195 alpha），底下原画会改变实际对比度；目前没有对“原画最亮像素 + 卡片 alpha”的系统测量，只能标记【待验证】。
- 结论：待验证现象 3（辅助说明偏暗）**部分成立**。在纯色午夜蓝上不是 WCAG 对比度失败，而是“字号小 + 字重轻 + 禁用/低 alpha 用法 + 艺术底透出”的综合观感；不能简单归结为 Csub 颜色错误。

---

## 6. 多主题系统架构

### 6.1 主题数量与注册

- 内置主题：`ArtTheme.All` 共 **13 套**（ID 0–12）。其中 9 套带完整页面美术（2、5、6、7、8、9、10、11、12），4 套是轻量配色（0、1、3、4）。
- 另有 **自定义壁纸皮肤**：`CustomThemeStore.ActiveTheme` 非空时覆盖内置主题；支持全局壁纸与按页面绑定（`custom-themes.json`）。
- 注册方式：`ArtTheme.All` 的数组顺序就是 `Store.ThemeId`；主题美术资源在 `ThemeAssets.Catalog` 按主题 ID 登记；构建时在 `build.bat` 的 `/resource:` 列表里嵌入；页面索引固定为 `TabId`（总览 0、趋势 1、时间洞察 2、按键 3、应用 4、旧洞察 5、字符 6、日报 7、热击 8）。【源码确认】`Themes.cs:160-181`、`NikkiTheme.cs:15-25`、`build.bat:29-37`、`Dashboard.cs:496-504`。

### 6.2 午夜蓝完整配置

来源：`Themes.cs:161`。`Create("午夜蓝", 13, ...)`，字段顺序为 Background, Card, Raised, Line, Text, Muted, Accent, Green, Orange, Purple, Red, Cyan, Sidebar, OnAccent。

| 令牌 | 值 |
|---|---|
| Background | `#0F141E` |
| Card | `#18202E` |
| Raised | `#1D2737` |
| Line | `#303F54` |
| Text | `#E9EDF6` |
| Muted | `#A0ABBC` |
| Accent | `#729BFF` |
| Green | `#4BD2A8` |
| Orange | `#F1BB6F` |
| Purple | `#B19DF8` |
| Red | `#FF6B81` |
| Cyan | `#4CC9F0` |
| Sidebar | `#0C111A` |
| OnAccent | `#101622` |
| Radius | 13 |

### 6.3 琴心剑魄（古剑奇谭）完整配置

来源：`Themes.cs:173`、`GujianTheme.cs`。`Create("古剑奇谭 · 琴心剑魄", 7, ...)`。

| 令牌 | 值 |
|---|---|
| Background | `#07121B` |
| Card | `#10232D` |
| Raised | `#17343D` |
| Line | `#557070` |
| Text | `#F1E8D3` |
| Muted | `#A8B7B3` |
| Accent | `#49BFC3` |
| Green | `#68A98D` |
| Orange | `#D5AA58` |
| Purple | `#8F78B6` |
| Red | `#B74E46` |
| Cyan | `#62E0DD` |
| Sidebar | `#061018` |
| OnAccent | `#081416` |
| Radius | 7 |
| 页面资源 | `GujianOverview/Trend/Hours/Keys/Apps/Insights/Text/Day/Heat` |
| 侧栏图标 | `NavSymbols={0,1,2,3,4,5,6,7,8}` |
| 页面副标题 | `PageLabels`：星仪 · 十二时辰 等 |
| 卡片装饰 | 金色贝塞尔角饰 + 青色点线 + 玉点 |
| 按钮 | 青/金渐变底、选中青色描边、菱形宝石 |

证据：【源码确认】`Themes.cs:173`、`GujianTheme.cs:10-28`、`40-60`。

### 6.4 主题切换流程

1. 侧栏主题色点点击 → `HandleThemeClick`。
2. `Store.ThemeId = i`；`CustomThemeStore.ClearActive()`；`NikkiArt.SyncTheme()`；`RefreshThemeSurfaces()`；`Store.Save()`。
3. `RefreshThemeSurfaces` 设置 `BackColor`，更新健康宿主缩放，请求自定义合成，遍历 `Application.OpenForms` 触发 `RefreshTheme`/`Invalidate`。
4. `OnPaint` 比较 `_paintedTheme` 与 `Store.ThemeId`，`needsFull=true`，整窗重建场景缓存。
5. `ThemeFadeTick` 用旧主题 `Background` 做 220ms 全窗 alpha 淡化；`ThemeImages` 以 generation 防止旧解码结果污染新主题。
证据：【源码确认】`Themes.cs:339-359`、`316-328`、`Dashboard.cs:2959-2963`、`487-527`、`NikkiTheme.cs:43-54`、`87-93`。

### 6.5 绘制优先级与样式覆盖

没有 CSS 优先级。实际顺序是：

1. `PaintThemeTexture` 先铺主题原画/底纹/页脚渐变。
2. `PaintCardBase` 画卡片底（纯色或半透明渐变）+ `Cline` 描边 + 阴影。
3. 主题专属装饰：`GujianArt.CardOrnaments`、`WuxiaArt.CardOrnaments`、`OriArt`、`EuroTruckArt`；然后才是文字。
4. 胶囊/按钮：`PaintChipFont` 对 Gujian/Ori/EuroTruck/Wuxia **整体替换**为 `XxxArt.Button`；其他主题走通用 `Cblue/Ccard2/Cline`。
5. 焦点环最后画（`PaintFocusRing`），确保压过页脚按钮；加载层和主题淡化再叠在最上。

因此“主题样式优先级”不是级联，而是**绘制顺序 + 显式 if 分支**。同一控件在不同主题下可能完全不走通用令牌；这也是后续统一组件时必须保留的覆盖点。

### 6.6 背景图片、半透明面板、图标、艺术边框

- 背景：主题页面图以嵌入资源存在；`NikkiArt.Load → ThemeImages.Get` 异步解码，单主题原图预算 96MiB；`DrawCached` 按设备尺寸预缩放并缓存；大背景只保留一张，小图标缓存上限 4MiB/128 项。【源码确认】`NikkiTheme.cs:36-94`、`217-252`。
- 半透明面板：`PaintCardBase` 对美术主题的**大卡**（`ThemeArt.Active && (ThemeArt.Dark || _tab!=Overview) && w>400 && h>120`）使用 `LinearGradientBrush`，暗色美术 216→236 alpha，浅色美术 176→195 alpha；小卡（如 1072 下的四张 KPI 卡，宽 199）仍是纯色 `Ccard`。筛选托盘：纯色主题 18 alpha 的 `Ctext`，美术主题 232 alpha 的 `Card`。【源码确认】`Dashboard.cs:4109-4115`、`5240-5248`、`Themes.cs:236-246`。
- 图标：先用 `IconPack.Draw`（用户自定义图标包）；否则 `ThemeArt.Symbol` 走主题图集；`NavSymbolFor` 按主题 `NavSymbols` 映射；再否则 `DrawGlyph` 矢量图形。【源码确认】`Dashboard.cs:3444-3448`、`3713-3722`、`HaloTheme.cs:34-41`。
- 艺术边框：`PaintCardBase` 统一描边后调用主题 `CardOrnaments`；古剑是金色贝塞尔角饰 + 青色点线 + 玉点；碧血是金色角线 + 菱形；不是独立边框组件。【源码确认】`Dashboard.cs:4121-4126`、`GujianTheme.cs:40-51`、`WuxiaTheme.cs:67-78`。

### 6.7 图表颜色与主题

- 跟随主题：24h 柱（`Cblue/Ccyan/Csub`）、时间轴活跃/空闲（`Cgreen/Corange`）、日历/矩阵热力（`HeatScale`，其中古剑/碧血/奥日/小丑牌/Halo/暖暖有专属色阶）、选中/焦点（`Cblue/Ccyan`）。
- 不跟随主题：心流四态 `FlowDeep=#4A7AD6`、`FlowNormal=#40C4BE`、`FlowFragmented=#E2A048`、`FlowIdle=rgba(128,138,152,18)`、`FlowGold=#BE8C2A`、`FlowGlow=rgba(64,220,180,70)`，全部是 `static readonly` 固定色。【源码确认】`InsightsFlow.cs:68-81`。
- 数据语义色与主题强调色耦合：`活跃=Cgreen`、`空闲=Corange`、`异常=Corange`、`今天=Cblue`。古剑的 Green 是灰绿 `#68A98D`，不是高能量绿；碧血的 Green 是青绿；不同主题下“活跃”观感不一致。【源码确认】`Rhythm.cs:787-800`、`862-864`、`1170-1174`。
- 心流固定深蓝在午夜蓝卡片上对比度约 3.93:1，在古剑卡片上约 3.88:1；作为色块可以，但作为小字/图例文字不满足 4.5:1。古剑整体是青金，心流的深蓝/琥珀会形成色系冲突。【源码确认 + 按 `ArtTheme.ContrastRatio` 公式复算】

### 6.8 是否存在主题专属布局

- 基本没有。时间洞察的卡片位置、字号、轨道高度在所有主题下一致。
- 少量主题专属位移：Resident 主题把右上时钟整体平移 `(-398,-52)`，`DashboardLiveRegions.Clock` 也同步偏移；这是窗口壳层的特例，不影响时间洞察内容布局。【源码确认】`Dashboard.cs:3338`、`Dashboard.cs:91-94`。
- 主题专属文案：页面副标题、`PageLabels`、加载文案按主题变化。【源码确认】`Dashboard.cs:3319`、`3323`、`3274`。

### 6.9 主题切换残留与重复样式

- 未发现明显的主题切换残留：`needsFull` 会重建场景缓存；`ThemeImages` 用 generation 丢弃旧主题解码；`ThemeFade` 只铺旧背景色，不重绘旧美术，不会留下旧图。快速连续切换的极端情况未验证。【源码确认】+【待验证】
- 重复样式：大量 `Color.FromArgb(…, Ctext/Csub/Cblue)` 内联；心流色单独一套；每个主题的 `Button`/`CardOrnaments` 各自实现；卡片渐变、筛选托盘、步进按钮有相似但不同的配方。`PaintCardBase` 集中了卡片，但文字/标签/图表颜色没有集中。

### 6.10 新增/修改主题涉及的文件

新增一套带美术主题，至少涉及：

1. `Themes.cs`：`ArtTheme.All` 新条目（ID 顺序不能重排）。
2. `NikkiTheme.cs`：`ThemeAssets.Catalog` 登记资源名。
3. 新主题类（仿 `GujianTheme.cs`/`WuxiaTheme.cs`）：`Active`、`DrawPage`、`NavSymbols`、`PageLabels`、`Symbol`、`CardOrnaments`、`Button`、`KeyCap` 等。
4. `HaloTheme.cs` 的 `ThemeArt` 分发器（`Active/Dark/Symbol/Sticker`）。
5. `build.bat` / `test.bat` 的 `/resource:` 映射。
6. `Dashboard.cs` 的多处分支：`PaintThemeTexture`、`PaintHeader` 副标题/`PageLabelFor`、`NavSymbolFor`、`PaintCardBase`、`PaintChipFont`、`PaintLoading`、`ThemeShortName` 等。
7. `docs/theme-resources.md` 资源约定与测试。
8. 若支持自定义皮肤，还要考虑 `CustomThemeStore.PageKeys` 的 `hours` 页面绑定。

结论：**主题系统不是“单一注册表 + 数据驱动”**，而是“调色板集中 + 美术/组件分支分散”。颜色令牌可复用，布局/组件令牌尚未建立。

---

## 7. 当前真实设计令牌清单

### 7.1 13 套内置主题的关键颜色

| ID | 主题 | Radius | Background | Card | Text | Muted | Accent |
|---:|---|---:|---|---|---|---|---|
| 0 | 午夜蓝 | 13 | `#0F141E` | `#18202E` | `#E9EDF6` | `#A0ABBC` | `#729BFF` |
| 1 | 奶油手账 | 4 | `#F1EBDD` | `#FFFCF5` | `#382F27` | `#746452` | `#9C4A30` |
| 2 | 奥日 · 灵光森林 | 13 | `#050D20` | `#0B1D34` | `#F0FCFF` | `#9ABCCB` | `#54D7F0` |
| 3 | 霓虹夜航 | 5 | `#130E25` | `#201536` | `#F5ECFF` | `#C0AED7` | `#E68EFF` |
| 4 | 蓝图工坊 | 0 | `#EAF0F7` | `#FFFFFF` | `#142C4D` | `#4F6581` | `#235DB4` |
| 5 | 暖暖 · 星愿织梦 | 18 | `#F8F4FC` | `#FFFCFF` | `#473B59` | `#796884` | `#9263AA` |
| 6 | 士官长 · 战术终端 | 6 | `#0C141C` | `#14212A` | `#E5ECE8` | `#A9BABF` | `#ADC184` |
| 7 | 生化危机 · 档案 | 5 | `#111416` | `#1B2326` | `#EBEEE9` | `#B7C2C1` | `#DA7773` |
| 8 | 我的世界 · 方块 | 2 | `#101D18` | `#1B2C23` | `#EDF0DB` | `#B5C6A5` | `#9BCB70` |
| 9 | 小丑牌 · 幻彩牌桌 | 7 | `#101F23` | `#193037` | `#F5E9CB` | `#ADC5C5` | `#F08075` |
| 10 | 大侠立志传 · 碧血丹心 | 5 | `#091318` | `#122226` | `#F2E7CA` | `#BDB49D` | `#B7453F` |
| 11 | 欧洲卡车 · 长途之路 | 7 | `#07111E` | `#0E1C2B` | `#EDF4F8` | `#93A9B7` | `#E7A23B` |
| 12 | 古剑奇谭 · 琴心剑魄 | 7 | `#07121B` | `#10232D` | `#F1E8D3` | `#A8B7B3` | `#49BFC3` |

来源：【源码确认】`Themes.cs:160-181`。完整 14 色见 6.2/6.3。

### 7.2 状态色（当前真实实现，不是建议）

| 状态 | 实现 | 午夜蓝示例 | 古剑示例 |
|---|---|---|---|
| Hover | 胶囊/步进按钮填充 `Ccard2`，文字 `Ctext`；导航 hover 填充 `Ccard` | `#1D2737` + `#E9EDF6` | `#17343D` + `#F1E8D3` |
| Selected | 通用胶囊填充 `Cblue`，文字 `ChipSelectedInk()` 动态择优；导航 `Cblue` 文字 + 3px 竖条 | `#729BFF` | `#49BFC3` |
| Pressed | **未发现**按下态；鼠标按下没有独立视觉 | — | — |
| Disabled | `StepDisabledInk = Color.FromArgb(84, Csub)`；禁用步进不登记命中区 | 合成约 `#454E5D`，1.95:1 | 合成约 `#425459`，2.03:1 |
| Focus | `PaintFocusRing`：`Ccyan` 1.8px 圆角环，外扩 2px | `#4CC9F0` | `#62E0DD` |
| Error/Danger | `Cred`（用于错误/异常） | `#FF6B81` | `#B74E46` |
| Border | `Cline` | `#303F54`（对卡片 1.53:1） | `#557070`（对卡片 3.03:1） |

来源：【源码确认】`Dashboard.cs:4819-4837`、`4904-4917`、`3702-3710`、`Themes.cs:158-181`。

### 7.3 数据状态色

| 语义 | 颜色/实现 | 是否随主题 |
|---|---|---|
| 活跃 | `Cgreen` | 是 |
| 观测空闲 | `Corange` | 是 |
| 未采集（时间轴） | `Cbg` 底色；没有独立色/纹理 | 是（背景色） |
| 未来（时间轴） | `Cbg` 底色；没有独立色/纹理 | 是（背景色） |
| 未来（矩阵按日期） | `Cbg` + `Color.FromArgb(65,Csub)` 斜线 | 是 |
| 历史异常 | `Corange` 1.6px 外框 | 是 |
| 今天 | `Cblue` 2.2px 外框 + 4px 光晕 | 是 |
| 日历/矩阵热力 | `HeatScale`：古剑/碧血/奥日/小丑牌/Halo/暖暖 6 套有专属 stops；其余用默认色阶 | 是 |
| 深度心流 | `#4A7AD6` | **否** |
| 常规活跃 | `#40C4BE` | **否** |
| 碎片切换 | `#E2A048` | **否** |
| 空闲/挂机 | `rgba(128,138,152,18)` | **否** |
| 黄金时段 | `#BE8C2A` | **否** |
| 深流高光 | `rgba(64,220,180,70)` | **否** |

来源：【源码确认】`Rhythm.cs:806-809`、`1170-1176`、`InsightsFlow.cs:68-81`、`Themes.cs:52-92`。

### 7.4 圆角、透明度、渐变、阴影

| 项 | 实现 |
|---|---|
| 卡片圆角 | `ArtTheme.Radius`：午夜蓝 13、古剑 7、奶油 4、蓝图 0、暖暖 18 |
| 胶囊圆角 | 固定 8；筛选托盘 10；步进按钮 8 |
| 卡片阴影 | 向下偏移 3px，`Color.FromArgb(25, Sidebar)`；蓝图主题额外 `x+3`、alpha 75；无模糊 |
| 卡片填充 | 纯色主题：`Ccard2 → Ccard` 不透明；美术主题且 `w>400 && h>120` 时暗色 216→236 alpha、浅色 176→195 alpha；否则不透明 |
| 筛选托盘 | 纯色：18 alpha `Ctext`；美术：232 alpha `Card`；描边混合 `Cline/Ctext` |
| 心流比例条 | 高 8，圆角 4；底槽 22 alpha `Csub`；三段按 `Deep/Normal/Fragmented` 比例 |
| 心流轨道 | 高 22，圆角 6；底槽 20 alpha `Csub`；Idle 底带 10 alpha `Csub` |
| 渐变 | 卡片垂直渐变；古剑/碧血按钮各自 90° 渐变；无 CSS 式多 stop 令牌 |

来源：【源码确认】`Dashboard.cs:4104-4115`、`InsightsFlow.cs:297-336`、`342-349`。

### 7.5 字体与间距令牌（现状）

- 字体：见 5.1；没有 `Typography` 对象/配置，只有 `RebuildFonts()` 的硬编码。
- 间距：`Cx=24`、`Cy=98`、卡片内边距 12/16/18/20、卡片间距 12/14/16、页脚 58；没有 4/8dp 体系。
- 结论：**颜色令牌 + 圆角令牌存在；字体、间距、状态、数据语义令牌不存在或不完整。**

### 7.6 对比度复算（WCAG 2.1）

按 `ArtTheme.RelativeLuminance/ContrastRatio` 的同一公式（sRGB 线性化）复算：

| 组合 | 午夜蓝 | 古剑 | 说明 |
|---|---:|---:|---|
| Text / Card | 13.94 | 13.25 | 正文通过 |
| Muted / Card | 7.04 | 7.76 | 辅助正文通过 |
| Accent / Card | 6.11 | 7.32 | 通过 |
| Green / Card | 8.63 | 5.88 | 通过 |
| Orange / Card | 9.40 | 7.48 | 通过 |
| Purple / Card | 7.04 | **4.25** | 古剑紫作小字不达 4.5 |
| Red / Card | 5.97 | **3.22** | 古剑红作小字不达 4.5 |
| Disabled(84/255 Csub) / Card | **1.95** | **2.03** | 禁用态，故意低对比 |
| FlowDeep / Card | **3.93** | **3.88** | 色块可，文字不达 4.5 |
| Line / Card | 1.53 | 3.03 | 非文字边框 |

测量依据：【源码确认】`Themes.cs:217-234`；数值为按该公式复算，不是屏幕取色。艺术背景上的实际对比度仍【待验证】。

---

## 8. 核心指标卡片实现分析

### 8.1 是否复用同一组件

- 四张卡没有独立组件类；只是在 `PaintRhythmTimeline` 里用一个 `for` 循环调用 `PaintCardBase` + `InsightText`。卡片框架 `PaintCardBase` 可复用，内容排版没有组件化。
- 同一页还有三套“统计卡”实现：
  - 24h 分布：`PaintHourStatCards`（19px 值 + 11px 标题 + 62px 高）。
  - 日历摘要：`PaintCalendarSummary`（19px 值 + 11/12px 标签）。
  - 心流：专注分 19px + 小字说明。
- 因此“四张核心卡”在视觉上与同页其他统计卡不是同一套组件，字号/内边距/基线都不一致。

### 8.2 布局与尺寸

```csharp
// Rhythm.cs:794-801
float tileGap = 12f, tileW = (Cw - tileGap * 3f) / 4f;
for (int i = 0; i < 4; i++)
{
    float x = Cx + i * (tileW + tileGap);
    PaintCardBase(g, x, 145, tileW, 73);
    InsightText(g, labels[i], x + 12, 151, tileW - 24, _fBody, Csub);
    InsightText(g, values[i], x + 12, 182, tileW - 24, _fH2, i == 3 ? Corange : Cgreen);
}
```

- 卡片高度固定 73px；标签 y=151，数值 y=182；文字区高度 24px（`InsightText` 内部固定 24）。
- 卡片宽度随 `Cw` 四等分；没有最小宽度、没有换行、没有“窄窗口变两列”规则。
- 2K 下 `tileW≈571`（Cw 2320），文字仍只占左上角约 100px，右侧大量空白；卡片高度仍 73。
- 1072 下 `tileW=199`，文字宽度 175，足够；极端窄窗口（Cw 夹到 320）`tileW=71`，文字宽度 47，`无时间记录` 这类 5 字文案会被省略号截断。支持窗口最小 1072 时不会触发，但工作区夹紧可能触发。

### 8.3 标签、数值、单位渲染

- 标签：`_fBody` 12px Regular，`Csub`。
- 数值：`_fH2` 13px Bold，活跃/平均/最长用 `Cgreen`，长空闲用 `Corange`。
- 单位：没有独立绘制；`ActivityMonitor.FormatDuration` 返回 `"7 时 16 分"`、`"52 分 30 秒"`、`"1 时 45 分"`，数值和单位在同一个字符串、同一字体、同一颜色里。
- 空值：`"无时间记录"`、`"--"`、`"未定位"`、`"0 段"` 也都是同一字号/颜色。

### 8.4 数据来源与更新

| 卡片 | 数据 | 代码 |
|---|---|---|
| 活跃时长 | `day.ActiveSeconds`（`known` 为 false 时 `"无时间记录"`） | `Rhythm.cs:790` |
| 平均活跃段 | `TimeInsights.MeanSession(day)`，只统计 `Seconds>0` 的会话 | `Rhythm.cs:791`、`Insights.cs:15-21` |
| 最长活跃段 | `max(session.Seconds)` | `Rhythm.cs:788-792` |
| 长空闲 ≥15 分钟 | `TimeInsights.LongGaps(day, 900).Count + " 段"`；`known && (IdlePeriods.Count>0 || IdleSeconds==0)` 才显示，否则 `"未定位"` | `Rhythm.cs:782`、`792-793`、`Insights.cs:23-30` |

更新频率：页面由 1 秒定时器 + `StatsRevision` 驱动；数据版本变化时整窗重建，所以今日卡片最多约 1 秒更新一次；没有独立动画/数字滚动。证据：【源码确认】`Dashboard.cs:885-940`、`KeyMouseWidget.cs:171-176`。

### 8.5 动态字体与窗口宽度

- 不支持：字号固定，卡片高度固定；`Cw` 只改宽度，不改字号/行高。
- 不支持“按可用宽度自动降级为 2×2”：四张卡始终一行四列。
- `InsightText` 使用 `AppText` 的 `Trimming=EllipsisCharacter + NoWrap`，所以文本不会被硬裁，但会省略；没有测量后换行/缩字。
- 结论：**“动态字体/不同窗口宽度自适应”当前不成立**，只有宽度分配。

### 8.6 是否有文本截断风险

- 1072/2K 正常窗口：不截断。
- 极端夹紧窗口（Cw 接近 320）：`tileW=71`、可用文字宽 47px，`无时间记录` 等会被省略。
- 任何新增更长文案（如“平均活跃段（按有效段）”）都会在 1072 下接近 175px 上限；目前没有 `TextFit` 测量保护。

### 8.7 卡片是否有多余留白

- 垂直：卡片 73 高，标签/数值只占 151–206 的约 55px，底部 206–218 约 12px 空白；不算严重。
- 水平：2K 下卡片宽约 571，文字约 100–150，右侧约 400px 空白；这是“空间利用率”的主要问题，不是卡片内部 padding 问题。
- 根本原因：卡片只按 `Cw` 分宽度，没有按内容/窗口宽度调整字号或布局，也没有把单位/辅助信息放到右侧形成信息密度。

### 8.8 放大核心数值是否会影响其他页面

- 直接改 `_fH2`：会影响 **35 处**使用（卡片标题、页面标题旁产品名、日报标题、按键排行标题、勋章馆等），不只是时间洞察。
- 直接改 `_fNum2`：会影响 **35 处**（24h 统计卡、日历摘要、应用页、日报、心流专注分等）。
- 安全做法（技术判断，不是最终方案）：新增页面专用字体令牌（如 `_fMetric`）并只在这四张卡使用；或在 `Rhythm` 内部用局部 `Font` 对象。这样不会改变其他页面。
- 结论：**当前共享字体下直接放大有跨页影响；新增专用令牌可以隔离。**

### 8.9 数字与单位分别控制字号/字重/颜色是否可行

- 可行，且不需要改统计逻辑。底层数据是 `double ActiveSeconds`、`double MeanSession`、`long longest`、`int gaps.Count`；单位只是 `FormatDuration` 拼接出来的文本。
- 需要新增一个“展示分段”格式化函数（返回值文本、单位文本、单位位置），或在卡片内按已知单位拆分；然后用两次 `DrawString`/`TextFit` 测量排版。
- 当前没有这种 API；只有 `ActivityMonitor.FormatDuration` 的整串输出。实现属于表现层，但要注意 `--`、`无时间记录`、`未定位` 等非数值状态的分支。
- 结论：**技术上可行；当前未实现；不需要修改 `ActiveSession/DayRecord` 数据模型。**

---

## 9. 全天时间轴实现分析

### 9.1 原始数据结构

- `DayRecord.Sessions`：`List<ActiveSession>`，每段有 `Start/End/Seconds/StartReason`。
- `DayRecord.IdlePeriods`：`List<ActiveSession>`，观测空闲段。
- `DayRecord.ActiveSeconds`、`IdleSeconds`、`ActiveHours[24]`。
- `ActiveSession` 还有 `PeakApm/LastApm/PeakOffsetSeconds/CrossObservedSeconds/AppSeconds` 等，但全天时间轴只用到 `Start/End/Seconds`。
证据：【源码确认】`ActivityTime.cs:13-33`、`ActivityTime.cs:108-146`。

### 9.2 活跃/空闲/未采集/未来

| 状态 | 数据层 | 渲染层（区间模式） |
|---|---|---|
| 活跃 | `Sessions`，由 `ActivityTracker.Add(active=true)` 生成 | 绿色 `Cgreen` 矩形 |
| 观测空闲 | `IdlePeriods`，空闲超过阈值后生成 | 橙色 `Corange` 矩形 |
| 未采集/程序未运行/锁屏/休眠 | 两边都没有区间；`HasTime` 可能为 false 或 true（部分采集） | 与卡片底色相同的 `Cbg`，无纹理、无标签 |
| 今天未来时间 | 没有区间（`now` 之后不会采样） | 与未采集相同的 `Cbg`，无纹理、无标签 |
| 今天当前时刻 | 无显式标记 | 区间模式**没有**当前时间线；强度模式有红色虚线；24h 分布只给当前小时柱描边 |
| 历史异常 | `DailySignal.High` | 日历用橙色外框；时间轴不标 |
| 今天 | `DateTime.Today` | 日历蓝框；时间轴不标（除强度模式红线） |

证据：【源码确认】`ActivityTracker.Sample/Add`（`ActivityTime.cs:55-146`）、`TimeInsights.HasTime`（`Insights.cs:12-13`）、`Rhythm.cs:803-831`、`1040-1045`。

### 9.3 区间生成逻辑

- `ActivityTracker.Sample` 每个采样点比较系统空闲时间与阈值（默认 60 秒，可在设置中 10–500 秒）。
- 阈值内的停顿计入活跃：`prefix = min(span, max(0, threshold - previousIdle))`；所以活跃段末端包含最多一个阈值的“缓冲”。
- 超过阈值后进入空闲，生成 `IdlePeriods`；再次输入后关闭空闲、开启新会话。
- 锁屏/断连/休眠会 `Tracker.Reset`，不补计；恢复后新会话的 `StartReason` 分别为 `Lock/Suspend/Disconnect`。
- 采样中断超过 5 秒且不是“保证活跃”时，`Break(ObservationGap)`，不把不确定间隔补进统计。
- 每跨一个整点/午夜切段；`LoadPeriod` 拒绝跨日区间。
证据：【源码确认】`ActivityTime.cs:55-95`、`108-146`、`216-234`、`303-317`。

### 9.4 时间到像素映射

- 全天轨道（区间/强度）不使用 `TimelineWindow`；直接用当日秒：
  ```csharp
  from = (s.Start - _insightDay).TotalSeconds
  x = track.X + from / 86400 * track.Width
  width = max(1, (until - from) / 86400 * track.Width)
  ```
  【源码确认】`Rhythm.cs:953-957`。
- 强度模式同样以 `_insightDay.Date` 为起点，`max(2, width)`，命中区至少 8px。【源码确认】`Rhythm.cs:1012-1027`。
- 心流轨道使用 `TimelineWindow.MapSecToX(sec, track, StartSec, SpanSec)`，支持缩放/平移/裁剪。【源码确认】`InsightsFlow.cs:476-489`、`TimelineWindow.cs:20-38`。

### 9.5 刻度

- 全天轨道：每 1 小时画小刻度，每 3 小时画长刻度并标 `HH:00`；`24:00` 标签被夹到 `track.Right-36`。
- 心流轨道：按视口跨度动态选择 5/15/30/60/240 分钟步长；每两格标一次 `HH:mm`。
证据：【源码确认】`Rhythm.cs:823-830`、`InsightsFlow.cs:443-460`。

### 9.6 交互

| 交互 | 全天轨道 | 心流轨道 |
|---|---|---|
| 悬停 | `PaintPeriods` 里 `rect.Contains(mouse)`，更新卡片底部 `detail` 字符串；无浮层、无高亮 | 更新 `PaintFlowDetail` 行；游标线 |
| 单击 | 无 | `TimelineDrag.EndDrag` 吸附到分钟，设置 `CursorSec` |
| 双击 | 无 | `ResetView` 回全天 |
| 拖拽平移 | 无 | `BeginDrag/Drag`，按像素平移 |
| 滚轮缩放 | 无 | `Wheel`，锚点缩放 1.5× |
| 键盘 | 无 | 有游标后 ←/→ 步进 60s，Shift 600s，Esc 清除 |
| 与明细联动 | 无 | 只有详情行显示 `SessionAt/StateAt/DensityAt`，明细列表不选中 |

证据：【源码确认】`Rhythm.cs:948-961`、`InsightsFlow.cs:342-473`、`504-538`、`TimelineDrag.cs:48-132`、`Dashboard.cs:1378-1401`。

### 9.7 边界情况

- 跨午夜：`ActivityTracker.Add` 按整点切段，午夜也切；`LoadPeriod` 要求 `end <= day.Date.AddDays(1)`，跨日数据不会载入单日。因此单日时间轴不会出现跨午夜区间。
- 历史日期：`CanStepInsight` 限制 `[今天-364, 今天]`；日历 53 周可显示 371 天，`DrillToDay` 只挡未来，不挡更早，存在“日历可下钻到单日步进范围之外”的边界不一致（低）。
- 实时日期：会话会随输入延伸；但 Dashboard 只在 `StatsRevision` 变化时整窗重绘，空闲但仍在阈值内的会话增长可能不会立即刷新。
- 锁屏/休眠/关机：不补计，时间轴上表现为空白；没有“未采集”纹理。
- 高 DPI：轨道高度 34/58 逻辑像素，随 `_s` 缩放；没有实际 200% 视觉验证。
- 数据更新：`StatsRevision` 变化 → 整窗重建；没有局部时间轴失效。

### 9.8 重点验证结论

1. **活跃、观测空闲、未采集、未来是否在数据层和渲染层明确区分？**
   - 数据层：活跃/空闲有明确列表；未采集/未来只能通过“没有区间”推断，没有显式状态字段；`HasTime` 只表示“这一天是否有任何时间数据”，不能区分“部分未采集”和“未来”。
   - 渲染层：活跃/空闲有颜色；未采集/未来没有区别，都是 `Cbg`。矩阵的按日期模式是唯一对“未来小时”画斜线的地方。
   - 结论：**数据层部分区分，渲染层未明确区分。**
2. **当前时间轴是否存在视觉误导？**
   - 是。今天 14:00 之后的深色区域与“程序没运行/锁屏 3 小时”的深色区域完全相同；图例只写“底色：无区间记录”，页脚写“空白可能是未采集”。用户可能把未来读成空闲/未采集。
3. **增加当前时间指示线的技术可行性？**
   - 高。强度模式已有实现：`record.Date == Today` 时用 `DateTime.Now` 计算 x，画红色虚线。区间模式只需同样的 5 行；心流轨道可在 `StartSec/SpanSec` 视口内画，视口外则不画或夹到边缘。不需要数据模型变更。
4. **增加区间选中和明细联动的技术可行性？**
   - 高。`ActiveSession` 已有 Start/End/Seconds；`PaintPeriods` 已经能算出每段矩形；只需把矩形登记到列表，增加 `_selectedSession`，明细行按同一列表绘制并支持点击/键盘；分页时把选中页同步。心流侧 `SessionAt/StateAt` 已存在。不需要改统计逻辑。

---

## 10. 活跃段明细与最长空档分析

### 10.1 明细的呈现形式

- 不是表格控件，也不是 ListView；是 3 行 `Graphics.DrawString` 文本。
- 每行一条会话：`HH:mm:ss — HH:mm:ss    X 时 X 分`。
- 没有列头、没有行分隔线、没有悬停高亮、没有选中态。
- 下面是 `PaintSegmentBins` 四档段长卡（`<5分/5–30分/30–60分/≥60分`）和一行“共 N 段 · 第 X/Y 页 · 短段占比”。
证据：【源码确认】`Rhythm.cs:833-853`、`895-931`。

### 10.2 分页

- `SessionPageSize = 3`（`Rhythm.cs:89`）。
- `pages = max(1, (count + 2) / 3)`；`_sessionPage` 夹在 `[0, pages-1]`。
- 上一页/下一页是 `PaintStepChip`，到边界时禁用且不登记命中区。
- 切日期会 `_sessionPage=0`。
- **每页 3 条不是数据策略，而是布局预算**：卡片 189 高，标题 404、行 434/458/482、段长卡 506–559、说明 564；3×24px 正好塞满。没有 `CalcVisibleRows`、没有读取容器高度。
- 2K 下卡片仍 189 高，段长卡仍 53 高，下方没有更多行；多出来的高度全部给了心流卡。空间利用率问题成立。
- 是否可按高度自适应：可以。`LayoutFrame.CalcVisibleRows/CalcRowHeight` 已被按键排行等页面使用；把明细卡高度改为弹性、按 `PageBottom` 计算可用行数即可。需要同步分页大小、`_sessionPage` 夹取和“共 N 段/第 X/Y 页”文案；属于表现层，不改数据模型。

### 10.3 排序、格式化、段长分布

- 排序：`day.Sessions` 的写入顺序；`ActivityTracker` 按时间追加，加载按文件顺序。没有显式 `Sort`，所以正常数据是时间升序，但导入/合并/旧文件顺序没有强制保证。【源码确认】
- 时间格式：`HH:mm:ss`；时长 `ActivityMonitor.FormatDuration`（中文，秒/分/时）。
- 段长分档：`ReportDesign.SegmentBins`，阈值 5/30/60 分钟；短段占比 = `<5 分钟段数 ÷ 总段数`（按段数，不按时间）。【源码确认】`ReportDesign.cs:50-83`。
- 空档排序：`TimeInsights.LongGaps(day, 15*60)` 过滤 `IdlePeriods >= 900s`，按 `Seconds` 降序，取前 3；显示 `HH:mm — HH:mm`，无秒。【源码确认】`Insights.cs:23-30`、`Rhythm.cs:858-860`。
- “工间休息 ≥15 分钟”= `gaps.Count`；与“长空闲 ≥15 分钟”是同一集合，不是另外一个指标。

### 10.4 共享数据模型

- 明细和空档都用 `ActiveSession` 列表；`TimeInsights` 是共享查询层。
- 段长分档与报告页共用 `ReportDesign`；这是现有最成熟的一处“同一口径多处复用”。
- 但明细行、空档行、段长卡没有共享的“行渲染”组件；各自 `InsightText`。

### 10.5 选中与双向联动

- 当前没有列表选中，也没有时间轴选中。
- 时间轴区间模式只做 hover 文本；点击不选中。
- 心流轨道有游标，但只更新详情行，不更新明细列表。
- 技术可行性：需要新增一个选中索引（会话在 `day.Sessions` 中的下标）和一个共享的当前页面/滚动位置；时间轴点击 → 选中并翻到对应页；列表点击 → 高亮时间轴矩形并设置游标。数据模型不需要改，但要注意跨页、跨日期、空档/会话两种类型、以及键盘焦点。

### 10.6 是否适合增加排序与横向时长对比图

- 排序：适合，但当前卡片只能放 3 行；需要先解决“自适应行数/滚动”，否则排序只改变 3 条的内容，价值有限。
- 横向时长条：适合。每条会话的时长相对当日最长段归一，画在时间文字右侧；不需要改数据，只需测量列宽。它可以同时解决“时间/时长对齐”和“3 行信息密度”两个问题。
- 但“按开始时间/按时长排序”会改变“时间轴顺序”的心智模型，需要明确排序状态和默认值；属于交互设计决策，不是数据限制。

### 10.7 「专注占比（活跃/观测）」的真实口径

```csharp
// Rhythm.cs:862-863
double observedSeconds = day == null ? 0 : day.ActiveSeconds + day.IdleSeconds;
string focusText = observedSeconds > 0
    ? (100.0 * day.ActiveSeconds / observedSeconds).ToString("0") + "%"
    : "--";
```

- 分子：`ActiveSeconds`。
- 分母：`ActiveSeconds + IdleSeconds`，即“已观测时间”。
- 不含：锁屏、休眠、断连、程序未运行、采样中断等未观测时间。
- `ActiveSeconds` 包含空闲阈值内的缓冲（默认最多 60 秒），不是“纯输入时间”。
- 命名依据：代码只写“专注占比（活跃/观测）”；页脚另有“活跃不等于专注”。因此它实际是**活跃时间占已观测时间的比例**，不是心理学意义上的专注度；不能把它当作专注分或效率指标。
- 结论：公式明确、统计口径可复现；命名容易让人误解，但本次不改定义。

---

## 11. 深度心流模块专项分析（最高优先级）

### 11.1 数据来源与调用链

```text
ShadowPipeline（SQLite 阴影写库，后台线程）
  → KmsDb.ReadSessionsForDay / ReadBurstsForDay
  → FlowAnalyzer.Analyze(sessions, bursts, FlowConfig)
  → FlowReport（Segments / FocusScore / LongestDeepMs / LongestFocusMs / Parts）
  → ContextCost.Analyze(...)（干扰源与平均打断损耗）
  → FlowBoardData（DeepMs/NormalMs/FragmentedMs/IdleMs/Costs/Sessions/Bursts）
  → FlowBoard.Get(day) 按日缓存（最多 6 天；今天 TTL 30 秒）
  → InsightsFlow.PaintFlowBoard
```

证据：【源码确认】`FlowBoard.cs:202-262`、`InsightsFlow.cs:27-49`、`FlowAnalyzer.cs:177-232`、`ContextCost.cs:56-118`。

清爽版 `#if CLEAN_EDITION` 下 `FlowBoard.Available=false`，不读库，显示 `FlowBoard.CleanHint` 胶囊；标准版初始化失败时显示 `UnavailableHint`。【源码确认】`FlowBoard.cs:148-154`、`InsightsFlow.cs:121-132`。

### 11.2 专注评分计算

`FlowAnalyzer.ComputeScore`（`FlowAnalyzer.cs:671-712`）：

- `total` = 所有非 Idle 段时长之和（Deep + Normal + Fragmented）。
- `deepShare = deep / total`。
- `normalShare = normal / total`。
- `quality = deepShare + 0.5 * normalShare`（0..1）。
- `stickiness` = 所有非 Idle 的 5 分钟窗口粘性均值（0..1）。
- `calm = 1 - min(1, workToNonWork / 12)`；`workToNonWork` 是相邻非 Idle 段中“工作类→非工作类”的切换次数。
- `FocusScore = round(100 * (0.70*quality + 0.15*stickiness + 0.15*calm), 1)`。
- 显示时取整：`((int)Math.Round(FocusScore)).ToString()`。【源码确认】`InsightsFlow.cs:142-147`。

关键含义：

- 分数范围 0–100；Idle 完全排除在分母之外。**一个只有 1 小时 Deep、其余 7 小时 Idle 的日子，仍可能接近 100 分**；它衡量“活跃时间内的专注质量”，不衡量“这一天投入了多久”。
- `Parts`（DeepShare/NormalShare/Stickiness/Calm）已计算，但 UI 没有展示分解，也没有 tooltip；用户只看到一个不解释的数字。
- 结论：评分逻辑可复现，但展示层缺少解释；命名“专注分”容易被理解为“全天专注程度”。

### 11.3 四态判定

`FlowConfig` 默认值（`FlowAnalyzer.cs:75-106`）：

| 参数 | 默认 | 含义 |
|---|---:|---|
| `MicroCheckoutSeconds` | 20 | 同应用切出 <20s 立即切回，不打断 |
| `BreakSeconds` | 45 | 单次切出 >45s 判中断 |
| `UnrelatedSwitchLimit` | 3 | 连续无关窗口上限 |
| `StickinessThreshold` | 0.72 | 深度心流主窗口停留占比 |
| `NormalStickinessThreshold` | 0.45 | 常规专注最低粘性 |
| `MaxCategoriesPerWindow` | 3 | 5 分钟窗内类别上限 |
| `MaxWorkToNonWork` | 2 | 工作→非工作切换上限 |
| `WindowSeconds` | 300 | 5 分钟滑窗 |
| `StepSeconds` | 60 | 60 秒步长 |
| `DeepMinMinutes` | **10** | 连续满足 Deep 判据的最短分钟数 |
| `MinInputPerWindow` | 15 | 5 分钟窗内最少有效输入 |
| `IkiVarMin/Max` | 40 / 5e7 | IKI 方差保险 |
| `IkiCvMin/Max` | 0.03 / 6.0 | IKI 变异系数区间 |
| `ScoreSwitchCap` | 12 | 平静度扣分上限 |

判定（`FlowAnalyzer.cs:445-458`）：

- `Idle`：没有 burst 且 `EffectiveInput==0`。
- `Deep`：粘性 ≥0.72、类别数 ≤3、工作→非工作 ≤2、长切出=0、连续无关 <3、节律 OK。
- `Normal`：节律 OK 且粘性 ≥0.45（但未达 Deep）。
- `Fragmented`：其余。
- 分钟段合并后，**Deep 段不足 10 分钟会被降级为 Normal**（`FlowAnalyzer.cs:222-227`）。
- 注意：文件头注释第 12 行写“≥15 分钟”，但实际配置是 10 分钟；这是注释/实现不一致，不是行为不确定。【源码确认】

### 11.4 深度连击 / 最长专注

- “深度连击”显示 `data.Report.LongestDeepMs`：**单个最长 Deep 段的时长**，不是连续 Deep 段的总和，也不是“连击次数”。【源码确认】`InsightsFlow.cs:153-154`。
- “最长专注”显示 `LongestFocusMs`：Deep 或 Normal 的连续段总时长；Fragmented/Idle/空洞会切断。【源码确认】`FlowAnalyzer.cs:648-669`。
- 两个时长都用 `FlowDuration`，输出 `0m`、`1h30m`，与页面顶部的 `7 时 16 分` 格式不一致。

### 11.5 黄金时段

- `FlowGoldenSegments` 只取 `Deep` 或 `Normal` 且长度 ≥60 秒的段。
- 评分 `length * (Deep ? 10 : 6)`；取分数最高的两段；如果两段顺序颠倒，按 `StartMs` 排回时间顺序。
- `FlowGoldenLine` 固定前缀“今日黄金时段 · ”，最多拼接两个 `HH:mm–HH:mm 应用名`。
- 这不是“按历史统计找出的每天黄金时段”，而是“当天最长的两段专注段”；在历史日期查看时仍写“今日”。【源码确认】`InsightsFlow.cs:220-272`。

### 11.6 平均打断损耗

`ContextCost.Analyze`（`ContextCost.cs:56-118`）：

1. 归一化会话，至少 3 段。
2. 找到工作类会话（CategoryId 0/5/6/7）后**紧邻的**干扰源（CategoryId 8 或 chrome/msedge/firefox/brave/opera/vivaldi/iexplore）。
3. 从干扰源之后找“恢复稳定输入”的时刻：
   - 在该干扰源之后的第一段工作会话内，若存在 `KeyCount >= 5` 的 burst，取 burst 起点；
   - 否则若该工作会话 `ActiveMs >= 15s`，取 `Start + 15s`；
   - 找不到则丢弃这次。
4. 单次损耗 = `(recoveryMs - distractor.StartMs) / 1000`。
5. 按干扰源 `ProcessName` 聚合，计算 Count/Avg/Median/Total；按 Total 降序。
6. UI 显示前 2 个，格式 `应用名 · 平均打断损耗 X.X 分钟`。

注意：它只统计“工作→干扰源→恢复工作”的链路，不是所有切窗；平均值的分母是该干扰源被成功恢复的次数；不是全局平均。【源码确认】

### 11.7 应用名称

- `FlowSegment.PrimaryProcess` 是进程路径；`FlowSegmentApp` 取最后一个 `\`/`/` 后的文件名，`ShortApp` 去掉 `.exe`。
- 如果段没有 PrimaryProcess，用 `SessionAt(mid).ProcessName`；再没有就“未知应用”。
- 详情行显示 `row.ProcessName` 和 `row.WindowTitle`；成本列表只显示 `ShortApp(cost.ProcessName)`，不显示窗口标题。【源码确认】`InsightsFlow.cs:282-295`、`504-538`、`560-567`。

### 11.8 图表数据结构与绘制

- `FlowBoardData.Report.Segments`：每段有 `StartMs/EndMs/State/PrimaryProcess/Keys/MinuteKeys`。
- `DeepMs/NormalMs/FragmentedMs/IdleMs`：按状态累计。
- `Costs`：`ContextSwitchStat`。
- `Sessions/Bursts`：原始只读投影，用于 `SessionAt/DensityAt`。
- 绘制：
  1. `PaintFlowBar`：三态比例条（8px 高，宽度 = inner*0.5），图例按文字宽度递推。
  2. `PaintFlowDetail`：游标详情或操作提示，一行省略。
  3. `PaintFlowTrack`：22px 高轨道；底部状态带 2–3px；分钟脉冲柱；Deep 顶部 3px 翡翠高光；时间刻度；游标线。
- 轨道映射：`FlowTrackSpan` 把每段裁剪到 track；分钟柱按 `MinuteKeys` 逐分钟映射；宽度 <1px 抬到 1px；脉冲高度 `3 + (trackHeight-4)*sqrt(keys/maxKeys)`，不溢出。
- **重要数据边界**：`BuildMinuteSegments` 只遍历 `windows[0].StartMs` 到 `end`，且 `HasActivity` 为 false 的分钟直接跳过（`FlowAnalyzer.cs:516-551`）。因此 `FlowBoardData.IdleMs` 只包含“有前台会话/输入但被判定为 Idle”的分钟，不包含程序未运行、没有前台会话的整段空档；后者在轨道上就是空白，不会进入 Idle 比例。
证据：【源码确认】`InsightsFlow.cs:297-336`、`342-501`、`FlowAnalyzer.cs:516-551`。

### 11.9 容器尺寸 / 绘图区域 / 坐标系

- 容器：`FlowBoardRect` 返回 `x=Cx, w=Cw, y=Cy+500=598, h=96+ElasticH`，上限 `PageBottom-y-8`。
- 内部：`pad=20`；`left=x+20`；`inner=w-40`。
- 绘图区：分数/标签从 `y+26` 开始；比例条 `barY=cy0+big.Height+12`；详情 `barY+11`；轨道 `barY+30`，高 22。
- **没有使用 `h` 做任何垂直分区**；`h` 只用于 `PaintCard` 外框和上限判断。
- 因此“容器高度”与“绘图高度”脱钩：2K 容器 700，绘图内容约 115。

### 11.10 心流卡大空白：逐项验证

| 可能原因 | 是否成立 | 证据 |
|---|---|---|
| 父容器拉伸导致 | **成立**：`h=96+ElasticH`，2K 可到 700 | `InsightsFlow.cs:99-112` |
| 固定绘图高度导致 | **成立**：内容全部固定偏移，轨道 22px | `InsightsFlow.cs:137-168`、`342-345` |
| 绘图坐标计算错误 | **不成立**：坐标本身正确，轨道在卡片顶部正常绘制 | `InsightsFlow.cs:145-168` |
| 图表视口导致 | **部分成立**：默认只显示活跃区间，但不是下方空白的原因 | `InsightsFlow.cs:60-66` |
| 数据不足导致正常留白 | **不成立**：有数据时同样空白；空白在卡片下半部，不在轨道数据区 | 2K 数学 + 代码 |
| 实际绘制缺陷 | **成立**：`h` 没有参与内部布局，属于“空壳”缺陷 | `LayoutFlow.cs:1-13` 的注释也描述了同类问题 |
| 原有设计决策 | **部分成立**：`FlowBoardRect` 注释明确“高度随 ElasticH 向下长”；但没有同步设计内容布局 | `InsightsFlow.cs:99-112` |

**精确结论**：

- 2K/100%（2560×1440，`_s=1`）：`PageBottom=1306`，`ElasticH=716`，卡高 `min(812, 700)=700`；内容底约 `y+115`（按 19px Segoe UI 行高约 25px 估算），下方约 **585px** 空白。
- 1080p/100%（1920×1080）：`PageBottom=946`，`ElasticH=356`，卡高 `min(452, 340)=340`；下方约 **225px** 空白。
- 1072×724：`limit=-16`，整卡隐藏，不是“空白”，而是“没有卡”。
- 1080p/150%（逻辑 693）：`PageBottom=559`，`limit=-47`，整卡隐藏；同时明细卡底部 586 被裁 27px。

证据：【源码确认】`LayoutFrame.cs:59-71`、`Dashboard.cs:488-493`、`InsightsFlow.cs:99-112`、`137-168`；2K 数值为几何计算【合理推断】，未做屏幕测量。

### 11.11 为什么只显示部分时间范围

两层原因：

1. **视口自动聚焦**：`PrepareFlowData → ApplyFlowFocusOnce → ApplyFlowFocus → _timelineDrag.FocusRange(first,last)`；`first/last` 是 `FlowBoardData.ActiveRange` 的当日首末非 Idle 段秒偏移；`FocusRange` 前后各加 1800 秒、最小跨度 7200 秒。它不是 24 小时全天。
2. **数据覆盖范围**：`FlowAnalyzer.Analyze` 的 `origin = normalized[0].StartMs`，`end = normalized[last].EndMs`；分钟段只在这个范围内生成。即使双击复位到 24 小时，轨道两端也没有段可画，只有背景。

因此：

- 初始打开：显示“活跃区间 + 30 分钟”，不是全天。
- 双击：显示 0–24 小时刻度，但数据段仍只在首末会话之间；两端空白是数据覆盖，不是缩放。
- 没有视觉提示告诉用户“当前是 14h 视口 / 已放大 1.5× / 双击复位”；只有刻度密度变化和一行操作提示。选中游标后，操作提示还会被详情行替换，提示消失。
- 结论：**“只显示部分时间范围”主要是设计行为，不是坐标 bug；但缺少视口状态提示，造成误解。**

### 11.12 缩放/平移状态管理

- `TimelineDrag.StartSec/SpanSec`：视口起点/跨度；`SpanSec` 夹在 600–86400。
- `Zoom`：每次 1.5×，以鼠标锚点保持相对位置；`Pan`：按像素位移换算秒；`FocusRange`：自动聚焦；`ResetView`：全天。
- 状态没有持久化到 Store，离开页面再回来仍在同一 `Dashboard` 实例中保留；换日期时 `PrepareFlowData(true)` 可能重新聚焦（`_flowViewDay` 不同）。
- 没有“当前视口”文本、没有缩放按钮、没有重置按钮；只有双击和滚轮。键盘只有在已有游标时才能步进，无法纯键盘缩放/复位。【源码确认】`TimelineDrag.cs:17-37`、`121-132`、`Dashboard.cs:1378-1401`。

### 11.13 空数据/少量数据

- `FlowBoard.Available=false`：卡内只画 34px 胶囊，卡本身仍按 `h` 高度存在（2K 下就是 700px 大卡 + 顶部一条提示）。
- `data==null || !HasData || Report==null`：同样只画胶囊。
- 有数据但 `ActiveRange` 失败：`ApplyFlowFocus` 返回 false，视口保持默认 24h；轨道大部分为空。
- 数据很少：比例条很短、图例仍在、轨道中间一小段；没有“数据不足”的专门版式。
- 结论：空状态是“胶囊 + 大卡”，在 2K 下会放大“空壳”观感。

### 11.14 实时刷新

- Dashboard 1 秒定时器：数据版本变化 → Full；否则只刷时钟（Hours 页不是 Overview，所以不会走 OverviewLive）。
- `PrepareFlowData` 在 Full 时调用；今天数据在 `FlowBoard` 缓存 30 秒；30 秒内直接复用，超过后重新读 SQLite。
- `FlowBoard.TagSessions` 每天首次加载时把四态标签回写 SQLite（幂等）。
- 结论：心流数据最多约 30 秒更新一次；输入变化可能触发整窗重绘，但 Flow 数据本身不一定重算。实时性不是“每秒”。

---

## 12. 数据指标定义与计算口径

> 本节只记录现状，不修改定义。所有公式均来自源码。

| 指标/显示 | 代码 | 真实口径 | 数据源 | 注意 |
|---|---|---|---|---|
| 活跃时长 | `day.ActiveSeconds` | 所有 active 区间秒数之和；包含空闲阈值内缓冲 | `ActivityTracker.Add(active=true)` | 不是“纯输入时长” |
| 观测空闲 | `day.IdleSeconds` | 超过空闲阈值后的区间秒数；锁屏/休眠/断连不计 | `ActivityTracker.Add(active=false)` | 默认阈值 60s，设置 10–500s |
| 活跃段 | `day.Sessions` | 连续 active 区间；按整点/午夜切段；`StartReason` 记录开始原因 | `ActivityTracker` | 段末包含阈值缓冲 |
| 平均活跃段 | `MeanSession` | `sum(session.Seconds) / count(Seconds>0)` | `Insights.cs:15-21` | 不含 0 秒段 |
| 最长活跃段 | `max(session.Seconds)` | 单段最长秒数 | `Rhythm.cs:788-792` | 不是“最长连续专注” |
| 长空闲 ≥15 分钟 | `LongGaps(day, 900)` | `IdlePeriods` 中 `Seconds>=900`，按秒降序 | `Insights.cs:23-30` | 显示 `HH:mm`，无秒 |
| 工间休息 | `gaps.Count` | 同上，≥15 分钟空闲的次数 | `Rhythm.cs:864` | 与长空闲同一集合 |
| 专注占比（活跃/观测） | `Active/(Active+Idle)` | 活跃秒 / 已观测秒；不含未采集 | `Rhythm.cs:862-863` | 不是心理学“专注” |
| 24h 分布（击键/点击） | `Analysis.SumHourKeys/SumHourClicks` | 选定日期集合的逐小时求和 | `Dashboard.cs:343-355` | 今日含实时内存 |
| 24h 分布（活跃时长） | `sum(day.ActiveHours[h])` | 逐小时活跃秒求和，纵轴换成分钟 | `Rhythm.cs:358-366` | 柱高是秒，标签是分钟 |
| 作息矩阵（按星期） | `HourProfile.BuildRange` | 每个星期几/小时的平均值；分母是该星期几“有记录日”数 | `HourProfile.cs:31-62` | 矩阵标题写“含今天”；代码确实包含今天 |
| 作息矩阵（按日期） | `PaintDateMatrix` | 近 7 天逐日 7×24；今天未来小时画斜线 | `Rhythm.cs:673-766` | 只有这里显式处理“未来” |
| 活跃日历 | `CalendarKnown` | 活跃时长看 `HasTime`，击键看 `!IsEmpty`；无记录画斜线 | `Rhythm.cs:1062-1064`、`1150-1184` | 53 周滚动窗口 |
| 日历“最长连续” | `bestStreak` | 连续有活动（value>0）的天数 | `Rhythm.cs:1105-1118` | 无记录会中断 |
| 心流专注分 | `FocusScore` | `100*(0.70*quality+0.15*stickiness+0.15*calm)`；Idle 排除 | `FlowAnalyzer.cs:671-712` | 0–100；显示取整 |
| 深度心流占比 | `DeepMs/TotalMs` | Deep / (Deep+Normal+Fragmented) | `FlowAnalyzer.cs:697-712` | Idle 不进分母 |
| 常规活跃占比 | `NormalMs/TotalMs` | Normal / 非 Idle 总时长 | 同上 | 质量项权重 0.5 |
| 深度连击 | `LongestDeepMs` | 单个最长 Deep 段 | `FlowAnalyzer.cs:689-690` | 不是连击次数 |
| 最长专注 | `LongestFocusMs` | Deep+Normal 连续段总时长 | `FlowAnalyzer.cs:648-669` | Fragmented/Idle 切断 |
| 黄金时段 | `FlowGoldenSegments` | Deep/Normal 且 ≥60s，按 `长度×10/6` 取前 2 | `InsightsFlow.cs:235-272` | 历史日期仍写“今日” |
| 平均打断损耗 | `ContextCost.Analyze` | 工作→干扰源→恢复工作的时间差均值 | `ContextCost.cs:56-118` | 只统计可恢复的链路 |
| 深度心流判定 | `Classify` | 粘性≥0.72、类别≤3、工作→非工作≤2、长切出=0、无关切换<3、节律 OK | `FlowAnalyzer.cs:445-458` | 5 分钟窗/60s 步长 |
| 常规活跃判定 | `Classify` | 节律 OK 且粘性≥0.45，未达 Deep | 同上 | 低于 0.45 为碎片 |
| 碎片切换判定 | `Classify` | 其余非 Idle | 同上 | 没有输入突发且有效输入 0 才是 Idle |

**重要口径提醒**：

- 专注分与三态比例条都排除 Idle；一个大量挂机的日子可能仍有很高的专注分。报告只描述现状，不建议直接改公式。
- Flow 的 `Idle` 只覆盖“有前台会话/输入活动但被判定为无有效输入”的分钟；没有前台会话的整段空档会被 `BuildMinuteSegments` 跳过，不进入 `IdleMs`，也不进入 `TotalMs`。因此心流轨道的空白不等于“已计入 Idle”。【源码确认】`FlowAnalyzer.cs:516-551`。
- `ActiveSeconds` 包含阈值缓冲；因此“专注占比”的分子不是严格输入时间。
- `HourProfile` 的注释说“不把今天半天算进分母”，但 `PaintRhythmMatrix` 传入的 `bounds` 包含今天，代码实际会计入今天；这是注释与实现不一致（见问题表 P-28）。【源码确认】
- `FlowAnalyzer` 文件头写 Deep ≥15 分钟，实际 `DeepMinMinutes=10`；文档/注释需要以代码为准。【源码确认】

---

## 13. 交互与可访问性分析

### 13.1 键盘与导航

| 操作 | 行为 | 证据 |
|---|---|---|
| `1–9` | 切换页面；3 进时间洞察并保留子视图；6 直达活跃日历 | `Dashboard.cs:1433-1454` |
| `←/→` | 普通状态切页；时间轴有游标时改为游标步进（60s / Shift 600s） | `Dashboard.cs:1378-1430` |
| `Tab/Shift+Tab` | 在当前帧登记的 chip 之间循环；顺序 = 绘制顺序 | `Dashboard.cs:1407-1414`、`ChipLedger.cs:21-43` |
| `Enter/Space` | 激活当前焦点 chip | `Dashboard.cs:1416-1419` |
| `Esc` | 关闭详情/返回上层/关闭面板；有游标时先清游标 | `Dashboard.cs:1395-1404` |
| `Ctrl+C` | 复制悬停明细或本页提示 | `Dashboard.cs:1431-1432` |
| 时间轴缩放/平移 | 只能鼠标滚轮/拖拽；键盘无缩放/复位 | `TimelineDrag.cs:121-132` |
| 时间轴游标 | 必须先鼠标点击轨道产生 `CursorSec`，之后键盘 ←/→ 才生效 | `Dashboard.cs:1378` |

### 13.2 Tab 焦点顺序

- `_chips`/`_chipIds` 在每帧 `BeginFrame` 清空，绘制时 `Add`；Tab 顺序等于绘制顺序。
- 时间洞察的典型顺序：视图胶囊 → 指标/轨道模式 → 范围/日期胶囊 → 分页按钮 → 页脚导出。
- 图表轨道、卡片本身、明细行、空档行都不在 `_chips` 中，无法 Tab 到达。
- 焦点环只画在 chip 上；卡片/图表没有焦点态。

### 13.3 Hover / Pressed / Disabled / Focus

- Hover：chip 填充 `Ccard2`、文字 `Ctext`；导航 hover 填充 `Ccard`；卡片本身无 hover；时间轴 hover 只改底部文字。
- Pressed：**未发现**。`OnMouseDown` 只处理拖拽/窗口拖动，没有 pressed 视觉。
- Disabled：`PaintStepChip` 在 `enabled=false` 时用 `84/255 Csub` 且**不登记命中区**；因此“看起来能点但点不动”不会发生，但禁用态形状不变、对比度仅约 2:1。
- Focus：`PaintFocusRing` 青色 1.8px 圆角环；只在 chip 上。
- 正常可操作与禁用控件：形状/边框相同，仅文字明显变暗；在低对比/艺术背景上辨识度一般。

### 13.4 Tooltip 与悬停

- 24h 柱：浮动 tooltip（`PaintHourBars` 内画圆角框）。
- 矩阵：浮动 tooltip（`PaintMatrixTip`）。
- 全天时间轴：没有浮层，只更新卡片底部 `detail` 文本；鼠标离开后文本保持最后一次/恢复提示。
- 心流轨道：没有浮层，更新 `PaintFlowDetail` 一行；游标线是唯一视觉反馈。
- 主面板/时间洞察没有 `ToolTip` 组件；所有提示都是自绘。证据：【未发现】`ToolTip/SetToolTip` 在 `Dashboard.cs` 中无匹配；`PaintMatrixTip` 是自绘。

### 13.5 分页/日期/图表/主题/页面反馈

- 分页：按钮禁用态正确；没有页码输入/跳转；`_sessionPage` 越界会夹取。
- 日期：前一天/回今天/后一天；回今天在已是今天时禁用；没有日期选择器；日历点击可下钻。
- 图表：只有心流轨道可缩放/平移/点选；全天轨道只能 hover。
- 主题切换：220ms 旧背景色淡化；页面整体重建；没有 toast。
- 页面切换：160ms 薄幕淡入；标题/内容立即切换；没有滑动。
- 空数据：时间轴显示“这一天尚无时间数据”、卡片 `--/未定位`；心流显示胶囊提示。
- 加载：只有主题图片加载时有 `PaintLoading`；数据读取没有 loading/skeleton。
- 异常：心流不可用有诊断胶囊；CSV 导出失败用 `ThemeMessage` 弹窗；时间洞察没有页面级错误态。
- 历史缺失：`HasTime=false` 显示“无时间记录”；旧数据可能只有汇总没有会话。

### 13.6 对比度与可访问性结论

- 纯色午夜蓝的 `Text/Card 13.94:1`、`Muted/Card 7.04:1` 均通过 AA；辅助文字“偏暗”更多是字号/字重/低 alpha 用法，而不是主色对比度失败。
- 古剑 `Purple/Card 4.25:1`、`Red/Card 3.22:1` 若用于小字不达 AA；目前主要作为强调/图形，需按实际用法复核。
- 禁用态 1.95–2.03:1 是刻意低对比；但它仍保留按钮形状，和正常按钮的区分主要靠字色。
- **重大可访问性缺陷**：在 `Dashboard.cs`、`Rhythm.cs`、`InsightsFlow.cs`、`ChipLedger.cs` 中未发现 `AccessibleName/AccessibleRole/CreateAccessibilityInstance/UI Automation` 实现；所有 chip、图表、卡片都是自绘像素，没有控件语义。键盘只能 Tab 到 chip；图表轨道无法聚焦；屏幕阅读器无法读出“活跃段明细”“专注分”等。此为【未发现】+【合理推断】，实际屏幕阅读器行为未测试。
- 颜色不是唯一信息载体：活跃/空闲有文字图例，矩阵有斜线，日历有外框；但时间轴的未采集/未来没有纹理，仍依赖颜色/空白。

---

## 14. 窗口适配及 DPI 分析

### 14.1 窗口尺寸

| 项 | 值/行为 | 证据 |
|---|---|---|
| 默认客户区 | `Store.WindowW/H=0` 时取最小安全尺寸 `1072×724` 逻辑像素 | `KeyMouseWidget.cs:1056-1058`、`LayoutFrame.cs:121-134` |
| 最小客户区 | `1072×724 × _s`，再按当前显示器工作区夹紧 | `LayoutFrame.cs:93-116`、`Dashboard.cs:974-984` |
| 最大化 | 自绘无边框；`ToggleMaximize` 设为当前屏幕工作区；最大化时圆角切直角 | `Dashboard.cs:1640-1665`、`1195-1210` |
| 还原 | `_restoreBounds` 保存原 Bounds | `Dashboard.cs:1572-1593` |
| 自由缩放 | 支持：`WM_NCHITTEST` 四边/四角 6px 命中区 | `Dashboard.cs:1690-1745` |
| 标题栏双击 | 最大化/还原 | `Dashboard.cs:1942-1958` |
| 页面滚动 | **无** | `Dashboard` 无 `AutoScroll`；只有弹窗/报告页有滚动 |
| 窄窗口排列 | 四卡仍一行四列；顶栏仍一行；无换行/折叠 | `Rhythm.cs:228-257`、`794-801` |

### 14.2 DPI 机制

- 进程：`SetProcessDPIAware()`（`KeyMouseWidget.cs:34`）；manifest `PerMonitorV2`（`app.manifest:29-31`）。
- 窗口：`GetDpiForWindow` 采样；`WM_DPICHANGED` 处理；跨屏拖动结束同步；`_s` 夹在 1–4。
- 绘制：唯一 `g.ScaleTransform(_s,_s)`；字体是逻辑像素，不乘 `_s`；`AutoScaleMode.None` 禁止 WinForms 二次缩放。
- 窗口尺寸：`PrepareForShow` 按 `Store.WindowW/H × _s` 计算物理客户区，并按工作区夹紧。
- 运行测试：`DashboardPresentationTests` 642 项通过，覆盖 96–192 DPI 的窗口/缓存逻辑；不等于 150%/200% 的视觉验收。
证据：【源码确认】`Dashboard.cs:991-1033`、`1035-1056`、`1559-1614`、`3046-3057`；【运行确认】`DashboardPresentationTests`。

### 14.3 不同尺寸下的实际行为（几何推断）

| 场景 | 逻辑客户区 | Cw | PageBottom | 结果 |
|---|---:|---:|---:|---|
| 1072×724 @100% | 1072×724 | 832 | 590 | 心流卡隐藏；明细刚好到 586；顶栏刚好不重叠 |
| 1920×1080 @100% | 1920×1080 | 1680 | 946 | 心流卡 340 高，内容 ~115，下方 ~225 空白；明细仍 3 行 |
| 2560×1440 @100% | 2560×1440 | 2320 | 1306 | 心流卡 700 高，下方 ~585 空白；四卡横向大量空白 |
| 1920×1080 @150% | 1280×693 | 1040 | 559 | 明细卡底 586 被裁 27px；心流卡隐藏；无滚动 |
| 1366×768 @150% | ~911×485 | ~671 | ~351 | 顶栏重叠；明细/心流基本不可见；侧栏快捷键提示与导航重叠 |
| 3840×2160 @200% | ~1920×1040（工作区） | ~1680 | ~926 | 接近 1080p@100%；物理字体放大 2×；工作区/任务栏会影响实际高度 |

说明：以上为按 `LayoutFrame` 公式计算【合理推断】，未在对应显示器上实跑截图；实际工作区夹紧值会随任务栏/显示器不同。

### 14.4 字体缩放与滚动

- 字体只随系统 DPI 缩放，不随窗口大小/用户字号设置缩放；没有“界面缩放”选项。
- 页面没有滚动；内容超出 `PageBottom` 只能被裁切或由模块自己隐藏（心流卡）。
- 图表响应：24h 柱/矩阵/日历按 `Cw`/`ElasticH` 重算；时间轴轨道按 `Cw` 重算宽度但高度固定；心流轨道只按 `Cw` 重算宽度，高度固定 22。
- 结论：**高分屏“能放大”不等于“布局自适应”**；在 2K 100% 下字体仍按 96dpi 逻辑像素，视觉上会显得小。

---

## 15. 性能与维护性分析

### 15.1 初始化与页面切换

- `Dashboard` 构造时创建定时器、订阅 `CustomThemeStore.CompositeReady`/`IconPack.Changed`；`PrepareForShow` 创建句柄、重建字体、加载数据、预绘场景。
- 页面切换 `NavigateTo` 设置 `_tab`，`PrepareActivePage(true)`，`Invalidate`；`OnPaint` 检测 `_tab != _paintedTab` → `needsFull` → 整窗重建场景缓存。
- 没有为每个页面创建控件；页面切换不会重复 new 组件，但会重建整张场景位图。
- 心流首次进入会 `PrepareFlowData(true)` → SQLite 读取 + `FlowAnalyzer` + `ContextCost`，在 UI 线程执行。
证据：【源码确认】`Dashboard.cs:804-879`、`1473-1483`、`1559-1614`、`2953-3043`、`InsightsFlow.cs:27-49`。

### 15.2 刷新频率与重绘

- 1 秒定时器：`DashboardRefreshPlanner.Decide`。
- 数据版本变化 → `Full`：`PrepareActivePage(false)` + 清空场景缓存 + 整窗 `Invalidate`。
- 秒变化但数据未变 → 只刷时钟（非 Overview 页）。
- 心流数据今天 TTL 30 秒；30 秒内 Full 重绘不会重读 SQLite，但可能重算页面绘制。
- 每次输入 `MarkDirty` 都 `StatsRevision.Bump()`；所以用户持续输入时，Dashboard 每秒可能触发一次 Full。对时间洞察而言，每次 Full 会重新执行 `PaintRhythmTimeline` 的会话遍历、`PaintFlowBoard`、`PaintFlowTrack` 等。
- 结论：**存在“输入越频繁、整窗重绘越频繁”的潜在风险**；没有时间洞察的帧耗时证据，不能断言卡顿。

### 15.3 图表是否高频重绘

- 悬停移动经过 16ms 合并门控；悬停变化只失效相关区域（`_hoverCacheDirty`），但 Full 仍整窗。
- 时间洞察没有图表级缓存；`PaintRhythmTimeline` 每帧重建 `sessions` 列表（`new List<ActiveSession>`），`PaintTrackIntensity` 对每段 × 24 小时做重叠计算。
- 日历每帧遍历 13/26/53 周的所有日期，并调用 `Analysis.GetDay`/`DailySignal.Get`。
- 24h 柱每帧遍历日期集合的 24 小时。
- 这些在 365 天数据下仍是几千次循环，通常不构成瓶颈；但没有实测。标记【合理推断】/【待验证】。

### 15.4 主题切换

- 主题切换会整窗重建、重新解码新主题资源；`ThemeImages` 异步解码，首帧可能先显示底色/旧图，随后 `Revision` 触发再刷。
- `NikkiArt.DrawCached` 的大背景缓存只保留一张；切换主题/尺寸/DPI 会重建。
- 没有发现“切换一次主题构建多次页面”的明确证据；但 `ThemeImages.Revision`/`CompositeReady` 可能导致 2–3 帧过渡。标记【待验证】。

### 15.5 背景图片与图标缓存

- 原图：每主题 96MiB 预算；当前主题原图常驻，切主题释放旧原图。
- 预缩放：大背景 1 张；小图标 4MiB/128 项 LRU。
- 自定义皮肤：合成缓存 3 项；分页面壁纸按页面 key。
- 风险：高度艺术资源在低内存机器上可能触发预算拒绝，界面回退底色；不是崩溃。
证据：【源码确认】`NikkiTheme.cs:36-94`、`217-252`、`CustomTheme.cs:288-334`、`docs/theme-resources.md:9-16`。

### 15.6 大量历史数据

- `Store.SnapshotHistory()` 返回缓存数组；日历/矩阵按需 `Analysis.GetDay`。
- 24h/矩阵的日期集合由 `StatsTimeRangeResolver` 解析；“全部”可能覆盖全部历史。
- 日历 53 周约 371 天；矩阵 7×24；24h 24 柱；都不是大数据量。
- 真正的成本在 FlowBoard：每天 sessions/bursts 从 SQLite 读出，`FlowAnalyzer` 按 60 秒步长滑窗；长日（数万条 burst）可能较慢。当前只缓存 6 天。
- 结论：时间洞察的常规图表风险低；心流是主要潜在成本。

### 15.7 UI 主线程阻塞

- `FlowBoard.Load` 在 UI 线程打开 SQLite、读 sessions/bursts、跑分析、写语义标签；虽然不在 `Paint` 内，但在 `PrepareActivePage`（定时器/切页）内。
- `TagSessions` 是 SQLite 写操作，每天首次加载执行一次。
- 大数据库/慢磁盘/杀软扫描时可能造成切页卡顿；没有异步/取消。
- 结论：潜在风险，需实测；不要在没有证据时断言“必然卡顿”。

### 15.8 定时器与事件生命周期

- `_timer`、`_hoverPaintTimer`、`_loadingTimer`、`_mouseMoveTimer` 在构造中创建，`OnFormClosed` 停止/Dispose。
- `CustomThemeStore.CompositeReady`、`IconPack.Changed` 在构造订阅，`OnFormClosed` 取消。
- `FlowBoard.Cache/Stamp` 静态字典，6 天上限；`NikkiArt.Cache` 静态有界；`CustomThemeStore` 合成缓存 3 项。
- 未发现明显无界增长；但 `FlowBoard` 缓存对象包含完整 sessions/bursts，6 天大数据下内存占用需实测。
- 结论：生命周期基本完整；【未发现】明显泄漏路径。

### 15.9 重复计算与耦合

- `PaintTrackIntensity` 每段 × 24 小时重复计算，但只在重绘时。
- `PaintFlowTrack` 先算 `maxKeys`，再逐段逐分钟画；每帧重复。
- `FlowBoard.TagSessions` 每天一次，幂等。
- `Dashboard` 是巨大的 partial class，`Rhythm.cs` 1281 行，`PaintRhythmTimeline` 约 100 行；`InsightsFlow.cs` 587 行。页面逻辑、布局、绘制、交互、数据准备混在一个类中，维护成本高。
- 主题分支分散在 `Dashboard` 多处，新增主题需要改多个文件。

### 15.10 现有性能证据

`docs/v3-fullscreen-performance.md` 记录了 2560×1440/3840×2160 下键盘热力、点击热区、趋势页的基准；**没有时间洞察/心流专项**。文档明确这些数字是“采样帧 CPU 时间”，不是显示器实际掉帧率；且全屏回放每组只触发 1 次局部绘制，不能外推到持续重绘。引用它只能说明项目已有性能基线方法，不能证明时间洞察性能。证据：【源码确认】`docs/v3-fullscreen-performance.md:5-9`、`28-35`、`54-58`。

---

## 16. 已确认问题清单

> 严重程度：高/中/低。改造复杂度：S 局部样式；M 组件/布局；L 多模块/共享架构；XL 核心数据模型/重大架构。
> 所有行号对应当前工作区源码；未修改源码。

| 编号 | 问题 | 证据状态 | 根因 | 文件及行号 | 影响范围 | 严重程度 | 改造复杂度 |
|---|---|---|---|---|---|---|---|
| P-01 | 四张核心指标数值仅 13px，与 12px 标签几乎同级，2K 下明显偏小 | 【源码确认】 | 数值复用模块标题字体 `_fH2`；字体固定逻辑像素 | `Rhythm.cs:799-800`、`Dashboard.cs:1530-1532` | 时间洞察单日时间轴；影响首屏信息层级 | 高 | S |
| P-02 | 四张指标卡固定 73px 高，2K 下右侧/下方大量空白，未随内容或高度自适应 | 【源码确认】 | 只按 `Cw` 分宽度，高度硬编码；无卡片组件 | `Rhythm.cs:794-801` | 时间洞察；空间利用率 | 中 | M |
| P-03 | 活跃段明细固定每页 3 条、卡片固定 189px，2K 下不扩展，无法利用高度 | 【源码确认】 | `SessionPageSize=3` + 固定 y/行高；未用 `CalcVisibleRows` | `Rhythm.cs:89`、`835-853` | 时间洞察明细；大屏/小屏都受影响 | 高 | M |
| P-04 | 明细时间/时长用比例字体+空格拼接，列不对齐；空档用 HH:mm、会话用 HH:mm:ss | 【源码确认】 | 单字符串 `DrawString`；无列模型/tabular figures | `Rhythm.cs:845`、`859`、`AppPanel.cs:191-198` | 明细/空档可读性；数据对比效率 | 中 | S |
| P-05 | 全天时间轴区间模式不区分未采集/未来，且无当前时间线；两者与“无区间记录”同底色 | 【源码确认】 | 只画 Sessions/IdlePeriods，缺省即 Cbg；now 线只在强度模式 | `Rhythm.cs:806-831`、`1040-1045` | 单日时间轴；可能误读为闲置 | 高 | M |
| P-06 | 全天时间轴与心流轨道是两套映射/交互，无会话选中、无列表联动；明细列表不参与 | 【源码确认】 | 全天用直接秒→像素；心流用 TimelineWindow/TimelineDrag；无 selected 状态 | `Rhythm.cs:948-961`、`InsightsFlow.cs:342-473`、`Dashboard.cs:1876-1958` | 时间轴、明细、空档；交互一致性 | 中 | L |
| P-07 | 全天时间轴 hover 只改卡片底部文字，无浮层/高亮；鼠标与阅读位置分离 | 【源码确认】 | `PaintPeriods` 直接改 `ref detail`，无 tooltip/hover index | `Rhythm.cs:948-961` | 时间轴可用性 | 中 | S/M |
| P-08 | 心流卡外壳随 ElasticH 拉伸，内容固定约 115px；2K 下方约 585px 空白 | 【源码确认】 | `h=96+ElasticH`，`PaintFlowBoard` 不使用 `h` 做内容布局 | `InsightsFlow.cs:99-112`、`137-168` | 心流卡；全页最大空间浪费 | 高 | M |
| P-09 | 心流卡在 1072×724 及 1080p@150% 逻辑高度下整卡隐藏，最高优先级模块不可见 | 【源码确认】 | `limit<76` 时 `h=0` 返回 false；固定 y=598 | `InsightsFlow.cs:100-112` | 小屏/高缩放；功能可发现性 | 高 | M/L |
| P-10 | 心流默认视口只显示活跃区间±30min（最小 2h），无缩放级别/视口范围提示 | 【源码确认】 | `ApplyFlowFocus` + `FocusRange`；UI 无状态文本 | `InsightsFlow.cs:60-66`、`TimelineDrag.cs:93-106`、`TimelineWindow.cs:81-100` | 心流轨道；用户误以为数据缺失 | 高 | M |
| P-11 | 心流数据段只覆盖首末会话之间，复位全天也只在中间有段；与视口叠加造成“只显示一段” | 【源码确认】 | `FlowAnalyzer.Analyze` origin/end 取首末 normalized session | `FlowAnalyzer.cs:185-187`、`FlowBoard.cs:81-102` | 心流轨道；空数据观感 | 中 | S/M |
| P-12 | 1080p@150% 逻辑高 693，明细卡底 586 > PageBottom 559，底部裁切；无滚动 | 【源码确认】 | 固定 y=397/h=189；无页面滚动 | `Rhythm.cs:835-856`、`LayoutFrame.cs:59-71` | 小屏/高缩放；明细/空档不可见 | 高 | L |
| P-13 | 顶栏固定宽度，Cw<~794 时视图/指标/范围胶囊重叠；1366@150% 触发 | 【源码确认】+【合理推断】 | 316/192/276 固定宽 + 右对齐夹取，无换行/折叠 | `Rhythm.cs:228-257`、`Dashboard.cs:5251-5284`、`4886-4893` | 时间洞察顶栏；窄窗口 | 高 | M/L |
| P-14 | 侧栏固定 146+36×8，FrameH<576 时导航与快捷键提示重叠 | 【源码确认】+【合理推断】 | 导航/提示都用固定 y | `Dashboard.cs:3436`、`3454-3463` | 所有页面侧栏；小屏 | 中 | M |
| P-15 | 字体全为固定逻辑 px，不随窗口大小/用户字号缩放；2K 100% 下 13px 明显小 | 【源码确认】 | `RebuildFonts` 固定值；无 Typography 令牌 | `Dashboard.cs:1528-1544` | 全站；时间洞察首当其冲 | 高 | M |
| P-16 | `_fH2`/`_fNum2` 全局共享（各约 35 处），直接放大影响多页 | 【源码确认】 | 字体令牌粒度过粗 | `Dashboard.cs:1530/1535`、`Rhythm.cs:800` | 全站卡片标题/统计数字 | 中 | S/M |
| P-17 | 心流四态色/黄金色硬编码，不随主题；古剑青金下出现深蓝/琥珀冲突 | 【源码确认】 | `static readonly Color`；未接 ArtTheme | `InsightsFlow.cs:68-81`、`Themes.cs:160-181` | 心流卡；多主题一致性 | 中 | S/M |
| P-18 | 活跃/空闲语义色绑定主题 Green/Orange，跨主题语义漂移 | 【源码确认】 | 数据语义直接使用主题装饰色 | `Themes.cs:160-181`、`Rhythm.cs:787-800`、`862-864` | 时间轴/日历/卡片；跨主题识别 | 中 | M |
| P-19 | 艺术主题卡片半透明 216–236，背景原画影响对比；古剑紫/红小字低于 4.5 | 【源码确认】+【待验证】 | 半透明 glass + 无背景对比测量 | `Dashboard.cs:4109-4115`、`Themes.cs:217-234` | 所有美术主题；文字可读性 | 中 | M |
| P-20 | 无 AccessibleObject/UI Automation；自绘 chip/图表无名称/角色，屏幕阅读器不可达 | 【未发现】+【合理推断】 | 立即模式绘制，没有控件语义 | `Dashboard.cs:5251-5284`、`InsightsFlow.cs:342-473`、`ChipLedger.cs:21-43` | 全站可访问性 | 高 | L |
| P-21 | 时间轴/心流轨道不可 Tab 聚焦；游标必须先鼠标点击，键盘无法进入图表 | 【源码确认】 | 轨道不在 `_chips`；`HasCursor` 门控 | `Dashboard.cs:1378-1401`、`InsightsFlow.cs:572-575` | 键盘用户/无障碍 | 中 | M |
| P-22 | 无 pressed 态；禁用态仅 1.95–2.03:1 灰字、形状不变 | 【源码确认】 | 只有 hover/selected/disabled 绘制分支 | `Dashboard.cs:4819-4837`、`4904-4917` | 所有胶囊/步进按钮 | 低 | S |
| P-23 | 专注分无解释，`Parts` 分解未展示；“专注占比”命名易误解 | 【源码确认】 | 只画数字；无 tooltip/分解面板 | `FlowAnalyzer.cs:671-712`、`Rhythm.cs:862-864`、`InsightsFlow.cs:142-147` | 心流/时间轴指标理解 | 中 | S/M |
| P-24 | “今日黄金时段”在历史日期仍写今日；“深度连击”实为最长单段；FlowDuration 中英混用 | 【源码确认】 | 文案硬编码/命名不精确 | `InsightsFlow.cs:220-233`、`153-156`、`91-97` | 心流卡文案；历史日期 | 低 | S |
| P-25 | FlowBoard SQLite 读取/标签回写在 UI 线程；大数据/慢盘可能卡顿 | 【合理推断】 | `PrepareFlowData` 同步调用 `FlowBoard.Get/Load/TagSessions` | `InsightsFlow.cs:27-49`、`FlowBoard.cs:228-262`、`277-283` | 切页/定时刷新卡顿 | 中 | L |
| P-26 | 每次输入 revision 变化触发整窗重建；时间洞察全量重算，潜在 CPU/绘制压力 | 【源码确认】+【待验证】 | `StatsRevision.Bump` → Full → `Invalidate` | `Dashboard.cs:885-940`、`KeyMouseWidget.cs:3405-3412`、`Rhythm.cs:775-873` | 输入密集时的帧耗时 | 中 | L/M |
| P-27 | 新增主题需改 ArtTheme.All、ThemeAssets、主题类、build/test 资源、多处 if 分支，无单一注册 | 【源码确认】 | 主题系统“调色板集中 + 组件/美术分支分散” | `Themes.cs:160-181`、`NikkiTheme.cs:15-25`、`build.bat:29-37`、`Dashboard.cs:3319/3356/4102-4130/4822-4825` | 主题维护/扩展 | 中 | L |
| P-28 | 注释与实现不一致：FlowAnalyzer 头注释 15min vs 代码 10min；HourProfile 注释排除今天但矩阵含今天 | 【源码确认】 | 注释未随实现更新 | `FlowAnalyzer.cs:12/94/222`、`HourProfile.cs:8`、`Rhythm.cs:525-529` | 维护者理解/统计解释 | 低 | S |
| P-29 | CSV 导出在时间轴与其他子视图语义不同（区间 vs 日汇总），按钮文案相同 | 【源码确认】 | `ExportCsv` 按 `IsTimelineView` 分流 | `Dashboard.cs:6816-6824`、`Insights.cs:32-43` | 导出预期 | 低 | S |
| P-30 | 日历可下钻到 53 周前，但单日步进只允许 364 天；边界不一致 | 【源码确认】 | `InsightHistoryDays=364` vs `Rolling53Weeks=371` | `Rhythm.cs:88`、`139`、`157-165`、`65-70` | 历史日期导航 | 低 | S |

---

## 17. 问题根因与影响范围

### 17.1 主题造成 vs 共享布局造成

**主题造成（换主题才出现/变化）**

- 半透明卡片底板与原画的对比：`PaintCardBase` 的 glass alpha 随 `ThemeArt.Dark` 变化，艺术背景亮度不受控；古剑紫/红小字、卡片上的辅助文字可能低于 4.5:1。
- 心流固定色与主题色系冲突：古剑是青金，心流深蓝 `#4A7AD6` 与琥珀 `#E2A048` 仍在；而 24h/时间轴已经用主题色。
- 活跃/空闲语义色随主题 Green/Orange 漂移：古剑 Green 偏灰绿，碧血 Green 偏青；同一“活跃”在不同主题下观感不一致。
- 主题专属卡片角饰可能与标题/内容争空间：古剑左上贝塞尔 + 点线、碧血左上角线，标题从 x+18/y+12 开始，装饰在其附近；当前视觉上可接受，但没有避让规则。
- 主题切换的过渡/资源解码：可能有 2–3 帧底色/旧图过渡；未验证残留。

**共享布局造成（与主题无关）**

- 13px/12px/11px 字体层级；四张卡固定 73；明细固定 3 行/189；心流卡外壳拉伸内容不拉伸；顶栏固定宽度；侧栏固定行距；无滚动；1080p@150% 裁切；无 pressed/焦点/可访问性。这些在任何主题下都存在。

### 17.2 严重度排序（建议关注顺序，不是最终方案）

1. **P-08/P-09/P-10**：心流卡空白/隐藏/视口提示——最高优先级模块的可用性问题。
2. **P-01/P-15/P-16**：核心指标字号与全站固定字体——首屏专业感/可读性。
3. **P-12/P-13/P-14**：小屏/高缩放裁切与重叠——功能性可用性。
4. **P-05/P-06/P-21**：时间轴未采集/未来、联动、键盘可达——数据解释与交互。
5. **P-03/P-04**：明细 3 行/对齐——信息密度与对比效率。
6. **P-17/P-18/P-19**：主题语义色/对比——多主题一致性。
7. **P-20**：无障碍——结构性缺陷，工作量大。
8. **P-25/P-26**：UI 线程/整窗重绘——潜在性能风险，需实测。
9. 其余文案/一致性/边界问题。

### 17.3 影响范围

- 只影响时间洞察：P-01/02/03/04/05/06/07/08/09/10/11/12/13（顶栏在时间洞察，但共享 chip 绘制也影响其他页）/23/24。
- 影响全站：P-14/15/16/17/18/19/20/21/22/25/26/27/28。
- 影响主题扩展：P-17/18/19/27。
- 影响小屏/高 DPI：P-09/12/13/14/15。

---

## 18. 现有可复用组件清单

| 组件/原语 | 文件 | 当前用途 | 可复用点/备注 |
|---|---|---|---|
| `PaintCardBase` / `PaintCard` | `Dashboard.cs:4102-4138` | 所有卡片底板/标题 | 已有主题描边/装饰/glass；可继续作为卡片壳 |
| `AppText` / `InsightText` / `SegmentText` | `AppPanel.cs:191-198`、`Rhythm.cs:1050-1051`、`933-946` | 单行省略文本 | 可扩展列对齐/数字/单位分段 |
| `PaintToggleChip` / `PaintChipFont` | `Dashboard.cs:4814-4852` | 胶囊、选中/悬停 | 统一选中态/命中登记；注意主题 Button 覆盖 |
| `PaintStepChip` / `PaintStepArrow` | `Dashboard.cs:4904-4942` | 上/下一天、分页 | 已有禁用语义；可复用为“复位/缩放”按钮 |
| `PaintSegmentGroup` / `PaintSegmentTray` | `Dashboard.cs:5240-5284` | 视图/指标/轨道模式组 | 固定宽高；需响应式包装 |
| `PaintStatsRangeChips` | `Dashboard.cs:4858-4883` | 统一时间范围胶囊 | 6 档范围已统一；可加折叠 |
| `LayoutFrame` | `LayoutFrame.cs` | Cw/ContentBottom/CalcVisibleRows/CalcRowHeight/Split | 已有正确布局数学；心流/明细未用 |
| `LayoutFlow.Flow/RowLayout/TextFit` | `LayoutFlow.cs` | 垂直游标/水平分配/测量省略 | 专为“容器长高、内容跟”设计；心流卡未用 |
| `TimelineWindow` | `TimelineWindow.cs` | 秒↔像素、缩放、平移、聚焦 | 心流已用；全天时间轴未用 |
| `TimelineDrag` | `TimelineDrag.cs` | 拖拽/滚轮/点选/键盘步进 | 心流已用；可复用到全天/选中 |
| `TimeInsights` | `Insights.cs:10-44` | HasTime/MeanSession/LongGaps/CSV | 明细/空档共享；可加“区间选中”查询 |
| `FlowBoardData` | `FlowBoard.cs:18-143` | StateAt/SessionAt/DensityAt/ActiveRange/TotalMs | 已有联动所需查询；UI 未接列表 |
| `FlowAnalyzer` / `ContextCost` | `FlowAnalyzer.cs` / `ContextCost.cs` | 四态/评分/黄金/损耗 | 纯函数；可测试、可复用 |
| `ChipLedger` | `ChipLedger.cs` | 绘制时登记命中/Tab 顺序 | 统一交互登记；可扩展焦点组 |
| `HeatScale` / `ChannelScale` | `Themes.cs:52-154` | 热力色阶 | 主题化热力；心流未用 |
| `ArtTheme` / `ThemeArt` | `Themes.cs:155-247`、`HaloTheme.cs:34-41` | 颜色/圆角/主题分发 | 颜色令牌基础；需扩展语义/字体/间距 |
| `ReportDesign.SegmentBins/ShortShare` | `ReportDesign.cs:46-83` | 段长分档/短段占比 | 面板与报告共用；可继续复用 |
| `PaintFooterPrimaryChip` | `Dashboard.cs:3497-3532` | 导出主按钮 | 统一描边/图标/命中；可复用为其他主操作 |

---

## 19. 后续改造的技术约束与风险

### 19.1 不可破坏的约束

1. **统计口径不变**：`ActiveSeconds/IdleSeconds/Sessions/IdlePeriods/FocusScore` 的定义、阈值、公式不能因 UI 重构改变。特别是活跃段包含阈值缓冲、Idle 排除在专注分之外、Deep 最小 10 分钟。
2. **主题特色保留**：13 套调色板、9 套页面美术、半透明卡片、专属导航图标、艺术角饰、分页面壁纸、自定义皮肤都要保留；不能为了统一布局把所有主题做成同一张皮。
3. **多主题机制保留**：`ArtTheme.Current`、`ThemeArt.Active/Dark`、`ThemeAssets`、`NikkiArt.DrawCached`、`CustomThemeStore` 的资源生命周期不能被绕过。
4. **窗口/DPI 机制保留**：`_s` 单入口缩放、`AutoScaleMode.None`、`PerMonitorV2`、`PageBottom` 收口、场景缓存策略不能破坏。
5. **C# 5 / .NET 4.x / csc 构建**：不能引入现代语法/第三方包/新项目文件；新增 `.cs` 必须加入 `build.bat`/`test.bat`。
6. **测试兼容**：大量测试通过反射访问私有字段/方法（`_fH2`、`_sessionPage`、`_tab`、`_hourView` 等）；重命名/移动会破坏测试，需要同步更新。
7. **导出/导入/统计报告**：时间区间 CSV、日汇总 CSV、报告页、日报、海报可能复用同一数据/格式；改动要检查交叉影响。

### 19.2 主要风险

| 风险 | 说明 | 缓解方向（不是最终方案） |
|---|---|---|
| 改 `_fH2`/`_fNum2` 波及全站 | 各约 35 处使用 | 新增页面专用字体令牌，避免改共享字体 |
| 改 `PaintCardBase` 波及所有主题/页面 | 卡片壳是全局共享 | 只增加可选参数/钩子，不改变现有默认外观 |
| 改 `PaintSegmentGroup` 波及所有筛选栏 | 视图/指标/范围/日历都用 | 保留现有几何，新增响应式包装层 |
| 改 `_chips` 顺序破坏 Tab | Tab 顺序=绘制顺序 | 新控件按视觉顺序登记；测试焦点顺序 |
| 改场景缓存导致残影 | 局部/整窗重建逻辑复杂 | 保持 `needsFull`/`_sceneCacheValid` 语义；加渲染回归 |
| 心流卡改布局影响 1072/2K/150% | 三种高度差异大 | 用 `PageBottom`/`CalcVisibleRows` 做断点；先做几何测试 |
| 时间轴加选中影响 hover/导出 | 现有 `detail`/`_hoverDetail`/CSV 共用 | 明确 hover/selected/export 三种状态优先级 |
| SQLite 改异步引入竞态 | 当前 UI 线程顺序简单 | 先测量；若要异步，保留 generation/cancellation |
| 无障碍改造成本高 | 立即模式没有控件语义 | 需要 AccessibleObject 适配层或改为真实控件，属于 L/XL |
| 主题令牌化破坏美术 | 主题分支/角饰/按钮是特色 | 令牌只覆盖颜色/字体/间距；美术钩子保留 |

### 19.3 样式层 / 布局层 / 业务层边界

- **样式层（S）**：字体令牌、字号/字重/颜色、数值/单位分色、列右对齐、当前时间线、hover 高亮、禁用/焦点视觉、主题语义色映射。无需改数据模型。
- **布局层（M/L）**：四卡组件、明细自适应行数、心流卡分区、顶栏响应式、侧栏小屏折叠、页面滚动/折叠、时间轴选中联动。需要新的布局状态/组件，但不改统计。
- **业务层（XL，谨慎）**：专注分公式、Deep/Normal 阈值、专注占比分子分母、长空闲阈值、活跃段合并、未采集判定。任何改动都必须单独立项、更新文档/测试/导出，并确认产品定义。

---

## 20. 待验证事项

1. **真实 2K / 1080p@150% / 200% 视觉**：本次只做几何计算和逻辑测试；需要在目标显示器上跑一次时间洞察截图/录屏，确认心流卡空白高度、明细裁切、顶栏重叠。
2. **艺术背景对比度**：半透明卡片叠在最亮原画像素上的实际对比度；需要取色/测量，而不是只看 `ArtTheme` 纯色。
3. **屏幕阅读器**：自绘页面没有 UIA 语义；需要 Narrator/NVDA 实测确认“完全不可达”还是“只能读到 Form 标题”。
4. **时间洞察帧耗时**：在大历史数据、2K/4K、持续输入下测 `OnPaint`/`PaintRhythmTimeline`/`PaintFlowTrack`；现有性能文档没有本页数据。
5. **SQLite 读取/标签回写延迟**：在真实事件库（数十万 burst）下测 `FlowBoard.Get/Load/TagSessions` 的 UI 阻塞；当前只有源码推断。
6. **快速主题切换残留**：连续切换 5–10 次，观察 `ThemeImages` 解码、`ThemeFade`、场景缓存是否出现旧图/闪白。
7. **矩阵“含今天”的实际分母**：用真实数据核对 `HourProfile.BuildRange` 是否把今天半天计入；代码是计入，注释说不计入。
8. **历史日期心流标签**：确认“今日黄金时段”在历史日期是否真的显示“今日”，以及产品是否接受。
9. **极端窄窗口**：1366×768@150%/175%、1024×768@200% 的实际顶栏/侧栏/明细裁切；需要真实窗口，不是几何推断。
10. **键盘焦点顺序**：实际 Tab 一遍，确认与绘制顺序一致，且没有隐藏 chip 被聚焦。
11. **CSV 导出预期**：时间轴 vs 24h/矩阵/日历的导出列是否满足用户预期；按钮文案是否需要区分。
12. **`src/` V4**：如果后续要在 Avalonia V4 上重构，本报告只覆盖 V3；V4 无源码，不能假设行为一致。

---

## 21. 后续方案制定所需的信息汇总

> 本节只汇总“做方案前需要拍板/补充的信息”，不是改造方案。

### 21.1 产品/设计决策

1. **目标最小支持尺寸**：是坚持 1072×724 逻辑像素，还是允许 1080p@150%（693 逻辑高）/1366×768@150%（约 485 逻辑高）？这决定是否需要滚动/折叠/重排。
2. **心流卡定位**：是“固定高度的小结卡 + 可展开详情”，还是“占满剩余高度的主图表”？如果是后者，轨道必须随 `h` 拉伸，不能固定 22px。
3. **全天时间轴交互**：只做 hover，还是加入缩放/平移/选中/当前时间线？如果要缩放，是否复用 `TimelineWindow/TimelineDrag`，并与心流轨道统一？
4. **明细列表**：固定 3 条 + 分页，还是按高度自适应 + 滚动？是否需要排序、横向时长条、选中联动？
5. **未采集/未来**：是否需要在时间轴上显式纹理/标签/图例？这会影响数据/渲染的语义，但不一定改统计。
6. **专注分解释**：是否展示 `Parts` 分解/tooltip？是否要把“专注分”改名为“活跃专注质量”之类？命名涉及产品口径。
7. **主题语义色**：是否允许为“活跃/空闲/深度/碎片”定义独立于 Green/Orange 的语义令牌？这会影响所有主题的观感。
8. **可访问性目标**：只做键盘可达，还是要支持屏幕阅读器/UIA？后者是 L/XL 级改造。

### 21.2 需要补充的测量

- 2K/4K 时间洞察整页截图 + 心流卡区域实际像素高度。
- 1080p@150%、1366×768@150% 的顶栏/侧栏/明细/心流状态。
- 心流卡有数据/无数据/清爽版三种状态的 2K 截图。
- `OnPaint`/`PaintRhythmTimeline`/`PaintFlowTrack` 的 P50/P95。
- `FlowBoard.Get/Load/TagSessions` 的耗时。
- 艺术主题卡片文字的实测对比度。
- 键盘 Tab 顺序/焦点环实际路径。
- 屏幕阅读器可读内容。

### 21.3 现有代码里可直接复用的“答案”

- 布局：`LayoutFlow.Flow`（垂直游标）+ `LayoutFrame.CalcVisibleRows/CalcRowHeight`（行数/行高）+ `PageBottom`（底边）。
- 视口：`TimelineWindow` + `TimelineDrag`。
- 联动：`FlowBoardData.SessionAt/StateAt/DensityAt` + `TimeInsights`。
- 分段：`ReportDesign.SegmentBins/ShortShare`。
- 主题：`ArtTheme` 颜色/圆角 + `ThemeArt` 美术钩子。
- 交互登记：`ChipLedger`。
- 卡片壳：`PaintCardBase`。
- 主按钮：`PaintFooterPrimaryChip`。
- 段长小卡：`PaintSegmentBins`。

### 21.4 优先级建议（仅排序，不是实施计划）

1. 先修“心流卡外壳拉伸/内容不跟”和小屏隐藏（P-08/P-09），这是最高优先级模块的最大观感问题。
2. 再修核心指标字体层级（P-01/P-15/P-16），用页面专用令牌隔离。
3. 同步解决小屏裁切/顶栏重叠（P-12/P-13/P-14），决定滚动/折叠策略。
4. 再做时间轴未采集/未来/当前线/选中联动（P-05/P-06/P-21），统一两套轨道交互。
5. 之后做明细自适应/列对齐/横向条（P-03/P-04）。
6. 最后做主题语义令牌/对比度/无障碍/性能（P-17/P-18/P-19/P-20/P-25/P-26）。

---

## 22. 调研范围及证据索引

### 22.1 已检查的关键文件

| 文件 | 检查内容 |
|---|---|
| `Dashboard.cs` | Form 壳、OnPaint/场景缓存、页头/侧栏/页脚、字体、卡片、chip、主题切换、窗口/DPI、刷新、导出、命中 |
| `Rhythm.cs` | 时间洞察 4 个子视图、筛选栏、四卡、全天时间轴、明细、空档、日历、段长分档 |
| `InsightsFlow.cs` | 心流卡布局、评分显示、成本、比例条、轨道、详情、缩放/游标入口 |
| `FlowBoard.cs` | 心流数据读取/缓存/TTL/标签回写/能力探测 |
| `FlowAnalyzer.cs` | 四态、评分、黄金时段、最长专注/深度连击、归一化 |
| `ContextCost.cs` | 干扰源、恢复判据、平均打断损耗 |
| `TimelineWindow.cs` / `TimelineDrag.cs` | 视口数学、缩放/平移/点选/键盘 |
| `LayoutFrame.cs` / `LayoutFlow.cs` / `UiPrimitives.cs` | 布局数学、Flow/RowLayout/TextFit、圆角 |
| `Themes.cs` / `GujianTheme.cs` / `WuxiaTheme.cs` / `NikkiTheme.cs` / `HaloTheme.cs` / `CustomTheme.cs` | 调色板、主题美术、资源加载/缓存、自定义皮肤、主题分发 |
| `ActivityTime.cs` / `Insights.cs` / `HourProfile.cs` / `ReportDesign.cs` / `StatsTimeRangeResolver.cs` | 活跃/空闲、会话、长空闲、矩阵、段长、时间范围 |
| `KeyMouseWidget.cs` | 入口、窗口记忆、空闲阈值、Store、StatsRevision、钩子 |
| `app.manifest` / `build.bat` / `test.bat` / `Version.cs` | DPI/权限、构建、测试、版本 |
| `docs/v3-fullscreen-performance.md` / `docs/theme-resources.md` | 性能口径、主题资源约定、V4 范围 |
| `tests/*`（Flow/Timeline/Layout/DashboardPresentation/Insights/Hours） | 现有测试覆盖与缺口 |
| `previews/insights-timeline.png`、`previews/audit-2k-insights-timeline.png` | 仓库既有预览旁证（非本次运行） |

### 22.2 已执行的命令

```text
git status --short
test.bat --logic-only FlowAnalyzerTests
test.bat --logic-only TimelineWindowTests
test.bat --logic-only TimelineInteractionTests
test.bat --rebuild --logic-only LayoutMetricsTests
test.bat --logic-only DashboardPresentationTests
```

结果：上述 5 个测试全部通过（88/83/98/499/642 项断言）。没有运行会写入 `previews/` 的渲染测试；没有构建/启动产品 EXE；没有修改源码。

### 22.3 证据边界

- 本文的布局空白高度、顶栏重叠阈值、1080p@150% 裁切均为按源码公式的几何计算，标记【合理推断】；未在目标显示器上实测。
- 对比度为按 `ArtTheme.ContrastRatio` 公式复算，标记【源码确认】+计算；不是屏幕取色。
- 可访问性结论基于“未发现 AccessibleObject/UIA 实现”，实际屏幕阅读器行为未测试，标记【未发现】+【合理推断】。
- 性能结论基于刷新链/绘制链源码，未对时间洞察做基准；标记【合理推断】/【待验证】。
- 仓库既有预览图不是本次运行结果；只作为“1072 下心流卡不出现”等源码结论的旁证。
- `src/` 的 Avalonia V4 产物没有源码/工程文件，未纳入本报告结论；`docs/v3-fullscreen-performance.md:3` 也明确 V4 不参与 V3 的修改/测试。

### 22.4 结论可信度汇总

| 结论 | 可信度 |
|---|---|
| 当前是 WinForms + GDI+ 自绘，不是 Web/控件树 | 高【源码确认】 |
| 四张核心卡数值 13px、标签 12px | 高【源码确认】 |
| 心流卡外壳拉伸、内容固定，导致大空白 | 高【源码确认】；具体像素高度为几何推断 |
| 心流默认视口为活跃区间±30min/最小2h | 高【源码确认】 |
| 全天时间轴区间模式不区分未采集/未来、无当前线 | 高【源码确认】 |
| 明细固定 3 行、无自适应 | 高【源码确认】 |
| 1080p@150% 明细裁切/心流隐藏 | 中高【源码确认】+几何推断，未实跑 |
| 顶栏在 Cw<~794 重叠 | 中高【源码确认】+几何推断，未实跑 |
| 主题无字体/间距/状态/数据语义令牌 | 高【源码确认】 |
| 心流色不随主题 | 高【源码确认】 |
| 无 AccessibleObject/UIA | 中高【未发现】+合理推断，未做屏幕阅读器测试 |
| 输入频繁导致整窗重绘 | 高【源码确认】；是否卡顿待测 |
| SQLite 在 UI 线程 | 高【源码确认】；实际延迟待测 |

---

**报告结束。本阶段只做调研，未修改任何现有业务代码、样式、配置、依赖或资源。**
