using System.Threading;

namespace Kms.Core.Model;

/// <summary>
/// In-memory statistics revision used as a cheap dirty marker for live views.
/// The counter is intentionally process-wide and contains no UI or persistence
/// behavior; producers only increment it after publishing a visible data change.
/// </summary>
public static class StatsRevision
{
    private static long _value;

    public static long Value => Interlocked.Read(ref _value);

    public static long Bump() => Interlocked.Increment(ref _value);

    /// <summary>Test isolation hook; production code never resets the counter.</summary>
    public static void ResetForTest() => Interlocked.Exchange(ref _value, 0);
}
