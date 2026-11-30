using Avalonia;
using Avalonia.Controls;
using Kms.Render.Tokens;

namespace Kms.Render.Theming;

/// <summary>
/// 卡片令牌沿控件树继承。同步构建/绘制期间提供嵌套作用域，兼容旧模块的主题辅助函数；
/// 不跨 await，不改全局主题，Dispose 后立即恢复，避免相邻卡片或下一帧串色。
/// </summary>
public sealed class CardThemeScope : IDisposable
{
    public static readonly AttachedProperty<ResolvedCardTheme?> ThemeProperty =
        AvaloniaProperty.RegisterAttached<CardThemeScope, Control, ResolvedCardTheme?>("Theme", inherits: true);

    [ThreadStatic] private static ResolvedCardTheme? _current;
    private readonly ResolvedCardTheme? _previous;
    private bool _disposed;

    private CardThemeScope(ResolvedCardTheme? theme)
    {
        _previous = _current;
        _current = theme ?? _current;
    }

    public static ResolvedCardTheme? Current => _current;
    public static ResolvedCardTheme? GetTheme(Control control) => control.GetValue(ThemeProperty);
    public static void SetTheme(Control control, ResolvedCardTheme? theme) => control.SetValue(ThemeProperty, theme);
    public static CardThemeScope Enter(ResolvedCardTheme theme) => new(theme);
    public static CardThemeScope Enter(Control control) => new(GetTheme(control));

    public void Dispose()
    {
        if (_disposed) return;
        _current = _previous;
        _disposed = true;
    }
}
