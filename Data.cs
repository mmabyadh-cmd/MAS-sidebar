using System;
using System.Collections.Generic;

namespace PulseBar
{
    public class GpuInfo { public string Name; public double Load, MemUsedGB, MemTotalGB; public double? Temp; public bool HasLoad, HasMemory; }
    public class DriveData { public string Name, VolumeLabel, DriveType, FileSystem; public double Load, TotalGB, UsedGB, FreeGB, ReadBps, WriteBps; public bool HasRead, HasWrite; }
    public class NetData { public string Id, Name, Ip; public double InBps, OutBps, SessionIn, SessionOut; public bool HasRate; }
    public class ProcData { public string Name; public double Cpu, MemMB; public bool HasCpu; }

    public class Snapshot
    {
        public DateTime Time = DateTime.Now;
        public string PcName = "", CpuName = "", TempSource = "";
        public double CpuLoad, ClockMHz;
        public bool HasCpuLoad, HasCpuClock, HasRam, HasProcessData, ClockIsBase;
        public double[] Cores = new double[0];
        public double? Temp, Voltage, PowerW, FanRpm, PingMs;
        public double RamLoad, RamUsedGB, RamFreeGB, RamTotalGB;
        public List<GpuInfo> Gpus = new List<GpuInfo>();
        public List<DriveData> Drives = new List<DriveData>();
        public List<NetData> Nets = new List<NetData>();
        public List<ProcData> TopCpu = new List<ProcData>(), TopMem = new List<ProcData>();
        public bool HasBattery, Charging, PluggedIn;
        public double Battery;
        public int BatterySeconds = -1, ProcessCount;
        public TimeSpan Uptime;
    }

    public struct Sample { public DateTime T; public double V; }

    // Keeps up to one hour of values for each metric, for sparklines and the graph window.
    public class History
    {
        public readonly Dictionary<string, List<Sample>> Series = new Dictionary<string, List<Sample>>();
        public readonly List<string> Keys = new List<string>();

        public void Add(string key, DateTime t, double v)
        {
            List<Sample> l;
            if (!Series.TryGetValue(key, out l)) { l = new List<Sample>(); Series[key] = l; Keys.Add(key); }
            l.Add(new Sample { T = t, V = v });
            while (l.Count > 0 && (t - l[0].T).TotalSeconds > 3600) l.RemoveAt(0);
        }

        // Key format: "Group|Metric|Unit"
        public void Record(Snapshot s)
        {
            DateTime t = s.Time;
            if (s.HasCpuLoad)
            {
                Add("CPU|Load|%", t, s.CpuLoad);
                for (int i = 0; i < s.Cores.Length; i++) Add("CPU|Core " + i + "|%", t, s.Cores[i]);
            }
            if (s.HasCpuClock && !s.ClockIsBase) Add("CPU|Clock|MHz", t, s.ClockMHz);
            if (s.Temp.HasValue) Add("CPU|Temperature|°C", t, s.Temp.Value);
            if (s.Voltage.HasValue) Add("CPU|Voltage|V", t, s.Voltage.Value);
            if (s.PowerW.HasValue) Add("CPU|Power|W", t, s.PowerW.Value);
            if (s.HasRam)
            {
                Add("RAM|Load|%", t, s.RamLoad);
                Add("RAM|Used|GB", t, s.RamUsedGB);
            }
            for (int i = 0; i < s.Gpus.Count; i++)
            {
                if (s.Gpus[i].HasLoad) Add("GPU|" + i + " Load|%", t, s.Gpus[i].Load);
                if (s.Gpus[i].HasMemory) Add("GPU|" + i + " Memory|GB", t, s.Gpus[i].MemUsedGB);
            }
            foreach (DriveData d in s.Drives)
            {
                if (d.HasRead) Add("Drives|" + d.Name + " Read|B/s", t, d.ReadBps);
                if (d.HasWrite) Add("Drives|" + d.Name + " Write|B/s", t, d.WriteBps);
            }
            double i2 = 0, o = 0;
            bool hasNetworkRate = false;
            foreach (NetData n in s.Nets) if (n.HasRate) { i2 += n.InBps; o += n.OutBps; hasNetworkRate = true; }
            if (hasNetworkRate)
            {
                Add("Network|Download|B/s", t, i2);
                Add("Network|Upload|B/s", t, o);
            }
            if (s.PingMs.HasValue) Add("Network|Ping|ms", t, s.PingMs.Value);
            if (s.HasBattery) Add("Battery|Charge|%", t, s.Battery);
        }
    }

    public static class Fmt
    {
        public static string Bytes(double b)
        {
            if (b >= 1073741824) return (b / 1073741824).ToString("0.00") + " GB";
            if (b >= 1048576) return (b / 1048576).ToString("0.0") + " MB";
            if (b >= 1024) return (b / 1024).ToString("0.0") + " kB";
            return b.ToString("0") + " B";
        }
        public static string Bits(double bytesPerSec)
        {
            double b = bytesPerSec * 8;
            if (b >= 1e6) return (b / 1e6).ToString("0.00") + " Mbps";
            if (b >= 1e3) return (b / 1e3).ToString("0.0") + " kbps";
            return b.ToString("0") + " bps";
        }
        public static string Value(double v, string unit)
        {
            if (unit == "B/s") return Bytes(v) + "/s";
            if (unit == "V") return v.ToString("0.00") + " V";
            return v.ToString(unit == "MHz" ? "#,0" : "0.#") + " " + unit;
        }
        public static string Span(TimeSpan t)
        {
            if (t.TotalDays >= 1) return (int)t.TotalDays + "d " + t.Hours + "h " + t.Minutes + "m";
            return t.Hours + "h " + t.Minutes + "m";
        }
    }
}
