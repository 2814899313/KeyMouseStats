using System.Collections.Immutable;

namespace Kms.Storage.Footprint;

public enum StorageFootprintCategory
{
    Program,
    Core,
    Backup,
    Configuration
}

public sealed record StorageFootprintPart(StorageFootprintCategory Category, long Bytes, decimal Percentage);

/// <summary>一次完整发布的不可变快照；外部字符日志不参加总量、占比或日增量。</summary>
public sealed record StorageFootprintSnapshot
{
    public StorageFootprintSnapshot(
        long programBytes,
        long coreBytes,
        long backupBytes,
        long configurationBytes,
        bool characterExists = false,
        long characterBytes = 0,
        long? todayGrowthBytes = null,
        long? yesterdayGrowthBytes = null,
        DateTimeOffset measuredAt = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(programBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(coreBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(backupBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(configurationBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(characterBytes);
        ProgramBytes = programBytes;
        CoreBytes = coreBytes;
        BackupBytes = backupBytes;
        ConfigurationBytes = configurationBytes;
        DataBytes = checked(coreBytes + backupBytes + configurationBytes);
        TotalBytes = checked(programBytes + DataBytes);
        CharacterExists = characterExists;
        CharacterBytes = characterBytes;
        TodayGrowthBytes = todayGrowthBytes;
        YesterdayGrowthBytes = yesterdayGrowthBytes;
        MeasuredAt = measuredAt;

        // 最大余数法分配 0.1% 单位，显示值之和也恰好为 100.0%。空目录保持全零。
        long[] sizes = [programBytes, coreBytes, backupBytes, configurationBytes];
        decimal[] exact = sizes.Select(bytes => TotalBytes == 0 ? 0 : bytes * 1000m / TotalBytes).ToArray();
        int[] units = exact.Select(value => (int)decimal.Floor(value)).ToArray();
        int remainder = TotalBytes == 0 ? 0 : 1000 - units.Sum();
        foreach (int index in Enumerable.Range(0, 4).OrderByDescending(index => exact[index] - units[index]).Take(remainder))
        {
            units[index]++;
        }

        Parts = Enumerable.Range(0, 4)
            .Select(index => new StorageFootprintPart((StorageFootprintCategory)index, sizes[index], units[index] / 10m))
            .ToImmutableArray();
    }

    public static StorageFootprintSnapshot Empty { get; } = new(0, 0, 0, 0);

    public long ProgramBytes { get; }
    public long CoreBytes { get; }
    public long BackupBytes { get; }
    public long ConfigurationBytes { get; }
    public long DataBytes { get; }
    public long TotalBytes { get; }
    public bool CharacterExists { get; }
    public long CharacterBytes { get; }
    public long? TodayGrowthBytes { get; }
    public long? YesterdayGrowthBytes { get; }
    public DateTimeOffset MeasuredAt { get; }
    public bool IsMeasured => MeasuredAt != default;
    public ImmutableArray<StorageFootprintPart> Parts { get; }
}
