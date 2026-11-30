using System.Globalization;
using System.Text;

namespace Kms.Storage.Footprint;

public sealed record StorageFootprintPaths(string ProgramPath, string DataDirectory, string? CharacterLogPath = null);

/// <summary>
/// 启动时及每五分钟在后台读取文件长度。UI 仅访问 Snapshot；并发刷新合并为同一个任务。
/// 不跟随联接/符号链接，不读取外部日志内容，不扫描安装目录中的旧 exe 或其他项目。
/// </summary>
public sealed class StorageFootprintService : IDisposable
{
    public const string HistoryFileName = "storage-footprint-history.txt";
    private static readonly EnumerationOptions Enumeration = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    private readonly StorageFootprintPaths _paths;
    private readonly TimeSpan _interval;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private Task<StorageFootprintSnapshot>? _refresh;
    private Task? _worker;
    private bool _disposed;
    private StorageFootprintSnapshot _snapshot = StorageFootprintSnapshot.Empty;

    public StorageFootprintService(
        StorageFootprintPaths paths,
        TimeSpan? refreshInterval = null,
        Func<DateTimeOffset>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(paths.DataDirectory);
        _paths = paths with
        {
            ProgramPath = string.IsNullOrWhiteSpace(paths.ProgramPath) ? "" : Path.GetFullPath(paths.ProgramPath),
            DataDirectory = Path.GetFullPath(paths.DataDirectory),
            CharacterLogPath = string.IsNullOrWhiteSpace(paths.CharacterLogPath) ? null : Path.GetFullPath(paths.CharacterLogPath)
        };
        _interval = refreshInterval ?? TimeSpan.FromMinutes(5);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_interval, TimeSpan.Zero);
        _clock = clock ?? (() => DateTimeOffset.Now);
    }

    public StorageFootprintSnapshot Snapshot => Volatile.Read(ref _snapshot);

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _worker ??= Task.Run(RunAsync);
        }
    }

    public Task<StorageFootprintSnapshot> RefreshAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_refresh is null || _refresh.IsCompleted)
            {
                _refresh = Task.Run(() => Measure(_stop.Token), _stop.Token);
            }

            return _refresh.WaitAsync(cancellationToken);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _stop.Cancel();
            // 退出不在 UI 线程等磁盘；最后一个后台任务结束后释放取消源。
            _ = Task.WhenAll(_worker ?? Task.CompletedTask, (Task?)_refresh ?? Task.CompletedTask)
                .ContinueWith(_ => _stop.Dispose(), CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private async Task RunAsync()
    {
        try
        {
            using PeriodicTimer timer = new(_interval);
            do
            {
                await RefreshAsync(_stop.Token).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (_stop.IsCancellationRequested)
        {
        }
    }

    private StorageFootprintSnapshot Measure(CancellationToken cancellationToken)
    {
        DateTimeOffset now = _clock();
        string historyPath = Path.Combine(_paths.DataDirectory, HistoryFileName);
        long[] sizes = new long[4];
        long previousHistoryBytes = 0;
        HashSet<string> counted = new(StringComparer.OrdinalIgnoreCase);

        void Count(string path, StorageFootprintCategory category)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(path, _paths.CharacterLogPath, StringComparison.OrdinalIgnoreCase) || !counted.Add(path))
            {
                return;
            }

            long length = FileBytes(path);
            sizes[(int)category] = checked(sizes[(int)category] + length);
            if (string.Equals(path, historyPath, StringComparison.OrdinalIgnoreCase))
            {
                previousHistoryBytes = length;
            }
        }

        if (_paths.ProgramPath.Length > 0)
        {
            Count(_paths.ProgramPath, StorageFootprintCategory.Program);
            string? programDirectory = Path.GetDirectoryName(_paths.ProgramPath);
            if (programDirectory is not null)
            {
                string assemblyName = Path.GetFileNameWithoutExtension(_paths.ProgramPath);
                foreach (string file in Files(programDirectory, recursive: false, cancellationToken))
                {
                    string name = Path.GetFileName(file);
                    if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                        || name.Equals(assemblyName + ".deps.json", StringComparison.OrdinalIgnoreCase)
                        || name.Equals(assemblyName + ".runtimeconfig.json", StringComparison.OrdinalIgnoreCase)
                        || name.Equals(assemblyName + ".exe.config", StringComparison.OrdinalIgnoreCase))
                    {
                        Count(file, StorageFootprintCategory.Program);
                    }
                }

                foreach (string file in Files(Path.Combine(programDirectory, "runtimes"), recursive: true, cancellationToken))
                {
                    Count(file, StorageFootprintCategory.Program);
                }
            }
        }

        foreach (string file in Files(_paths.DataDirectory, recursive: true, cancellationToken))
        {
            Count(file, Classify(Path.GetRelativePath(_paths.DataDirectory, file)));
        }

        SortedDictionary<DateOnly, long> history = ReadHistory(historyPath, DateOnly.FromDateTime(now.Date));
        DateOnly today = DateOnly.FromDateTime(now.Date);
        long DataBytes() => checked(sizes[1] + sizes[2] + sizes[3]);
        history[today] = DataBytes();
        if (SaveHistory(historyPath, history))
        {
            // 历史文件本身也计入配置。固定宽度字节数保证第二次写入不会再次改变文件长度。
            sizes[3] = checked(sizes[3] - previousHistoryBytes + FileBytes(historyPath));
            history[today] = DataBytes();
            SaveHistory(historyPath, history);
        }

        long? todayGrowth = history.TryGetValue(today.AddDays(-1), out long yesterday)
            ? DataBytes() - yesterday : null;
        long? yesterdayGrowth = history.TryGetValue(today.AddDays(-2), out long dayBefore)
            && history.ContainsKey(today.AddDays(-1)) ? yesterday - dayBefore : null;
        bool characterExists = _paths.CharacterLogPath is { } characterPath && File.Exists(characterPath);
        StorageFootprintSnapshot snapshot = new(
            sizes[0], sizes[1], sizes[2], sizes[3], characterExists,
            characterExists ? FileBytes(_paths.CharacterLogPath!) : 0,
            todayGrowth, yesterdayGrowth, now);
        cancellationToken.ThrowIfCancellationRequested();
        Volatile.Write(ref _snapshot, snapshot);
        return snapshot;
    }

    private static StorageFootprintCategory Classify(string relativePath)
    {
        string[] components = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string name = components[^1];
        if (components.Any(part => part.Equals("backup", StringComparison.OrdinalIgnoreCase)
            || part.Equals("backups", StringComparison.OrdinalIgnoreCase)
            || part.StartsWith("backup_", StringComparison.OrdinalIgnoreCase)
            || part.Equals("snapshots", StringComparison.OrdinalIgnoreCase)
            || part.Equals("auto-archives", StringComparison.OrdinalIgnoreCase))
            || name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)
            || name.Contains(".bak-", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".backup", StringComparison.OrdinalIgnoreCase))
        {
            return StorageFootprintCategory.Backup;
        }

        if (components.Take(components.Length - 1).Any(part => part.Equals("cache", StringComparison.OrdinalIgnoreCase)
            || part.Equals("caches", StringComparison.OrdinalIgnoreCase)
            || part.Equals("config", StringComparison.OrdinalIgnoreCase)
            || part.Equals("presets", StringComparison.OrdinalIgnoreCase)
            || part.Equals("archives", StringComparison.OrdinalIgnoreCase)
            || part.Equals("reports", StringComparison.OrdinalIgnoreCase)
            || part.Equals("日报", StringComparison.Ordinal)))
        {
            return StorageFootprintCategory.Configuration;
        }

        if (name.Equals("stats.txt", StringComparison.OrdinalIgnoreCase)
            || name.Equals("stats.json", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".db", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".db-wal", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".db-shm", StringComparison.OrdinalIgnoreCase)
            || components.Any(part => part.Equals("buckets", StringComparison.OrdinalIgnoreCase)
                || part.Equals("app-buckets", StringComparison.OrdinalIgnoreCase)
                || part.Equals("apps", StringComparison.OrdinalIgnoreCase)
                || part.Equals("indexes", StringComparison.OrdinalIgnoreCase)))
        {
            return StorageFootprintCategory.Core;
        }

        return StorageFootprintCategory.Configuration;
    }

    private static IEnumerable<string> Files(string root, bool recursive, CancellationToken cancellationToken)
    {
        Stack<string> pending = new();
        pending.Push(root);
        while (pending.TryPop(out string? directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileSystemInfo[] entries;
            try
            {
                DirectoryInfo info = new(directory);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                entries = info.GetFileSystemInfos("*", Enumeration);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (FileSystemInfo entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry is DirectoryInfo)
                {
                    if (recursive)
                    {
                        pending.Push(entry.FullName);
                    }
                }
                else
                {
                    yield return entry.FullName;
                }
            }
        }
    }

    private static long FileBytes(string path)
    {
        try
        {
            FileInfo file = new(path);
            return file.Exists && (file.Attributes & FileAttributes.ReparsePoint) == 0 ? file.Length : 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static SortedDictionary<DateOnly, long> ReadHistory(string path, DateOnly today)
    {
        SortedDictionary<DateOnly, long> history = [];
        try
        {
            foreach (string line in File.ReadLines(path))
            {
                int split = line.IndexOf('|');
                if (split > 0
                    && DateOnly.TryParseExact(line.AsSpan(0, split), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out DateOnly date)
                    && long.TryParse(line.AsSpan(split + 1), NumberStyles.None, CultureInfo.InvariantCulture, out long bytes)
                    && bytes >= 0 && date >= today.AddDays(-89) && date <= today)
                {
                    history[date] = bytes;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        return history;
    }

    private static bool SaveHistory(string path, SortedDictionary<DateOnly, long> history)
    {
        string temporary = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            StringBuilder text = new();
            foreach ((DateOnly date, long bytes) in history)
            {
                text.Append(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
                    .Append(bytes.ToString("D20", CultureInfo.InvariantCulture)).Append('\n');
            }

            File.WriteAllText(temporary, text.ToString(), new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
