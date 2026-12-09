// Battery command layouts adapted from Battery Hub v2.0.12 (MIT).
// See THIRD_PARTY_NOTICES.md. Only explicit device/collection matches can issue a command.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;

namespace KeyMouseStats
{
    internal static class BatteryProtocols
    {
        internal sealed class Rule
        {
            internal string Name, Kind;
            internal int Vendor, Page, Usage = -1;
            internal int[] Products;
            internal Func<BatteryChannel, BatterySample> Read;
            internal bool Matches(BatteryChannel c)
            { return c.Vendor == Vendor && Array.IndexOf(Products, c.Product) >= 0 && c.Page == Page && (Usage < 0 || c.Usage == Usage); }
        }
        internal static BatterySample Level(int n, int charging)
        { return n < 0 || n > 100 ? null : new BatterySample { Level = n, Charging = charging, UtcMs = BatteryAnalysis.NowMs }; }
        internal static byte[] Pad(int length, params byte[] data)
        { byte[] b = new byte[length]; Array.Copy(data, b, Math.Min(length, data.Length)); return b; }
        private static byte[] TrimZero(byte[] f)
        {
            if (f.Length > 1 && f[0] == 0) { byte[] v = new byte[f.Length - 1]; Array.Copy(f, 1, v, 0, v.Length); return v; }
            return f;
        }
        private static BatterySample Exchange(BatteryChannel c, byte[] request, Func<byte[], BatterySample> parse, bool feature, int timeout)
        {
            using (BatteryHid hid = new BatteryHid(c, false))
            {
                // Drain pre-existing input only on vendor command collections, never the keyboard/mouse stream.
                if (!feature && c.Page >= 0xff00) for (int i = 0; i < 32 && hid.Read(0).Length > 0; i++) { }
                hid.Send(request, feature, false);
                Stopwatch wait = Stopwatch.StartNew();
                do
                {
                    byte[] frame;
                    if (feature) { Thread.Sleep(50); frame = hid.Feature(request[0], request.Length); }
                    else frame = hid.Read(Math.Min(100, Math.Max(0, timeout - (int)wait.ElapsedMilliseconds)));
                    if (frame.Length > 0)
                    {
                        BatterySample p = parse(frame); if (p != null) return p;
                    }
                } while (wait.ElapsedMilliseconds < timeout);
            }
            throw new TimeoutException("设备休眠 / 暂时无法读取");
        }
        private static Rule Simple(string name, string kind, int vendor, int[] products, int page, int usage,
            byte[] request, Func<byte[], BatterySample> parse, bool feature)
        {
            return new Rule { Name = name, Kind = kind, Vendor = vendor, Products = products, Page = page, Usage = usage,
                Read = delegate(BatteryChannel c) { return Exchange(c, request, parse, feature, 1300); } };
        }
        internal static readonly Rule[] Rules = MakeRules();
        private static Rule[] MakeRules()
        {
            List<Rule> rules = new List<Rule>();
            Func<byte[], BatterySample> aula = delegate(byte[] raw)
            { byte[] f = TrimZero(raw); return f.Length >= 4 && f[0] == 0x20 && f[1] == 1 && f[2] == 0 && f[3] > 0 && f[3] <= 100 ? Level(f[3], -1) : null; };
            byte[] aulaRequest = Pad(33, 0, 0x20, 1); aulaRequest[32] = 0x21;
            rules.Add(Simple("AULA / EWEADN SONiX", "keyboard", 0x0c45, new int[] { 0xfefe, 0xfdfd }, 0xff60, -1, aulaRequest, aula, false));
            rules.Add(Simple("AULA F108 Pro", "keyboard", 0x05ac, new int[] { 0x024f }, 0xff60, 0x61, aulaRequest, aula, false));
            Func<byte[], BatterySample> sonix = delegate(byte[] raw)
            { byte[] f = TrimZero(raw); return f.Length > 26 && f[0] == 0x55 && f[1] == 0x10 && f[3] == 0 && f[4] == 0 && f[25] > 0 ? Level(f[25], f[26] == 1 || f[26] == 2 ? 1 : 0) : null; };
            rules.Add(Simple("AJAZZ / AULA SONiX", "keyboard", 0x0c45, new int[] { 0xfefc, 0xfef9 }, 0xff80, 1, Pad(33, 0, 0xaa, 0x10, 0x18), sonix, false));
            rules.Add(Simple("Weikav SONiX", "keyboard", 0x0c45, new int[] { 0xfef9 }, 0xff60, -1, Pad(33, 0, 0xaa, 0x10, 0x18), sonix, false));
            rules.Add(Simple("GANSS / SONiX", "keyboard", 0x0c45, new int[] { 0xfefe }, 0xff60, 0x61, Pad(33, 0, 0xaa, 0x10, 0x18), sonix, false));
            Func<byte[], BatterySample> mchose = delegate(byte[] raw)
            { byte[] f = TrimZero(raw); return f.Length > 40 && f[0] == 0xaa && f[1] == 5 && f[5] == 0 && f[6] == 0 && (f[40] & 0x7f) > 0 ? Level(f[40] & 0x7f, (f[40] & 0x80) != 0 ? 1 : 0) : null; };
            rules.Add(Simple("MCHOSE CZ", "keyboard", 0x3837, new int[] { 0x3033 }, 1, 0,
                Pad(65, 0, 0x55, 5, 0, 0x38, 0x38, 0, 0, 0), mchose, false));
            // Compx keyboard receivers: exact ids. Other SinoWealth products use different commands.
            int[] cv = { 0x3554, 0x41e4, 0x391d, 0x258a, 0x379a };
            int[][] cp = { new int[] { 0xfa09 }, new int[] { 0x2001, 0x2004 }, new int[] { 0x2a01, 0x2a02 }, new int[] { 0x027b, 0x024f, 0x027f }, new int[] { 0xa006 } };
            for (int i = 0; i < cv.Length; i++)
                rules.Add(new Rule { Name = "Compx 键盘", Kind = "keyboard", Vendor = cv[i], Products = cp[i], Page = 0xff02, Usage = 2, Read = ReadCompx });
            rules.Add(Simple("ASUS ROG 键盘", "keyboard", 0x0b05, new int[] { 0x196b, 0x1a83, 0x1a85, 0x1c24, 0x1c25, 0x1b3f, 0x1cef, 0x1aae, 0x1b78, 0x1a07 }, 0xff00, 1,
                Pad(65, 0, 0x12, 1), delegate(byte[] raw) { byte[] f = TrimZero(raw); return f.Length > 8 && f[0] == 0x12 && f[1] == 1 && f[5] > 0 ? Level(f[5], f[8] != 0 ? 1 : 0) : null; }, false));
            rules.Add(Simple("ASUS ROG Falchion", "keyboard", 0x0b05, new int[] { 0x193c, 0x193e, 0x1b04 }, 0xff00, 1,
                Pad(65, 0, 0x12, 1), delegate(byte[] raw) { byte[] f = TrimZero(raw); return f.Length > 10 && f[0] == 0x12 && f[1] == 1 && f[10] > 0 ? Level(f[10], -1) : null; }, false));
            rules.Add(Simple("Keychron / SKN Ultra-Link", "mouse", 0x3434, new int[] { 0xd028 }, 0xffc1, 1, Pad(64, 0xb3, 6), ParseKeychron, false));
            rules.Add(Simple("SKN Ultra-Link", "mouse", 0x362d, new int[] { 0xd028 }, 0xffc1, 1, Pad(64, 0xb3, 6), ParseKeychron, false));
            rules.Add(Simple("VGN Keychron", "mouse", 0x391d, new int[] { 0x103c, 0x103d, 0x1045, 0x1023, 0x1024, 0x1042, 0x1043, 0x1025, 0x1026, 0x1a35, 0x1a36, 0x1a3e, 0x1a20, 0x1a21, 0x1a3b, 0x1a3c, 0x1a22, 0x1a23 }, 0xffc1, 1, Pad(64, 0xb3, 6), ParseKeychron, false));
            rules.Add(Simple("MSI VERSA 300 Elite", "mouse", 0x0db0, new int[] { 0x9e22 }, 0xff0d, 0xb0, Pad(65, 0, 0x0f, 0x20),
                delegate(byte[] raw) { byte[] f = TrimZero(raw); return f.Length > 14 && f[0] == 0x0f && f[1] == 0x20 && f[14] > 0 ? Level(f[14] & 0x7f, (f[14] & 0x80) != 0 ? 1 : 0) : null; }, false));
            rules.Add(Simple("1EA7 无线鼠标", "mouse", 0x1ea7, new int[] { 0x0064, 0x0066 }, 0xffb5, 1, new byte[] { 0xb5, 5, 0, 0, 0, 0, 0, 0 },
                delegate(byte[] f) { return f.Length >= 8 && f[0] == 0xb5 ? f[1] == 5 && f[2] == 0x94 && f[6] > 0 ? Level(f[6], -1) : f[1] == 0x67 && f[7] > 0 ? Level(f[7], -1) : null : null; }, false));
            rules.Add(Simple("SteelSeries Rival 3", "mouse", 0x1038, new int[] { 0x1830, 0x1872 }, 0xff00, -1, new byte[] { 0, 0xaa, 1 },
                delegate(byte[] raw) { byte[] f = TrimZero(raw); return f.Length >= 3 && f[0] > 0 && f[0] <= 100 ? Level(f[0], f[2] != 0 ? 1 : 0) : null; }, false));
            Func<byte[], BatterySample> evision = delegate(byte[] f)
            { return f.Length >= 10 && f[1] == 1 && f[2] == 0 && f[8] > 0 ? Level(Math.Min(100, (int)f[8]), f[9] > 0 ? 1 : 0) : null; };
            int[] atk = { 0x108c, 0x108b, 0x1179, 0x11b5, 0x1156 };
            foreach (int page in new int[] { 0xffb2, 0xffb1 })
                rules.Add(new Rule { Name = "ATK NearLink", Kind = "mouse", Vendor = 0x373b, Products = atk, Page = page,
                    Read = delegate(BatteryChannel c)
                    {
                        byte rid = c.Product == 0x108c ? (byte)5 : (byte)4;
                        try { return Exchange(c, Pad(64, rid, 1, 0, 0x1a), evision, false, 1000); }
                        catch (Exception) { return Exchange(c, Pad(64, (byte)(rid == 5 ? 4 : 5), 1, 0, 0x1a), evision, false, 1000); }
                    } });
            int[] mv = { 0x3837, 0x5253, 0x41e4, 0x0bda };
            int[][] mp = { new int[] { 0x1001, 0x4150, 0x4022, 0x100a, 0x100b, 0x100c, 0x1009 }, new int[] { 0x1001, 0x4150, 0x4022 }, new int[] { 0x1101, 0x1102 }, new int[] { 0x4762 } };
            for (int i = 0; i < mv.Length; i++) foreach (int page in new int[] { 0xff01, 0xff0b })
                rules.Add(new Rule { Name = "MCHOSE 鼠标", Kind = "mouse", Vendor = mv[i], Products = mp[i], Page = page, Read = ReadMchose });
            rules.Add(new Rule { Name = "Beken / Xenta", Kind = "mouse", Vendor = 0x1d57, Products = new int[] { 0xfa60, 0xfa61, 0xfa55, 0xfa65, 0x2015 }, Page = 0x0a, Read = ReadBeken });
            rules.Add(new Rule { Name = "Beken / Xenta", Kind = "mouse", Vendor = 0x1d57, Products = new int[] { 0xfa60, 0xfa61, 0xfa55, 0xfa65, 0x2015 }, Page = 0x0b, Read = ReadBeken });
            return rules.ToArray();
        }

        internal static BatterySample ParseKeychron(byte[] f)
        {
            if (f.Length >= 6 && f[0] == 0xb6 && f[1] == 0xe2) return f[3] == 1 && f[5] > 0 ? Level(f[5], f[4] != 0 ? 1 : 0) : null;
            return f.Length > 20 && f[0] == 0xb4 && f[1] == 6 && (f[20] & 0x7f) > 0 ? Level(f[20] & 0x7f, (f[20] & 0x80) != 0 ? 1 : 0) : null;
        }
        internal static BatterySample ParseTelink(byte[] f)
        { return f.Length >= 10 && f[0] == 4 && f[3] == 0x1a && f[8] > 0 ? Level(f[8], f[9] == 1 ? 1 : 0) : null; }
        internal static BatterySample ParseKysona(byte[] f)
        {
            if (f.Length < 8 || f[1] != 4 || f[0] != 8 && f[0] != 9) return null;
            int n = f[6] & 0x7f;
            if (f[0] == 9 && (f[5] == 1 || f[4] == 0x0a) && n <= 10) n *= 10;
            return n > 0 ? Level(n, n < 100 && (f[7] == 1 || (f[6] & 0x80) != 0) ? 1 : 0) : null;
        }
        internal static bool? ParseKysonaStatus(byte[] f)
        {
            if (f.Length < 17 || (f[0] != 8 && f[0] != 9) || f[1] != 3 || f[6] > 1) return null;
            int sum = 0; for (int i = 0; i < 16; i++) sum += f[i];
            return ((0x55 - sum) & 0xff) == f[16] ? (bool?)(f[6] == 1) : null;
        }
        private static BatterySample ReadMchose(BatteryChannel c)
        {
            byte[] request = Pad(21, 0x11); for (int i = 1; i < request.Length; i++) request[i] = 0xff; request[1] = 0xf9;
            return Exchange(c, request, delegate(byte[] f)
            { return f.Length > 12 && f[0] == 0x11 && (f[1] ^ 0xff) == 6 && (f[11] ^ 0xff) > 0 ? Level(f[11] ^ 0xff, (f[12] ^ 0xff) == 1 ? 1 : 0) : null; }, true, 700);
        }
        private static byte[] CompxFrame(byte command, byte argument)
        {
            byte[] b = Pad(20, 0x13, command, argument); int sum = 0; for (int i = 0; i < 19; i++) sum += b[i]; b[19] = (byte)sum; return b;
        }
        internal static BatterySample ParseCompx(byte[] f)
        {
            if (f.Length < 8 || f[0] != 0x13) return null;
            int n, flags;
            if (f[1] == 0x0a && f[2] == 1 && f[4] == 4 && f[5] == 5) { n = f[6]; flags = f[7]; }
            else if (f[1] == 0x4a && f[2] == 1 && f[4] == 2) { n = f[5]; flags = f[6]; }
            else return null;
            return n > 0 ? Level(n, (flags & 0xf0) != 0 && (flags & 0x0f) == 0 ? 1 : 0) : null;
        }
        private static BatterySample ReadCompx(BatteryChannel c)
        {
            for (int mode = 0; mode < 2; mode++)
            {
                using (BatteryHid hid = new BatteryHid(c, false))
                {
                    foreach (byte[] request in new byte[][] { CompxFrame(5, 1), CompxFrame(0x4a, 1), CompxFrame(0x4a, 0) })
                        hid.Send(request, false, mode == 1);
                    Stopwatch watch = Stopwatch.StartNew();
                    while (watch.ElapsedMilliseconds < 1100)
                    { BatterySample p = ParseCompx(hid.Read(100)); if (p != null) return p; }
                }
            }
            throw new TimeoutException("设备休眠 / 暂时无法读取");
        }
        internal static BatterySample ParseBeken(byte[] f, int product)
        {
            if (f.Length < 5 || f[0] != 3 || f[2] != 0x40 && f[2] != 0x41 || f[4] > 100 || f[4] == 0) return null;
            int n = f[4]; if ((product == 0xfa60 || product == 0xfa61) && f[1] == 0x10 && n <= 10) n *= 10;
            return Level(n, f[3] == 3 ? 1 : 0);
        }
        private static BatterySample ReadBeken(BatteryChannel c)
        {
            using (BatteryHid hid = new BatteryHid(c, true))
            {
                Stopwatch watch = Stopwatch.StartNew();
                while (watch.ElapsedMilliseconds < 2500)
                { BatterySample p = ParseBeken(hid.Read(100), c.Product); if (p != null) return p; }
            }
            throw new TimeoutException("设备休眠 / 暂时无法读取");
        }
        private static bool Has(List<BatteryChannel> channels, int page, int usage)
        { return channels.Exists(delegate(BatteryChannel c) { return c.Page == page && (usage < 0 || c.Usage == usage); }); }
        internal static string InferKind(List<BatteryChannel> channels, string declaredKind)
        {
            // A protocol/model declaration wins over a gaming mouse's macro keyboard collection.
            if (declaredKind == "mouse" || declaredKind == "keyboard") return declaredKind;
            foreach (BatteryChannel c in channels)
                if (c.Vendor == 0x320f && c.Product == 0x5088) return "keyboard"; // Wobkey Rainy75 Telink receiver
            string named = "";
            foreach (BatteryChannel c in channels)
            {
                string kind = KindFromName(c.Name);
                if (kind.Length == 0) continue;
                if (named.Length > 0 && named != kind) return "";
                named = kind;
            }
            if (named.Length > 0) return named;
            return KindFromClasses((Has(channels, 1, 6) ? 1 : 0) | (Has(channels, 1, 2) ? 2 : 0));
        }
        internal static string KindFromClasses(int flags) { return flags == 1 ? "keyboard" : flags == 2 ? "mouse" : ""; }
        internal static string KindFromName(string name)
        {
            string text = (name ?? "").ToLowerInvariant();
            bool keyboard = text.Contains("keyboard") || text.Contains("键盘")
                || System.Text.RegularExpressions.Regex.IsMatch(text, @"\bkbd\b");
            bool mouse = text.Contains("mouse") || text.Contains("鼠标") || text.Contains("trackball");
            return keyboard == mouse ? "" : keyboard ? "keyboard" : "mouse";
        }
        private static bool KysonaMatch(BatteryChannel c, List<BatteryChannel> channels)
        {
            if (c.Page != 0xff02 || c.Usage != 2) return false;
            if (c.Vendor == 0x3554 && c.Product != 0xfa09 && c.Product != 0xfa0a) return true;
            if ((c.Vendor == 0x373b || c.Vendor == 0x25a7 || c.Vendor == 0x260d || c.Vendor == 0x379a) && Has(channels, 0xff04, 2)) return true;
            if (c.Vendor == 0x391d && Array.IndexOf(new int[] { 0x1005, 0x1a05, 0x101d, 0x1a1a, 0x1032, 0x102d, 0x1034, 0x1a2f, 0x1035, 0x1a30, 0x1036, 0x1a31, 0x1038, 0x1a32, 0x1039, 0x1a33 }, c.Product) >= 0) return true;
            return Array.IndexOf(new string[] { "3710:5406", "3710:3414", "3710:3510", "3710:3527", "3710:5504", "3710:7507", "33e4:3854", "3367:1961", "14a5:c009", "14a5:c010", "35bb:d3fb" }, c.Vendor.ToString("x4") + ":" + c.Product.ToString("x4")) >= 0;
        }
        private static BatterySample ReadKysona(BatteryChannel c, List<BatteryChannel> channels)
        {
            byte[] request = Pad(17, 8, 4); request[16] = 0x49;
            BatteryChannel answer = channels.Find(delegate(BatteryChannel v) { return v.Page == 0xff01 && v.InputLength > 0; });
            if (answer != null)
            {
                using (BatteryHid reply = new BatteryHid(answer, true))
                using (BatteryHid command = new BatteryHid(c, false))
                {
                    for (int i = 0; i < 32 && reply.Read(0).Length > 0; i++) { }
                    byte[] statusRequest = Pad(17, 8, 3); statusRequest[16] = 0x4a;
                    Stopwatch wait = Stopwatch.StartNew();
                    bool? connected = null; int offlineInRow = 0; long nextPoke = 0;
                    while (wait.ElapsedMilliseconds < 4000)
                    {
                        long now = wait.ElapsedMilliseconds;
                        if (now >= nextPoke)
                        {
                            try { command.Send(statusRequest, c.FeatureLength > 0, false); }
                            catch (Exception) { command.Send(statusRequest, false, true); }
                            if (connected == true || connected == null && now >= 500)
                            {
                                try { command.Send(request, c.FeatureLength > 0, false); }
                                catch (Exception) { command.Send(request, false, true); }
                            }
                            nextPoke = now + 500;
                        }
                        byte[] frame = reply.Read(100);
                        BatterySample p = ParseKysona(frame);
                        if (p != null) return p;
                        bool? status = ParseKysonaStatus(frame);
                        if (status == true) { connected = true; offlineInRow = 0; nextPoke = 0; }
                        else if (status == false) { connected = false; if (++offlineInRow >= 4) throw new TimeoutException("鼠标休眠 / 接收器未连接"); }
                    }
                    throw new TimeoutException("接收器未返回电量报告");
                }
            }
            if (c.InputLength == 0) return Exchange(c, request, ParseKysona, true, 1000);
            try { return Exchange(c, request, ParseKysona, false, 1500); }
            catch (Exception) { return Exchange(c, request, ParseKysona, true, 800); }
        }

        internal static List<BatteryDevice> Read(List<BatteryChannel> channels)
        {
            List<BatteryDevice> result = new List<BatteryDevice>();
            BatteryChannel first = channels[0];
            if (first.Vendor == 0x046d && (Has(channels, 0xff00, 2) || Has(channels, 0xff43, 0x0202) || Has(channels, 0xff43, 0x0302)))
            { return Logitech(channels); }
            BatteryDevice d = Device(first); bool matched = false;
            BatteryChannel telink = channels.Find(delegate(BatteryChannel c) { return c.Page == 0xff1c && c.Usage == 0x92; });
            if (telink != null)
            {
                matched = true; d.Supported = true; d.Source = "Telink / Akko / Wobkey";
                d.Kind = InferKind(channels, "");
                byte[] request = first.Vendor == 0x046a ? new byte[] { 4,0x72,0,0x1a,3,0,0,0x55 } : new byte[] { 4,0,0,0x1a,6,0,0,0 };
                try
                {
                    d.Last = Exchange(telink, request, ParseTelink, false, 1800); d.Online = true; d.Status = "使用中";
                    result.Add(d); return result;
                }
                catch (Exception ex) { d.Status = "暂时无法读取电量 · " + ex.Message; }
            }
            foreach (Rule r in Rules)
            {
                foreach (BatteryChannel c in channels)
                {
                    if (!r.Matches(c)) continue;
                    matched = true; d.Supported = true; d.Source = r.Name; d.Kind = r.Kind;
                    try { d.Last = r.Read(c); if (d.Last != null) { d.Online = true; d.Status = "使用中"; result.Add(d); return result; } }
                    catch (Exception ex) { d.Status = "暂时无法读取电量 · " + ex.Message; }
                }
            }
            foreach (BatteryChannel c in channels)
            {
                if (KysonaMatch(c, channels))
                {
                    matched = true; d.Supported = true; d.Source = "VXE / ATK / Compx"; d.Kind = "mouse";
                    try { d.Last = ReadKysona(c, channels); d.Online = true; d.Status = "使用中"; break; }
                    catch (Exception ex) { d.Status = "暂时无法读取电量 · " + ex.Message; }
                }
            }
            int tid = RazerTransaction(first.Product);
            if (first.Vendor == 0x1532 && tid >= 0)
            {
                matched = true; d.Supported = true; d.Source = "Razer HID"; d.Kind = first.Product >= 0x0200 ? "keyboard" : "mouse";
                foreach (BatteryChannel c in channels)
                {
                    if (c.FeatureLength < 90) continue;
                    try { d.Last = ReadRazer(c, tid); d.Online = true; d.Status = "使用中"; break; }
                    catch (Exception ex) { d.Status = "暂时无法读取电量 · " + ex.Message; }
                }
            }
            if (matched) result.Add(d);
            else if (Has(channels, 0xff02, -1) || first.Name.IndexOf("wireless", StringComparison.OrdinalIgnoreCase) >= 0
                || first.Name.IndexOf("2.4", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                d.Status = "此接收器尚无电量适配"; d.Source = "未适配";
                d.Kind = InferKind(channels, "");
                result.Add(d);
            }
            return result;
        }
        private static BatteryDevice Device(BatteryChannel c)
        {
            string mac = BatteryNative.AncestorMac(c.Instance);
            BatteryDevice d = new BatteryDevice();
            d.Id = mac.Length > 0 ? "bt:" + mac : "hid:" + (c.Serial.Length > 0 ? c.Vendor.ToString("X4") + ":" + c.Product.ToString("X4") + ":" + c.Serial
                : c.Container.Length > 0 ? c.Container : c.Physical.Length > 0 ? KeyboardDeviceIdentity.Fnv(c.Physical).ToString("X16") : KeyboardDeviceIdentity.Fnv(c.Instance).ToString("X16"));
            d.Name = c.Name.Length > 0 ? c.Name : "无线外设 " + c.Vendor.ToString("X4") + ":" + c.Product.ToString("X4");
            d.Vendor = c.Vendor; d.Product = c.Product; d.Container = c.Container; d.Instance = c.Instance;
            return d;
        }

        private static int RazerTransaction(int product)
        {
            int[] old = { 0x001f, 0x0024, 0x0025, 0x0032, 0x003e, 0x003f, 0x0044, 0x0045, 0x007a, 0x007b };
            if (Array.IndexOf(old, product) >= 0) return 0xff;
            if (Array.IndexOf(new int[] { 0x0059, 0x005a, 0x006f, 0x0070, 0x0072, 0x0073, 0x007c, 0x007d, 0x025a }, product) >= 0) return 0x3f;
            if (Array.IndexOf(new int[] { 0x025c, 0x0271, 0x0290, 0x0296, 0x02ba, 0x02d2, 0x02d5 }, product) >= 0) return 0x9f;
            return Array.IndexOf(new int[] { 0x0062,0x0077,0x0080,0x0083,0x0086,0x0088,0x008f,0x0090,0x0094,0x0095,0x009a,0x009c,0x009e,0x009f,0x00a4,0x00a5,0x00a6,0x00a7,0x00a8,0x00aa,0x00ab,0x00af,0x00b0,0x00b3,0x00b4,0x00b6,0x00b7,0x00b8,0x00b9,0x00be,0x00bf,0x00c0,0x00c1,0x00c2,0x00c3,0x00c4,0x00c5,0x00c7,0x00c8,0x00cc,0x00cd,0x00d0,0x00d1,0x00d3,0x00d4,0x00d6,0x00d7,0x00da,0x00db,0x00de,0x00df,0x00e0,0x00e2,0x00e3,0x00e7,0x00e8,0x00ea,0x00eb,0x00e5,0x00e6,0x0258,0x0292,0x0298,0x02b9,0x02cd,0x02d4,0x02d7 }, product) >= 0 ? 0x1f : -1;
        }
        private static byte[] AskRazer(BatteryHid hid, int tid, byte command)
        {
            byte[] r = Pad(91, 0, (byte)tid, 0, 0, 0, 2, 7, command);
            for (int i = 3; i < 89; i++) r[89] ^= r[i];
            hid.Send(r, true, false);
            for (int i = 0; i < 8; i++)
            {
                Thread.Sleep(40); byte[] f = hid.Feature(0, 91);
                if (f.Length >= 91 && f[1] == 2 && f[7] == 7 && f[8] == command) return f;
            }
            throw new TimeoutException();
        }
        private static BatterySample ReadRazer(BatteryChannel c, int tid)
        {
            using (BatteryHid hid = new BatteryHid(c, false))
            {
                byte[] level = AskRazer(hid, tid, 0x80); if (level[10] == 0) throw new TimeoutException();
                int charging = -1;
                try { charging = AskRazer(hid, tid, 0x84)[10] != 0 ? 1 : 0; } catch (Exception) { }
                return Level((int)Math.Round(level[10] * 100.0 / 255), charging);
            }
        }

        private static byte[] LogiCall(BatteryHid hid, int slot, int index, int function, byte[] parameters, int software = 0x0b)
        {
            byte[] r = Pad(20, 0x11, (byte)slot, (byte)index, (byte)((function << 4) | software));
            if (parameters != null) Array.Copy(parameters, 0, r, 4, Math.Min(16, parameters.Length));
            hid.Send(r, false, false); Stopwatch watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 350)
            {
                byte[] f = hid.Read(50);
                if (f.Length < 6 || f[0] != 0x11 || f[1] != slot) continue;
                if (f[2] == 0xff && f[3] == index && f[4] == r[3]) throw new InvalidOperationException("设备不支持该电量特性");
                if (f[2] != index || f[3] != r[3]) continue;
                byte[] data = new byte[f.Length - 4]; Array.Copy(f, 4, data, 0, data.Length); return data;
            }
            throw new TimeoutException();
        }
        private static int LogiFeature(BatteryHid hid, int slot, int feature, int software = 0x0b)
        { return LogiCall(hid, slot, 0, 0, new byte[] { (byte)(feature >> 8), (byte)feature }, software)[0]; }
        internal static BatterySample ParseLogi(int feature, byte[] p)
        {
            if (p.Length < 3) return null;
            if (feature == 0x1004)
            {
                int n = p[0];
                if (n == 0) n = (p[1] & 8) != 0 ? 100 : (p[1] & 4) != 0 ? 50 : (p[1] & 2) != 0 ? 20 : (p[1] & 1) != 0 ? 5 : 0;
                return n > 0 ? Level(p[2] == 3 ? 100 : n, p[2] >= 1 && p[2] <= 3 ? 1 : 0) : null;
            }
            if (feature == 0x1000) return p[0] > 0 || p[2] == 3 ? Level(p[2] == 3 ? 100 : p[0], p[2] >= 1 && p[2] <= 4 ? 1 : 0) : null;
            int mv = p[0] * 256 + p[1];
            int[] volts = { 3500,3690,3730,3760,3790,3830,3870,3920,3980,4060,4190 };
            if (mv < 3000 || mv > 4500) return null;
            double level = 100;
            for (int i = 1; i < volts.Length; i++) if (mv < volts[i]) { level = (i - 1) * 10 + (mv - volts[i - 1]) * 10.0 / (volts[i] - volts[i - 1]); break; }
            return Level(Math.Max(0, Math.Min(100, (int)Math.Round(level))), (p[2] & 0x80) != 0 && (p[2] & 7) < 2 ? 1 : 0);
        }
        private static List<BatteryDevice> Logitech(List<BatteryChannel> channels)
        {
            List<BatteryDevice> rows = new List<BatteryDevice>();
            BatteryChannel c = channels.Find(delegate(BatteryChannel v) { return v.Page == 0xff00 && v.Usage == 2 || v.Page == 0xff43 && (v.Usage == 0x0202 || v.Usage == 0x0302); });
            BatteryDevice fallback = Device(c); fallback.Supported = true; fallback.Source = "Logitech HID++"; fallback.Status = "设备休眠 / 暂时无法读取";
            try
            {
                using (BatteryHid hid = new BatteryHid(c, false))
                {
                    Stopwatch watch = Stopwatch.StartNew();
                    foreach (int slot in new int[] { 255, 1, 2, 3, 4, 5, 6 })
                    {
                        if (watch.ElapsedMilliseconds > 6500) break;
                        foreach (int feature in new int[] { 0x1004, 0x1000, 0x1001 })
                        {
                            try
                            {
                                int index = LogiFeature(hid, slot, feature); if (index == 0) continue;
                                BatterySample p = ParseLogi(feature, LogiCall(hid, slot, index, feature == 0x1004 ? 1 : 0, null)); if (p == null) continue;
                                BatteryDevice d = Device(c); d.Source = feature == 0x1001 ? "Logitech HID++ · 电压估算" : "Logitech HID++";
                                d.Last = p; d.Supported = true; d.Online = true; d.Status = "使用中";
                                d.Id += ":" + slot; d.SharedReceiver = slot != 255;
                                try
                                {
                                    int info = LogiFeature(hid, slot, 3, 0x0c);
                                    if (info > 0)
                                    {
                                        byte[] identity = LogiCall(hid, slot, info, 0, null, 0x0c);
                                        if (identity.Length >= 13 && (identity[1] | identity[2] | identity[3] | identity[4]) != 0)
                                            d.Id = "logi:" + BitConverter.ToString(identity, 7, 6) + ":" + BitConverter.ToString(identity, 1, 4);
                                    }
                                    int name = LogiFeature(hid, slot, 5, 0x0d);
                                    if (name > 0)
                                    {
                                        int length = Math.Min(64, (int)LogiCall(hid, slot, name, 0, null, 0x0d)[0]);
                                        List<byte> bytes = new List<byte>();
                                        for (int at = 0; at < length; at += 16) bytes.AddRange(LogiCall(hid, slot, name, 1, new byte[] { (byte)at }, 0x0d));
                                        if (bytes.Count >= length && length > 0) d.Name = Encoding.UTF8.GetString(bytes.ToArray(), 0, length);
                                        byte[] type = LogiCall(hid, slot, name, 2, null, 0x0d); d.Kind = type[0] == 0 ? "keyboard" : type[0] == 3 ? "mouse" : "";
                                    }
                                }
                                catch (Exception) { }
                                if (d.Kind.Length == 0) d.Kind = InferKind(channels, BatteryProtocols.KindFromName(d.Name));
                                rows.Add(d); break;
                            }
                            catch (TimeoutException) { break; }
                            catch (Exception) { break; }
                        }
                        if (slot == 255 && rows.Count > 0) break;
                    }
                }
            }
            catch (Exception) { }
            if (rows.Count == 0) rows.Add(fallback);
            return rows;
        }
    }
}
