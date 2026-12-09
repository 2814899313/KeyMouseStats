// Windows HID transport and battery probe subprocess. No third-party runtime or driver install.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace KeyMouseStats
{
    internal sealed class BatteryChannel
    {
        public string Path = "", Instance = "", Container = "", Physical = "", Name = "", Serial = "";
        public int Vendor, Product, Page, Usage, InputLength, OutputLength, FeatureLength;
        public int Interface;
    }

    internal static class BatteryNative
    {
        [StructLayout(LayoutKind.Sequential)] internal struct PropertyKey { public Guid Format; public uint Id; }
        [StructLayout(LayoutKind.Sequential)] private struct InterfaceData { public int Size; public Guid Guid; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] private struct DeviceInfo { public int Size; public Guid Guid; public uint Node; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] private struct Attributes { public int Size; public ushort Vendor, Product, Version; }
        [StructLayout(LayoutKind.Sequential)] private struct Caps
        {
            public ushort Usage, Page, Input, Output, Feature;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort Links, InputButtons, InputValues, InputIndices, OutputButtons, OutputValues, OutputIndices, FeatureButtons, FeatureValues, FeatureIndices;
        }
        internal static PropertyKey Property(string guid, uint id) { return new PropertyKey { Format = new Guid(guid), Id = id }; }
        internal static readonly PropertyKey ContainerKey = Property("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2);
        internal static readonly PropertyKey BatteryKey = Property("104ea319-6ee2-4701-bd47-8ddbf425bbe5", 2);
        internal static readonly PropertyKey ConnectedKey = Property("83da6326-97a6-4088-9453-a1923f573b29", 15);
        internal static readonly PropertyKey NameKey = Property("b725f130-47ef-101a-a5f1-02608c9eebac", 10);
        [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SetupDiGetClassDevsW(ref Guid guid, string enumerator, IntPtr parent, uint flags);
        [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, uint index, ref InterfaceData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref InterfaceData data, IntPtr detail, uint size, out uint required, ref DeviceInfo info);
        [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] internal static extern int CM_Locate_DevNodeW(out uint node, string instance, uint flags);
        [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
        [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Child(out uint child, uint node, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_IDW(uint node, StringBuilder text, int length, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, byte[] buffer, ref int size, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] internal static extern int CM_Get_Device_ID_List_SizeW(out int length, string filter, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] internal static extern int CM_Get_Device_ID_ListW(string filter, char[] buffer, int length, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("hid.dll")] private static extern bool HidD_GetAttributes(SafeFileHandle handle, ref Attributes attributes);
        [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
        [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out Caps caps);
        [DllImport("hid.dll")] private static extern bool HidD_GetProductString(SafeFileHandle handle, byte[] text, int length);
        [DllImport("hid.dll")] private static extern bool HidD_GetSerialNumberString(SafeFileHandle handle, byte[] text, int length);

        internal static byte[] ReadProperty(uint node, PropertyKey key)
        {
            uint type; int size = 1024; byte[] bytes = new byte[size];
            if (CM_Get_DevNode_PropertyW(node, ref key, out type, bytes, ref size, 0) != 0 || size < 0 || size > bytes.Length) return null;
            Array.Resize(ref bytes, size); return bytes;
        }
        internal static string ContainerOf(string instance)
        {
            uint node;
            if (string.IsNullOrEmpty(instance) || CM_Locate_DevNodeW(out node, instance, 0) != 0) return "";
            byte[] bytes = ReadProperty(node, ContainerKey);
            return bytes != null && bytes.Length == 16 ? new Guid(bytes).ToString("D") : "";
        }
        internal static bool SameContainer(string instance, string container, string other)
        {
            if (string.IsNullOrEmpty(instance)) return false;
            if (string.Equals(instance, other, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(container) && string.Equals(ContainerOf(instance), container, StringComparison.OrdinalIgnoreCase)) return true;
            string physical = PhysicalOf(instance);
            return physical.Length > 0 && string.Equals(physical, PhysicalOf(other), StringComparison.OrdinalIgnoreCase);
        }
        internal static string PhysicalOf(string instance)
        {
            uint node;
            if (string.IsNullOrEmpty(instance) || CM_Locate_DevNodeW(out node, instance, 0) != 0) return "";
            string bluetooth = "";
            for (int i = 0; i < 10; i++)
            {
                StringBuilder b = new StringBuilder(1024);
                if (CM_Get_Device_IDW(node, b, b.Capacity, 0) == 0)
                {
                    string id = b.ToString();
                    if (id.StartsWith("USB\\VID_", StringComparison.OrdinalIgnoreCase) && id.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) < 0) return id.ToUpperInvariant();
                    if (id.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) && MacOf(id).Length > 0) bluetooth = "BT:" + MacOf(id);
                }
                uint parent; if (CM_Get_Parent(out parent, node, 0) != 0) break; node = parent;
            }
            return bluetooth;
        }
        internal static List<string> ParentsOf(string instance)
        {
            List<string> ids = new List<string>(); uint node;
            if (string.IsNullOrEmpty(instance) || CM_Locate_DevNodeW(out node, instance, 0) != 0) return ids;
            for (int i = 0; i < 10; i++)
            {
                StringBuilder b = new StringBuilder(1024);
                if (CM_Get_Device_IDW(node, b, b.Capacity, 0) == 0) ids.Add(b.ToString());
                uint parent; if (CM_Get_Parent(out parent, node, 0) != 0) break; node = parent;
            }
            return ids;
        }
        internal static string IdOfNode(uint node)
        { StringBuilder b = new StringBuilder(1024); return CM_Get_Device_IDW(node, b, b.Capacity, 0) == 0 ? b.ToString() : ""; }
        internal static string MacOf(string instance)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(instance ?? "", @"(?:DEV_|&)([0-9A-F]{12})(?:\\|_|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.ToUpperInvariant() : "";
        }
        internal static string AncestorMac(string instance)
        {
            uint node;
            if (CM_Locate_DevNodeW(out node, instance, 0) != 0) return "";
            for (int i = 0; i < 8; i++)
            {
                StringBuilder b = new StringBuilder(1024);
                if (CM_Get_Device_IDW(node, b, b.Capacity, 0) == 0)
                { string mac = MacOf(b.ToString()); if (mac.Length > 0) return mac; }
                uint parent; if (CM_Get_Parent(out parent, node, 0) != 0) break; node = parent;
            }
            return "";
        }
        internal static List<BatteryChannel> Enumerate()
        {
            Guid hid; HidD_GetHidGuid(out hid);
            IntPtr set = SetupDiGetClassDevsW(ref hid, null, IntPtr.Zero, 0x12);
            List<BatteryChannel> channels = new List<BatteryChannel>();
            if (set == new IntPtr(-1)) return channels;
            try
            {
                for (uint i = 0; i < 512; i++)
                {
                    InterfaceData data = new InterfaceData(); data.Size = Marshal.SizeOf(data);
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, i, ref data)) break;
                    DeviceInfo dev = new DeviceInfo(); dev.Size = Marshal.SizeOf(dev);
                    uint needed;
                    SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out needed, ref dev);
                    if (needed < 8 || needed > 65536) continue;
                    IntPtr detail = Marshal.AllocHGlobal((int)needed);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, needed, out needed, ref dev)) continue;
                        string path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                        using (SafeFileHandle file = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                        {
                            if (file.IsInvalid) continue;
                            Attributes a = new Attributes(); a.Size = Marshal.SizeOf(a);
                            if (!HidD_GetAttributes(file, ref a)) continue;
                            Caps caps; IntPtr parsed;
                            if (!HidD_GetPreparsedData(file, out parsed)) continue;
                            try { if (HidP_GetCaps(parsed, out caps) < 0) continue; }
                            finally { HidD_FreePreparsedData(parsed); }
                            BatteryChannel c = new BatteryChannel();
                            c.Path = path; c.Instance = KeyboardDeviceIdentity.NormalizePath(path);
                            StringBuilder nodeId = new StringBuilder(1024);
                            if (CM_Get_Device_IDW(dev.Node, nodeId, nodeId.Capacity, 0) == 0) c.Instance = nodeId.ToString();
                            c.Container = ContainerOf(c.Instance); c.Vendor = a.Vendor; c.Product = a.Product;
                            c.Physical = PhysicalOf(c.Instance);
                            if (string.IsNullOrEmpty(c.Physical)) c.Physical = c.Container;
                            c.Page = caps.Page; c.Usage = caps.Usage; c.InputLength = caps.Input;
                            c.OutputLength = caps.Output; c.FeatureLength = caps.Feature;
                            byte[] text = new byte[512];
                            if (HidD_GetProductString(file, text, text.Length)) c.Name = Encoding.Unicode.GetString(text).TrimEnd('\0');
                            Array.Clear(text, 0, text.Length);
                            if (HidD_GetSerialNumberString(file, text, text.Length)) c.Serial = Encoding.Unicode.GetString(text).TrimEnd('\0');
                            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(path, @"&mi_([0-9a-f]{2})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            c.Interface = m.Success ? int.Parse(m.Groups[1].Value, NumberStyles.HexNumber) : -1;
                            channels.Add(c);
                        }
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return channels;
        }
    }

    // All allocations survive until an overlapped operation has completed or been cancelled.
    // Synchronous HID feature calls are bounded by the parent process' watchdog.
    internal sealed class BatteryHid : IDisposable
    {
        private readonly SafeFileHandle _file;
        private readonly BatteryChannel _channel;
        [StructLayout(LayoutKind.Sequential)] private struct Overlapped { public IntPtr Internal, InternalHigh; public uint Offset, OffsetHigh; public IntPtr Event; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateEventW(IntPtr attrs, bool manual, bool initial, string name);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadFile(SafeFileHandle file, IntPtr buffer, int count, IntPtr read, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool WriteFile(SafeFileHandle file, IntPtr buffer, int count, IntPtr written, IntPtr overlapped);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetOverlappedResult(SafeFileHandle file, IntPtr overlapped, out uint count, bool wait);
        [DllImport("kernel32.dll")] private static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlapped);
        [DllImport("hid.dll", SetLastError = true)] private static extern bool HidD_GetFeature(SafeFileHandle file, byte[] buffer, int length);
        [DllImport("hid.dll", SetLastError = true)] private static extern bool HidD_SetFeature(SafeFileHandle file, byte[] buffer, int length);
        [DllImport("hid.dll", SetLastError = true)] private static extern bool HidD_SetOutputReport(SafeFileHandle file, byte[] buffer, int length);
        internal BatteryHid(BatteryChannel channel, bool readOnly)
        {
            _channel = channel;
            _file = BatteryNative.CreateFileW(channel.Path, readOnly ? 0x80000000u : 0xc0000000u, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
            if (_file.IsInvalid) { _file.Dispose(); throw new InvalidOperationException("无法打开设备接口"); }
        }
        internal byte[] Read(int timeout)
        {
            if (_channel.InputLength < 1) return new byte[0];
            return Transfer(null, _channel.InputLength, timeout);
        }
        private byte[] Transfer(byte[] send, int size, int timeout)
        {
            if (size < 1 || size > 8192) throw new InvalidOperationException("HID 报告长度无效");
            IntPtr buffer = Marshal.AllocHGlobal(size), ov = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Overlapped)));
            IntPtr ev = CreateEventW(IntPtr.Zero, true, false, null);
            try
            {
                Marshal.StructureToPtr(new Overlapped { Event = ev }, ov, false);
                if (send != null) Marshal.Copy(send, 0, buffer, size);
                bool ok = send == null ? ReadFile(_file, buffer, size, IntPtr.Zero, ov) : WriteFile(_file, buffer, size, IntPtr.Zero, ov);
                if (!ok && Marshal.GetLastWin32Error() != 997) throw new InvalidOperationException("HID 读写失败");
                if (!ok && WaitForSingleObject(ev, (uint)Math.Max(0, timeout)) != 0)
                {
                    CancelIoEx(_file, ov);
                    uint ignored; GetOverlappedResult(_file, ov, out ignored, true);
                    return new byte[0];
                }
                uint count;
                if (!GetOverlappedResult(_file, ov, out count, true)) throw new InvalidOperationException("HID 设备已断开");
                byte[] result = new byte[Math.Min(size, (int)count)];
                Marshal.Copy(buffer, result, 0, result.Length); return result;
            }
            finally { CloseHandle(ev); Marshal.FreeHGlobal(ov); Marshal.FreeHGlobal(buffer); }
        }
        internal void Send(byte[] request, bool feature, bool control)
        {
            int length = Math.Max(request.Length, feature ? _channel.FeatureLength : _channel.OutputLength);
            if (length > 8192) throw new InvalidOperationException("报告过长");
            byte[] buffer = new byte[length]; Array.Copy(request, buffer, request.Length);
            if (feature)
            { if (!HidD_SetFeature(_file, buffer, buffer.Length)) throw new InvalidOperationException("设备拒绝电量请求"); }
            else if (control)
            { if (!HidD_SetOutputReport(_file, buffer, buffer.Length)) throw new InvalidOperationException("设备拒绝控制请求"); }
            else if (Transfer(buffer, buffer.Length, 600).Length == 0) throw new TimeoutException("电量请求超时");
        }
        internal byte[] Feature(int report, int size)
        {
            byte[] buffer = new byte[Math.Max(size, _channel.FeatureLength)];
            if (buffer.Length == 0 || buffer.Length > 8192) throw new InvalidOperationException("报告长度无效");
            buffer[0] = (byte)report;
            if (!HidD_GetFeature(_file, buffer, buffer.Length)) throw new InvalidOperationException("读取 Feature 报告失败");
            return buffer;
        }
        public void Dispose() { _file.Dispose(); }
    }

    internal static class BatteryProbeWorker
    {
        internal static void PrepareOutput()
        {
            // A windowed subprocess has redirected pipes, but no console. Setting
            // Console.OutputEncoding calls SetConsoleOutputCP and throws there.
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
            Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
        }
        internal static string Encode(BatteryDevice d)
        {
            BatterySample p = d.Last;
            return "BAT1|" + BatteryHistoryStore.Enc(d.Id) + "|" + BatteryHistoryStore.Enc(d.Name) + "|" + d.Kind
                + "|" + BatteryHistoryStore.Enc(d.Source) + "|" + BatteryHistoryStore.Enc(d.Container) + "|" + BatteryHistoryStore.Enc(d.Instance)
                + "|" + d.Vendor + "|" + d.Product + "|" + (d.Supported ? 1 : 0) + "|" + (d.Online ? 1 : 0)
                + "|" + BatteryHistoryStore.Enc(d.Status) + "|" + (p == null ? -1 : p.Level) + "|" + (p == null ? -1 : p.Charging)
                + "|" + (p == null ? 0 : p.UtcMs) + "|" + (d.SharedReceiver ? 1 : 0);
        }
        internal static bool TryDecode(string text, out BatteryDevice d)
        {
            d = null;
            if (text == null || !text.StartsWith("BAT1|", StringComparison.Ordinal)) return false;
            try
            {
                string[] a = text.Split('|'); if (a.Length != 16) return false;
                BatteryDevice b = new BatteryDevice();
                b.Id = BatteryHistoryStore.Dec(a[1]); b.Name = BatteryHistoryStore.Dec(a[2]); b.Kind = a[3];
                b.Source = BatteryHistoryStore.Dec(a[4]); b.Container = BatteryHistoryStore.Dec(a[5]); b.Instance = BatteryHistoryStore.Dec(a[6]);
                b.Vendor = int.Parse(a[7], CultureInfo.InvariantCulture); b.Product = int.Parse(a[8], CultureInfo.InvariantCulture);
                b.Supported = a[9] == "1"; b.Online = a[10] == "1"; b.Status = BatteryHistoryStore.Dec(a[11]); b.SharedReceiver = a[15] == "1";
                int level = int.Parse(a[12], CultureInfo.InvariantCulture), charge = int.Parse(a[13], CultureInfo.InvariantCulture);
                long at = long.Parse(a[14], CultureInfo.InvariantCulture);
                if (level >= 0 && level <= 100 && charge >= -1 && charge <= 1 && at > 0)
                    b.Last = new BatterySample { Level = level, Charging = charge, UtcMs = at };
                if (b.Id.Length == 0) return false;
                d = b; return true;
            }
            catch (FormatException) { return false; }
            catch (OverflowException) { return false; }
        }
        internal static void Run()
        {
            PrepareOutput();
            Stopwatch budget = Stopwatch.StartNew();
            List<BatteryChannel> all = BatteryNative.Enumerate();
            Dictionary<string, BatteryDevice> devices = new Dictionary<string, BatteryDevice>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<BatteryChannel>> groups = new Dictionary<string, List<BatteryChannel>>(StringComparer.OrdinalIgnoreCase);
            foreach (BatteryChannel c in all)
            {
                string key = c.Physical.Length > 0 ? c.Physical : c.Container.Length > 0 ? c.Container : c.Serial.Length > 0 ? c.Vendor + ":" + c.Product + ":" + c.Serial
                    : System.Text.RegularExpressions.Regex.Replace(c.Instance, @"&COL[0-9A-F]{2}", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                List<BatteryChannel> list;
                if (!groups.TryGetValue(key, out list)) { list = new List<BatteryChannel>(); groups.Add(key, list); }
                list.Add(c);
            }
            List<List<BatteryChannel>> ordered = new List<List<BatteryChannel>>(groups.Values);
            ordered.Sort(delegate(List<BatteryChannel> a, List<BatteryChannel> b)
            {
                bool ak = a[0].Name.IndexOf("keyboard", StringComparison.OrdinalIgnoreCase) >= 0;
                bool bk = b[0].Name.IndexOf("keyboard", StringComparison.OrdinalIgnoreCase) >= 0;
                return bk.CompareTo(ak);
            });
            foreach (List<BatteryChannel> channels in ordered)
            {
                if (budget.ElapsedMilliseconds > 33000) break;
                foreach (BatteryDevice d in BatteryProtocols.Read(channels))
                    MergeProbeDevice(devices, d);
            }
            ReadWindows(all, devices);
            List<BatteryDevice> orderedDevices = new List<BatteryDevice>(devices.Values);
            orderedDevices.Sort(delegate(BatteryDevice a, BatteryDevice b) { return string.Compare(a.Id, b.Id, StringComparison.Ordinal); });
            foreach (BatteryDevice d in orderedDevices) { Console.WriteLine(Encode(d)); Console.Out.Flush(); }
        }
        internal static void MergeProbeDevice(Dictionary<string, BatteryDevice> devices, BatteryDevice candidate)
        {
            if (!BatteryAnalysis.IsInputDevice(candidate)) return;
            BatteryDevice previous;
            if (!devices.TryGetValue(candidate.Id, out previous)
                || !previous.Supported && candidate.Supported
                || previous.Last == null && candidate.Last != null)
                devices[candidate.Id] = candidate;
        }
        internal static void ListChannels()
        {
            PrepareOutput();
            foreach (BatteryChannel c in BatteryNative.Enumerate())
                Console.WriteLine(c.Vendor.ToString("X4") + ":" + c.Product.ToString("X4") + " page=" + c.Page.ToString("X4") + " usage=" + c.Usage.ToString("X4")
                    + " input=" + c.InputLength + " output=" + c.OutputLength + " feature=" + c.FeatureLength + " interface=" + c.Interface
                    + " node=" + c.Instance + " parents=" + string.Join(" <- ", BatteryNative.ParentsOf(c.Instance).ToArray())
                    + " group=" + (c.Physical.Length > 0 ? KeyboardDeviceIdentity.Fnv(c.Physical).ToString("X16") : "unknown") + " " + c.Name);
        }
        private static void ReadWindows(List<BatteryChannel> channels, Dictionary<string, BatteryDevice> devices)
        {
            const string bluetooth = "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}";
            Dictionary<string, int> classes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            AddWindowsClass(classes, "{4d36e96b-e325-11ce-bfc1-08002be10318}", 1);
            AddWindowsClass(classes, "{4d36e96f-e325-11ce-bfc1-08002be10318}", 2);
            int length;
            if (BatteryNative.CM_Get_Device_ID_List_SizeW(out length, bluetooth, 0x300) != 0 || length < 1 || length > 1048576) return;
            char[] ids = new char[length];
            if (BatteryNative.CM_Get_Device_ID_ListW(bluetooth, ids, length, 0x300) != 0) return;
            foreach (string id in new string(ids).Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
            {
                uint node; if (BatteryNative.CM_Locate_DevNodeW(out node, id, 0) != 0) continue;
                byte[] level = BatteryNative.ReadProperty(node, BatteryNative.BatteryKey);
                if (level == null || level.Length < 1 || level[0] > 100) continue;
                string mac = BatteryNative.MacOf(id);
                string key = mac.Length > 0 ? "bt:" + mac : "win:" + id;
                if (devices.ContainsKey(key)) continue;
                byte[] name = BatteryNative.ReadProperty(node, BatteryNative.NameKey), linked = BatteryNative.ReadProperty(node, BatteryNative.ConnectedKey);
                BatteryDevice d = new BatteryDevice(); d.Id = key; d.Name = name == null ? "蓝牙外设" : Encoding.Unicode.GetString(name).TrimEnd('\0');
                d.Instance = id; d.Container = BatteryNative.ContainerOf(id); d.Source = "Windows 蓝牙"; d.Supported = true;
                d.Online = linked != null && linked.Length > 0 && linked[0] != 0;
                List<BatteryChannel> own = channels.FindAll(delegate(BatteryChannel c) {
                    return d.Container.Length > 0 && c.Container == d.Container
                        || mac.Length > 0 && BatteryNative.AncestorMac(c.Instance) == mac;
                });
                d.Kind = BatteryProtocols.InferKind(own, "");
                if (d.Kind.Length == 0)
                {
                    int flags;
                    if (d.Container.Length > 0 && classes.TryGetValue(d.Container, out flags)) d.Kind = BatteryProtocols.KindFromClasses(flags);
                }
                if (d.Kind.Length == 0) d.Kind = BatteryProtocols.KindFromName(d.Name);
                if (!BatteryAnalysis.IsInputDevice(d)) continue;
                d.Status = d.Online ? "Windows 报告" : "设备未连接 / 休眠";
                if (d.Online) d.Last = new BatterySample { Level = level[0], UtcMs = BatteryAnalysis.NowMs };
                MergeProbeDevice(devices, d);
            }
        }
        private static void AddWindowsClass(Dictionary<string, int> classes, string classId, int flag)
        {
            int length;
            if (BatteryNative.CM_Get_Device_ID_List_SizeW(out length, classId, 0x300) != 0 || length < 1 || length > 1048576) return;
            char[] ids = new char[length];
            if (BatteryNative.CM_Get_Device_ID_ListW(classId, ids, length, 0x300) != 0) return;
            foreach (string id in new string(ids).Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string container = BatteryNative.ContainerOf(id);
                if (container.Length == 0) continue;
                int existing; classes.TryGetValue(container, out existing); classes[container] = existing | flag;
            }
        }
    }
}
