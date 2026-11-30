using System.Globalization;
using Kms.Storage.Footprint;

namespace Kms.Storage.Tests;

public sealed class StorageFootprintServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kms-footprint-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset FirstDay = new(2026, 11, 28, 12, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public async Task Refresh_CountsActualFilesOnceInFourCategories_ExcludesExternalLogAndOldExecutables()
    {
        string program = Write("program/Kms.App.exe", 1000);
        Write("program/Kms.App.dll", 210);
        Write("program/native.dll", 50);
        Write("program/Kms.App.deps.json", 10);
        Write("program/Kms.App.runtimeconfig.json", 11);
        Write("program/runtimes/win-x64/native/native.dll", 12);
        Write("program/Kms.App.previous.exe", 9000);
        Write("program/Kms.App.pdb", 9000);
        Write("program/unrelated/readme.txt", 9000);
        Write("data/stats.txt", 100);
        Write("data/stats.json", 101);
        Write("data/kmstats.db", 102);
        Write("data/kmstats.db-wal", 103);
        Write("data/kmstats.db-shm", 104);
        Write("data/app-buckets/app-a/hour.bin", 105);
        Write("data/indexes/buckets.index", 106);
        Write("data/backup/stats-20261128.txt", 200);
        Write("data/backups/nested/copy.db", 201);
        Write("data/backup_v2/copy.txt", 202);
        Write("data/kmstats.db.bak-3995-fix", 203);
        Write("data/auto-archives/copy.zip", 204);
        Write("data/stats.txt.bak", 205);
        Write("data/layouts.json", 300);
        Write("data/category-rules.json", 301);
        Write("data/cache/icons.db", 302);
        Write("data/archives/report.md", 303);
        string external = Write("data/commit_log.csv", 9999);
        using StorageFootprintService service = NewService(program, external);

        Assert.Same(StorageFootprintSnapshot.Empty, service.Snapshot);
        StorageFootprintSnapshot snapshot = await service.RefreshAsync();

        Assert.Equal(1293, snapshot.ProgramBytes);
        Assert.Equal(721, snapshot.CoreBytes);
        Assert.Equal(1215, snapshot.BackupBytes);
        Assert.Equal(1206 + new FileInfo(HistoryPath).Length, snapshot.ConfigurationBytes);
        Assert.Equal(snapshot.ProgramBytes + snapshot.DataBytes, snapshot.TotalBytes);
        Assert.Equal(snapshot.Parts.Sum(part => part.Bytes), snapshot.TotalBytes);
        Assert.Equal(100m, snapshot.Parts.Sum(part => part.Percentage));
        Assert.True(snapshot.CharacterExists);
        Assert.Equal(9999, snapshot.CharacterBytes);
        Assert.Equal(9999, new FileInfo(external).Length);
        Assert.Equal(FirstDay, snapshot.MeasuredAt);
        Assert.Same(snapshot, service.Snapshot);
        Assert.Equal(Directory.EnumerateFiles(Path.Combine(_root, "data"), "*", SearchOption.AllDirectories)
            .Where(file => file != external).Sum(file => new FileInfo(file).Length), snapshot.DataBytes);
    }

    [Theory]
    [InlineData(1L, 1L, 1L, 0L)]
    [InlineData(997L, 1L, 1L, 1L)]
    [InlineData(1L, 10000000L, 1L, 100L)]
    [InlineData(long.MaxValue - 3, 1L, 1L, 1L)]
    public void NonemptyPercentages_NormalizeToExactlyOneHundred(long program, long core, long backup, long config)
    {
        StorageFootprintSnapshot snapshot = new(program, core, backup, config);

        Assert.Equal(100m, snapshot.Parts.Sum(part => part.Percentage));
        Assert.All(snapshot.Parts, part => Assert.InRange(part.Percentage, 0m, 100m));
        Assert.All(snapshot.Parts.Where(part => part.Bytes == 0), part => Assert.Equal(0m, part.Percentage));
        Assert.All(snapshot.Parts, part =>
            Assert.InRange(Math.Abs(part.Percentage - part.Bytes * 100m / snapshot.TotalBytes), 0m, 0.1m));
    }

    [Fact]
    public void EmptyPercentages_AreZero_AndExternalBytesDoNotAffectTotals()
    {
        StorageFootprintSnapshot snapshot = new(0, 0, 0, 0, true, 10000);
        Assert.Equal(0, snapshot.TotalBytes);
        Assert.Equal(0, snapshot.DataBytes);
        Assert.All(snapshot.Parts, part => Assert.Equal(0m, part.Percentage));
    }

    [Fact]
    public async Task DailyHistory_PersistsAcrossRestarts_TracksPositiveAndNegativeChanges_ExcludesExeAndExternal()
    {
        string program = Write("program/Kms.App.exe", 1000);
        string core = Write("data/stats.txt", 1000);
        string external = Write("external/commit_log.csv", 1000);
        StorageFootprintSnapshot first;
        using (StorageFootprintService service = NewService(program, external))
        {
            first = await service.RefreshAsync();
        }
        Assert.Null(first.TodayGrowthBytes);
        Assert.Null(first.YesterdayGrowthBytes);

        Write("data/stats.txt", 1500);
        Write("program/Kms.App.exe", 9000);
        Write("external/commit_log.csv", 3000);
        StorageFootprintSnapshot second;
        using (StorageFootprintService service = NewService(program, external, FirstDay.AddDays(1)))
        {
            second = await service.RefreshAsync();
            StorageFootprintSnapshot repeat = await service.RefreshAsync();
            Assert.Equal(second.DataBytes, repeat.DataBytes);
            Assert.Equal(second.TodayGrowthBytes, repeat.TodayGrowthBytes);
            Assert.Equal(first.DataBytes, first.ConfigurationBytes + 1000);
        }
        Assert.Equal(second.DataBytes - first.DataBytes, second.TodayGrowthBytes);
        Assert.Equal(532, second.TodayGrowthBytes); // 数据增长 500 B + 新一日历史 32 B。
        Assert.Null(second.YesterdayGrowthBytes);

        File.Delete(core);
        using StorageFootprintService thirdService = NewService(program, external, FirstDay.AddDays(2));
        StorageFootprintSnapshot third = await thirdService.RefreshAsync();
        Assert.Equal(third.DataBytes - second.DataBytes, third.TodayGrowthBytes);
        Assert.Equal(-1468, third.TodayGrowthBytes);
        Assert.Equal(second.TodayGrowthBytes, third.YesterdayGrowthBytes);
        Assert.Equal(3, File.ReadAllLines(HistoryPath).Length);
        Assert.Equal(third.DataBytes, ParseHistoryValue(File.ReadAllLines(HistoryPath)[2]));
    }

    [Fact]
    public async Task ProgramOrExternalLogChangesAlone_DoNotCreateDataGrowth()
    {
        string program = Write("program/Kms.App.exe", 1000);
        string external = Write("external/commit_log.csv", 1000);
        using (StorageFootprintService firstService = NewService(program, external))
        {
            await firstService.RefreshAsync();
        }
        using (StorageFootprintService nextService = NewService(program, external, FirstDay.AddDays(1)))
        {
            await nextService.RefreshAsync();
        }

        Write("program/Kms.App.exe", 9000);
        Write("external/commit_log.csv", 5000);
        using StorageFootprintService service = NewService(program, external, FirstDay.AddDays(1));
        StorageFootprintSnapshot updated = await service.RefreshAsync();
        Assert.Equal(32, updated.TodayGrowthBytes);
        Assert.Equal(9000, updated.ProgramBytes);
        Assert.Equal(5000, updated.CharacterBytes);
    }

    [Fact]
    public async Task MissingPreviousDates_AreNotInterpolated_AndInvalidOrOldHistoryIsPruned()
    {
        string program = Write("program/Kms.App.exe", 10);
        Write("data/stats.txt", 100);
        File.WriteAllText(HistoryPath, "bad\n2026-11-27|-7\n2026-11-26|40\n2026-01-01|1\n2027-01-01|5\n");
        using StorageFootprintService service = NewService(program);
        StorageFootprintSnapshot snapshot = await service.RefreshAsync();
        Assert.Null(snapshot.TodayGrowthBytes);
        Assert.Null(snapshot.YesterdayGrowthBytes);
        Assert.Equal(2, File.ReadAllLines(HistoryPath).Length);
        Assert.StartsWith("2026-11-26|", File.ReadAllLines(HistoryPath)[0]);
    }

    [Fact]
    public async Task EmptyExternalLog_IsDetected_AndNeverIncluded()
    {
        string program = Write("program/Kms.App.exe", 10);
        string external = Write("data/empty.csv", 0);
        using StorageFootprintService service = NewService(program, external);
        StorageFootprintSnapshot snapshot = await service.RefreshAsync();
        Assert.True(snapshot.CharacterExists);
        Assert.Equal(0, snapshot.CharacterBytes);
        Assert.Equal(new FileInfo(HistoryPath).Length, snapshot.ConfigurationBytes);
    }

    [Fact]
    public async Task LockedHistory_DoesNotPreventPublishingMeasuredBytes()
    {
        string program = Write("program/Kms.App.exe", 10);
        Write("data/stats.txt", 100);
        Write("data/" + StorageFootprintService.HistoryFileName, 10);
        using FileStream locked = new(HistoryPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using StorageFootprintService service = NewService(program);
        StorageFootprintSnapshot snapshot = await service.RefreshAsync();
        Assert.Equal(100, snapshot.CoreBytes);
        Assert.Equal(10, snapshot.ConfigurationBytes);
        Assert.True(snapshot.IsMeasured);
        Assert.Null(snapshot.TodayGrowthBytes);
    }

    [Fact]
    public async Task StartupRunsOffCallerThread_CoalescesRefreshes_AndPublishesAtomically()
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim release = new(false);
        string program = Write("program/Kms.App.exe", 10);
        using StorageFootprintService service = new(
            new StorageFootprintPaths(program, Path.Combine(_root, "data")),
            clock: () =>
            {
                entered.TrySetResult();
                release.Wait(TimeSpan.FromSeconds(10));
                return FirstDay;
            });
        try
        {
            service.Start();
            service.Start();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Task<StorageFootprintSnapshot> first = service.RefreshAsync();
            Task<StorageFootprintSnapshot> second = service.RefreshAsync();
            Assert.Same(first, second);
            Assert.Same(StorageFootprintSnapshot.Empty, service.Snapshot);
            release.Set();
            StorageFootprintSnapshot snapshot = await first;
            Assert.Same(snapshot, service.Snapshot);
            Assert.Equal(10, snapshot.ProgramBytes);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task ConstructionAndSnapshotRead_DoNotTouchDisk_CanceledRefreshDoesNotWriteHistory()
    {
        using StorageFootprintService service = NewService(Path.Combine(_root, "missing.exe"));
        Assert.False(Directory.Exists(_root));
        Assert.False(service.Snapshot.IsMeasured);
        using CancellationTokenSource canceled = new();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RefreshAsync(canceled.Token));
        Assert.False(Directory.Exists(_root));
        service.Dispose();
        Assert.Throws<ObjectDisposedException>(() => service.Start());
    }

    private string HistoryPath => Path.Combine(_root, "data", StorageFootprintService.HistoryFileName);

    private StorageFootprintService NewService(string program, string? external = null, DateTimeOffset? date = null) =>
        new(new StorageFootprintPaths(program, Path.Combine(_root, "data"), external), clock: () => date ?? FirstDay);

    private string Write(string relative, int bytes)
    {
        string path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    private static long ParseHistoryValue(string line) => long.Parse(line[(line.IndexOf('|') + 1)..], CultureInfo.InvariantCulture);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
