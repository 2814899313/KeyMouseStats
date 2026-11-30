using Kms.Core.Stats;

namespace Kms.Core.Tests;

public sealed class InputKeyGroupsTests
{
    [Theory]
    [InlineData(0x41, 0)]
    [InlineData(0x57, 0)]
    [InlineData(0x5A, 0)]
    [InlineData(0x30, 1)]
    [InlineData(0x65, 1)]
    [InlineData(0x6B, 1)]
    [InlineData(0xBA, 1)]
    [InlineData(0xE2, 1)]
    [InlineData(0x10, 2)]
    [InlineData(0xA3, 2)]
    [InlineData(0x5B, 2)]
    [InlineData(0x08, 3)]
    [InlineData(0x09, 3)]
    [InlineData(0x0D, 3)]
    [InlineData(0x25, 3)]
    [InlineData(0x2E, 3)]
    [InlineData(0x1B, 4)]
    [InlineData(0x70, 4)]
    [InlineData(0x87, 4)]
    [InlineData(0x90, 4)]
    [InlineData(0x20, 5)]
    [InlineData(0xFF, 5)]
    public void Classify_UsesOfficeGroupsRatherThanLegacyGameGroups(int vk, int group) =>
        Assert.Equal(group, InputKeyGroups.Classify(vk));
}
