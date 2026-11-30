using System.Runtime.InteropServices;
using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Kms.App.Platform;

namespace Kms.App.Overlays;

/// <summary>
/// 悬浮窗基类：无边框、透明、置顶、不抢焦点、不进 Alt+Tab。
/// 点击穿透由 <see cref="SetClickThrough"/> 显式切换（GameHud/FocusBreakToast 用）。
/// </summary>
public class OverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020;
    private const long WsExToolWindow = 0x00000080;
    private const long WsExNoActivate = 0x08000000;

    private IntPtr _hwnd;
    private volatile bool _clickThrough;
    private IntPtr _previousWndProc;

    private const int GwlpWndProc = -4;
    private const uint WmNcHitTest = 0x0084;
    private static readonly ConcurrentDictionary<IntPtr, OverlayWindow> Windows = new();
    private static readonly WindowProc WindowProcThunk = ForwardWindowMessage;

    protected OverlayWindow()
    {
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.Manual;
    }

    protected IntPtr Hwnd => _hwnd;

    protected PixelSize PhysicalSize => OverlayPlacement.PhysicalSize(this);

    /// <summary>是否当前处于点击穿透。</summary>
    public bool IsClickThrough => _clickThrough;

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        _hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        long style = GetWindowLongPtr(_hwnd, GwlExStyle).ToInt64();
        style |= WsExToolWindow | WsExNoActivate;
        if (_clickThrough)
        {
            style |= WsExTransparent;
        }

        SetWindowLongPtr(_hwnd, GwlExStyle, new IntPtr(style));
        _previousWndProc = SetWindowLongPtr(
            _hwnd,
            GwlpWndProc,
            Marshal.GetFunctionPointerForDelegate(WindowProcThunk));
        Windows[_hwnd] = this;
        RefreshWindowStyle();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_hwnd != IntPtr.Zero)
        {
            Windows.TryRemove(_hwnd, out _);
            if (_previousWndProc != IntPtr.Zero)
            {
                SetWindowLongPtr(_hwnd, GwlpWndProc, _previousWndProc);
                _previousWndProc = IntPtr.Zero;
            }
        }

        base.OnClosed(e);
    }

    public void SetClickThrough(bool enabled)
    {
        _clickThrough = enabled;
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        long style = GetWindowLongPtr(_hwnd, GwlExStyle).ToInt64();
        style = enabled ? style | WsExTransparent : style & ~WsExTransparent;
        SetWindowLongPtr(_hwnd, GwlExStyle, new IntPtr(style));
        RefreshWindowStyle();
    }

    protected void PlaceOnScreen(PixelPoint preferred) => OverlayPlacement.Place(this, preferred);

    protected PixelPoint ClampPosition(PixelPoint preferred) =>
        OverlayPlacement.ClampToScreen(this, preferred);

    protected void EnableDrag(PointerPressedEventArgs e)
    {
        if (!_clickThrough && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    private static IntPtr ForwardWindowMessage(
        IntPtr hWnd,
        uint message,
        IntPtr wParam,
        IntPtr lParam)
    {
        if (Windows.TryGetValue(hWnd, out OverlayWindow? window))
        {
            if (window._clickThrough && message == WmNcHitTest)
            {
                return new IntPtr(-1); // HTTRANSPARENT: let the window below receive the input.
            }

            if (window._previousWndProc != IntPtr.Zero)
            {
                return CallWindowProc(window._previousWndProc, hWnd, message, wParam, lParam);
            }
        }

        return DefWindowProc(hWnd, message, wParam, lParam);
    }

    private void RefreshWindowStyle()
    {
        SetWindowPos(
            _hwnd,
            new IntPtr(-1),
            0,
            0,
            0,
            0,
            0x0001 | 0x0002 | 0x0010 | 0x0020);
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    private delegate IntPtr WindowProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    private static extern IntPtr CallWindowProc(
        IntPtr previousWndProc,
        IntPtr hWnd,
        uint message,
        IntPtr wParam,
        IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(
        IntPtr hWnd,
        uint message,
        IntPtr wParam,
        IntPtr lParam);
}
