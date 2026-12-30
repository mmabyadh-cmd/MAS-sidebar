using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PulseBar
{
    // All readings come from Windows itself. Temperature, voltage, power and fan speed
    // are read from LibreHardwareMonitor's web server when it is running.
    public class Sensors : IDisposable
    {
        public Settings Config;
        IntPtr query, cPerf, cGpu, cGpuDed, cGpuShared, cRead, cWrite, cThermal;
        long[] prevIdle, prevTotal;
        double baseMHz;
        string cpuName = "";
        readonly Dictionary<string, long[]> netPrev = new Dictionary<string, long[]>();
        readonly Dictionary<string, double[]> netSession = new Dictionary<string, double[]>();
        readonly Stopwatch netClock = new Stopwatch();
        readonly Dictionary<int, double> procPrev = new Dictionary<int, double>();
        readonly Dictionary<int, bool> procDenied = new Dictionary<int, bool>();
        DateTime procTime = DateTime.MinValue, lhmRetry = DateTime.MinValue;
        List<ProcData> topCpu = new List<ProcData>(), topMem = new List<ProcData>();
        int procCount;
        volatile Ping ping;
        double? pingMs;
        List<Adapter> adapters = new List<Adapter>();

        public Sensors(Settings cfg)
        {
            Config = cfg;
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    cpuName = Regex.Replace(((string)k.GetValue("ProcessorNameString", "CPU")), @"\(R\)|\(TM\)|CPU|@.*$", "").Trim();
                    cpuName = Regex.Replace(cpuName, @"\s+", " ");
                    baseMHz = Convert.ToDouble(k.GetValue("~MHz", 0));
                }
            }
            catch (Exception ex) { Log.Write("cpu info: " + ex.Message); }
            try
            {
                Native.PdhOpenQuery(IntPtr.Zero, IntPtr.Zero, out query);
                cPerf = AddCounter(@"\Processor Information(_Total)\% Processor Performance");
                cGpu = AddCounter(@"\GPU Engine(*)\Utilization Percentage");
                cGpuDed = AddCounter(@"\GPU Adapter Memory(*)\Dedicated Usage");
                cGpuShared = AddCounter(@"\GPU Adapter Memory(*)\Shared Usage");
                cRead = AddCounter(@"\LogicalDisk(*)\Disk Read Bytes/sec");
                cWrite = AddCounter(@"\LogicalDisk(*)\Disk Write Bytes/sec");
                cThermal = AddCounter(@"\Thermal Zone Information(*)\High Precision Temperature");
                Native.PdhCollectQueryData(query);
            }
            catch (Exception ex) { Log.Write("pdh init: " + ex.Message); }
            try { adapters = Dxgi.Adapters(); } catch (Exception ex) { Log.Write("dxgi: " + ex.Message); }
        }

        IntPtr AddCounter(string path)
        {
            IntPtr c;
            return Native.PdhAddEnglishCounter(query, path, IntPtr.Zero, out c) == 0 ? c : IntPtr.Zero;
        }

        public Snapshot Read()
        {
            Snapshot s = new Snapshot();
            s.PcName = Environment.MachineName;
            s.CpuName = cpuName;
            try { Native.PdhCollectQueryData(query); } catch { }
            Try("cpu", () => ReadCpu(s));
            Try("memory", () => ReadMemory(s));
            Try("gpu", () => ReadGpu(s));
            Try("drives", () => ReadDrives(s));
            Try("network", () => ReadNetwork(s));
            Try("processes", () => ReadProcesses(s));
            Try("battery", () => ReadBattery(s));
            Try("ping", () => ReadPing(s));
            Try("thermal", () => ReadThermal(s));
            ReadLhm(s);
            s.Uptime = TimeSpan.FromMilliseconds(Native.GetTickCount64());
            return s;
        }

        static void Try(string what, Action a)
        {
            try { a(); } catch (Exception ex) { Log.Write(what + ": " + ex.Message); }
        }

        void ReadCpu(Snapshot s)
        {
            int n = Environment.ProcessorCount, size = 48, len;
            IntPtr buf = Marshal.AllocHGlobal(size * n);
            try
            {
                if (Native.NtQuerySystemInformation(8, buf, size * n, out len) == 0)
                {
                    int count = len / size;
                    long[] idle = new long[count], total = new long[count];
                    double sumIdle = 0, sumTotal = 0;
                    s.Cores = new double[count];
                    for (int i = 0; i < count; i++)
                    {
                        idle[i] = Marshal.ReadInt64(buf, i * size);
                        total[i] = Marshal.ReadInt64(buf, i * size + 8) + Marshal.ReadInt64(buf, i * size + 16); // kernel (includes idle) + user
                        if (prevIdle != null && prevIdle.Length == count)
                        {
                            double di = idle[i] - prevIdle[i], dt = total[i] - prevTotal[i];
                            if (dt > 0) s.Cores[i] = Math.Max(0, Math.Min(100, 100 * (1 - di / dt)));
                            sumIdle += di; sumTotal += dt;
                        }
                    }
                    prevIdle = idle; prevTotal = total;
                    if (sumTotal > 0) { s.CpuLoad = Math.Max(0, Math.Min(100, 100 * (1 - sumIdle / sumTotal))); s.HasCpuLoad = true; }
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            double perf = Value(cPerf);
            if (perf > 0 && baseMHz > 0) { s.ClockMHz = baseMHz * perf / 100; s.HasCpuClock = true; }
            else if (baseMHz > 0) { s.ClockMHz = baseMHz; s.HasCpuClock = true; s.ClockIsBase = true; }
        }

        void ReadMemory(Snapshot s)
        {
            Native.MEMORYSTATUSEX m = new Native.MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
            if (!Native.GlobalMemoryStatusEx(ref m)) return;
            const double G = 1073741824.0;
            if (m.ullTotalPhys == 0) return;
            s.RamTotalGB = m.ullTotalPhys / G;
            s.RamFreeGB = m.ullAvailPhys / G;
            s.RamUsedGB = s.RamTotalGB - s.RamFreeGB;
            s.RamLoad = 100 * s.RamUsedGB / s.RamTotalGB;
            s.HasRam = true;
        }

        void ReadGpu(Snapshot s)
        {
            Dictionary<string, double> engines = Array(cGpu), ded = Array(cGpuDed), shared = Array(cGpuShared);
            foreach (Adapter a in adapters)
            {
                // Sum each engine type over all processes, then take the busiest engine (like Task Manager).
                Dictionary<string, double> byEngine = new Dictionary<string, double>();
                foreach (KeyValuePair<string, double> e in engines)
                {
                    if (e.Key.IndexOf(a.Luid, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    int at = e.Key.IndexOf("_eng_");
                    string type = at >= 0 ? e.Key.Substring(at) : e.Key;
                    double v; byEngine.TryGetValue(type, out v);
                    byEngine[type] = v + e.Value;
                }
                GpuInfo g = new GpuInfo { Name = a.Name };
                g.HasLoad = byEngine.Count > 0;
                foreach (double v in byEngine.Values) g.Load = Math.Max(g.Load, Math.Min(100, v));
                bool dedicated = a.DedicatedGB >= 0.5;
                Dictionary<string, double> memoryCounters = dedicated ? ded : shared;
                foreach (KeyValuePair<string, double> e in memoryCounters)
                    if (e.Key.IndexOf(a.Luid, StringComparison.OrdinalIgnoreCase) >= 0) { g.MemUsedGB += e.Value / 1073741824.0; g.HasMemory = true; }
                g.MemTotalGB = dedicated ? a.DedicatedGB : a.SharedGB;
                g.HasMemory = g.HasMemory && g.MemTotalGB > 0;
                s.Gpus.Add(g);
            }
        }

        static string NormalizeDriveCounter(string name)
        {
            if (name == null) return "";
            return name.Trim().TrimEnd('\\').ToUpperInvariant();
        }

        void ReadDrives(Snapshot s)
        {
            Dictionary<string, double> r = Array(cRead), w = Array(cWrite);
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady || d.TotalSize <= 0) continue;
                    DriveType type = d.DriveType;
                    if (type != DriveType.Fixed && type != DriveType.Removable && type != DriveType.Ram &&
                        !(type == DriveType.Network && Config.IncludeNetworkDrives) &&
                        !(type == DriveType.CDRom && Config.IncludeOpticalDrives)) continue;
                    string n = d.Name.TrimEnd('\\');
                    DriveData x = new DriveData { Name = n, VolumeLabel = d.VolumeLabel, FileSystem = d.DriveFormat };
                    x.DriveType = type == DriveType.Fixed ? "Fixed disk" : type == DriveType.Removable ? "Removable" :
                        type == DriveType.Network ? "Network" : type == DriveType.CDRom ? "Optical" : "RAM disk";
                    x.TotalGB = d.TotalSize / 1073741824.0;
                    x.FreeGB = d.TotalFreeSpace / 1073741824.0;
                    x.UsedGB = (d.TotalSize - d.TotalFreeSpace) / 1073741824.0;
                    x.Load = 100.0 * (d.TotalSize - d.TotalFreeSpace) / d.TotalSize;
                    string driveKey = NormalizeDriveCounter(n);
                    foreach (KeyValuePair<string, double> item in r)
                        if (NormalizeDriveCounter(item.Key) == driveKey) { x.ReadBps = item.Value; x.HasRead = true; break; }
                    foreach (KeyValuePair<string, double> item in w)
                        if (NormalizeDriveCounter(item.Key) == driveKey) { x.WriteBps = item.Value; x.HasWrite = true; break; }
                    s.Drives.Add(x);
                }
                catch (Exception ex) { Log.Write("drive " + d.Name + ": " + ex.Message); }
            }
            s.Drives.Sort((a, b) => String.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        }

        void ReadNetwork(Snapshot s)
        {
            double secs = netClock.IsRunning ? netClock.Elapsed.TotalSeconds : 0;
            netClock.Reset(); netClock.Start();
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                string ip = "";
                foreach (UnicastIPAddressInformation a in ni.GetIPProperties().UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork) { ip = a.Address.ToString(); break; }
                if (ip == "" || (Config.HideIdleAdapters && (ip.StartsWith("169.254.") || Regex.IsMatch(ni.Description, "Virtual|VMware|Hyper-V", RegexOptions.IgnoreCase)))) continue;
                IPv4InterfaceStatistics st = ni.GetIPv4Statistics();
                NetData n = new NetData { Id = ni.Id, Name = ni.Description, Ip = ip };
                long[] prev;
                double[] total;
                if (!netSession.TryGetValue(ni.Id, out total)) netSession[ni.Id] = total = new double[2];
                if (netPrev.TryGetValue(ni.Id, out prev) && secs > 0)
                {
                    double di = Math.Max(0, st.BytesReceived - prev[0]), dout = Math.Max(0, st.BytesSent - prev[1]);
                    n.InBps = di / secs; n.OutBps = dout / secs; n.HasRate = true;
                    total[0] += di; total[1] += dout;
                }
                netPrev[ni.Id] = new long[] { st.BytesReceived, st.BytesSent };
                n.SessionIn = total[0]; n.SessionOut = total[1];
                s.Nets.Add(n);
            }
        }

        void ReadProcesses(Snapshot s)
        {
            double elapsed = (DateTime.UtcNow - procTime).TotalMilliseconds;
            if (!Config.Disabled.Contains("Processes") && elapsed >= 2000)
            {
                Dictionary<string, ProcData> by = new Dictionary<string, ProcData>();
                Dictionary<int, double> now = new Dictionary<int, double>();
                Process[] all = Process.GetProcesses();
                foreach (Process p in all)
                {
                    using (p)
                    {
                        if (p.Id == 0) continue;
                        ProcData d;
                        if (!by.TryGetValue(p.ProcessName, out d)) by[p.ProcessName] = d = new ProcData { Name = p.ProcessName };
                        d.MemMB += p.WorkingSet64 / 1048576.0;
                        if (procDenied.ContainsKey(p.Id)) continue;
                        try
                        {
                            double ms = p.TotalProcessorTime.TotalMilliseconds, old;
                            now[p.Id] = ms;
                            if (procPrev.TryGetValue(p.Id, out old) && elapsed < 60000)
                            {
                                d.Cpu += Math.Max(0, ms - old) / elapsed / Environment.ProcessorCount * 100;
                                d.HasCpu = true;
                            }
                        }
                        catch { procDenied[p.Id] = true; } // protected system process
                    }
                }
                procPrev.Clear();
                foreach (KeyValuePair<int, double> kv in now) procPrev[kv.Key] = kv.Value;
                procTime = DateTime.UtcNow;
                procCount = all.Length;
                List<ProcData> list = new List<ProcData>(by.Values);
                list.Sort((a, b) => b.Cpu.CompareTo(a.Cpu));
                topCpu = list.GetRange(0, Math.Min(Config.ProcessRows, list.Count));
                list.Sort((a, b) => b.MemMB.CompareTo(a.MemMB));
                topMem = list.GetRange(0, Math.Min(Config.ProcessRows, list.Count));
            }
            s.TopCpu = topCpu; s.TopMem = topMem; s.ProcessCount = procCount; s.HasProcessData = procTime != DateTime.MinValue;
        }

        void ReadBattery(Snapshot s)
        {
            PowerStatus p = SystemInformation.PowerStatus;
            if ((p.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) != 0 || p.BatteryLifePercent > 1) return;
            s.HasBattery = true;
            s.Battery = p.BatteryLifePercent * 100;
            s.PluggedIn = p.PowerLineStatus == PowerLineStatus.Online;
            s.Charging = (p.BatteryChargeStatus & BatteryChargeStatus.Charging) != 0;
            s.BatterySeconds = p.BatteryLifeRemaining;
        }

        void ReadPing(Snapshot s)
        {
            if (!Config.PingEnabled || Config.PingHost.Length == 0) return;
            s.PingMs = pingMs;
            if (ping != null) return; // one ping at a time
            Ping p = new Ping();
            ping = p;
            p.PingCompleted += (o, e) =>
            {
                pingMs = (!e.Cancelled && e.Error == null && e.Reply.Status == IPStatus.Success) ? (double?)e.Reply.RoundtripTime : null;
                ping = null;
                p.Dispose();
            };
            try { p.SendAsync(Config.PingHost, 2000, null); }
            catch { ping = null; pingMs = null; p.Dispose(); }
        }

        void ReadThermal(Snapshot s)
        {
            double best = 0;
            foreach (double v in Array(cThermal).Values) best = Math.Max(best, v / 10 - 273.15);
            if (best > 1 && best < 125) { s.Temp = best; s.TempSource = "zone"; }
        }

        void ReadLhm(Snapshot s)
        {
            if (Config.LhmUrl.Length == 0 || DateTime.UtcNow < lhmRetry) return;
            try
            {
                HttpWebRequest q = (HttpWebRequest)WebRequest.Create(Config.LhmUrl);
                q.Timeout = 700; q.ReadWriteTimeout = 700; q.Proxy = null;
                using (WebResponse res = q.GetResponse())
                using (StreamReader rd = new StreamReader(res.GetResponseStream()))
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    js.MaxJsonLength = 8 * 1024 * 1024;
                    Lhm.Apply(js.DeserializeObject(rd.ReadToEnd()), s);
                }
            }
            catch { lhmRetry = DateTime.UtcNow.AddSeconds(30); } // not running: try again later
        }

        double Value(IntPtr counter)
        {
            uint type;
            Native.PDH_FMT_COUNTERVALUE v;
            if (counter == IntPtr.Zero || Native.PdhGetFormattedCounterValue(counter, Native.PDH_FMT_DOUBLE | Native.PDH_FMT_NOCAP100, out type, out v) != 0) return 0;
            return v.doubleValue;
        }

        Dictionary<string, double> Array(IntPtr counter)
        {
            Dictionary<string, double> d = new Dictionary<string, double>();
            if (counter == IntPtr.Zero) return d;
            uint size = 0, count = 0;
            if (Native.PdhGetFormattedCounterArray(counter, Native.PDH_FMT_DOUBLE, ref size, ref count, IntPtr.Zero) != Native.PDH_MORE_DATA) return d;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (Native.PdhGetFormattedCounterArray(counter, Native.PDH_FMT_DOUBLE, ref size, ref count, buf) != 0) return d;
                int step = Marshal.SizeOf(typeof(Native.PDH_ITEM));
                for (int i = 0; i < count; i++)
                {
                    Native.PDH_ITEM it = (Native.PDH_ITEM)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + i * step), typeof(Native.PDH_ITEM));
                    if (it.Value.CStatus <= 1) d[Marshal.PtrToStringUni(it.Name)] = it.Value.doubleValue;
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return d;
        }

        public void Dispose()
        {
            if (query != IntPtr.Zero) Native.PdhCloseQuery(query);
            query = IntPtr.Zero;
        }
    }

    public static class Lhm
    {
        public static void Apply(object root, Snapshot s)
        {
            List<double> clocks = new List<double>();
            double? package = null, anyTemp = null, volt = null, coreVolt = null;
            Walk(root, (id, type, text, v) =>
            {
                bool cpu = id.StartsWith("/intelcpu/") || id.StartsWith("/amdcpu/");
                if (cpu && type == "Temperature" && text.IndexOf("Distance", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    if (text == "CPU Package" || text.StartsWith("Core (Tctl")) package = v;
                    if (!anyTemp.HasValue || v > anyTemp.Value) anyTemp = v;
                }
                else if (cpu && type == "Voltage")
                {
                    if (text == "CPU Core" || text.StartsWith("Core (SVI")) coreVolt = v;
                    if (!volt.HasValue) volt = v;
                }
                else if (cpu && type == "Clock" && (text.StartsWith("CPU Core") || text.StartsWith("Core #"))) clocks.Add(v);
                else if (cpu && type == "Power" && (text == "CPU Package" || text == "Package")) s.PowerW = v;
                else if (type == "Fan" && v > 0 && !s.FanRpm.HasValue) s.FanRpm = v;
                else if (id.StartsWith("/gpu") && type == "Temperature" && s.Gpus.Count > 0)
                {
                    foreach (GpuInfo g in s.Gpus)
                    {
                        string vendor = id.Contains("nvidia") ? "NVIDIA" : id.Contains("intel") ? "Intel" : "AMD";
                        if (g.Name.IndexOf(vendor, StringComparison.OrdinalIgnoreCase) >= 0 && !g.Temp.HasValue) g.Temp = v;
                    }
                }
            });
            double? t = package ?? anyTemp;
            if (t.HasValue) { s.Temp = t; s.TempSource = "LHM"; }
            s.Voltage = coreVolt ?? volt;
            if (clocks.Count > 0)
            {
                double sum = 0;
                foreach (double c in clocks) sum += c;
                s.ClockMHz = sum / clocks.Count;
            }
        }

        static void Walk(object node, Action<string, string, string, double> sensor)
        {
            IDictionary<string, object> d = node as IDictionary<string, object>;
            if (d == null) return;
            object id, type, text, value, children;
            if (d.TryGetValue("SensorId", out id) && d.TryGetValue("Type", out type) && d.TryGetValue("Text", out text) && d.TryGetValue("Value", out value))
            {
                Match m = Regex.Match(Convert.ToString(value), @"-?\d+([.,]\d+)?");
                if (m.Success) sensor(Convert.ToString(id), Convert.ToString(type), Convert.ToString(text), double.Parse(m.Value.Replace(',', '.'), CultureInfo.InvariantCulture));
            }
            if (d.TryGetValue("Children", out children) && children is IEnumerable)
                foreach (object c in (IEnumerable)children) Walk(c, sensor);
        }
    }

    public class Adapter { public string Name, Luid; public double DedicatedGB, SharedGB; }

    // Lists graphics adapters through DXGI so GPU counters can be matched to a name.
    public static class Dxgi
    {
        [DllImport("dxgi.dll")]
        static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int EnumAdapters1(IntPtr self, uint index, out IntPtr adapter);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int GetDesc1(IntPtr self, out Desc desc);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Desc
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public uint VendorId, DeviceId, SubSysId, Revision;
            public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
            public uint LuidLow; public int LuidHigh;
            public uint Flags;
        }

        static Delegate Method(IntPtr obj, int slot, Type t)
        {
            IntPtr table = Marshal.ReadIntPtr(obj);
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, slot * IntPtr.Size), t);
        }

        public static List<Adapter> Adapters()
        {
            List<Adapter> list = new List<Adapter>();
            Guid iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
            IntPtr factory;
            if (CreateDXGIFactory1(ref iid, out factory) != 0) return list;
            EnumAdapters1 next = (EnumAdapters1)Method(factory, 12, typeof(EnumAdapters1));
            for (uint i = 0; i < 16; i++)
            {
                IntPtr a;
                if (next(factory, i, out a) != 0) break;
                Desc d;
                GetDesc1 get = (GetDesc1)Method(a, 10, typeof(GetDesc1));
                if (get(a, out d) == 0 && (d.Flags & 2) == 0 && d.VendorId != 0x1414) // skip software adapters
                    list.Add(new Adapter
                    {
                        Name = d.Description,
                        Luid = string.Format("luid_0x{0:X8}_0x{1:X8}", d.LuidHigh, d.LuidLow),
                        DedicatedGB = d.DedicatedVideoMemory.ToUInt64() / 1073741824.0,
                        SharedGB = d.SharedSystemMemory.ToUInt64() / 1073741824.0
                    });
                Marshal.Release(a);
            }
            Marshal.Release(factory);
            return list;
        }
    }
}
