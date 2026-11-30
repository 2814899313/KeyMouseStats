namespace Kms.Core.Stats;

/// <summary>办公输入指纹。独立于 v3 的游戏语义分组，不能把旧 key_g0…5 直接改标签。</summary>
public static class InputKeyGroups
{
    public const int Count = 6;

    public static IReadOnlyList<string> Names { get; } =
        ["字母", "数字/符号", "修饰键", "导航/编辑", "功能键", "其他"];

    public static int Classify(int vk) => vk switch
    {
        >= 0x41 and <= 0x5A => 0,
        >= 0x30 and <= 0x39 or >= 0x60 and <= 0x6F
            or >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDF or 0xE2 => 1,
        0x10 or 0x11 or 0x12 or 0x14 or 0x5B or 0x5C
            or >= 0xA0 and <= 0xA5 => 2,
        0x08 or 0x09 or 0x0D or >= 0x21 and <= 0x28 or 0x2D or 0x2E => 3,
        0x1B or >= 0x70 and <= 0x87 or 0x2C or 0x13 or 0x90 or 0x91 => 4,
        _ => 5
    };
}
