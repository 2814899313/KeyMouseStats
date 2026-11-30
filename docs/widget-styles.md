# 单模块视觉风格（4.3.0-pre）

在任一主页面进入“自定义布局”，点击卡片或卡片标题旁的 ◈ 打开样式检查器。检查器提供变体、材质胶囊、强调色预设、自定义 Hex、图表质感、标题头模式与“恢复全局默认”。修改立即预览，点击“保存布局”后写入 `layouts.json`；取消恢复进入编辑前的布局和样式。

| 维度 | 可选值 | 行为 |
|---|---|---|
| `surface` | `Inherit`、`ElevatedGlow`、`TintedGlass`、`FlatMinimal`、`TerminalGrid` | 继承、焦点径向微光、染色玻璃、无边框极简、工程点阵 |
| `accentHex` | `null`、`#RGB`、`#RRGGBB` | 继承全局强调色或局部色系，保存时规范为大写六位 Hex |
| `chartFinish` | `Inherit`、`Solid`、`GradientGlow`、`Segmented` | 沿用全局/模块图形、纯净实色、微光渐变、分段能量格 |
| `headerMode` | `Standard`、`Compact`、`HoverOnly` | 原模块标题约定、单行紧凑标题、悬停或键盘焦点进入时显示 |

`HoverOnly` 静置时释放整个标题行；标题出现时占用独立的 Auto 行，图表随剩余空间布局。编辑态始终保留紧凑标题和操作入口。检查器覆盖在现有 12×6 画布之上，并随可用高度缩放，不增加页面滚动。

“复制当前卡片样式”和“粘贴样式”使用应用会话内格式刷，可跨页面操作，也可复制全局默认。粘贴只替换四个样式维度，保留模块、图表变体、坐标与尺寸。“应用到当前页同类卡片”匹配相同尺寸：KPI 匹配所有 `*.kpi.*`，其余模块匹配同一模块分类。按钮的提示说明匹配规则；批量操作同样需要保存。

布局实例由 `BentoItemLayout` 定义，现有 `WidgetPlacement` 继承该模型。旧版没有 `style` 的 JSON 继续有效，空样式可省略，文件 schemaVersion 仍为 1：

```json
{
  "moduleId": "hourly.distribution_chart",
  "variantId": "area",
  "col": 0,
  "row": 0,
  "colSpan": 12,
  "rowSpan": 3,
  "style": {
    "surface": "ElevatedGlow",
    "accentHex": "#A78BFA",
    "chartFinish": "GradientGlow",
    "headerMode": "HoverOnly"
  }
}
```

`WidgetStyleOverride` 是不可变强类型记录；`LayoutJsonContext` 显式登记布局与样式，枚举使用泛型字符串转换器，整个序列化路径不依赖反射。布局归一化验证 Hex 与枚举，非法保存不会覆盖现有文件。

`ResolvedCardTheme.Resolve` 将覆写与全局 `ThemeTokens` 合并，产生该实例的强调色系、热力色阶、材质、图表质感与标题策略。`WidgetContext.CardTheme` 保留这些令牌；`BentoCardFrame` 与内容树共享同一解析结果。`CardThemeScope` 通过继承附加属性保存实例令牌，同步构建、绘制与交互后重建时进入嵌套作用域，退出后恢复，不修改 `ThemeManager.Current`。新绘图控件应在 `Render` 开头使用 `CardThemeScope.Enter(this)`，并通过 `ChartInk` 消费图表质感。

工作性质分类图在指定局部强调色时也派生该卡片的分类色系；分类定义与其他卡片仍使用原有颜色。

官方 `gallery` 为主图配置焦点微光、染色玻璃、独立蓝/紫/青配色与悬停标题；`telemetry` 使用工程点阵、能量格和紧凑标题，并把一行指标设为极简材质。

`WidgetStyleTests` 覆盖所有 60 种材质×图表质感×标题模式的源生成 JSON 往返，以及旧布局、颜色/材质合并、非法输入原子性、格式刷跨页/批量匹配、保存/取消、作用域恢复、图形差异、实时订阅数量及 96/144/192 DPI 下的悬停标题零重叠/零滚动。现有 `DefaultLayoutsTests` 继续验证全部 54 组官方布局的实际渲染与边界。
