using System.Globalization;
using System.Text.Json.Serialization;
using Avalonia.Media;

namespace Kms.Render.Tokens;

[JsonConverter(typeof(JsonStringEnumConverter<CardSurface>))]
public enum CardSurface { Inherit, ElevatedGlow, TintedGlass, FlatMinimal, TerminalGrid }

[JsonConverter(typeof(JsonStringEnumConverter<ChartFinish>))]
public enum ChartFinish { Inherit, Solid, GradientGlow, Segmented }

[JsonConverter(typeof(JsonStringEnumConverter<CardHeaderMode>))]
public enum CardHeaderMode { Standard, Compact, HoverOnly }

/// <summary>单个布局实例的四个正交覆写；不可变，复制/格式刷不会共享可变状态。</summary>
public sealed record WidgetStyleOverride
{
    public CardSurface Surface { get; init; }
    public string? AccentHex { get; init; }
    public ChartFinish ChartFinish { get; init; }
    public CardHeaderMode HeaderMode { get; init; }

    public bool TryNormalize(out WidgetStyleOverride? normalized)
    {
        normalized = null;
        if (!Enum.IsDefined(Surface) || !Enum.IsDefined(ChartFinish) || !Enum.IsDefined(HeaderMode))
            return false;

        string? hex = null;
        if (AccentHex is not null)
        {
            if (!TryParseAccent(AccentHex, out Color color)) return false;
            hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        }

        WidgetStyleOverride value = this with { AccentHex = hex };
        normalized = value == new WidgetStyleOverride() ? null : value;
        return true;
    }

    /// <summary>只接受不透明 #RGB / #RRGGBB，避免透明强调色使图表不可见。</summary>
    public static bool TryParseAccent(string? value, out Color color)
    {
        color = default;
        ReadOnlySpan<char> hex = value.AsSpan().Trim();
        if (hex.Length is not (4 or 7) || hex[0] != '#') return false;
        if (!uint.TryParse(hex[1..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb))
            return false;
        if (hex.Length == 4)
            rgb = ((rgb & 0xF00) * 0x1100) | ((rgb & 0x0F0) * 0x110) | ((rgb & 0x00F) * 0x11);
        color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }
}

/// <summary>解析后的独立卡片令牌；从不修改 ThemeManager.Current 或共享主题。</summary>
public sealed record ResolvedCardTheme(
    ThemeTokens Tokens, CardSurface Surface, ChartFinish ChartFinish, CardHeaderMode HeaderMode,
    bool HasLocalAccent)
{
    public Color Accent => Tokens.Accent;
    public CardMaterialTokens Material => Tokens.Material;

    public static ResolvedCardTheme Resolve(ThemeTokens global, WidgetStyleOverride? style)
    {
        ArgumentNullException.ThrowIfNull(global);
        if (style is not null && !style.TryNormalize(out style)) style = null;
        CardSurface surface = style is { Surface: not CardSurface.Inherit } ? style.Surface : global.Surface;
        ChartFinish finish = style is { ChartFinish: not ChartFinish.Inherit } ? style.ChartFinish : global.ChartFinish;
        bool local = WidgetStyleOverride.TryParseAccent(style?.AccentHex, out Color accent);
        ThemeTokens tokens = global;
        if (local)
        {
            Color darkText = Color.FromRgb(15, 18, 25);
            tokens = tokens with
            {
                Accent = accent,
                OnAccent = ColorMath.ContrastRatio(accent, darkText) >= ColorMath.ContrastRatio(accent, Colors.White)
                    ? darkText : Colors.White,
                Cyan = ColorMath.Mix(accent, global.Cyan, 0.25),
                Green = ColorMath.Mix(accent, global.Green, 0.25),
                Purple = ColorMath.Mix(accent, global.Purple, 0.25),
                Orange = ColorMath.Mix(accent, global.Orange, 0.25),
                HeatStops = Enumerable.Range(0, global.HeatStops.Count)
                    .Select(i => ColorMath.Mix(global.Card, accent, (i + 1.0) / Math.Max(1, global.HeatStops.Count)))
                    .ToArray()
            };
        }

        CardMaterialTokens material = tokens.Material;
        material = surface switch
        {
            CardSurface.ElevatedGlow => material with
            {
                TopEdge = ColorMath.Mix(material.TopEdge, tokens.Accent, 0.45),
                SideEdge = ColorMath.Mix(material.SideEdge, tokens.Accent, 0.14)
            },
            CardSurface.TintedGlass => material with
            {
                SurfaceTop = ColorMath.Mix(material.SurfaceTop, tokens.Accent, 0.14),
                SurfaceBottom = ColorMath.Mix(material.SurfaceBottom, tokens.Accent, 0.045),
                TopEdge = ColorMath.Mix(material.TopEdge, tokens.Accent, 0.28)
            },
            CardSurface.FlatMinimal => material with { SurfaceTop = tokens.Card, SurfaceBottom = tokens.Card },
            CardSurface.TerminalGrid => material with
            {
                SurfaceTop = ColorMath.Mix(tokens.Background, tokens.Card, 0.5),
                SurfaceBottom = tokens.Background,
                TopEdge = ColorMath.Mix(material.TopEdge, tokens.Accent, 0.3)
            },
            _ => material
        };
        tokens = tokens with { Surface = surface, ChartFinish = finish, CardMaterial = material };
        return new(tokens, surface, finish, style?.HeaderMode ?? CardHeaderMode.Standard, local);
    }
}
