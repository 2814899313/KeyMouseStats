# 时间洞察主题语义调色板报告（Phase 3）

- 项目：`C:\YaoYao\game\键鼠统计`
- 版本：`3.5.0`（未修改）
- 日期：2026-12-03
- 范围：时间洞察单日时间轴、心流卡、KPI、明细、空档、图例、交互状态
- 证据：`artifacts/time-insight-phase3/phase3-palette-audit.csv`、`phase3-theme-color-matrix.csv`、`phase3-contrast-samples.txt`、`phase3-palette-audit.png`

---

## 1. 颜色来源与解析边界

Phase 3 没有替换主题注册、主题原画或 `ArtTheme` 原始字段。新增的 `InsightSemanticColors` 是**只读解析层**：

1. 读取当前 `ArtTheme`（内置主题或自定义壁纸派生主题）。
2. 优先使用少量显式语义覆盖（午夜蓝、琴心剑魄、奶油手账）。
3. 其余令牌从主题现有字段派生，并用 sRGB 相对亮度/对比度做安全调整。
4. 结果缓存到主题对象或 `ThemeId` 变化为止；不持有 Brush/Bitmap/Graphics。
5. 主题切换、壁纸变化、`RefreshThemeSurfaces` 会失效缓存。

原始主题字段仍用于其他页面，时间洞察之外的外观没有被统一改写。`HeatScale`、`ChannelScale`、其他页面和 24h/作息矩阵/日历子视图仍保留原有取色；Phase 3 只在单日时间轴与心流卡完成语义化。

---

## 2. 真实主题架构

`ArtTheme.All` 中共有 **13 个内置主题**。自定义壁纸不是第 14 个内置项，而是从壁纸构建的派生 `ArtTheme`；清爽版不是额外主题，而是 `CLEAN_EDITION` 下固定回退到 ID 0 的构建形态。工作区没有独立 `ThemeArt.cs`；`ThemeArt` 实际位于 `HaloTheme.cs`。

| ID | 名称 | 类型 | 艺术资源 / 备注 |
|---:|---|---|---|
| 0 | 午夜蓝 | 普通深色 | 基准主题 |
| 1 | 奶油手账 | 普通浅色 | 纸张纹理 |
| 2 | 奥日 · 灵光森林 | 美术深色 | `OriArt` |
| 3 | 霓虹夜航 | 普通深色 | 霓虹渐变 |
| 4 | 蓝图工坊 | 普通浅色 | 几何网格 |
| 5 | 暖暖 · 星愿织梦 | 美术浅色 | `NikkiArt` |
| 6 | 士官长 · 战术终端 | 美术深色 | `HaloArt` |
| 7 | 生化危机 · 档案 | 美术深色 | `ResidentArt` |
| 8 | 我的世界 · 方块 | 美术深色 | `MinecraftArt` |
| 9 | 小丑牌 · 幻彩牌桌 | 美术深色 | `BalatroArt` |
| 10 | 大侠立志传 · 碧血丹心 | 美术深色 | `WuxiaArt` |
| 11 | 欧洲卡车 · 长途之路 | 美术深色 | `EuroTruckArt` |
| 12 | 古剑奇谭 · 琴心剑魄 | 美术深色 | `GujianArt` |
| — | 自定义壁纸 | 派生主题 | `CustomThemeStore`，合成缓存上限 3 |
| — | 清爽版 | `CLEAN_EDITION` | `ArtTheme.Validate` 回退 ID 0；无内置事件库 |

`ThemeArt.Active` 的成立条件是自定义壁纸或 9 个美术主题之一；`ThemeArt.Dark` 对自定义壁纸始终为真。清爽版不加载内置美术资源，但仍可使用外部自定义壁纸。

---

## 3. 原始主题颜色

完整矩阵见 `phase3-theme-color-matrix.csv`（包含 Raised/Line/Purple/Red/Sidebar/OnAccent/Surface）。核心字段如下：

| 主题 | ID | 类型 | Background | Card | Text | Muted | Accent | Green | Orange | Cyan |
|---|---:|---|---|---|---|---|---|---|---|---|
| 午夜蓝 | 0 | 深色 | `#0F141E` | `#18202E` | `#E9EDF6` | `#A0ABBC` | `#729BFF` | `#4BD2A8` | `#F1BB6F` | `#4CC9F0` |
| 奶油手账 | 1 | 浅色 | `#F1EBDD` | `#FFFCF5` | `#382F27` | `#746452` | `#9C4A30` | `#357258` | `#93651B` | `#336E80` |
| 奥日 · 灵光森林 | 2 | 美术深色 | `#050D20` | `#0B1D34` | `#F0FCFF` | `#9ABCCB` | `#54D7F0` | `#65D6B4` | `#F2C66D` | `#6DEAFF` |
| 霓虹夜航 | 3 | 深色 | `#130E25` | `#201536` | `#F5ECFF` | `#C0AED7` | `#E68EFF` | `#63E3BC` | `#FFCB7A` | `#62DCEE` |
| 蓝图工坊 | 4 | 浅色 | `#EAF0F7` | `#FFFFFF` | `#142C4D` | `#4F6581` | `#235DB4` | `#237654` | `#976016` | `#176C8E` |
| 暖暖 · 星愿织梦 | 5 | 美术浅色 | `#F8F4FC` | `#FFFCFF` | `#473B59` | `#796884` | `#9263AA` | `#548F8D` | `#B78945` | `#578BAD` |
| 士官长 · 战术终端 | 6 | 美术深色 | `#0C141C` | `#14212A` | `#E5ECE8` | `#A9BABF` | `#ADC184` | `#7EB99F` | `#D5AF62` | `#63B8D8` |
| 生化危机 · 档案 | 7 | 美术深色 | `#111416` | `#1B2326` | `#EBEEE9` | `#B7C2C1` | `#DA7773` | `#8AB9A1` | `#D6AE72` | `#7BAEBB` |
| 我的世界 · 方块 | 8 | 美术深色 | `#101D18` | `#1B2C23` | `#EDF0DB` | `#B5C6A5` | `#9BCB70` | `#75BDA0` | `#DEB26B` | `#70C9CF` |
| 小丑牌 · 幻彩牌桌 | 9 | 美术深色 | `#101F23` | `#193037` | `#F5E9CB` | `#ADC5C5` | `#F08075` | `#87C3A2` | `#E6B964` | `#6AD3DD` |
| 大侠立志传 · 碧血丹心 | 10 | 美术深色 | `#091318` | `#122226` | `#F2E7CA` | `#BDB49D` | `#B7453F` | `#54A194` | `#C8A55E` | `#62B5B3` |
| 欧洲卡车 · 长途之路 | 11 | 美术深色 | `#07111E` | `#0E1C2B` | `#EDF4F8` | `#93A9B7` | `#E7A23B` | `#58BCA5` | `#F0A840` | `#3CCBE7` |
| 古剑奇谭 · 琴心剑魄 | 12 | 美术深色 | `#07121B` | `#10232D` | `#F1E8D3` | `#A8B7B3` | `#49BFC3` | `#68A98D` | `#D5AA58` | `#62E0DD` |

美术主题的卡片实际是半透明渐变：深色艺术主题约 216/236 alpha，Nikki 约 176/195 alpha。解析层使用 `Surface = 合成(Card, alpha, Background)` 作为对比度承载面；它不是对任意原画像素的保证。

---

## 4. 语义令牌与最终色值

完整值见 `phase3-palette-audit.csv`。核心令牌：

- 数据：`DataActive`、`DataObservedIdle`、`DataUnrecorded`、`DataUnrecordedHatch`、`DataFuture`。
- 心流：`FlowDeep`、`FlowNormal`、`FlowFragmented`、`FlowIdle`、`FlowDeepHighlight`。
- 交互：`InteractionHover`、`InteractionSelected`、`InteractionSelectedFill`、`InteractionFocus`、`TimelineNow`、`TimelineCursor`、`DisabledText`。
- 图表/信息：`ChartTrack`、`ChartGrid`、`ChartText`、`InsightHighlight`、`InsightMuted`。

### 数据与心流

| 主题 | Active | Idle | Unrecorded | Future | Deep | Normal | Fragmented |
|---|---|---|---|---|---|---|---|
| 午夜蓝 | `#4BD2A8` | `#F1BB6F` | `#333A48` | `#131A26` | `#648DE6` | `#40BEBB` | `#E3A24C` |
| 奶油手账 | `#357258` | `#93651B` | `#DBD7CF` | `#F5F0E4` | `#4C6DA5` | `#327E70` | `#AD741F` |
| 奥日 · 灵光森林 | `#65D6B4` | `#F2C66D` | `#28394E` | `#08152B` | `#5CB6EC` | `#67DDCE` | `#F2C66D` |
| 霓虹夜航 | `#63E3BC` | `#FFCB7A` | `#3B3050` | `#1A112E` | `#56AEE2` | `#62E0CD` | `#FFCB7A` |
| 蓝图工坊 | `#237654` | `#976016` | `#D4D9DE` | `#F0F4F9` | `#2E72AF` | `#1E7268` | `#976016` |
| 暖暖 · 星愿织梦 | `#548F8D` | `#A37B40` | `#DDD9E1` | `#FAF6FC` | `#5183BF` | `#558D98` | `#A37B40` |
| 士官长 · 战术终端 | `#7EB99F` | `#D5AF62` | `#2F3B42` | `#101B23` | `#579BD7` | `#74B8B2` | `#D5AF62` |
| 生化危机 · 档案 | `#8AB9A1` | `#D6AE72` | `#363D3F` | `#161C1E` | `#6496C7` | `#84B5AA` | `#D6AE72` |
| 我的世界 · 方块 | `#75BDA0` | `#DEB26B` | `#36453A` | `#16251E` | `#5EA4D2` | `#73C1B0` | `#DEB26B` |
| 小丑牌 · 幻彩牌桌 | `#87C3A2` | `#E6B964` | `#35484A` | `#14282E` | `#5BAAD9` | `#7CC8B6` | `#E6B964` |
| 大侠立志传 · 碧血丹心 | `#54A194` | `#C8A55E` | `#2F3B3B` | `#0D1B1F` | `#5699C3` | `#58A89E` | `#C8A55E` |
| 欧洲卡车 · 长途之路 | `#58BCA5` | `#F0A840` | `#2A3845` | `#0A1725` | `#42A5DF` | `#4EC1BC` | `#F0A840` |
| 古剑奇谭 · 琴心剑魄 | `#68A98D` | `#D5AA58` | `#2D3C42` | `#0B1B24` | `#779ACB` | `#5FBCA9` | `#D5A657` |

### 交互与强调

| 主题 | Selected | Now | Cursor | Highlight | Muted/ChartText |
|---|---|---|---|---|---|
| 午夜蓝 | `#4CC9F0` | `#4CC9F0` | `#B19DF8` | `#F0C46A` | `#A0ABBC` |
| 奶油手账 | `#336E80` | `#336E80` | `#805C82` | `#8A5A12` | `#746452` |
| 奥日 · 灵光森林 | `#6DEAFF` | `#6DEAFF` | `#A783E8` | `#F1CF87` | `#9ABCCB` |
| 霓虹夜航 | `#62DCEE` | `#62DCEE` | `#B49BFF` | `#FDD091` | `#C0AED7` |
| 蓝图工坊 | `#176C8E` | `#176C8E` | `#7655A7` | `#7F561F` | `#4F6581` |
| 暖暖 · 星愿织梦 | `#578BAD` | `#578BAD` | `#AE75A2` | `#82633D` | `#796884` |
| 士官长 · 战术终端 | `#63B8D8` | `#63B8D8` | `#A0AFBF` | `#D7B97A` | `#A9BABF` |
| 生化危机 · 档案 | `#7BAEBB` | `#7BAEBB` | `#ACA6BA` | `#D9B987` | `#B7C2C1` |
| 我的世界 · 方块 | `#70C9CF` | `#70C9CF` | `#B6A2D6` | `#E0BD7F` | `#B5C6A5` |
| 小丑牌 · 幻彩牌桌 | `#6AD3DD` | `#6AD3DD` | `#BB99D6` | `#E8C176` | `#ADC5C5` |
| 大侠立志传 · 碧血丹心 | `#62B5B3` | `#62B5B3` | `#8872A4` | `#CFB071` | `#BDB49D` |
| 欧洲卡车 · 长途之路 | `#3CCBE7` | `#3CCBE7` | `#8D86C9` | `#EFB561` | `#93A9B7` |
| 古剑奇谭 · 琴心剑魄 | `#62E0DD` | `#62E0DD` | `#8F78B6` | `#E2B86A` | `#A8B7B3` |

说明：Nikki 的 `ObservedIdle` 从原始 `#B78945` 微调为 `#A37B40`，原因是实际半透明卡片采样后的对比度只有 2.83:1；调整后在截图采样中为 3.46:1。其余主题的数据色保留原 Green/Orange（或只做安全微调）。

---

## 5. 显式覆盖与派生规则

### 显式覆盖

| 主题 | Deep | Normal | Fragmented | Highlight |
|---|---|---|---|---|
| 午夜蓝 | `#648DE6` | `#40BEBB` | `#E3A24C` | `#F0C46A` |
| 古剑奇谭 · 琴心剑魄 | `#779ACB` | `#5FBCA9` | `#D5A657` | `#E2B86A` |
| 奶油手账 | `#4C6DA5` | `#327E70` | `#AD741F` | `#8A5A12` |

覆盖只作用于时间洞察的语义令牌，不写回 `ArtTheme` 原始字段。覆盖后仍过一次 `Ensure` 对比度安全线。

### 派生

- `DataActive = Ensure(Green, Surface, 3.3)`
- `DataObservedIdle = Ensure(Orange, Surface, 3.4)`
- `DataUnrecorded = Mix(Card, Text, 0.13/0.18)`（深/浅）
- `DataUnrecordedHatch = ARGB 70, Mix(Text, Background, 0.12/0.22)`
- `DataFuture = Mix(Background, Card, 0.55/0.30)`（深/浅）
- `FlowDeep = Ensure(Mix(Cyan, #4A7AD6, 0.46), Surface, 3.2)`
- `FlowNormal = Ensure(Mix(Green, Cyan, 0.35), Surface, 3.2)`
- `FlowFragmented = Ensure(Orange, Surface, 3.2)`
- `FlowIdle = ARGB 18, Muted`
- `FlowDeepHighlight = ARGB 70, Mix(FlowNormal, White, 0.25)`
- `InteractionSelected = Ensure(Cyan, Surface, 3.0)`
- `InteractionSelectedFill = ARGB 40, Selected`
- `InteractionHover = Ensure(Text, Surface, 3.0)`
- `InteractionFocus = Ensure(Text, Surface, 4.5)`
- `TimelineNow = Ensure(Cyan, Surface, 3.0)`
- `TimelineCursor = Ensure(Purple, Surface, 3.0)`
- `ChartText/InsightMuted = Ensure(Muted, Surface, 5.0)`
- `InsightHighlight = Ensure(Mix(Orange, Text, 0.18), Surface, 4.5)`
- `DisabledText = Mix(Muted, Card, 0.58)`
- `ChartTrack = ARGB 22, Text`；`ChartGrid = ARGB 48, Text`

安全回退：主题为空时使用 `ArtTheme.All[0]`；`Ensure` 朝黑/白方向逐步混合，最多 24 步，不直接替换成纯黑/纯白。

---

## 6. 对比度计算结果

按 `Surface` 计算（sRGB 线性化，WCAG 相对亮度）：

| 主题 | Text | Muted | Active | Idle | Deep | Normal | Frag | Highlight |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 午夜蓝 | 13.94 | 7.04 | 8.63 | 9.40 | 5.05 | 7.24 | 7.42 | 9.97 |
| 奶油手账 | 12.78 | 5.56 | 5.54 | 4.98 | 5.08 | 4.71 | 3.87 | 5.77 |
| 奥日 · 灵光森林 | 16.68 | 8.67 | 9.83 | 10.86 | 7.78 | 10.65 | 10.86 | 11.65 |
| 霓虹夜航 | 15.00 | 8.41 | 10.84 | 11.52 | 7.00 | 10.69 | 11.52 | 11.95 |
| 蓝图工坊 | 14.03 | 5.98 | 5.54 | 5.25 | 5.07 | 5.73 | 5.25 | 6.45 |
| 暖暖 · 星愿织梦 | 9.87 | 5.72 | 3.54 | 3.68 | 3.76 | 3.56 | 3.68 | 5.29 |
| 士官长 · 战术终端 | 13.98 | 8.36 | 7.46 | 8.10 | 5.66 | 7.39 | 8.10 | 8.88 |
| 生化危机 · 档案 | 14.10 | 9.04 | 7.49 | 7.98 | 5.29 | 7.21 | 7.98 | 8.83 |
| 我的世界 · 方块 | 13.10 | 8.39 | 6.91 | 7.74 | 5.59 | 7.23 | 7.74 | 8.52 |
| 小丑牌 · 幻彩牌桌 | 11.92 | 7.93 | 7.10 | 7.87 | 5.62 | 7.40 | 7.87 | 8.44 |
| 大侠立志传 · 碧血丹心 | 13.73 | 8.19 | 5.56 | 7.24 | 5.43 | 6.05 | 7.24 | 8.13 |
| 欧洲卡车 · 长途之路 | 15.81 | 7.19 | 7.66 | 8.68 | 6.42 | 8.10 | 8.68 | 9.58 |
| 古剑奇谭 · 琴心剑魄 | 13.68 | 8.02 | 6.08 | 7.72 | 5.77 | 7.35 | 7.48 | 8.98 |

全部 13 个内置主题满足工程目标：正文 ≥4.5、辅助 ≥4.5、数据/心流图形 ≥3、黄金时段文字 ≥4.5。Nikki 是最低项，但仍在目标线上。

---

## 7. 实际截图抽样

从实际渲染 PNG 的 KPI 卡右上空白区与时间轴卡右上空白区读取像素，再与对应语义色计算：

| 主题 / 壁纸 | KPI 卡采样 | Text | Muted | Active | 时间轴采样 | Idle |
|---|---|---:|---:|---:|---|---:|
| 午夜蓝 | `#1C2636` | 12.98 | 6.56 | 8.03 | `#1D2736` | 8.65 |
| 奶油手账 | `#FFFCF5` | 12.78 | 5.56 | 5.54 | `#FFFCF5` | 4.98 |
| 奥日 · 灵光森林 | `#0F2941` | 14.20 | 7.38 | 8.37 | `#1E3447` | 7.98 |
| 霓虹夜航 | `#2B1A47` | 13.66 | 7.66 | 9.87 | `#2B1B48` | 10.40 |
| 蓝图工坊 | `#FFFFFF` | 14.03 | 5.98 | 5.54 | `#FFFFFF` | 5.25 |
| 暖暖 · 星愿织梦 | `#F5EEF9` | 9.07 | 5.25 | 3.25 | `#F7F1F9` | 3.46 |
| 士官长 · 战术终端 | `#1B2B34` | 12.13 | 7.26 | 6.47 | `#1D2C38` | 6.90 |
| 生化危机 · 档案 | `#273034` | 11.51 | 7.38 | 6.12 | `#272D30` | 6.75 |
| 我的世界 · 方块 | `#273C2C` | 10.23 | 6.55 | 5.39 | `#283B28` | 6.12 |
| 小丑牌 · 幻彩牌桌 | `#244048` | 9.15 | 6.08 | 5.45 | `#223A40` | 6.57 |
| 大侠立志传 · 碧血丹心 | `#1B2E30` | 11.53 | 6.88 | 4.66 | `#23302F` | 5.86 |
| 欧洲卡车 · 长途之路 | `#132739` | 13.72 | 6.25 | 6.65 | `#122333` | 7.90 |
| 古剑奇谭 · 琴心剑魄 | `#16323B` | 11.09 | 6.49 | 4.92 | `#2E3E43` | 5.15 |
| 自定义 · 亮色（50% 遮罩） | `#443D30` | 9.93 | 4.56 | 4.88 | `#4A4338` | 4.94 |
| 自定义 · 暗色 | `#1B2B3C` | 12.26 | 5.20 | 6.34 | `#182736` | 7.05 |
| 自定义 · 复杂高对比 | `#453640` | 10.18 | 4.63 | 5.10 | `#3F303A` | 6.17 |

最低值：正文 9.07、辅助 4.56（自定义亮色）、数据 3.25、空闲 3.46。均达到目标；自定义壁纸的 4.56 只有很小余量，已在报告中列为风险。

`Future` 与卡片的填充对比度约 1.04–1.58，这是刻意的“安静底色”，不按文字对比度要求；它与 `Unrecorded` 的区分依靠平铺/斜纹、选中描边和图例，而不是只靠色差。

---

## 8. 未达目标与限制

- 内置主题与三张自定义壁纸的抽样均达到设计目标；没有发现低于 3.0 的数据图形对比度。
- 自定义壁纸是任意像素输入，静态抽样不能证明所有像素、所有缩放、所有高光位置都满足 4.5:1。当前依赖卡片 216/236/176 alpha、壁纸 50–85% 遮罩和 `InsightMuted` 的 5.0 安全线；极端亮部仍可能局部不足。
- 真实 Windows 100/125/150/200% DPI 切换未验证；当前只有 150% 离屏缩放。
- 原画纹理的“最坏情况”用 `Surface` 近似，未对每个美术图片的每个像素做全图扫描。
- 禁用文字刻意低于普通辅助文字；不纳入 4.5:1 正文目标，只要求与可操作状态可区分。
- 清爽版固定回退 Midnight 语义；不依赖内置艺术资源。

---

## 9. 视觉预览与证据

- 调色板审计图：`artifacts/time-insight-phase3/phase3-palette-audit.png`
- 原始/解析矩阵：`phase3-theme-color-matrix.csv`、`phase3-palette-audit.csv`
- 实际截图抽样：`phase3-contrast-samples.txt`
- 主题正常渲染：`phase3-theme-00-midnight.png` 至 `phase3-theme-12-gujian.png`
- 三主题修改前后：`phase3-before-midnight-normal.png` / `phase3-midnight-normal.png`，Gujian、Cream 同理
- 10 种交互状态：`phase3-{midnight|gujian|cream}-{normal|active|idle|unrecorded|future|cursor|focus|noflow|norecord|pagination-disabled}.png`
- 2K：`phase3-gujian-2k.png`、`phase3-size-2560x1440.png`
- 自定义壁纸：`phase3-custom-{light|dark|complex}-normal.png`
- 清爽版：`phase3-clean-edition.png`

本报告中的色值来自 `InsightSemanticColors.Build` 和实际渲染采样，不是手工设计稿。
