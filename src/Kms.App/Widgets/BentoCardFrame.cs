using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Kms.App.Pages;
using Kms.App.Theming;
using Kms.Render.Theming;
using Kms.Render.Tokens;
using TextBlock = Avalonia.Controls.TextBlock;

namespace Kms.App.Widgets;

/// <summary>
/// 模块统一外框：圆角、主题毛玻璃底色、描边令牌与标题栏槽位。
/// 具体变体只放进内嵌的 ContentControl，保证任意模块混搭时视觉一致。
/// </summary>
public sealed class BentoCardFrame : UserControl
{
    private readonly Border _root;
    private readonly Border _focusLight;
    private readonly TerminalPattern _pattern;
    private readonly Grid _layout;
    private readonly Grid _header;
    private readonly StackPanel _titles;
    private readonly TextBlock _titleText;
    private readonly TextBlock _hintText;
    private readonly ContentControl _trailingHost;
    private readonly Border _globalBadge;
    private readonly ContentControl _variantSelectorHost;
    private readonly ContentControl _editorHost;
    private readonly StackPanel _trailingPanel;
    private readonly ContentControl _bodyHost;

    private string _title = "";
    private string? _headerHint;
    private Control? _headerTrailing;
    private bool _globalOnly;
    private Control? _body;
    private bool _showHeader = true;
    private bool _showVariantSelector;
    private bool _showEditorControls;
    private bool _elevated;
    private Color? _focusTone;
    private Thickness _contentPadding = new(16);
    private VerticalAlignment _bodyVerticalAlignment = VerticalAlignment.Stretch;
    private double _fillOpacity = 1;
    private double _borderOpacity = 0.9;
    private ResolvedCardTheme? _cardTheme;
    private bool _pointerWithin;
    private bool _editing;
    private bool _selected;

    public BentoCardFrame()
    {
        Focusable = false;
        ClipToBounds = true;

        _titleText = new TextBlock
        {
            Name = "card-title",
            Text = "",
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Foreground = PageKit.Brush(PageKit.T.Text),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _hintText = new TextBlock
        {
            Name = "card-subtitle",
            Text = "",
            IsVisible = false,
            FontSize = 9.5,
            Foreground = PageKit.Brush(PageKit.T.Muted),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _titles = new StackPanel
        {
            Spacing = 2,
            Background = Brushes.Transparent,
            Children =
            {
                _titleText,
                _hintText
            }
        };

        _trailingHost = new ContentControl
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        _variantSelectorHost = new ContentControl
        {
            IsVisible = false,
            VerticalAlignment = VerticalAlignment.Center
        };
        _editorHost = new ContentControl
        {
            IsVisible = false,
            VerticalAlignment = VerticalAlignment.Center
        };
        _trailingPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                _trailingHost,
                _variantSelectorHost,
                _editorHost
            }
        };
        _globalBadge = PageKit.Badge("全生命周期·全局", PageKit.T.Muted);
        _globalBadge.IsVisible = false;
        _trailingPanel.Children.Add(_globalBadge);

        _header = new Grid
        {
            Name = "card-header",
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(0, 0, 0, 8),
            Children =
            {
                _titles,
                _trailingPanel
            }
        };
        Grid.SetColumn(_trailingPanel, 1);

        _bodyHost = new ContentControl
        {
            Name = "card-body",
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            ClipToBounds = true
        };

        _layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Children =
            {
                _header,
                _bodyHost
            }
        };
        Grid.SetRow(_bodyHost, 1);

        _focusLight = new Border
        {
            IsHitTestVisible = false,
            CornerRadius = new CornerRadius(PageKit.R(10, 14))
        };
        _pattern = new TerminalPattern { IsHitTestVisible = false, IsVisible = false };
        _layout.Margin = _contentPadding;
        _root = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(PageKit.R(10, 14)),
            ClipToBounds = true,
            Child = new Grid { Children = { _focusLight, _pattern, _layout } }
        };

        Content = _root;
        PointerEntered += (_, _) => { _pointerWithin = true; UpdateHeaderVisibility(); };
        PointerExited += (_, _) => { _pointerWithin = false; UpdateHeaderVisibility(); };
        GotFocus += (_, _) => UpdateHeaderVisibility();
        LostFocus += (_, _) => UpdateHeaderVisibility();
        ApplyChrome();
    }

    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? "";
            _titleText.Text = _title;
            ToolTip.SetTip(_titleText, _title);
            UpdateHeaderVisibility();
        }
    }

    public string? HeaderHint
    {
        get => _headerHint;
        set
        {
            _headerHint = value;
            _hintText.Text = value ?? "";
            UpdateHeaderVisibility();
        }
    }

    public Control? HeaderTrailing
    {
        get => _headerTrailing;
        set
        {
            _headerTrailing = value;
            _trailingHost.Content = value;
            _trailingHost.IsVisible = value is not null;
        }
    }

    /// <summary>全生命周期模块角标；由页面构建器按描述符注入。</summary>
    public bool GlobalOnly
    {
        get => _globalOnly;
        set
        {
            _globalOnly = value;
            _globalBadge.IsVisible = value;
            UpdateHeaderVisibility();
        }
    }

    public Control? Body
    {
        get => _body;
        set
        {
            _body = value;
            _bodyHost.Content = value;
        }
    }

    public bool ShowHeader
    {
        get => _showHeader;
        set
        {
            _showHeader = value;
            UpdateHeaderVisibility();
        }
    }

    public Thickness ContentPadding
    {
        get => _contentPadding;
        set
        {
            _contentPadding = value;
            _layout.Margin = value;
        }
    }

    public VerticalAlignment BodyVerticalAlignment
    {
        get => _bodyVerticalAlignment;
        set
        {
            _bodyVerticalAlignment = value;
            _bodyHost.VerticalContentAlignment = value;
        }
    }

    public bool Elevated
    {
        get => _elevated;
        set
        {
            _elevated = value;
            ApplyChrome();
        }
    }

    public Color? FocusTone
    {
        get => _focusTone;
        set
        {
            _focusTone = value;
            ApplyChrome();
        }
    }

    public double FillOpacity
    {
        get => _fillOpacity;
        set
        {
            _fillOpacity = Math.Clamp(value, 0, 1);
            ApplyChrome();
        }
    }

    public double BorderOpacity
    {
        get => _borderOpacity;
        set
        {
            _borderOpacity = Math.Clamp(value, 0, 1);
            ApplyChrome();
        }
    }

    /// <summary>当前变体。默认锁定态不显示选择器；Step 4 编辑器可打开。</summary>
    public string CurrentVariant { get; private set; } = "";

    public void SetCurrentVariant(string variant)
    {
        CurrentVariant = variant ?? "";
    }

    public ResolvedCardTheme? CardTheme => _cardTheme;

    public void ApplyTheme(ResolvedCardTheme theme)
    {
        _cardTheme = theme;
        CardThemeScope.SetTheme(this, theme);
        ApplyChrome();
        UpdateHeaderVisibility();
    }

    public bool IsEditing
    {
        get => _editing;
        set { _editing = value; UpdateHeaderVisibility(); }
    }

    public void SetSelected(bool selected)
    {
        _selected = selected;
        ApplyChrome();
    }

    /// <summary>编辑态拖动标题栏的鼠标捕获区域。</summary>
    public Control DragHandle => _titles;

    /// <summary>编辑态开关；默认 false，锁定态完全隐藏切换器。</summary>
    public bool ShowVariantSelector
    {
        get => _showVariantSelector;
        set
        {
            _showVariantSelector = value;
            _variantSelectorHost.IsVisible = value && _variantSelectorHost.Content is not null;
            UpdateHeaderVisibility();
        }
    }

    /// <summary>
    /// 编辑态尺寸循环与移除按钮。仅在 Step 4 编辑器中挂载；
    /// 单变体/锁定态不会出现任何额外装饰。
    /// </summary>
    public void AttachEditorControls(WidgetSpan span, Action onCycleSpan, Action onRemove, Action? onInspect = null)
    {
        ArgumentNullException.ThrowIfNull(onCycleSpan);
        ArgumentNullException.ThrowIfNull(onRemove);

        Button spanButton = EditorButton($"{span.Columns}×{span.Rows}", "切换尺寸");
        spanButton.Click += (_, _) => onCycleSpan();

        Button removeButton = EditorButton("×", "移除模块");
        removeButton.Foreground = PageKit.Brush(PageKit.T.Red);
        removeButton.Click += (_, _) => onRemove();

        _editorHost.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                spanButton,
                removeButton
            }
        };
        if (onInspect is not null && _editorHost.Content is StackPanel controls)
        {
            Button inspect = EditorButton("◈", "编辑卡片样式");
            inspect.Click += (_, _) => onInspect();
            controls.Children.Insert(0, inspect);
        }
        _showEditorControls = true;
        _editorHost.IsVisible = true;
        ToolTip.SetTip(_titles, "按住标题栏拖动卡片");
        _titles.Cursor = new Cursor(StandardCursorType.SizeAll);
        UpdateHeaderVisibility();
    }

    private static Button EditorButton(string text, string tip)
    {
        Button button = new()
        {
            Content = text,
            FontSize = 9.5,
            Height = 22,
            MinWidth = 20,
            Padding = new Thickness(4, 0),
            CornerRadius = new CornerRadius(6),
            Background = PageKit.Brush(PageKit.Alpha(PageKit.T.Raised, 0.9)),
            Foreground = PageKit.Brush(PageKit.T.Muted),
            BorderBrush = PageKit.Brush(PageKit.Alpha(PageKit.T.Line, 0.8)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(button, tip);
        return button;
    }

    private void UpdateHeaderVisibility()
    {
        CardHeaderMode mode = _cardTheme?.HeaderMode ?? CardHeaderMode.Standard;
        bool editor = _editing || _showVariantSelector || _showEditorControls;
        // HoverOnly 隐藏时不占行；出现时 Auto 行压缩图表，绝不把标题叠在数据上。
        _header.IsVisible = editor || (mode == CardHeaderMode.HoverOnly
            ? _pointerWithin || IsKeyboardFocusWithin
            : _showHeader || _globalOnly || mode == CardHeaderMode.Compact);
        _hintText.IsVisible = !editor && mode == CardHeaderMode.Standard && !string.IsNullOrWhiteSpace(_headerHint);
        _titleText.FontSize = mode == CardHeaderMode.Standard && !editor ? 16 : 11;
        _header.Margin = new Thickness(0, 0, 0, mode == CardHeaderMode.Standard && !editor ? 8 : 4);
        _header.ClipToBounds = true;
    }

    /// <summary>
    /// 挂载轻量变体选择器。回调只重建当前卡片内容，复用页面级只读模型快照。
    /// </summary>
    public void AttachVariantSelector(
        IReadOnlyList<string> variants,
        string currentVariant,
        Action<string>? onSelected)
    {
        ArgumentNullException.ThrowIfNull(variants);
        if (variants.Count == 0)
        {
            _variantSelectorHost.Content = null;
            return;
        }

        CurrentVariant = string.IsNullOrWhiteSpace(currentVariant) || !variants.Contains(currentVariant, StringComparer.Ordinal)
            ? variants[0]
            : currentVariant;
        ComboBox selector = new()
        {
            ItemsSource = variants.ToArray(),
            SelectedItem = CurrentVariant,
            FontSize = 9.5,
            MinWidth = 66,
            Height = 22,
            Padding = new Thickness(5, 0, 1, 0),
            CornerRadius = new CornerRadius(6),
            Background = PageKit.Brush(PageKit.Alpha(PageKit.T.Raised, 0.9)),
            Foreground = PageKit.Brush(PageKit.T.Muted),
            BorderBrush = PageKit.Brush(PageKit.Alpha(PageKit.T.Line, 0.8)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(selector, "切换图表样式");
        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedItem is not string selected
                || string.Equals(selected, CurrentVariant, StringComparison.Ordinal))
            {
                return;
            }

            CurrentVariant = selected;
            onSelected?.Invoke(selected);
        };
        _variantSelectorHost.Content = selector;
        _variantSelectorHost.IsVisible = _showVariantSelector;
        UpdateHeaderVisibility();
    }

    public void AttachVariantSelector(
        IReadOnlyList<WidgetVariantDescriptor> variants,
        string currentVariant,
        Action<string>? onSelected)
    {
        ArgumentNullException.ThrowIfNull(variants);
        if (variants.Count == 0)
        {
            _variantSelectorHost.Content = null;
            return;
        }

        WidgetVariantDescriptor selectedVariant = variants.FirstOrDefault(
            variant => string.Equals(variant.VariantId, currentVariant, StringComparison.Ordinal)) ?? variants[0];
        CurrentVariant = selectedVariant.VariantId;
        ComboBox selector = new()
        {
            ItemsSource = variants.ToArray(),
            ItemTemplate = new FuncDataTemplate<WidgetVariantDescriptor>(
                (variant, _) =>
                {
                    TextBlock label = new() { Text = variant.DisplayName };
                    ToolTip.SetTip(label, WidgetVariantCatalog.DescribeForSelector(variant));
                    return label;
                },
                supportsRecycling: true),
            SelectedItem = selectedVariant,
            FontSize = 9.5,
            MinWidth = 66,
            Height = 22,
            Padding = new Thickness(5, 0, 1, 0),
            CornerRadius = new CornerRadius(6),
            Background = PageKit.Brush(PageKit.Alpha(PageKit.T.Raised, 0.9)),
            Foreground = PageKit.Brush(PageKit.T.Muted),
            BorderBrush = PageKit.Brush(PageKit.Alpha(PageKit.T.Line, 0.8)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(selector, WidgetVariantCatalog.DescribeForSelector(selectedVariant));
        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedItem is not WidgetVariantDescriptor selected
                || string.Equals(selected.VariantId, CurrentVariant, StringComparison.Ordinal))
            {
                return;
            }

            CurrentVariant = selected.VariantId;
            ToolTip.SetTip(selector, WidgetVariantCatalog.DescribeForSelector(selected));
            onSelected?.Invoke(selected.VariantId);
        };
        _variantSelectorHost.Content = selector;
        _variantSelectorHost.IsVisible = _showVariantSelector;
        UpdateHeaderVisibility();
    }

    /// <summary>用同一模块的新变体视图刷新外框，不重建页面或重新聚合数据。</summary>
    public void ApplyView(WidgetView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        HeaderHint = view.HeaderHint;
        HeaderTrailing = view.HeaderTrailing;
        Body = view.Content;
        ShowHeader = view.ShowHeader;
        ContentPadding = view.ContentPadding;
        BodyVerticalAlignment = view.BodyVerticalAlignment;
        Elevated = view.Elevated;
        FocusTone = view.FocusTone;
        FillOpacity = view.FillOpacity;
        BorderOpacity = view.BorderOpacity;
        ApplyChrome();
        UpdateHeaderVisibility();
    }

    public static BentoCardFrame Create(WidgetDescriptor descriptor, WidgetView view)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(view);

        return new BentoCardFrame
        {
            Title = descriptor.Title,
            HeaderHint = view.HeaderHint,
            HeaderTrailing = view.HeaderTrailing,
            GlobalOnly = descriptor.GlobalOnly,
            Body = view.Content,
            ShowHeader = view.ShowHeader,
            ContentPadding = view.ContentPadding,
            BodyVerticalAlignment = view.BodyVerticalAlignment,
            Elevated = view.Elevated,
            FocusTone = view.FocusTone,
            FillOpacity = view.FillOpacity,
            BorderOpacity = view.BorderOpacity
        };
    }

    private void ApplyChrome()
    {
        ThemeTokens theme = _cardTheme?.Tokens ?? PageKit.T;
        CardSurface surface = _cardTheme?.Surface ?? CardSurface.Inherit;
        _root.BorderThickness = new Thickness(_selected ? 2 : surface == CardSurface.FlatMinimal ? 0 : 1);
        double fillOpacity = _fillOpacity;
        if (ThemeArtwork.IsArtTheme(theme.Id) || ThemeArtwork.CustomActive)
        {
            // 壁纸主题下提高底板遮罩，避免原画纹理打断正文可读性。
            fillOpacity = Math.Max(fillOpacity, 0.88);
        }

        CardMaterialTokens material = theme.Material;
        if (fillOpacity >= 0.999)
        {
            fillOpacity = PageKit.CardFill.A / 255.0;
        }
        if (surface == CardSurface.TintedGlass) fillOpacity *= 0.94;

        _root.Background = PageKit.Gradient(PageKit.Alpha(material.SurfaceTop, fillOpacity),
            PageKit.Alpha(material.SurfaceBottom, fillOpacity), 90);
        _root.BorderBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(PageKit.Alpha(material.TopEdge, _borderOpacity), 0),
                new GradientStop(PageKit.Alpha(material.SideEdge, _borderOpacity), 0.22),
                new GradientStop(PageKit.Alpha(material.BottomEdge, _borderOpacity), 1)
            }
        };
        BoxShadow inset = new()
        {
            IsInset = true,
            OffsetY = -3,
            Blur = 18,
            Color = PageKit.Alpha(Colors.Black, fillOpacity * 0.10)
        };
        _root.BoxShadow = _elevated
            ? new BoxShadows(inset, [new BoxShadow { OffsetY = 5, Blur = 18, Color = PageKit.Alpha(Colors.Black, 0.14) }])
            : new BoxShadows(inset);
        if (surface == CardSurface.FlatMinimal)
        {
            _root.BoxShadow = default;
        }
        if (surface == CardSurface.ElevatedGlow)
            _root.BoxShadow = new BoxShadows(inset,
                [new BoxShadow { OffsetY = 4, Blur = 18, Color = PageKit.Alpha(theme.Accent, 0.10) }]);
        Color? focus = surface == CardSurface.ElevatedGlow ? theme.Accent
            : surface == CardSurface.Inherit ? _cardTheme?.HasLocalAccent == true && _focusTone is not null
                ? theme.Accent : _focusTone : null;
        _focusLight.Background = focus is { } tone ? PageKit.FocusLight(tone) : null;
        _pattern.IsVisible = surface == CardSurface.TerminalGrid;
        _pattern.Tone = PageKit.Alpha(theme.Accent, 0.14);
        _pattern.InvalidateVisual();
        _titleText.Foreground = PageKit.Brush(theme.Text);
        _hintText.Foreground = PageKit.Brush(theme.Muted);
        if (_selected) _root.BorderBrush = PageKit.Brush(theme.Accent);
    }

    private sealed class TerminalPattern : Control
    {
        public Color Tone { get; set; }
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            IBrush ink = PageKit.Brush(Tone);
            for (double y = 8; y < Bounds.Height; y += 14)
                for (double x = 8; x < Bounds.Width; x += 14)
                    context.DrawEllipse(ink, null, new Point(x, y), 0.65, 0.65);
        }
    }
}
