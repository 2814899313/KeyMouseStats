using Avalonia.Media;

namespace Kms.Render.Tokens;

/// <summary>字号阶梯（DIP）。13 套主题共用，M4 再按页面细化。</summary>
public sealed record Typography(
    double Display,
    double H1,
    double H2,
    double Body,
    double Caption,
    double Mono)
{
    public static Typography Default { get; } = new(38, 29, 21, 13, 11, 11);
}

/// <summary>
/// 一套主题的全部设计令牌。字段与 v3 <c>ArtTheme</c> 的 15 色 + 半径一一对应；
/// 后加的热力色阶用于点击热区，保持与 v3 <c>HeatScale</c> 一致。
/// </summary>
public sealed record ThemeTokens(
    int Id,
    string Name,
    double Radius,
    Color Background,
    Color Card,
    Color Raised,
    Color Line,
    Color Text,
    Color Muted,
    Color Accent,
    Color OnAccent,
    Color Green,
    Color Orange,
    Color Purple,
    Color Red,
    Color Cyan,
    Color Sidebar,
    IReadOnlyList<Color> HeatStops)
{
    public Typography Typography { get; init; } = Typography.Default;

    public CardSurface Surface { get; init; }
    public ChartFinish ChartFinish { get; init; }
    public CardMaterialTokens? CardMaterial { get; init; }

    /// <summary>从当前主题派生材质层次，兼容原画、自定义与浅色主题。</summary>
    public CardMaterialTokens Material => CardMaterial ?? new(
        ColorMath.Mix(Card, Raised, 0.28),
        ColorMath.Mix(Card, Background, 0.24),
        ColorMath.Mix(Card, Text, 0.21),
        ColorMath.Mix(Card, Text, 0.055),
        ColorMath.Mix(Card, Background, 0.55),
        ColorMath.Mix(Card, Background, 0.48));
}

public sealed record CardMaterialTokens(
    Color SurfaceTop,
    Color SurfaceBottom,
    Color TopEdge,
    Color SideEdge,
    Color BottomEdge,
    Color Track);
