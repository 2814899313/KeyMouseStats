using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Kms.App.Pages;
using Kms.App.Widgets;
using Kms.Render.Tokens;

namespace Kms.App.Layout;

/// <summary>紧凑的可视化单卡样式检查器；随画布可用高度缩放，不引入 ScrollViewer。</summary>
internal sealed class WidgetStyleInspector : UserControl
{
    private readonly BentoPageEditor _editor;
    private readonly StackPanel _panel = new() { Width = 292, Spacing = 6 };
    private bool _binding;

    public WidgetStyleInspector(BentoPageEditor editor)
    {
        _editor = editor;
        Name = "widget-style-inspector";
        Content = new Viewbox
        {
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            VerticalAlignment = VerticalAlignment.Top,
            Child = _panel
        };
    }

    public void Bind(BuiltWidget widget, bool canPaste)
    {
        _binding = true;
        _panel.Children.Clear();
        string id = widget.Placement.ModuleId;
        WidgetStyleOverride style = widget.Placement.Style ?? new();
        Grid heading = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        heading.Children.Add(PageKit.Label("卡片样式", 13, PageKit.T.Text, FontWeight.SemiBold));
        Button close = Button("×", "关闭样式检查器");
        close.Click += (_, _) => _editor.CloseStyleInspector();
        Grid.SetColumn(close, 1);
        heading.Children.Add(close);
        _panel.Children.Add(heading);
        _panel.Children.Add(PageKit.Label($"{widget.Descriptor.Title} · {widget.Placement.ColSpan}×{widget.Placement.RowSpan}",
            9.5, PageKit.T.Muted, maxWidth: 290, trimming: TextTrimming.CharacterEllipsis));

        ComboBox variant = new()
        {
            Name = "style-variant",
            ItemsSource = widget.Descriptor.Variants,
            SelectedItem = widget.Descriptor.Variants.FirstOrDefault(v => v.VariantId == widget.Placement.VariantId),
            ItemTemplate = new FuncDataTemplate<WidgetVariantDescriptor>((v, _) => new TextBlock { Text = v.DisplayName }),
            FontSize = 10,
            Height = 28,
            Padding = new Thickness(7, 0),
            CornerRadius = new CornerRadius(7),
            Background = PageKit.Brush(PageKit.Alpha(PageKit.T.Raised, 0.8)),
            Foreground = PageKit.Brush(PageKit.T.Text),
            BorderBrush = PageKit.Brush(PageKit.Alpha(PageKit.T.Line, 0.75)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        variant.SelectionChanged += (_, _) =>
        {
            if (!_binding && variant.SelectedItem is WidgetVariantDescriptor selected)
                _editor.TrySetVariant(id, selected.VariantId);
        };
        Section("图表变体", variant);

        Section("卡片材质", Choices(
            new (CardSurface, string)[]
            {
                (CardSurface.Inherit, "跟随全局"), (CardSurface.ElevatedGlow, "◉ 焦点微光"),
                (CardSurface.TintedGlass, "◈ 染色玻璃"), (CardSurface.FlatMinimal, "─ 极简"),
                (CardSurface.TerminalGrid, "⠿ 工程网格")
            }, style.Surface, value => _editor.TrySetStyle(id, style with { Surface = value })));

        WrapPanel colors = new() { Orientation = Orientation.Horizontal };
        string?[] ring = [null, "#60A5FA", "#22D3EE", "#34D399", "#A78BFA", "#F472B6", "#FB923C", "#FBBF24"];
        foreach (string? hex in ring)
        {
            Color color = WidgetStyleOverride.TryParseAccent(hex, out Color parsed) ? parsed : PageKit.T.Accent;
            Button swatch = Button(hex is null ? "↗" : "", hex ?? "继承全局强调色");
            swatch.Name = "style-accent-" + (hex ?? "inherit");
            swatch.Width = 27;
            swatch.Height = 25;
            swatch.Padding = default;
            swatch.CornerRadius = new CornerRadius(13);
            swatch.Background = PageKit.Brush(color);
            swatch.Foreground = PageKit.Brush(PageKit.T.OnAccent);
            swatch.BorderThickness = new Thickness(string.Equals(hex, style.AccentHex, StringComparison.OrdinalIgnoreCase) ? 2 : 0);
            swatch.BorderBrush = PageKit.Brush(PageKit.T.Text);
            swatch.Click += (_, _) => _editor.TrySetStyle(id, style with { AccentHex = hex });
            colors.Children.Add(swatch);
        }
        Section("局部强调色", colors);
        TextBox customHex = new()
        {
            Name = "style-accent-hex", Text = style.AccentHex ?? "", PlaceholderText = "#RRGGBB / #RGB",
            FontSize = 10, Height = 27, Padding = new Thickness(7, 0), MaxLength = 9,
            CornerRadius = new CornerRadius(7),
            Background = PageKit.Brush(PageKit.Alpha(PageKit.T.Raised, 0.8)),
            Foreground = PageKit.Brush(PageKit.T.Text),
            BorderBrush = PageKit.Brush(PageKit.Alpha(PageKit.T.Line, 0.75)),
            BorderThickness = new Thickness(1)
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(customHex, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(customHex, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        Button applyHex = Button("应用", "应用自定义 Hex 强调色");
        applyHex.Click += (_, _) =>
        {
            string? hex = string.IsNullOrWhiteSpace(customHex.Text) ? null : customHex.Text.Trim();
            bool valid = _editor.TrySetStyle(id, style with { AccentHex = hex });
            customHex.BorderBrush = PageKit.Brush(valid ? PageKit.T.Line : PageKit.T.Red);
            ToolTip.SetTip(customHex, valid ? "局部强调色" : "请输入 #RGB 或 #RRGGBB");
        };
        customHex.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                applyHex.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                e.Handled = true;
            }
        };
        Grid hexRow = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 5 };
        hexRow.Children.Add(customHex);
        hexRow.Children.Add(applyHex);
        Grid.SetColumn(applyHex, 1);
        _panel.Children.Add(hexRow);

        Section("图表质感", Choices(new (ChartFinish, string)[]
        {
            (ChartFinish.Inherit, "全局"), (ChartFinish.Solid, "实色"),
            (ChartFinish.GradientGlow, "渐变微光"), (ChartFinish.Segmented, "能量格")
        }, style.ChartFinish, value => _editor.TrySetStyle(id, style with { ChartFinish = value })));
        Section("标题头", Choices(new (CardHeaderMode, string)[]
        {
            (CardHeaderMode.Standard, "完整标题"), (CardHeaderMode.Compact, "单行紧凑"),
            (CardHeaderMode.HoverOnly, "悬停浮现")
        }, style.HeaderMode, value => _editor.TrySetStyle(id, style with { HeaderMode = value })));

        Button reset = Button("恢复全局默认", "清除这张卡片的全部视觉覆写");
        reset.HorizontalAlignment = HorizontalAlignment.Stretch;
        reset.Click += (_, _) => _editor.TrySetStyle(id, null);
        _panel.Children.Add(reset);

        StackPanel brush = new() { Orientation = Orientation.Horizontal, Spacing = 5 };
        Button copy = Button("复制当前卡片样式", "复制四个样式维度");
        copy.Click += (_, _) => _editor.CopyStyle(id);
        Button paste = Button("粘贴样式", "粘贴已复制的卡片样式");
        paste.IsEnabled = canPaste;
        paste.Click += (_, _) => _editor.PasteStyle(id);
        brush.Children.Add(copy);
        brush.Children.Add(paste);
        _panel.Children.Add(brush);
        Button batch = Button($"应用到当前页同类 {widget.Placement.ColSpan}×{widget.Placement.RowSpan} 卡片", "KPI 按尺寸匹配；其他模块按分类和尺寸匹配");
        batch.HorizontalAlignment = HorizontalAlignment.Stretch;
        batch.Click += (_, _) => _editor.ApplyStyleToSimilar(id);
        _panel.Children.Add(batch);
        _binding = false;
    }

    private void Section(string title, Control content)
    {
        _panel.Children.Add(PageKit.Label(title, 9, PageKit.T.Muted, FontWeight.Medium));
        _panel.Children.Add(content);
    }

    private Control Choices<T>(IReadOnlyList<(T Value, string Label)> items, T selected, Action<T> choose) where T : struct, Enum
    {
        WrapPanel row = new() { Orientation = Orientation.Horizontal };
        foreach ((T value, string label) in items)
        {
            Button pill = Button(label, label);
            pill.Name = "style-" + value;
            if (EqualityComparer<T>.Default.Equals(value, selected))
            {
                pill.Background = PageKit.Brush(PageKit.Alpha(PageKit.T.Accent, 0.2));
                pill.Foreground = PageKit.Brush(PageKit.T.Accent);
                pill.BorderBrush = PageKit.Brush(PageKit.Alpha(PageKit.T.Accent, 0.6));
            }
            pill.Click += (_, _) => { if (!_binding) choose(value); };
            row.Children.Add(pill);
        }
        return row;
    }

    private static Button Button(string text, string tip)
    {
        Button button = new()
        {
            Content = text, FontSize = 9.5, Height = 25, Margin = new Thickness(0, 0, 4, 3),
            Padding = new Thickness(8, 0), CornerRadius = new CornerRadius(8),
            Background = PageKit.Brush(PageKit.Alpha(PageKit.T.Raised, 0.75)),
            Foreground = PageKit.Brush(PageKit.T.Text), BorderThickness = new Thickness(1),
            BorderBrush = PageKit.Brush(PageKit.Alpha(PageKit.T.Line, 0.7))
        };
        ToolTip.SetTip(button, tip);
        return button;
    }
}
