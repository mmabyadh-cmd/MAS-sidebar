using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Web.Script.Serialization;

namespace PulseBar
{
    // Per-line or per-section override chosen by the user.
    public class ItemStyle
    {
        public bool Hidden;
        public string Name = "", Color = "";
    }

    public class Settings
    {
        public static readonly string[] Items = {
            "CPU", "CPU/Name", "CPU/Load", "CPU/Graph", "CPU/Clock", "CPU/Temp", "CPU/Voltage", "CPU/Power", "CPU/Fan", "CPU/Cores",
            "RAM", "RAM/Load", "RAM/Bar", "RAM/Used", "RAM/Free", "RAM/Graph",
            "GPU", "GPU/Name", "GPU/Load", "GPU/Bar", "GPU/Memory", "GPU/Temp", "GPU/Graph",
            "Drives", "Drives/Name", "Drives/Type", "Drives/Usage", "Drives/Bar", "Drives/Capacity", "Drives/Free", "Drives/Used", "Drives/Read", "Drives/Write",
            "Network", "Network/Name", "Network/IP", "Network/In", "Network/Out", "Network/Session", "Network/Graph", "Network/Ping",
            "Battery", "Battery/Charge", "Battery/Bar", "Battery/State", "Battery/Time left",
            "Processes", "Processes/By CPU", "Processes/By memory" };

        public Dictionary<string, ItemStyle> Custom = new Dictionary<string, ItemStyle>();
        public string LabelColor = "", HeaderStyle = "Clean", BarStyle = "Segments", GraphStyle = "Area", BackImage = "", CustomText = "";
        public int BarHeight = 7, ClockSize = 240, RowSpacing = 1, GraphHeight = 24, CoreColumns = 0, ProcessRows = 5, ScanStrength = 14, ImageOpacity = 35;
        public bool TextShadow = true, UpperHeaders = false, EdgeLine = true, ShowDate = true, ShowUptime = true;
        public bool ShowClockSeconds = true;
        public static readonly string[] AllMonitors = { "CPU", "RAM", "GPU", "Drives", "Network", "Battery", "Processes" };
        public static readonly string[] HotkeyNames = { "Toggle", "Show", "Hide", "Switch Edge", "Switch Screen", "Reserve Space", "Reload", "Close", "Click Through" };

        // General
        public string Dock = "Right";
        public int Screen = 0;
        public bool ReserveSpace = true, AlwaysOnTop = true, YieldToFullScreen = false, RunAtStartup = false;
        public bool IncludeNetworkDrives = false, IncludeOpticalDrives = true;
        // Advanced
        public double UiScale = 1.0;
        public int OffsetX = 0, OffsetY = 0, PollingMs = 1000;
        public bool TrayIcon = true, ToolWindow = true, ClickThrough = false, HideAtStartup = false, CollapseMenu = false;
        // Customize
        public int Width = 220, FontSize = 12, BlurOpacity = 88;
        public string BackColor = "#030A05", FontColor = "#C8FFD4", AccentColor = "#00FF66", AlertColor = "#FF3B3B";
        public string BackgroundStyle = "Glass";
        public string Theme = "Matrix", FontName = "Consolas", TitleText = "{user}@{host}:~$";
        public bool Scanlines = true, PrivacyMode = false;
        public int Version = 0;
        public string TextAlign = "Left", DateFormat = "dddd, MMMM d, yyyy";
        public bool AlertBlink = true, ShowPcName = true, ShowClock = true, Clock24 = true, Sparklines = true;
        // Alerts and extras
        public int WarnCpu = 90, WarnTemp = 85, WarnRam = 90, WarnDisk = 90, WarnBattery = 20;
        public bool Notify = true, LogCsv = false, HideIdleAdapters = true, PingEnabled = false;
        public string PingHost = "1.1.1.1", LhmUrl = "http://127.0.0.1:8085/data.json";
        // Monitors and hotkeys
        public List<string> Order = new List<string>();
        public List<string> Disabled = new List<string>();
        public List<string> Collapsed = new List<string>();
        public List<string> Hotkeys = new List<string>();

        // name, background, text, accent, alert, font
        public static readonly string[][] Themes = {
            new string[] { "Matrix", "#030A05", "#C8FFD4", "#00FF66", "#FF3B3B", "Consolas" },
            new string[] { "Cyberpunk", "#0D0221", "#E8E6FF", "#FF2BD6", "#FFD60A", "Consolas" },
            new string[] { "Amber CRT", "#120B00", "#FFD58A", "#FFB000", "#FF4136", "Lucida Console" },
            new string[] { "Ice Terminal", "#04101A", "#DDF4FF", "#00D9FF", "#FF5C7A", "Consolas" },
            new string[] { "Dracula", "#282A36", "#F8F8F2", "#BD93F9", "#FF5555", "Consolas" },
            new string[] { "Midnight", "#0B0F17", "#FFFFFF", "#38BDF8", "#FF4136", "Segoe UI" } };

        public void ApplyTheme(string name)
        {
            foreach (string[] t in Themes)
                if (t[0] == name) { Theme = name; BackColor = t[1]; FontColor = t[2]; AccentColor = t[3]; AlertColor = t[4]; FontName = t[5]; }
        }

        // Only looks are shared in theme files, so importing one cannot change what the app runs or contacts.
        static readonly string[] Look = { "Theme", "BackColor", "FontColor", "AccentColor", "AlertColor", "FontName", "FontSize", "Width",
            "BlurOpacity", "TextAlign", "TitleText", "Scanlines", "Sparklines", "AlertBlink", "Custom", "LabelColor", "HeaderStyle", "BarStyle",
            "GraphStyle", "BarHeight", "ClockSize", "RowSpacing", "GraphHeight", "CoreColumns", "ScanStrength", "TextShadow", "UpperHeaders",
            "EdgeLine", "ShowDate", "ShowUptime", "ShowClock", "ShowClockSeconds", "Clock24", "DateFormat", "BackgroundStyle", "Order", "Disabled" };
        // Personal things (background picture path, custom text) are deliberately not exported.

        public void ExportLook(string path)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            foreach (string n in Look) d[n] = typeof(Settings).GetField(n).GetValue(this);
            File.WriteAllText(path, new JavaScriptSerializer().Serialize(d));
        }

        public void ImportLook(string path)
        {
            JavaScriptSerializer j = new JavaScriptSerializer();
            Dictionary<string, object> d = j.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            foreach (string n in Look)
            {
                object v;
                System.Reflection.FieldInfo f = typeof(Settings).GetField(n);
                if (!d.TryGetValue(n, out v) || v == null) continue;
                try { f.SetValue(this, j.ConvertToType(v, f.FieldType)); }
                catch (Exception ex) { Log.Write("theme field " + n + ": " + ex.Message); }
            }
            Fix();
        }

        public static string Folder
        {
            get
            {
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PulseBar");
                Directory.CreateDirectory(f);
                return f;
            }
        }
        static string FilePath { get { return Path.Combine(Folder, "settings.json"); } }

        public static Settings Load()
        {
            Settings s = null;
            try { if (File.Exists(FilePath)) s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath)); }
            catch (Exception ex) { Log.Write("settings load: " + ex.Message); }
            if (s == null) s = new Settings();
            if (s.Version < 2) { s.ApplyTheme("Matrix"); s.BlurOpacity = 88; s.Version = 2; }
            if (s.Version < 3) { s.BackgroundStyle = "Glass"; s.ShowClockSeconds = true; s.Version = 3; }
            if (s.Version < 4) { s.HeaderStyle = "Clean"; s.UpperHeaders = false; s.Version = 4; }
            s.Fix();
            return s;
        }

        public void Fix()
        {
            if (Order == null) Order = new List<string>();
            if (Disabled == null) Disabled = new List<string>();
            if (Collapsed == null) Collapsed = new List<string>();
            if (Hotkeys == null) Hotkeys = new List<string>();
            Settings def = new Settings(); // a hand-edited file may contain nulls
            foreach (System.Reflection.FieldInfo f in typeof(Settings).GetFields())
                if (!f.IsStatic && f.GetValue(this) == null) f.SetValue(this, f.GetValue(def));
            foreach (string key in new List<string>(Custom.Keys)) if (Custom[key] == null) Custom.Remove(key);
            BarHeight = Math.Max(2, Math.Min(20, BarHeight));
            ClockSize = Math.Max(100, Math.Min(400, ClockSize));
            RowSpacing = Math.Max(0, Math.Min(12, RowSpacing));
            GraphHeight = Math.Max(10, Math.Min(80, GraphHeight));
            CoreColumns = Math.Max(0, Math.Min(4, CoreColumns));
            ProcessRows = Math.Max(1, Math.Min(15, ProcessRows));
            ScanStrength = Math.Max(1, Math.Min(80, ScanStrength));
            ImageOpacity = Math.Max(1, Math.Min(100, ImageOpacity));
            Order.RemoveAll(m => Array.IndexOf(AllMonitors, m) < 0);
            foreach (string m in AllMonitors) if (!Order.Contains(m)) Order.Add(m);
            if (Hotkeys.Count == 0) Hotkeys.Add("Ctrl+Alt+S");
            while (Hotkeys.Count < HotkeyNames.Length) Hotkeys.Add("None");
            UiScale = Math.Max(0.6, Math.Min(2.5, UiScale));
            Width = Math.Max(160, Math.Min(500, Width));
            FontSize = Math.Max(9, Math.Min(20, FontSize));
            BlurOpacity = Math.Max(0, Math.Min(100, BlurOpacity));
            if (BackgroundStyle != "Solid" && BackgroundStyle != "Gradient" && BackgroundStyle != "Glass") BackgroundStyle = "Glass";
            if (HeaderStyle != "Clean" && HeaderStyle != "Band" && HeaderStyle != "Brackets" && HeaderStyle != "Prompt" && HeaderStyle != "Line" && HeaderStyle != "Plain") HeaderStyle = "Clean";
            PollingMs = Math.Max(500, Math.Min(10000, PollingMs));
        }

        public void Save()
        {
            try { File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this)); }
            catch (Exception ex) { Log.Write("settings save: " + ex.Message); }
        }

        public Settings Clone()
        {
            JavaScriptSerializer j = new JavaScriptSerializer();
            Settings s = j.Deserialize<Settings>(j.Serialize(this));
            s.Fix();
            return s;
        }

        public static Color Parse(string hex, Color fallback)
        {
            try { return ColorTranslator.FromHtml(hex); } catch { return fallback; }
        }
    }

    public static class Log
    {
        static string last;
        public static void Write(string msg)
        {
            if (msg == last) return; // do not fill the disk with one repeating error
            last = msg;
            try { File.AppendAllText(Path.Combine(Settings.Folder, "error.log"), DateTime.Now.ToString("s") + " " + msg + Environment.NewLine); }
            catch { }
        }
    }
}
