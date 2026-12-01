// ============================================================================
//  键鼠统计 v3.0  Milestone 1 / Step 3  EventRing.cs
//  SPSC 环形缓冲区 + 值类型事件。正常入队/出队无锁;极端硬满使用有序应急 FIFO。
//
//  为什么是 SPSC:
//   低级钩子在专属消息线程复制 HookInputPacket,由 UI 批量消费;
//    统计、Raw Input 分发和本环入队仍只有 UI 一个生产者;
//    消费者是专用后台写线程。SPSC 因此不需要任何锁。
//
//  硬要求:
//   · **零堆分配常态**: RawInputEvent 是 struct,槽位数组在构造时一次性分配;
//     正常入队只做一次结构体拷贝与 volatile 下标发布。
//   · **关键边沿保序**: UI 生产者在硬满时将事件追加到应急 FIFO,不丢键/点击/滚轮。
//   · **Move 背压**: 精确 Move 到达 80% 水位后进入有序应急 FIFO,不丢积分也不越过边沿。
//   · 计数用 unchecked(int 差): 差值恒在 [0, capacity] 内,自然跨越 int 溢出,
//     不需要每 2^31 次事件做一次昂贵的 64 位原子读。
//
//  C# 5: 不使用 $"…" / ?. / => 成员 / nameof / out var / 元组。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Threading;

namespace KeyMouseStats
{
    /// <summary>低级钩子线程到 UI 的值包;不保留系统回调指针或可变统计对象。</summary>
    internal struct HookInputPacket
    {
        internal const int Keyboard = 1, Mouse = 2, Reset = 3;
        internal int Kind, Message, TickCount;
        internal long Ticks, Sequence, LastSequence;
        internal DateTime WallTime;
        internal IntPtr Window;
        internal bool SampleActive;
        internal uint Vk, Scan, Flags, NativeTime, MouseData;
        internal UIntPtr ExtraInfo;
        internal int FirstX, FirstY, X, Y, MoveSamples;
        // 合并相邻 Move 时保存每一步的积分,绝不以首尾直线代替曲线路径。
        internal double InteriorDistance;
        // Reset.Message:1=键盘,2=鼠标;按键种子在安装线程取样,UI 按队列顺序应用。
        internal long Seed0, Seed1, Seed2, Seed3;

        internal bool IsMove { get { return Kind == Mouse && Message == Native.WM_MOUSEMOVE; } }
        internal bool Seeded(int key)
        {
            long word = key < 64 ? Seed0 : key < 128 ? Seed1 : key < 192 ? Seed2 : Seed3;
            return (word & (1L << (key & 63))) != 0;
        }
    }

    /// <summary>
    /// 钩子线程生产、UI 消费。普通路径 SPSC 无锁;极端满仓时进入有序应急队列。
    /// Move 的 10ms 合并在唯一生产线程完成,保留逐步距离积分;键/鼠标边沿永不合并。
    /// </summary>
    internal sealed class HookPacketQueue
    {
        internal const int BacklogWarningThreshold = 8192;
        private const int Capacity = 65536;
        private const int Mask = Capacity - 1;
        private readonly HookInputPacket[] _items = new HookInputPacket[Capacity];
        private readonly object _overflowGate = new object();
        private readonly Queue<HookInputPacket> _overflow = new Queue<HookInputPacket>();
        private volatile bool _overflowing;
        private int _write, _read;
        private int _peak;
        private long _coalesced, _growths;
        internal int PendingCount
        {
            get
            {
                int primary = unchecked(Volatile.Read(ref _write) - Volatile.Read(ref _read));
                if (!_overflowing) return primary;
                lock (_overflowGate) return primary + _overflow.Count;
            }
        }
        internal int PeakPending { get { return Interlocked.CompareExchange(ref _peak, 0, 0); } }
        internal long CoalescedMoves { get { return Interlocked.Read(ref _coalesced); } }
        internal long OverflowGrowths { get { return Interlocked.Read(ref _growths); } }
        internal void NoteCoalescedMove() { Interlocked.Increment(ref _coalesced); }

        internal void Enqueue(HookInputPacket packet)
        {
            if (_overflowing)
            {
                lock (_overflowGate)
                {
                    if (_overflow.Count > 0)
                    {
                        _overflow.Enqueue(packet);
                        int total = unchecked(_write - _read) + _overflow.Count;
                        UpdatePeak(total);
                        return;
                    }
                    _overflowing = false;
                }
            }
            int write = Volatile.Read(ref _write);
            int used = unchecked(write - Volatile.Read(ref _read));
            if (used >= Capacity)
            {
                lock (_overflowGate)
                {
                    if (!_overflowing) Interlocked.Increment(ref _growths);
                    _overflowing = true;
                    _overflow.Enqueue(packet);
                    UpdatePeak(Capacity + _overflow.Count);
                }
                return;
            }
            _items[write & Mask] = packet;
            Volatile.Write(ref _write, unchecked(write + 1));
            UpdatePeak(used + 1);
        }

        internal int Drain(HookInputPacket[] buffer, int maximum)
        {
            if (buffer == null || maximum <= 0) return 0;
            int copied = 0;
            int read = Volatile.Read(ref _read);
            int available = unchecked(Volatile.Read(ref _write) - read);
            int primary = Math.Min(available, Math.Min(maximum, buffer.Length));
            for (int i = 0; i < primary; i++)
            {
                int index = (read + i) & Mask;
                buffer[i] = _items[index]; _items[index] = default(HookInputPacket);
            }
            if (primary > 0) Volatile.Write(ref _read, unchecked(read + primary));
            copied = primary;
            if (copied >= maximum || !_overflowing) return copied;
            lock (_overflowGate)
            {
                while (copied < maximum && copied < buffer.Length && _overflow.Count > 0)
                    buffer[copied++] = _overflow.Dequeue();
                if (_overflow.Count == 0) _overflowing = false;
            }
            return copied;
        }

        private void UpdatePeak(int value)
        {
            int old = Interlocked.CompareExchange(ref _peak, 0, 0);
            while (value > old)
            {
                int seen = Interlocked.CompareExchange(ref _peak, value, old);
                if (seen == old) break;
                old = seen;
            }
        }
    }

    /// <summary>事件种类。与 RawInputEvent.Kind 对应。</summary>
    internal static class InputEventKind
    {
        internal const int KeyDown = 1;
        internal const int KeyUp = 2;
        internal const int MouseDown = 3;
        internal const int Wheel = 4;
        internal const int Move = 5;

        internal static bool IsValid(int kind)
        {
            return kind >= KeyDown && kind <= Move;
        }
    }

    /// <summary>
    /// 一次原始输入事件。必须是值类型:入环时只做一次拷贝,不产生 GC 压力。
    /// </summary>
    // 字段由生产者(钩子)赋值,消费者(写线程)读取。清爽版没有消费者,
    // 编译器会认为这些字段「从未被赋值」而报 CS0649 —— 属误报,这里精确抑制。
    // 注意:C# 5 不允许结构体字段初始化器,所以不能靠 = 0 消除。
#pragma warning disable 0649
    internal struct RawInputEvent
    {
        /// <summary>Stopwatch.GetTimestamp() 的时刻;写线程用锚点换算成墙钟毫秒。</summary>
        public long TimestampTicks;
        /// <summary>事件发生瞬间的前台窗口句柄(GetForegroundWindow 的廉价结果)。</summary>
        public IntPtr Hwnd;
        /// <summary>InputEventKind.*</summary>
        public int Kind;
        /// <summary>按键事件的虚拟键码,或鼠标事件的键位序号(1=左 2=右 3=中 4/5=侧)。</summary>
        public int VkOrButton;
        /// <summary>屏幕坐标 X(鼠标事件);按键事件为 0。</summary>
        public int X;
        /// <summary>屏幕坐标 Y(鼠标事件);按键事件为 0。</summary>
        public int Y;
        /// <summary>滚轮增量(Move 事件为本次移动的像素增量,取整)。</summary>
        public int Delta;
        /// <summary>影子 Move 的精确浮点距离;Delta 保留给旧测试/其他事件。</summary>
        public double MoveDistance;
    }
#pragma warning restore 0649

    /// <summary>无锁 SPSC 环形缓冲区。</summary>
    internal sealed class EventRing
    {
    /// <summary>默认容量。32768 槽 × 约 48 字节 ≈ 1.5 MB,覆盖 8 kHz 鼠标 1 秒以上的突发。</summary>
        internal const int DefaultCapacity = 32768;

        private readonly RawInputEvent[] _slots;
        private readonly int _mask;
        private readonly int _capacity;
        private readonly object _overflowGate = new object();
        private readonly Queue<RawInputEvent> _overflow = new Queue<RawInputEvent>();
        private volatile bool _overflowing;

        /// <summary>生产者推进的写下标。只有生产者写,消费者读。</summary>
        private volatile int _write;
        /// <summary>消费者推进的读下标。只有消费者写,生产者读。</summary>
        private volatile int _read;

        /// <summary>高水位百分比:达到容量的 80% 即进入背压保护。</summary>
        internal const int BackpressurePercent = 80;

        private long _dropped;
        private long _droppedLowPriority;
        private long _enqueued;
        private long _rerouted;

        internal EventRing() : this(DefaultCapacity)
        {
        }

        internal EventRing(int capacity)
        {
            if (capacity < 2) capacity = 2;
            int rounded = 1;
            while (rounded < capacity) rounded <<= 1;
            _capacity = rounded;
            _mask = rounded - 1;
            _slots = new RawInputEvent[rounded];
        }

        internal int Capacity { get { return _capacity; } }

        /// <summary>当前积压数量(近似值:并发下只是快照)。</summary>
        internal int PendingCount
        {
            get
            {
                int primary = unchecked(_write - _read);
                if (!_overflowing) return primary;
                lock (_overflowGate) return primary + _overflow.Count;
            }
        }

        /// <summary>积压达到容量一半。写线程应在此时被提前唤醒。</summary>
        internal bool IsBacklogged { get { return PendingCount >= (_capacity >> 1); } }

        /// <summary>积压达到 80% 高水位:精确 Shadow Move 改走有序应急 FIFO。</summary>
        internal bool IsUnderBackpressure
        {
            get { return PendingCount * 100L >= _capacity * (long)BackpressurePercent; }
        }

        /// <summary>因环满被丢弃的事件总数(硬丢弃,原子读)。</summary>
        internal long DroppedCount { get { return Interlocked.Read(ref _dropped); } }

        /// <summary>
        /// 背压期间主动丢弃的低价值事件数(当前只针对 MouseMove)。
        /// 与硬丢弃分开计数,诊断时能区分「环真的满了」和「主动保护」。
        /// </summary>
        internal long BackpressureDroppedCount { get { return Interlocked.Read(ref _droppedLowPriority); } }

        /// <summary>硬丢弃 + 背压丢弃。</summary>
        internal long TotalDroppedCount { get { return DroppedCount + BackpressureDroppedCount; } }

        /// <summary>成功入队的事件总数。</summary>
        internal long EnqueuedCount { get { return Interlocked.Read(ref _enqueued); } }
        internal long ReroutedCount { get { return Interlocked.Read(ref _rerouted); } }

        /// <summary>
        /// 生产者入队。**绝不阻塞**:环满时丢弃并计数,返回 false。
        /// </summary>
        internal bool TryEnqueue(ref RawInputEvent item)
        {
            return TryEnqueue(ref item, false);
        }

        /// <summary>
        /// 生产者入队,支持低价值事件背压保护。
        ///
        /// lowPriority = true(鼠标连续移动):积压超过 80% 时直接丢弃并计入
        /// BackpressureDroppedCount,把剩余容量留给按键、点击、滚轮与会话边界。
        /// 高价值事件只有在环真的满了(100%)时才硬丢弃,绝不提前让路。
        ///
        /// 两条路径都只做整数比较与一次槽位拷贝,不会阻塞钩子回调。
        /// 移动采样在 StatsWidget 里已按 10 ms 窗口合并,这里再丢只影响
        /// SQLite 阴影库的细粒度路程,文本主链路的累计不受影响。
        /// </summary>
        internal bool TryEnqueue(ref RawInputEvent item, bool lowPriority)
        {
            return TryEnqueueCore(ref item, lowPriority, false);
        }

        /// <summary>仅供 UI 阴影入口:硬满时关键边沿转入有序应急队列,不阻塞消息泵。</summary>
        internal bool EnqueuePreservingEdges(ref RawInputEvent item, bool lowPriority)
        {
            return TryEnqueueCore(ref item, lowPriority, true);
        }

        /// <summary>
        /// 在 Move 背压水位进入有序应急 FIFO,而不是丢掉路程;之后的输入也保持同一 FIFO 顺序。
        /// </summary>
        internal void EnqueuePreservingOrder(ref RawInputEvent item)
        {
            lock (_overflowGate)
            {
                Interlocked.Increment(ref _rerouted);
                _overflowing = true;
                _overflow.Enqueue(item);
            }
            Interlocked.Increment(ref _enqueued);
        }

        private bool TryEnqueueCore(ref RawInputEvent item, bool lowPriority, bool preserveEdges)
        {
            if (_overflowing)
            {
                lock (_overflowGate)
                {
                    if (_overflow.Count > 0)
                    {
                        _overflow.Enqueue(item);
                        Interlocked.Increment(ref _enqueued);
                        return true;
                    }
                    _overflowing = false;
                }
            }
            int write = _write;
            int used = unchecked(write - _read);
            if (used >= _capacity)
            {
                if (!preserveEdges || lowPriority)
                {
                    Interlocked.Increment(ref _dropped);
                    return false;
                }
                lock (_overflowGate)
                {
                    _overflowing = true;
                    _overflow.Enqueue(item);
                }
                Interlocked.Increment(ref _enqueued);
                return true;
            }
            if (lowPriority && used * 100L >= _capacity * (long)BackpressurePercent)
            {
                Interlocked.Increment(ref _droppedLowPriority);
                return false;
            }
            _slots[write & _mask] = item;
            // volatile 写保证槽位内容先于写下标对外可见。
            _write = unchecked(write + 1);
            Interlocked.Increment(ref _enqueued);
            return true;
        }

        /// <summary>消费者出队。空返回 false。</summary>
        internal bool TryDequeue(out RawInputEvent item)
        {
            int read = _read;
            if (read != _write)
            {
                item = _slots[read & _mask];
                _read = unchecked(read + 1);
                return true;
            }
            lock (_overflowGate)
            {
                if (_overflow.Count == 0)
                {
                    _overflowing = false;
                    item = default(RawInputEvent);
                    return false;
                }
                item = _overflow.Dequeue();
                return true;
            }
        }

        /// <summary>
        /// 批量出队到调用方预分配的数组。返回实际取出条数。
        /// 数组由调用方复用,本方法不分配。
        /// </summary>
        internal int Drain(RawInputEvent[] buffer, int max)
        {
            if (buffer == null || max <= 0) return 0;
            if (max > buffer.Length) max = buffer.Length;
            int read = _read;
            int available = unchecked(_write - read);
            int copied = 0;
            if (available > 0)
            {
                copied = Math.Min(max, available);
                for (int i = 0; i < copied; i++) buffer[i] = _slots[(read + i) & _mask];
                _read = unchecked(read + copied);
            }
            if (copied >= max || !_overflowing) return copied;
            lock (_overflowGate)
            {
                while (copied < max && _overflow.Count > 0) buffer[copied++] = _overflow.Dequeue();
                if (_overflow.Count == 0) _overflowing = false;
                return copied;
            }
        }

        /// <summary>测试用:清空并复位计数。运行期不要调用。</summary>
        internal void Clear()
        {
            _write = 0;
            _read = 0;
            lock (_overflowGate) { _overflow.Clear(); _overflowing = false; }
            Interlocked.Exchange(ref _dropped, 0);
            Interlocked.Exchange(ref _droppedLowPriority, 0);
            Interlocked.Exchange(ref _enqueued, 0);
            Interlocked.Exchange(ref _rerouted, 0);
        }
    }
}
