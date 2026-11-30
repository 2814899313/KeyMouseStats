using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using KeyMouseStats;

internal static class HookThreadTests
{
    private static int _checks;
    private static void Check(bool value, string message)
    {
        _checks++;
        if (!value) throw new Exception(message);
    }

    [STAThread]
    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("HookThreadTests", Run);
    }

    private static HookInputPacket Keyboard(int vk, long ticks)
    {
        HookInputPacket packet = new HookInputPacket();
        packet.Kind = HookInputPacket.Keyboard;
        packet.Message = Native.WM_KEYDOWN;
        packet.Vk = (uint)vk;
        packet.Ticks = ticks;
        packet.TickCount = unchecked((int)ticks);
        packet.WallTime = new DateTime(2026, 11, 30, 12, 0, 0).AddTicks(ticks);
        return packet;
    }

    private static HookInputPacket Move(int x, int y, long ticks)
    {
        HookInputPacket packet = new HookInputPacket();
        packet.Kind = HookInputPacket.Mouse;
        packet.Message = Native.WM_MOUSEMOVE;
        packet.FirstX = packet.X = x;
        packet.FirstY = packet.Y = y;
        packet.MoveSamples = 1;
        packet.Ticks = ticks;
        packet.TickCount = unchecked((int)ticks);
        packet.WallTime = new DateTime(2026, 11, 30, 12, 0, 0).AddTicks(ticks);
        return packet;
    }

    private static void Run()
    {
        Check(!Store.PersistenceArmed, "test must not arm persistence");
        Check(!ShadowPipeline.Available, "test must not start the product shadow pipeline");
        Check(!SampleData.Active, "test must not enter sample mode");
        PacketThreadIsolationAndOrder();
        MouseButtonEdgesStayInOneSource();
        OverflowEdgesAndPreciseShadowDistance();
        WakeCanWaitAgain();
        Console.WriteLine("HookThreadTests: " + _checks + " checks passed");
    }

    private static void PacketThreadIsolationAndOrder()
    {
        LowLevelHookThread hooks = new LowLevelHookThread(false);
        try
        {
            Check(hooks.Start(), "private STA pump starts without native hooks");
            Check(hooks.ManagedThreadId != Thread.CurrentThread.ManagedThreadId, "message pump is on its own thread");
            HookInputPacket[] initial = new HookInputPacket[8];
            int initialCount = hooks.Packets.Drain(initial, initial.Length);
            Check(initialCount == 1 && initial[0].Kind == HookInputPacket.Reset, "startup publishes an ordered reset packet");

            const int moveCount = 1000;
            HookInputPacket[] packets = new HookInputPacket[moveCount + 1];
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < moveCount; i++)
            {
                long ticks = start + i * (Stopwatch.Frequency / 1000);
                packets[i] = Move(i, i, ticks);
                if (i == 500) packets[i] = Keyboard(65, ticks);
            }
            // The button/key edge splits move coalescing; later movement remains a separate run.
            packets[moveCount] = Keyboard(66, start + moveCount * (Stopwatch.Frequency / 1000));
            using (ManualResetEvent completed = new ManualResetEvent(false))
            {
                Check(hooks.PublishBatchForTest(packets, completed), "batch post is nonblocking");
                Check(completed.WaitOne(500), "dedicated STA publishes while the caller/UI proxy is blocked");
            }

            // A notification handle can be absent during HWND recreation. Pending packets remain queued.
            Check(hooks.Packets.PendingCount > 0, "packets survive a missing notification HWND");
            using (MessageSink first = new MessageSink())
            {
                hooks.SetNotificationWindow(first.WindowHandle);
                Check(first.WaitForInput(2000), "attaching a new HWND delivers one batched notification");
                hooks.AcknowledgeNotification();
            }
            using (MessageSink recreated = new MessageSink())
            {
                hooks.SetNotificationWindow(IntPtr.Zero);
                HookInputPacket edge = Keyboard(67, start + Stopwatch.Frequency * 2);
                using (ManualResetEvent completed = new ManualResetEvent(false))
                {
                    Check(hooks.PublishBatchForTest(new HookInputPacket[] { edge }, completed), "post after handle detach");
                    Check(completed.WaitOne(2000), "detached packet reached queue");
                }
                hooks.SetNotificationWindow(recreated.WindowHandle);
                Check(recreated.WaitForInput(2000), "recreated HWND is notified reliably");
            }

            // Drain and verify per-step path integration survives move aggregation and event boundaries.
            List<HookInputPacket> drained = new List<HookInputPacket>();
            HookInputPacket[] scratch = new HookInputPacket[257];
            int n;
            while ((n = hooks.Packets.Drain(scratch, scratch.Length)) > 0)
                for (int i = 0; i < n; i++) drained.Add(scratch[i]);
            double path = 0;
            long representedMoves = 0;
            bool havePrevious = false;
            int previousX = 0, previousY = 0, keys = 0, movePackets = 0;
            long lastSequence = 0;
            foreach (HookInputPacket packet in drained)
            {
                Check(packet.Sequence > lastSequence, "packet and coalesced ranges remain ordered");
                lastSequence = packet.LastSequence;
                if (packet.IsMove)
                {
                    representedMoves += packet.MoveSamples;
                    if (havePrevious)
                    {
                        double dx = packet.FirstX - previousX, dy = packet.FirstY - previousY;
                        path += Math.Sqrt(dx * dx + dy * dy);
                    }
                    path += packet.InteriorDistance;
                    previousX = packet.X; previousY = packet.Y; havePrevious = true; movePackets++;
                }
                else if (packet.Kind == HookInputPacket.Keyboard) keys++;
            }
            double expected = (moveCount - 1) * Math.Sqrt(2.0);
            Check(Math.Abs(path - expected) < 0.00001, "integrated path preserves every move step across coalescing: got " + path.ToString("R") + " expected " + expected.ToString("R") + " samples=" + representedMoves + " packets=" + movePackets);
            Check(keys == 3, "keyboard edges are not coalesced or lost");
            Check(movePackets < moveCount, "consecutive move packets are coalesced under load");
            HookInputPacket finalMove = Move(2000, 2000, start + Stopwatch.Frequency * 3);
            using (ManualResetEvent completed = new ManualResetEvent(false))
            {
                Check(hooks.PublishBatchForTest(new HookInputPacket[] { finalMove }, completed), "final Move command posts");
                Check(completed.WaitOne(2000), "final Move is pending before shutdown");
            }
            Check(hooks.Stop(3000), "hook message thread stops and joins");
            Check(hooks.Packets.PendingCount == 1, "shutdown flushes the producer's final coalesced Move");
            HookInputPacket[] finalDrain = new HookInputPacket[2];
            int finalCount = hooks.Packets.Drain(finalDrain, finalDrain.Length);
            Check(finalCount == 1 && finalDrain[0].IsMove && finalDrain[0].X == 2000, "final Move remains available for the UI drain");
            Check(!hooks.PublishForTest(Keyboard(68, start)), "stopped producer rejects new packets");
            hooks.Dispose();
        }
        finally { hooks.Dispose(); }
    }

    private static void OverflowEdgesAndPreciseShadowDistance()
    {
        EventRing ring = new EventRing(2);
        RawInputEvent first = new RawInputEvent(); first.Kind = InputEventKind.KeyDown; first.VkOrButton = 1;
        RawInputEvent second = new RawInputEvent(); second.Kind = InputEventKind.MouseDown; second.VkOrButton = 2;
        RawInputEvent third = new RawInputEvent(); third.Kind = InputEventKind.KeyUp; third.VkOrButton = 3;
        Check(ring.TryEnqueue(ref first) && ring.TryEnqueue(ref second), "primary event ring fills");
        Check(ring.EnqueuePreservingEdges(ref third, false), "critical edge moves to emergency FIFO instead of dropping");
        RawInputEvent[] all = new RawInputEvent[4];
        int count = ring.Drain(all, all.Length);
        Check(count == 3, "all primary and emergency events drain");
        Check(all[0].VkOrButton == 1 && all[1].VkOrButton == 2 && all[2].VkOrButton == 3, "overflow preserves FIFO ordering");
        Check(ring.DroppedCount == 0, "preserved edge does not count as a drop");

        DbWriter writer = (DbWriter)typeof(DbWriter).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic,
            null, new Type[] { typeof(KmsDb), typeof(EventRing) }, null).Invoke(new object[] { null, new EventRing() });
        MethodInfo countMove = typeof(DbWriter).GetMethod("CountMove", BindingFlags.Instance | BindingFlags.NonPublic);
        RawInputEvent move = new RawInputEvent(); move.Kind = InputEventKind.Move; move.MoveDistance = 0.123456789;
        countMove.Invoke(writer, new object[] { move });
        FieldInfo batchField = typeof(DbWriter).GetField("_batch", BindingFlags.Instance | BindingFlags.NonPublic);
        WriteBatch batch = (WriteBatch)batchField.GetValue(writer);
        Check(Math.Abs(batch.MovePx - move.MoveDistance) < 1e-12, "fractional accumulated Move distance survives Shadow processing");
        writer.Dispose();
    }

    private static void MouseButtonEdgesStayInOneSource()
    {
        int downId = Native.MouseButtonId(Native.WM_LBUTTONDOWN, 0);
        int upId = Native.MouseButtonId(Native.WM_LBUTTONUP, 0);
        Check(downId == 1 && upId == downId, "left down/up use the same LL button identity");
        DayRecord day = new DayRecord(); day.Date = DateTime.Today;
        MouseVectorTracker vectors = new MouseVectorTracker();
        vectors.Button(day, 10, downId, true);
        vectors.Move(day, 11, 1, 4, 0, 800);
        vectors.Button(day, 12, upId, false);
        vectors.Move(day, 13, 1, 4, 0, 800);
        Check(day.Cross.Clicks == 1, "button DOWN creates one held transition");
        Check(day.Cross.DragCounts == 4, "button UP ends drag accounting; it is not paired with RawInput DOWN");
    }

    private static void WakeCanWaitAgain()
    {
        EventRing ring = new EventRing(8);
        DbWriter writer = (DbWriter)typeof(DbWriter).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic,
            null, new Type[] { typeof(KmsDb), typeof(EventRing) }, null).Invoke(new object[] { null, ring });
        FieldInfo signalField = typeof(DbWriter).GetField("_signal", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo armedField = typeof(DbWriter).GetField("_wakeArmed", BindingFlags.Instance | BindingFlags.NonPublic);
        AutoResetEvent signal = signalField.GetValue(writer) as AutoResetEvent;
        Check(signal != null, "writer wake uses an auto-reset signal");
        writer.Wake();
        Check(signal.WaitOne(0), "first wake is delivered");
        armedField.SetValue(writer, 0); // Loop performs this after WaitOne.
        Check(!signal.WaitOne(0), "after consumption writer can block again");
        writer.Wake();
        Check(signal.WaitOne(0), "second wake after re-arming is delivered");
        Check(!signal.WaitOne(0), "second signal also resets after one consumer");
        writer.Dispose();
    }

    private sealed class MessageSink : NativeWindow, IDisposable
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostThreadMessage(uint threadId, uint message, IntPtr wParam, IntPtr lParam);
        private readonly ManualResetEvent _ready = new ManualResetEvent(false);
        private readonly AutoResetEvent _notified = new AutoResetEvent(false);
        private readonly Thread _thread;
        private IntPtr _handle;
        private uint _nativeThreadId;
        internal IntPtr WindowHandle { get { return _handle; } }

        internal MessageSink()
        {
            _thread = new Thread(Run); _thread.IsBackground = true; _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            if (!_ready.WaitOne(3000)) throw new Exception("message sink startup timeout");
        }

        private void Run()
        {
            _nativeThreadId = GetCurrentThreadId();
            CreateParams cp = new CreateParams(); cp.Parent = new IntPtr(-3); CreateHandle(cp);
            _handle = Handle; _ready.Set(); Application.Run(); DestroyHandle();
        }

        internal bool WaitForInput(int timeout) { return _notified.WaitOne(timeout); }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == LowLevelHookThread.InputReadyMessage) { _notified.Set(); return; }
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            PostThreadMessage(_nativeThreadId, 0x0012, IntPtr.Zero, IntPtr.Zero); // WM_QUIT
            if (!_thread.Join(3000)) throw new Exception("message sink shutdown timeout");
            _ready.Close(); _notified.Close();
        }
    }
}
