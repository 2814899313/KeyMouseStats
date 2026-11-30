using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Kms.App.Platform;

/// <summary>
/// Overlay window placement in physical screen pixels.
/// Avalonia window sizes are DIP values, while <see cref="Window.Position"/>
/// and <see cref="Screen.WorkingArea"/> are pixel values on Windows.
/// Keeping the conversion here prevents 150%/200% DPI overlays from being
/// clamped with a size that is too small.
/// </summary>
internal static class OverlayPlacement
{
    public static PixelSize PhysicalSize(Window window)
    {
        double width = double.IsNaN(window.Width) ? window.Bounds.Width : window.Width;
        double height = double.IsNaN(window.Height) ? window.Bounds.Height : window.Height;
        double scaling = window.RenderScaling > 0 ? window.RenderScaling : 1.0;
        return new PixelSize(
            Math.Max(1, (int)Math.Ceiling(width * scaling)),
            Math.Max(1, (int)Math.Ceiling(height * scaling)));
    }

    public static PixelPoint Clamp(PixelPoint preferred, PixelSize size, PixelRect workingArea)
    {
        int maxX = Math.Max(workingArea.X, workingArea.Right - size.Width);
        int maxY = Math.Max(workingArea.Y, workingArea.Bottom - size.Height);
        return new PixelPoint(
            Math.Clamp(preferred.X, workingArea.X, maxX),
            Math.Clamp(preferred.Y, workingArea.Y, maxY));
    }

    public static Screen? ScreenAt(Screens screens, PixelPoint point)
    {
        foreach (Screen screen in screens.All)
        {
            PixelRect bounds = screen.Bounds;
            if (point.X >= bounds.X && point.X < bounds.Right
                && point.Y >= bounds.Y && point.Y < bounds.Bottom)
            {
                return screen;
            }
        }

        return screens.Primary ?? screens.All.FirstOrDefault();
    }

    public static Screen? PrimaryOrFirst(Screens screens) =>
        screens.Primary ?? screens.All.FirstOrDefault();

    public static PixelPoint ClampToScreen(Window window, PixelPoint preferred)
    {
        Screen? screen = ScreenAt(window.Screens, preferred) ?? PrimaryOrFirst(window.Screens);
        return screen is null
            ? preferred
            : Clamp(preferred, PhysicalSize(window), screen.WorkingArea);
    }

    public static void Place(Window window, PixelPoint preferred)
    {
        window.Position = ClampToScreen(window, preferred);

        // Per-monitor DPI is updated by the native window manager after the
        // move. Re-clamp once after that update so the physical size used at
        // 200% is also respected when a window starts on another monitor.
        Dispatcher.UIThread.Post(() =>
        {
            if (window.IsVisible)
            {
                window.Position = ClampToScreen(window, window.Position);
            }
        });
    }

    public static PixelPoint TopLeft(Window window, int margin)
    {
        Screen? screen = PrimaryOrFirst(window.Screens);
        return screen is null
            ? new PixelPoint(margin, margin)
            : new PixelPoint(screen.WorkingArea.X + margin, screen.WorkingArea.Y + margin);
    }

    public static PixelPoint BottomRight(Window window, int margin)
    {
        Screen? screen = PrimaryOrFirst(window.Screens);
        if (screen is null)
        {
            return new PixelPoint(margin, margin);
        }

        PixelSize size = PhysicalSize(window);
        return Clamp(
            new PixelPoint(
                screen.WorkingArea.Right - size.Width - margin,
                screen.WorkingArea.Bottom - size.Height - margin),
            size,
            screen.WorkingArea);
    }

    public static PixelPoint BottomCenter(Window window, int margin)
    {
        Screen? screen = PrimaryOrFirst(window.Screens);
        if (screen is null)
        {
            return new PixelPoint(margin, margin);
        }

        PixelSize size = PhysicalSize(window);
        PixelRect area = screen.WorkingArea;
        return Clamp(
            new PixelPoint(area.X + (area.Width - size.Width) / 2, area.Bottom - size.Height - margin),
            size,
            area);
    }
}
