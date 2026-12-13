using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using KeyMouseStats;

// V3 only. Real layout/cache/visibility pipeline; all data and native extraction stay in a sandbox.
internal static class DashboardPresentationTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int checks;

    [STAThread]
    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("DashboardPresentationTests", Run);
    }

    private static void Run()
    {
        // Hosted CI desktops are often 1024x768, and WinForms clamps every window to
        // SystemInformation.MaxWindowTrackSize. Shrink the simulated monitors on those
        // machines instead of asserting sizes the OS will never grant. Large desktops
        // keep the original 2K/4K geometry untouched.
        Console.WriteLine("DashboardPresentationTests: screen " + Screen.PrimaryScreen.Bounds
            + ", max window track " + TrackLimit());
        string sandbox = Path.Combine(Path.GetTempPath(), "opencode", "kms-presentation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sandbox);
        string previousData = Store.DataDirectory;
        string previousNative = NativeBoot.RootOverride;
        string previousRime = RimeTextStats.PathOverride;
        try
        {
            Store.DataDirectory = Path.Combine(sandbox, "data");
            Store.PersistenceArmed = false;
            NativeBoot.RootOverride = Path.Combine(sandbox, "native");
            RimeTextStats.PathOverride = Path.Combine(sandbox, "missing.csv");
            Store.History.Clear();
            Store.Total = new Counters();
            Store.RollDay(DateTime.Today);
            Store.DailyReportDay = DateTime.Today;
            Store.ThemeId = 0;
            Store.CustomThemeId = "";
            Store.MotionLevel = Motion.LevelOff;
            Store.MotionFollowSystem = false;
            Motion.ResetForTests();

            foreach (float scale in new float[] { 1f, 1.5f, 1.75f, 2f })
            {
                Rectangle work = FitToTrack(new Rectangle(-2560, 48, 2560, 1392));
                CheckPlacement(work, scale, 0, 0, false);
                CheckPlacement(work, scale, 1280, 800, false);
                CheckPlacement(work, scale, 1280, 800, true);
                CheckPlacement(FitToTrack(new Rectangle(0, -1040, 1920, 1040)), scale, 0, 0, false);
            }
            CheckReopen(false);
            CheckReopen(true);
            CheckVisiblePipeline(false, false);
            CheckVisiblePipeline(true, false);
            CheckVisiblePipeline(true, true);
            CheckDpiSuggestedRect();
            CheckDragDpiCacheSequence();
            CheckMonitorDpiMoves(false);
            CheckMonitorDpiMoves(true);
            CheckRectangularRegions();
            CheckNativeMaxDpiMove();
            CheckFailedSceneSwap();
            Console.WriteLine("DashboardPresentationTests: " + checks + " assertions passed (first show / reopen / drag-DPI cache / 96-192 DPI / native visibility)");
        }
        finally
        {
            Motion.ResetForTests();
            CustomThemeStore.InvalidateForDataDirectoryChange();
            Store.DataDirectory = previousData;
            NativeBoot.RootOverride = previousNative;
            RimeTextStats.PathOverride = previousRime;
            try { Directory.Delete(sandbox, true); } catch { }
        }
    }

    private static void CheckPlacement(Rectangle work, float scale, int width, int height, bool maximized)
    {
        SetMemory(width, height, maximized);
        Dashboard form = new Dashboard();
        try
        {
            form.PrepareForShow(work, scale);
            Size expected = maximized ? work.Size : LayoutFrame.FitClientSize(
                (int)Math.Round(width * scale), (int)Math.Round(height * scale), scale, work.Size);
            Check(!form.Visible && form.IsHandleCreated, "placement and handle prepared while hidden");
            Check(form.ClientSize == expected, "final physical client size before first paint: " + scale);
            Check(work.Contains(form.Bounds), "placement fits offset/negative work area");
            if (maximized) Check(form.Bounds == work, "borderless maximize uses the exact work area");
            else Check(form.Location == new Point(work.Left + (work.Width - expected.Width) / 2,
                work.Top + (work.Height - expected.Height) / 2), "manual centering uses the target monitor");
            Check(form.StartPosition == FormStartPosition.Manual, "no deferred automatic centering");
            Check(form.AutoScaleMode == AutoScaleMode.None, "no second WinForms DPI scaling pass");
            Check((bool)Get(form, "_maximized") == maximized, "logical maximize set before visibility");
            if (maximized) Check(form.Region == null, "maximized borderless window keeps Region null");
            Check(Store.WindowW == width && Store.WindowH == height && Store.WindowMaximized == maximized,
                "initial resize callbacks do not overwrite remembered layout");
            CheckCache(form, "before first paint");
            CheckFirstBlit(form);
        }
        finally { DisposeDashboard(form); }
    }

    private static void CheckReopen(bool maximized)
    {
        SetMemory(1280, 800, maximized);
        Dashboard form = new Dashboard();
        try
        {
            form.PrepareForShow(FitToTrack(new Rectangle(-2560, 32, 2560, 1408)), 1.5f);
            Bitmap oldCache = (Bitmap)Get(form, "_sceneCache");
            form.PrepareForShow(FitToTrack(new Rectangle(-2560, 32, 2560, 1408)), 1.5f);
            Check(!object.ReferenceEquals(oldCache, Get(form, "_sceneCache")), "same-size reopening discards the old scene");
            CheckCache(form, "same-size reopen");
            oldCache = (Bitmap)Get(form, "_sceneCache");
            Rectangle work = FitToTrack(new Rectangle(0, 48, 1920, 1032));
            form.PrepareForShow(work, 1.75f);
            Check(!object.ReferenceEquals(oldCache, Get(form, "_sceneCache")), "monitor/DPI change discards the old scene");
            Check(work.Contains(form.Bounds), "reopened window fits the new monitor");
            if (maximized) Check(form.Bounds == work, "hidden maximized window adopts the new work area");
            Check((bool)Get(form, "_maximized") == maximized, "reopen keeps maximize intent");
            CheckCache(form, "different-DPI reopen");
            CheckFirstBlit(form);
        }
        finally { DisposeDashboard(form); }
    }

    private static void CheckVisiblePipeline(bool maximized, bool directShow)
    {
        SetMemory(1200, 800, maximized);
        Dashboard form = new Dashboard();
        PresentationProbe probe = new PresentationProbe(form);
        form.HandleCreated += delegate { probe.AssignHandle(form.Handle); };
        try
        {
            if (!directShow) form.PrepareForShow(Screen.FromPoint(Cursor.Position));
            if (directShow) form.Visible = true;
            else form.Show();
            form.Update();
            Application.DoEvents();
            Check(probe.ShowCount == 1 && probe.FirstPaintCount == 1, "native first show and first WM_PAINT observed");
            Rectangle finalBounds = form.Bounds;
            FormWindowState finalState = form.WindowState;
            Call(form, "OnShown", EventArgs.Empty);
            Call(form, "OnActivated", EventArgs.Empty);
            Call(form, "RefreshFromTimer");
            Check(form.Bounds == finalBounds && form.WindowState == finalState, "Shown/Activated/timer never correct the first-show geometry");

            form.Hide();
            Bitmap previous = (Bitmap)Get(form, "_sceneCache");
            // A stale, smaller hidden client must never be displayed, even through direct Show.
            form.ClientSize = new Size(1072, 724);
            if (!directShow) form.PrepareForShow(Screen.FromPoint(Cursor.Position));
            form.Show();
            form.Update();
            Application.DoEvents();
            Check(probe.ShowCount == 2 && probe.FirstPaintCount == 2, "hidden instance goes through the same native visibility gate");
            Check(!object.ReferenceEquals(previous, Get(form, "_sceneCache")), "real hide/show replaces the stale scene");
            Check((bool)Get(form, "_maximized") == maximized, "real reopen keeps maximize intent");

            form.Hide();
            form.WindowState = FormWindowState.Minimized;
            if (!directShow) form.PrepareForShow(Screen.FromPoint(Cursor.Position));
            form.Show();
            form.Update();
            Application.DoEvents();
            Check(probe.ShowCount == 3 && probe.FirstPaintCount == 3, "minimized reopen is normalized before native show/paint");
            Check(form.WindowState == FormWindowState.Normal, "borderless native state is final before presentation");
            Check(probe.GeometryChanges == 0, "zero visible Bounds/WindowState jumps");
            Check(probe.Failure == null, probe.Failure ?? "cache is ready before native show and native paint");
            if (maximized) Check(form.Bounds == Screen.FromControl(form).WorkingArea, "real maximized reopen covers current working area");
            CheckCache(form, "after real reopen");
        }
        finally
        {
            form.Hide();
            if (probe.Handle != IntPtr.Zero) probe.ReleaseHandle();
            DisposeDashboard(form);
        }
    }

    private static void CheckDpiSuggestedRect()
    {
        SetMemory(1200, 800, false);
        Dashboard form = new Dashboard();
        IntPtr memory = Marshal.AllocHGlobal(16);
        try
        {
            form.PrepareForShow(Screen.FromPoint(Cursor.Position));
            Rectangle work = Screen.FromControl(form).WorkingArea;
            Rectangle expected = new Rectangle(work.Left + 10, work.Top + 10,
                Math.Min(1300, work.Width), Math.Min(850, work.Height));
            Marshal.Copy(new int[] { expected.Left, expected.Top, expected.Right, expected.Bottom }, 0, memory, 4);
            Message message = Message.Create(form.Handle, 0x02E0, (IntPtr)(96 | (96 << 16)), memory);
            Call(form, "OnDpiChangedMessage", message);
            Check(form.Bounds == expected, "WM_DPICHANGED reads RECT as left/top/right/bottom, not x/y/width/height");
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
            DisposeDashboard(form);
        }
    }

    private static void CheckDragDpiCacheSequence()
    {
        SetFittingMemory(1200, 800);
        Dashboard form = new Dashboard();
        IntPtr memory = Marshal.AllocHGlobal(16);
        try
        {
            form.PrepareForShow(FitToTrack(new Rectangle(0, 48, 1920, 1032)), 1f);
            Bitmap previous = (Bitmap)Get(form, "_sceneCache");
            Check(previous.PixelFormat == PixelFormat.Format32bppPArgb, "scene cache uses opaque premultiplied pixels");

            InvokeWndProc(form, 0x0231, IntPtr.Zero, IntPtr.Zero); // WM_ENTERSIZEMOVE
            Check((bool)Get(form, "_inSizeMove"), "WM_ENTERSIZEMOVE locks drag state");
            Check(!((Timer)Get(form, "_timer")).Enabled,
                "drag state pauses the background clock");

            // Hold the atomic builder as if a GDI allocation/render is still in progress.
            // OnResize must keep the previous complete frame available to WM_PAINT.
            Set(form, "_sceneCacheRebuilding", true);
            form.ClientSize = new Size(previous.Width + 180, previous.Height + 96);
            using (Bitmap frame = new Bitmap(form.ClientSize.Width, form.ClientSize.Height, PixelFormat.Format32bppPArgb))
            using (Graphics graphics = Graphics.FromImage(frame))
            {
                graphics.Clear(Color.Black);
                Invoke(form, "OnPaint", new PaintEventArgs(graphics, new Rectangle(Point.Empty, frame.Size)));
                Check(frame.GetPixel(0, 0).A == 255 && frame.GetPixel(frame.Width - 1, frame.Height - 1).A == 255,
                    "resize fallback paints opaque corners: " + frame.GetPixel(0, 0) + " / " + frame.GetPixel(frame.Width - 1, frame.Height - 1));
                Check(frame.GetPixel(frame.Width / 2, frame.Height / 2).ToArgb() != Color.Black.ToArgb(),
                    "resize fallback has no black center frame");
                CheckOpaque(frame, "in-progress resize fallback");
            }
            Check(object.ReferenceEquals(previous, Get(form, "_sceneCache")), "old scene remains during an unfinished cache swap");
            Set(form, "_sceneCacheRebuilding", false);
            Check((bool)Invoke(form, "RebuildSceneCacheSynchronously"), "new physical cache completes synchronously");
            Bitmap resized = (Bitmap)Get(form, "_sceneCache");
            Check(!object.ReferenceEquals(previous, resized) && resized.Size == form.ClientSize,
                "completed resize atomically replaces the old scene");
            Check((bool)Get(form, "_sceneCacheValid") && (bool)Get(form, "_sceneCacheFrameValid"),
                "completed resize leaves a complete opaque cache");

            Rectangle expected = new Rectangle(form.Bounds.X + 24, form.Bounds.Y + 12,
                form.Bounds.Width, form.Bounds.Height);
            Marshal.Copy(new int[] { expected.Left, expected.Top, expected.Right, expected.Bottom }, 0, memory, 4);
            InvokeWndProc(form, 0x02E0, (IntPtr)(144 | (144 << 16)), memory); // WM_DPICHANGED
            Check(form.Bounds == expected, "WM_DPICHANGED adopts the suggested rectangle during drag");
            Check(Math.Abs((float)Get(form, "_dpiScale") - 1.5f) < 0.001f, "WM_DPICHANGED updates the scale factor");
            Check(((Bitmap)Get(form, "_sceneCache")).Size == form.ClientSize && (bool)Get(form, "_sceneCacheValid"),
                "WM_DPICHANGED finishes a cache for the suggested size");

            InvokeWndProc(form, 0x0232, IntPtr.Zero, IntPtr.Zero); // WM_EXITSIZEMOVE
            Check(!(bool)Get(form, "_inSizeMove"), "WM_EXITSIZEMOVE releases drag state");
            Check((bool)Get(form, "_sceneCacheValid"), "drag exit retains a complete scene");
            Check(form.Bounds == expected && Math.Abs((float)Get(form, "_dpiScale") - 1.5f) < 0.001f,
                "drag exit preserves the system rectangle and the last message DPI");
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
            DisposeDashboard(form);
        }
    }

    private static void CheckMonitorDpiMoves(bool maximized)
    {
        SetMemory(1200, 800, maximized);
        Dashboard form = new Dashboard();
        IntPtr memory = Marshal.AllocHGlobal(16);
        try
        {
            form.PrepareForShow(Screen.FromPoint(Cursor.Position));
            form.Show();
            form.Update();
            Call(form, "ScheduleIdleWarmup");
            Timer[] timers = { (Timer)Get(form, "_timer"), (Timer)Get(form, "_loadingTimer"),
                (Timer)Get(form, "_hoverPaintTimer"), (Timer)Get(form, "_mouseMoveTimer"), (Timer)Get(form, "_warmTimer") };
            foreach (Timer timer in timers) timer.Start();
            InvokeWndProc(form, 0x0231, IntPtr.Zero, IntPtr.Zero);
            InvokeWndProc(form, 0x0231, IntPtr.Zero, IntPtr.Zero); // duplicate enter must not lose timer state
            foreach (Timer timer in timers) Check(!timer.Enabled, "all UI background timers stop while dragging");
            Point previousMouse = (Point)Get(form, "_mouse");
            Call(form, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, 230, 220, 0));
            Call(form, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, 250, 240, 0));
            Call(form, "OnMouseLeave", EventArgs.Empty);
            Check((Point)Get(form, "_mouse") == previousMouse, "native window drag freezes content hover hit testing");
            foreach (Timer timer in timers) Check(!timer.Enabled, "drag mouse messages cannot restart stopped background timers");

            int memoryW = Store.WindowW, memoryH = Store.WindowH;
            long refreshes = form.FullRefreshCount + form.LocalRefreshCount;
            long seen = (long)Get(form, "_seenDataRevision");
            StatsRevision.Bump();
            Call(form, "RefreshFromTimer");
            Check(form.FullRefreshCount + form.LocalRefreshCount == refreshes && (long)Get(form, "_seenDataRevision") == seen,
                "queued clock tick neither invalidates nor consumes data changes during a visible drag");

            Rectangle[] monitors = { FitToTrack(new Rectangle(-2560, 0, 2560, 1392)), FitToTrack(new Rectangle(0, -720, 1280, 720)),
                FitToTrack(new Rectangle(1920, 48, 2560, 1392)), FitToTrack(new Rectangle(0, 0, 1920, 1080)) };
            int[] dpis = { 144, 192, 168, 96 };
            int observed = 0;
            EventHandler checkDuringBounds = delegate
            {
                Bitmap cache = (Bitmap)Get(form, "_sceneCache");
                Check(cache != null && (bool)Get(form, "_sceneCacheFrameValid"), "Bounds callbacks always retain a complete old scene");
                observed++;
            };
            form.LocationChanged += checkDuringBounds;
            form.SizeChanged += checkDuringBounds;
            int regionChanges = 0;
            form.RegionChanged += delegate { regionChanges++; };
            for (int i = 0; i < monitors.Length; i++)
            {
                Rectangle suggested = monitors[i];
                Marshal.Copy(new int[] { suggested.Left, suggested.Top, suggested.Right, suggested.Bottom }, 0, memory, 4);
                InvokeWndProc(form, 0x02E0, (IntPtr)(dpis[i] | (dpis[i] << 16)), memory);
                Check(form.Bounds == suggested, "cross-monitor DPI change adopts exact negative/offset/fullscreen RECT: " + i);
                Check(Math.Abs((float)Get(form, "_dpiScale") - dpis[i] / 96f) < 0.001f
                    && (float)Get(form, "_s") >= dpis[i] / 96f - 0.001f,
                    "DPI factor updates and the drawing scale never drops below it");
                Check(CacheReady(form), "cross-resolution DPI message synchronously builds final physical scene");
                Check((bool)Get(form, "_maximized") == maximized, "DPI messages preserve logical maximize intent");
                if (maximized) Check(form.Region == null, "maximized cross-monitor Region stays null");
                CheckOpaque((Bitmap)Get(form, "_sceneCache"), "cross-monitor completed scene");

                int changes = regionChanges;
                long paints = form.FullPaintCount;
                for (int step = 1; step <= 6; step++)
                    form.Location = new Point(suggested.Left - step, suggested.Top - step);
                Check(form.Location == new Point(suggested.Left - 6, suggested.Top - 6), "drag may touch/cross monitor edges without auto-correction");
                Check(regionChanges == changes && form.FullPaintCount == paints, "pixel moves neither rebuild Region nor repaint complex scenes");
                using (Bitmap frame = new Bitmap(form.ClientSize.Width, form.ClientSize.Height, PixelFormat.Format32bppPArgb))
                using (Graphics graphics = Graphics.FromImage(frame))
                {
                    graphics.Clear(Color.Transparent);
                    Call(form, "OnPaint", new PaintEventArgs(graphics, new Rectangle(Point.Empty, frame.Size)));
                    CheckOpaque(frame, "drag presentation frame");
                }
                Check(form.FullPaintCount == paints, "DWM exposure reuses the prepared drag frame");
                foreach (Timer timer in timers) Check(!timer.Enabled, "painting does not restart timers during drag");
                Check(Store.WindowW == memoryW && Store.WindowH == memoryH, "intermediate resize does not overwrite remembered restore size");
            }
            Check(observed > 0, "real Bounds callbacks inspected the cache during monitor transitions");
            Rectangle finalBounds = form.Bounds;
            InvokeWndProc(form, 0x0232, IntPtr.Zero, IntPtr.Zero);
            Check(form.Bounds == finalBounds && Math.Abs((float)Get(form, "_dpiScale") - 1f) < 0.001f,
                "drag exit does not re-clamp or re-scale the system final geometry");
            foreach (Timer timer in timers) Check(timer.Enabled, "drag exit restores each previously enabled timer");
            Call(form, "RefreshFromTimer");
            Check((long)Get(form, "_seenDataRevision") == StatsRevision.Value, "deferred data revision is consumed after drag ends");
            form.LocationChanged -= checkDuringBounds;
            form.SizeChanged -= checkDuringBounds;
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
            form.Hide();
            DisposeDashboard(form);
        }
    }

    private static void CheckRectangularRegions()
    {
        SetMemory(1200, 800, false);
        Dashboard form = new Dashboard();
        try
        {
            // Keep the normal window smaller than the physical screen so the rounded
            // Region branch is reachable even when a CI desktop is 1024x768 with no taskbar.
            Rectangle work = FitToTrack(new Rectangle(0, 0, 960, 680));
            form.PrepareForShow(work, 1f);
            Check(form.Region != null, "normal window retains its rounded Region");
            int changes = 0;
            form.RegionChanged += delegate { changes++; };
            Call(form, "ApplyWindowRegion");
            Call(form, "ApplyWindowRegion");
            Check(changes == 0, "unchanged size/DPI does not set an equivalent rounded Region again");
            Call(form, "ToggleMaximize");
            Check(form.Region == null, "custom maximize uses a rectangular Region");
            Call(form, "ToggleMaximize");
            Check(form.Region != null, "restore recreates rounded corners");
            Screen screen = Screen.FromControl(form);
            form.Bounds = screen.Bounds;
            Check(form.Region == null, "fullscreen bounds use a rectangular Region");
            form.Bounds = work;
            Call(form, "ApplyWindowRegion");
            form.WindowState = FormWindowState.Maximized;
            Call(form, "ApplyWindowRegion");
            Check(form.Region == null, "native Aero maximize has Region == null even without logical maximize");
        }
        finally { DisposeDashboard(form); }
    }

    private static void CheckFailedSceneSwap()
    {
        SetFittingMemory(1200, 800);
        Dashboard form = new Dashboard();
        try
        {
            form.PrepareForShow(FitToTrack(new Rectangle(0, 0, 1920, 1040)), 1f);
            Bitmap old = (Bitmap)Get(form, "_sceneCache");
            Color oldCenter = old.GetPixel(old.Width / 2, old.Height / 2);
            Font title = (Font)Get(form, "_fH2");
            Set(form, "_fH2", null); // Force the real scene renderer to fail after candidate allocation.
            InvokeWndProc(form, 0x0231, IntPtr.Zero, IntPtr.Zero);
            try
            {
                form.ClientSize = new Size(2560, 1440);
                Check(object.ReferenceEquals(old, Get(form, "_sceneCache")) && (bool)Get(form, "_sceneCacheFrameValid"),
                    "render failure preserves the previous complete bitmap");
                Check(old.GetPixel(old.Width / 2, old.Height / 2) == oldCenter, "failed candidate cannot modify old pixels");
                using (Bitmap frame = new Bitmap(form.ClientSize.Width, form.ClientSize.Height, PixelFormat.Format32bppPArgb))
                using (Graphics graphics = Graphics.FromImage(frame))
                {
                    graphics.Clear(Color.Transparent);
                    Call(form, "OnPaint", new PaintEventArgs(graphics, new Rectangle(Point.Empty, frame.Size)));
                    CheckOpaque(frame, "render-failure old-frame fallback");
                    Rectangle dirty = new Rectangle(frame.Width - 150, frame.Height - 100, 120, 80);
                    graphics.Clear(Color.Magenta);
                    Call(form, "BlitScene", graphics, dirty);
                    Check(frame.GetPixel(0, 0).ToArgb() == Color.Magenta.ToArgb(), "stretched fallback respects the dirty rectangle");
                    Check(frame.GetPixel(dirty.Right - 1, dirty.Bottom - 1).A == 255
                        && frame.GetPixel(dirty.Right - 1, dirty.Bottom - 1).ToArgb() != Color.Magenta.ToArgb(),
                        "stretched fallback paints beyond the old bitmap right/bottom edges");
                }
            }
            finally { Set(form, "_fH2", title); }
            Check((bool)Invoke(form, "RebuildSceneCacheSynchronously") && CacheReady(form), "cache recovers after a transient renderer failure");
            Check(!object.ReferenceEquals(old, Get(form, "_sceneCache")), "successful retry commits a new front frame");
            Set(form, "_sceneCacheValid", false);
            Call(form, "RebuildSceneCacheSynchronously");
            Bitmap spare = (Bitmap)Get(form, "_sceneBackBuffer");
            Set(form, "_sceneCacheValid", false);
            Call(form, "RebuildSceneCacheSynchronously");
            Check(object.ReferenceEquals(spare, Get(form, "_sceneCache")), "steady-size full rebuilds reuse the spare buffer");
            InvokeWndProc(form, 0x0232, IntPtr.Zero, IntPtr.Zero);
        }
        finally { DisposeDashboard(form); }
    }

    private static void CheckNativeMaxDpiMove()
    {
        SetMemory(1200, 800, false);
        Dashboard form = new Dashboard();
        IntPtr memory = Marshal.AllocHGlobal(16);
        try
        {
            form.PrepareForShow(Screen.FromPoint(Cursor.Position));
            form.Show();
            form.WindowState = FormWindowState.Maximized;
            InvokeWndProc(form, 0x0231, IntPtr.Zero, IntPtr.Zero);
            Rectangle suggested = FitToTrack(new Rectangle(-2560, 0, 2560, 1392));
            Marshal.Copy(new int[] { suggested.Left, suggested.Top, suggested.Right, suggested.Bottom }, 0, memory, 4);
            InvokeWndProc(form, 0x02E0, (IntPtr)(144 | (144 << 16)), memory);
            Check(form.WindowState == FormWindowState.Maximized && form.Region == null,
                "native maximized DPI move preserves state and rectangular clipping");
            Check(form.Bounds == suggested, "native maximized DPI move adopts the suggested RECT");
            Check(CacheReady(form), "native maximized DPI move prepares a complete final cache");
            CheckOpaque((Bitmap)Get(form, "_sceneCache"), "native maximized cross-DPI scene");
            InvokeWndProc(form, 0x0232, IntPtr.Zero, IntPtr.Zero);
            Check(form.Bounds == suggested && form.Region == null, "native maximize drag exit keeps the system rectangle");
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
            form.Hide();
            DisposeDashboard(form);
        }
    }

    private static void CheckOpaque(Bitmap bitmap, string label)
    {
        BitmapData data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            byte[] row = new byte[bitmap.Width * 4];
            long lit = 0;
            for (int y = 0; y < bitmap.Height; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                for (int x = 0; x < row.Length; x += 4)
                {
                    if (row[x + 3] != 255) throw new Exception(label + ": unpainted alpha at " + x / 4 + "," + y);
                    if (row[x] != 0 || row[x + 1] != 0 || row[x + 2] != 0) lit++;
                }
            }
            Check(lit > (long)bitmap.Width * bitmap.Height * 99 / 100, label + ": complete opaque frame with no black blank area");
        }
        finally { bitmap.UnlockBits(data); }
    }

    private static void CheckFirstBlit(Dashboard form)
    {
        Rectangle bounds = form.Bounds;
        FormWindowState state = form.WindowState;
        long renders = form.FullPaintCount;
        Bitmap cache = (Bitmap)Get(form, "_sceneCache");
        using (Bitmap frame = new Bitmap(form.ClientSize.Width, form.ClientSize.Height, PixelFormat.Format32bppPArgb))
        using (Graphics graphics = Graphics.FromImage(frame))
        {
            graphics.Clear(Color.Magenta);
            Call(form, "BlitScene", graphics, new Rectangle(Point.Empty, frame.Size));
            Check(form.FullPaintCount == renders, "prepared first frame blits without rebuilding");
            Check(form.Bounds == bounds && form.WindowState == state, "prepared first frame never changes geometry/state");
            foreach (Point point in new Point[] { Point.Empty, new Point(frame.Width - 1, 0),
                new Point(0, frame.Height - 1), new Point(frame.Width - 1, frame.Height - 1),
                new Point(frame.Width - 37, frame.Height - 43), new Point(frame.Width / 2, frame.Height / 2) })
                Check(frame.GetPixel(point.X, point.Y) == cache.GetPixel(point.X, point.Y), "first blit reaches the right/bottom edges at 1:1 pixels");
            // Hidden previews can change page/filter state after Load; the visible-only shortcut
            // must not suppress their requested full render (SegmentTrayTests regression).
            Call(form, "OnPaint", new PaintEventArgs(graphics, new Rectangle(Point.Empty, frame.Size)));
            Check(form.FullPaintCount == renders + 1, "offscreen preview still renders current page/filter state");
        }
    }

    private static void CheckCache(Dashboard form, string label)
    {
        Check(CacheReady(form), label + ": complete cache exactly matches physical ClientSize");
        Bitmap cache = (Bitmap)Get(form, "_sceneCache");
        Check(cache.GetPixel(cache.Width - 1, cache.Height - 1).A == 255, label + ": bottom/right pixel fully painted");
    }

    private static bool CacheReady(Dashboard form)
    {
        Bitmap cache = (Bitmap)Get(form, "_sceneCache");
        return cache != null && cache.Size == form.ClientSize && (bool)Get(form, "_sceneCacheValid");
    }

    private sealed class PresentationProbe : NativeWindow
    {
        private readonly Dashboard form;
        private bool displayed, awaitingPaint;
        private Rectangle bounds;
        private FormWindowState state;
        internal int ShowCount, FirstPaintCount, GeometryChanges;
        internal string Failure;

        internal PresentationProbe(Dashboard dashboard) { form = dashboard; }

        protected override void WndProc(ref Message message)
        {
            bool firstPaint = false;
            long renders = form.FullPaintCount;
            if (message.Msg == 0x0018)
            {
                displayed = message.WParam != IntPtr.Zero;
                if (displayed)
                {
                    ShowCount++;
                    awaitingPaint = true;
                    bounds = form.Bounds;
                    state = form.WindowState;
                    if (!CacheReady(form)) Failure = "cache is incomplete before WM_SHOWWINDOW";
                }
            }
            if (message.Msg == 0x000F && awaitingPaint)
            {
                firstPaint = true;
                awaitingPaint = false;
                FirstPaintCount++;
                if (!CacheReady(form)) Failure = "cache is incomplete before first WM_PAINT";
            }
            base.WndProc(ref message);
            if (firstPaint && form.FullPaintCount != renders) Failure = "first visible WM_PAINT rebuilt the prepared scene";
            if (displayed && (form.Bounds != bounds || form.WindowState != state)) GeometryChanges++;
        }
    }

    private static void SetMemory(int width, int height, bool maximized)
    {
        Store.WindowW = width;
        Store.WindowH = height;
        Store.WindowMaximized = maximized;
    }

    /// <summary>Leave room above the restored size so a later resize still changes the window on small CI desktops.</summary>
    private static void SetFittingMemory(int width, int height)
    {
        Size max = TrackLimit();
        int fitWidth = max.Width > 240 ? Math.Min(width, max.Width - 240) : width;
        int fitHeight = max.Height > 160 ? Math.Min(height, max.Height - 160) : height;
        SetMemory(Math.Max(640, fitWidth), Math.Max(480, fitHeight), false);
    }

    /// <summary>
    /// WinForms refuses to size a window past SystemInformation.MaxWindowTrackSize, which is
    /// derived from the physical desktop. Hosted CI desktops are small, so cap simulated work
    /// areas to that ceiling; a 2K desktop keeps the original rectangles unchanged.
    /// KMS_TEST_MAX_TRACK=1040x780 lets a local run exercise the small-desktop path.
    /// </summary>
    private static Rectangle FitToTrack(Rectangle rect)
    {
        Size max = TrackLimit();
        if (max.Width > 0 && rect.Width > max.Width) rect.Width = max.Width;
        if (max.Height > 0 && rect.Height > max.Height) rect.Height = max.Height;
        return rect;
    }

    private static Size TrackLimit()
    {
        string raw = Environment.GetEnvironmentVariable("KMS_TEST_MAX_TRACK");
        if (!string.IsNullOrEmpty(raw))
        {
            string[] parts = raw.Split(new char[] { 'x', 'X' });
            int width, height;
            if (parts.Length == 2 && int.TryParse(parts[0], out width) && int.TryParse(parts[1], out height)
                && width > 0 && height > 0)
                return new Size(width, height);
        }
        return SystemInformation.MaxWindowTrackSize;
    }

    private static object Get(Dashboard form, string field) { return typeof(Dashboard).GetField(field, Private).GetValue(form); }
    private static void Set(Dashboard form, string field, object value) { typeof(Dashboard).GetField(field, Private).SetValue(form, value); }
    private static void Call(Dashboard form, string method, params object[] args) { typeof(Dashboard).GetMethod(method, Private).Invoke(form, args); }
    private static object Invoke(object target, string method, params object[] args)
    {
        return target.GetType().GetMethod(method, Private).Invoke(target, args);
    }
    private static void InvokeWndProc(Dashboard form, int message, IntPtr wParam, IntPtr lParam)
    {
        Message value = Message.Create(form.Handle, message, wParam, lParam);
        Invoke(form, "WndProc", value);
    }
    private static void DisposeDashboard(Dashboard form)
    {
        Call(form, "OnFormClosed", new FormClosedEventArgs(CloseReason.None));
        form.Dispose();
    }
    private static void Check(bool ok, string message)
    {
        checks++;
        if (!ok)
        {
            Console.WriteLine("DashboardPresentationTests check failed: " + message);
            throw new Exception(message);
        }
    }
}
