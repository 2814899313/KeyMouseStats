using Avalonia.Controls;

namespace Kms.App.Pages;

/// <summary>
/// Contract for pages whose projections can be refreshed in place when today's
/// in-memory snapshot advances. The page surface and layout remain intact.
/// </summary>
public interface ILivePage
{
    bool ContainsLiveToday { get; }

    long LastRenderedRevision { get; }

    int LiveRefreshCount { get; }

    bool RefreshLive(long revision);

    void MarkRendered(long revision);
}

internal static class LiveRefreshPolicy
{
    internal static bool ShouldRun(bool attached, bool visible, WindowState state, bool active) =>
        attached && visible && state != WindowState.Minimized && active;

    internal static bool ShouldRefresh(bool visible, bool containsToday, long rendered, long current) =>
        visible && containsToday && current != rendered;
}
