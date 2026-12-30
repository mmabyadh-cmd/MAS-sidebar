using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PulseBar
{
    public class Sidebar : Form
    {
        Settings cfg = Settings.Load();
        readonly Renderer renderer = new Renderer();
        readonly History history = new History();
        readonly Sensors sensors;
        readonly Thread worker;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly System.Windows.Forms.Timer blink = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer clockTimer = new System.Windows.Forms.Timer();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Dictionary<string, DateTime> alerted = new Dictionary<string, DateTime>();
        readonly float dpi;
        readonly uint appbarMsg, taskbarMsg;
        Snapshot last;
        SettingsForm settingsForm;
        GraphForm graphForm;
        volatile bool running = true;
        bool appbar, hover, fullScreen, positioning;
        Rectangle target;
        float scroll;
        IntPtr icon = IntPtr.Zero;

        public Sidebar()
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96f;
            Text = "PulseBar";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            appbarMsg = Native.RegisterWindowMessage("PulseBarAppBar");
            taskbarMsg = Native.RegisterWindowMessage("TaskbarCreated");

            sensors = new Sensors(cfg);
            blink.Interval = 500;
            blink.Tick += (o, e) => { Guard(); if (cfg.AlertBlink && renderer.HasAlert) Redraw(); };
            clockTimer.Interval = 1000;
            clockTimer.Tick += (o, e) => { if (Visible && (cfg.ShowClock || cfg.ShowDate)) Redraw(); };
            tray.Text = "PulseBar";
            tray.Icon = SystemIcons.Application;
            tray.DoubleClick += (o, e) => Toggle();
            tray.ContextMenuStrip = BuildMenu();
            ContextMenuStrip = tray.ContextMenuStrip;
            SystemEvents.DisplaySettingsChanged += DisplayChanged;

            worker = new Thread(Poll);
            worker.IsBackground = true;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x80000; // layered
                if (cfg.ToolWindow) p.ExStyle |= 0x80;
                if (cfg.ClickThrough) p.ExStyle |= 0x20;
                return p;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (cfg.RunAtStartup) SetStartup();
            cfg.Save();
            ApplySettings();
            blink.Start();
            clockTimer.Start();
            worker.Start();
            if (cfg.HideAtStartup) HideBar();
        }

        void Poll()
        {
            while (running)
            {
                Stopwatch w = Stopwatch.StartNew();
                try
                {
                    Snapshot s = sensors.Read();
                    if (running && IsHandleCreated) BeginInvoke((Action)(() => OnData(s)));
                }
                catch (Exception ex) { Log.Write("poll: " + ex.Message); }
                wake.WaitOne(Math.Max(100, sensors.Config.PollingMs - (int)w.ElapsedMilliseconds));
            }
        }

        void OnData(Snapshot s)
        {
            if (!running) return;
            last = s;
            history.Record(s);
            Redraw();
            if (graphForm != null && !graphForm.IsDisposed) graphForm.Sync();
            CheckAlerts(s);
            if (cfg.LogCsv) WriteCsv(s);
            UpdateTray(s);
        }

        // ---------- drawing ----------
        float Zoom { get { return dpi * (float)cfg.UiScale; } }

        void Redraw()
        {
            if (!Visible || !IsHandleCreated || Width <= 0 || Height <= 0) return;
            scroll = Math.Max(0, Math.Min(scroll, renderer.ScrollRange));
            using (Bitmap bmp = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.ScaleTransform(Zoom, Zoom);
                    renderer.Draw(g, cfg, last, history, Width / Zoom, Height / Zoom, scroll, hover);
                }
                IntPtr screen = Native.GetDC(IntPtr.Zero), mem = Native.CreateCompatibleDC(screen);
                IntPtr hbmp = bmp.GetHbitmap(Color.FromArgb(0)), old = Native.SelectObject(mem, hbmp);
                Native.POINT dst = new Native.POINT { X = Left, Y = Top }, src = new Native.POINT();
                Native.SIZE size = new Native.SIZE { W = bmp.Width, H = bmp.Height };
                Native.BLEND blend = new Native.BLEND { Alpha = 255, Format = 1 };
                Native.UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2);
                Native.SelectObject(mem, old);
                Native.DeleteObject(hbmp);
                Native.DeleteDC(mem);
                Native.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        // ---------- input ----------
        bool dragging;
        float grab;

        void DragTo(float y)
        {
            float travel = renderer.ViewHeight - renderer.ThumbHeight;
            if (travel <= 0) return;
            scroll = Math.Max(0, Math.Min(renderer.ScrollRange, (y - grab - renderer.ViewTop) / travel * renderer.ScrollRange));
            Redraw();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            float x = e.X / Zoom, y = e.Y / Zoom;
            if (e.Button != MouseButtons.Left || renderer.ScrollRange <= 0 || x < Width / Zoom - 12 || y < renderer.ViewTop) return;
            dragging = true;
            bool onThumb = y >= renderer.ThumbTop && y <= renderer.ThumbTop + renderer.ThumbHeight;
            grab = onThumb ? y - renderer.ThumbTop : renderer.ThumbHeight / 2;
            DragTo(y);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) DragTo(e.Y / Zoom);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            float max = renderer.ScrollRange;
            scroll = Math.Max(0, Math.Min(max, scroll - e.Delta / 3f));
            Redraw();
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Redraw(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Redraw(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (dragging) { dragging = false; return; }
            PointF p = new PointF(e.X / Zoom, e.Y / Zoom);
            for (int i = renderer.Hits.Count - 1; i >= 0; i--)
            {
                Hit h = renderer.Hits[i];
                if (!h.Area.Contains(p)) continue;
                if (h.Action == "close") Close();
                else if (h.Action == "settings") OpenSettings();
                else if (h.Action == "graph") OpenGraph();
                else if (h.Action == "taskmgr") { try { Process.Start("taskmgr.exe"); } catch { } }
                else if (h.Action.StartsWith("toggle:"))
                {
                    string m = h.Action.Substring(7);
                    if (!cfg.Collapsed.Remove(m)) cfg.Collapsed.Add(m);
                    cfg.Save();
                    Redraw();
                }
                return;
            }
        }

        ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Items.Add("Show / Hide", null, (o, e) => Toggle());
            m.Items.Add("Graphs…", null, (o, e) => OpenGraph());
            m.Items.Add("Settings…", null, (o, e) => OpenSettings());
            m.Items.Add("Click through on / off", null, (o, e) => Command(8));
            m.Items.Add("Reload", null, (o, e) => Command(6));
            m.Items.Add("Exit", null, (o, e) => Close());
            return m;
        }

        void OpenSettings() { OpenSettings(null); }

        void OpenSettings(Settings cancelBaseline)
        {
            if (settingsForm == null || settingsForm.IsDisposed)
            {
                settingsForm = new SettingsForm(cfg, s =>
                {
                    cfg = s;
                    sensors.Config = s;
                    // Apply changes to the running sidebar, but only the Settings form's
                    // Save button writes them permanently to settings.json.
                    SetStartup();
                    ApplySettings();
                }, cancelBaseline ?? cfg);
                settingsForm.Reopened = OpenSettings;
            }
            settingsForm.Show();
            settingsForm.Activate();
        }

        void OpenGraph()
        {
            if (graphForm == null || graphForm.IsDisposed) graphForm = new GraphForm(history, cfg);
            graphForm.Show();
            graphForm.Activate();
        }

        // ---------- placement ----------
        void ApplySettings()
        {
            const int GWL_EXSTYLE = -20;
            int ex = Native.GetWindowLong(Handle, GWL_EXSTYLE) & ~(0x20 | 0x80);
            if (cfg.ClickThrough) ex |= 0x20;
            if (cfg.ToolWindow) ex |= 0x80;
            Native.SetWindowLong(Handle, GWL_EXSTYLE, ex);
            TopMost = cfg.AlwaysOnTop;
            // With click-through on, the tray icon is the only way back in.
            tray.Visible = cfg.TrayIcon || cfg.ClickThrough || cfg.HideAtStartup;
            RegisterHotkeys();
            Place();
            Redraw();
            wake.Set();
        }

        void Place()
        {
            Screen[] all = Screen.AllScreens;
            Screen screen = all[Math.Max(0, Math.Min(cfg.Screen, all.Length - 1))];
            int w = (int)(cfg.Width * Zoom);
            bool left = cfg.Dock == "Left";
            RemoveAppBar();
            Rectangle area = screen.WorkingArea;
            Rectangle r = new Rectangle(left ? area.Left : area.Right - w, area.Top, w, area.Height);
            if (cfg.ReserveSpace && Visible)
            {
                Native.APPBARDATA d = Data();
                d.uCallbackMessage = appbarMsg;
                if (Native.SHAppBarMessage(0 /*ABM_NEW*/, ref d) != IntPtr.Zero)
                {
                    appbar = true;
                    r = Reserve(screen, w, left);
                }
            }
            else r.Offset(cfg.OffsetX, cfg.OffsetY);
            target = r;
            Bounds = r;
        }

        // Asks Windows for a strip along the screen edge, so maximised windows stop beside it.
        Rectangle Reserve(Screen screen, int w, bool left)
        {
            Native.APPBARDATA d = Data();
            Rectangle b = screen.Bounds;
            d.uEdge = left ? 0u : 2u;
            d.rc = new Native.RECT { Left = left ? b.Left : b.Right - w, Top = b.Top, Right = left ? b.Left + w : b.Right, Bottom = b.Bottom };
            Native.SHAppBarMessage(2 /*ABM_QUERYPOS*/, ref d);
            if (left) d.rc.Right = d.rc.Left + w; else d.rc.Left = d.rc.Right - w;
            Native.SHAppBarMessage(3 /*ABM_SETPOS*/, ref d);
            return Rectangle.FromLTRB(d.rc.Left, d.rc.Top, d.rc.Right, d.rc.Bottom);
        }

        // The taskbar or another docked bar changed: take the new position.
        void Reposition()
        {
            if (!appbar || positioning) return;
            positioning = true;
            Screen[] all = Screen.AllScreens;
            Screen screen = all[Math.Max(0, Math.Min(cfg.Screen, all.Length - 1))];
            Rectangle r = Reserve(screen, (int)(cfg.Width * Zoom), cfg.Dock == "Left");
            if (r != target) { target = r; Bounds = r; Redraw(); }
            positioning = false;
        }

        // Puts the bar back if something moved it or covered it.
        void Guard()
        {
            if (!Visible || tray.ContextMenuStrip.Visible) return;
            if (!target.IsEmpty && Bounds != target) { Bounds = target; Redraw(); }
            if (cfg.AlwaysOnTop && !(fullScreen && cfg.YieldToFullScreen))
                Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13);
        }

        Native.APPBARDATA Data()
        {
            Native.APPBARDATA d = new Native.APPBARDATA();
            d.cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA));
            d.hWnd = Handle;
            return d;
        }

        void RemoveAppBar()
        {
            if (!appbar) return;
            Native.APPBARDATA d = Data();
            Native.SHAppBarMessage(1 /*ABM_REMOVE*/, ref d);
            appbar = false;
        }

        void DisplayChanged(object o, EventArgs e) { if (running && IsHandleCreated) BeginInvoke((Action)(() => { Place(); Redraw(); })); }

        void Toggle() { if (Visible) HideBar(); else ShowBar(); }
        void HideBar() { RemoveAppBar(); Hide(); tray.Visible = true; }
        void ShowBar() { Show(); ApplySettings(); }

        // ---------- hotkeys ----------
        void RegisterHotkeys()
        {
            List<string> failed = new List<string>();
            for (int i = 0; i < Settings.HotkeyNames.Length; i++)
            {
                Native.UnregisterHotKey(Handle, i);
                string k = cfg.Hotkeys[i];
                if (k == "None") continue;
                uint mods = (k.Contains("Ctrl+") ? 2u : 0) | (k.Contains("Alt+") ? 1u : 0) | (k.Contains("Shift+") ? 4u : 0);
                Keys key;
                if (!Enum.TryParse(k.Substring(k.LastIndexOf('+') + 1), out key) || !Native.RegisterHotKey(Handle, i, mods, (uint)key))
                    failed.Add(k);
            }
            if (failed.Count > 0) Balloon("Hotkey already in use", string.Join(", ", failed.ToArray()));
        }

        void Command(int id)
        {
            switch (id)
            {
                case 0: Toggle(); return;
                case 1: if (!Visible) ShowBar(); return;
                case 2: if (Visible) HideBar(); return;
                case 3: cfg.Dock = cfg.Dock == "Left" ? "Right" : "Left"; break;
                case 4: cfg.Screen = (cfg.Screen + 1) % Screen.AllScreens.Length; break;
                case 5: cfg.ReserveSpace = !cfg.ReserveSpace; break;
                case 6: cfg = Settings.Load(); sensors.Config = cfg; scroll = 0; break;
                case 7: Close(); return;
                case 8: cfg.ClickThrough = !cfg.ClickThrough; break;
            }
            cfg.Save();
            ApplySettings();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x312) { Command((int)m.WParam); return; } // hotkey
            if (m.Msg == appbarMsg && appbarMsg != 0)
            {
                if ((int)m.WParam == 1) Reposition(); // ABN_POSCHANGED
                else if ((int)m.WParam == 2) // full-screen app opened or closed
                {
                    fullScreen = m.LParam != IntPtr.Zero;
                    if (fullScreen && cfg.YieldToFullScreen) Native.SetWindowPos(Handle, new IntPtr(1), 0, 0, 0, 0, 0x13);
                    else Guard();
                }
                return;
            }
            if (m.Msg == taskbarMsg && taskbarMsg != 0 && Visible) { appbar = false; Place(); Redraw(); } // Explorer restarted
            base.WndProc(ref m);
        }

        // ---------- alerts, logging, tray ----------
        void Balloon(string title, string text)
        {
            if (tray.Visible) tray.ShowBalloonTip(4000, title, text, ToolTipIcon.Warning);
        }

        void Alert(bool hot, string key, string text)
        {
            DateTime when;
            if (!hot) return;
            if (alerted.TryGetValue(key, out when) && (DateTime.Now - when).TotalMinutes < 10) return;
            alerted[key] = DateTime.Now;
            Balloon("PulseBar", text);
        }

        int cpuHotFor;
        void CheckAlerts(Snapshot s)
        {
            if (!cfg.Notify) return;
            cpuHotFor = s.CpuLoad >= cfg.WarnCpu ? cpuHotFor + 1 : 0;
            Alert(cpuHotFor >= 10, "cpu", "CPU load has stayed above " + cfg.WarnCpu + "%");
            Alert(s.Temp.HasValue && s.Temp.Value >= cfg.WarnTemp, "temp", "Temperature is " + (s.Temp ?? 0).ToString("0") + " °C");
            Alert(s.RamLoad >= cfg.WarnRam, "ram", "Memory is " + s.RamLoad.ToString("0") + "% full");
            foreach (DriveData d in s.Drives)
                Alert(d.Load >= cfg.WarnDisk, "disk" + d.Name, d.Name + " has only " + d.FreeGB.ToString("0.0") + " GB free");
            Alert(s.HasBattery && !s.PluggedIn && s.Battery <= cfg.WarnBattery, "battery", "Battery at " + s.Battery.ToString("0") + "%");
        }

        void WriteCsv(Snapshot s)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PulseBar");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "pulsebar-" + s.Time.ToString("yyyy-MM-dd") + ".csv");
                double i = 0, o = 0;
                foreach (NetData n in s.Nets) { i += n.InBps; o += n.OutBps; }
                StringBuilder sb = new StringBuilder();
                if (!File.Exists(file)) sb.Append("time,cpu_percent,clock_mhz,temp_c,voltage_v,ram_percent,net_in_bytes_s,net_out_bytes_s,battery_percent\r\n");
                sb.AppendFormat(CultureInfo.InvariantCulture, "{0:s},{1:0.0},{2:0},{3:0.#},{4:0.###},{5:0.0},{6:0},{7:0},{8}\r\n",
                    s.Time, s.CpuLoad, s.ClockMHz, s.Temp, s.Voltage, s.RamLoad, i, o, s.HasBattery ? s.Battery.ToString("0") : "");
                File.AppendAllText(file, sb.ToString());
            }
            catch (Exception ex) { Log.Write("csv: " + ex.Message); }
        }

        void UpdateTray(Snapshot s)
        {
            string tip = "CPU " + s.CpuLoad.ToString("0") + "%  RAM " + s.RamLoad.ToString("0") + "%";
            tray.Text = tip;
            using (Bitmap b = new Bitmap(16, 16))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.Clear(Color.FromArgb(20, 24, 32));
                    float c = (float)s.CpuLoad * 16 / 100, r = (float)s.RamLoad * 16 / 100;
                    g.FillRectangle(Brushes.DeepSkyBlue, 2, 16 - c, 5, c);
                    g.FillRectangle(Brushes.Orange, 9, 16 - r, 5, r);
                }
                IntPtr h = b.GetHicon();
                tray.Icon = Icon.FromHandle(h);
                if (icon != IntPtr.Zero) Native.DestroyIcon(icon);
                icon = h;
            }
        }

        void SetStartup()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (cfg.RunAtStartup) k.SetValue("PulseBar", "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue("PulseBar", false);
                }
            }
            catch (Exception ex) { Log.Write("startup: " + ex.Message); }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            running = false;
            wake.Set();
            blink.Stop();
            clockTimer.Stop();
            RemoveAppBar();
            for (int i = 0; i < Settings.HotkeyNames.Length; i++) Native.UnregisterHotKey(Handle, i);
            SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            tray.Visible = false;
            tray.Dispose();
            if (worker.IsAlive && worker.Join(1500)) sensors.Dispose();
            base.OnFormClosing(e);
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool first;
            using (new Mutex(true, "PulseBar.SingleInstance", out first))
            {
                if (!first) { MessageBox.Show("PulseBar is already running. Look for its icon near the clock.", "PulseBar"); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (o, e) => Log.Write("ui: " + e.Exception);
                Application.Run(new Sidebar());
            }
        }
    }
}
