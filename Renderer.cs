using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PulseBar
{
    public class Hit { public RectangleF Area; public string Action; }

    // Draws the whole sidebar in logical pixels; the caller applies DPI and UI scale.
    public class Renderer
    {
        public readonly List<Hit> Hits = new List<Hit>();
        public float ContentHeight;
        public bool HasAlert;
        public float ViewTop, ViewHeight, ScrollRange, ThumbTop, ThumbHeight;
        Graphics g;
        Settings c;
        History h;
        Font font, bold, small, title, clock;
        Color fg, dim, accent, alert;
        float x, w, y, line;
        bool blinkOn;
        string section = "";
        Color secColor;
        Bitmap picture;
        string pictureKey;

        public void Draw(Graphics graphics, Settings cfg, Snapshot s, History hist, float width, float height, float scroll, bool showMenu)
        {
            g = graphics; c = cfg; h = hist;
            Hits.Clear();
            HasAlert = false;
            fg = Settings.Parse(c.FontColor, Color.White);
            dim = c.LabelColor.Length > 0 ? Settings.Parse(c.LabelColor, fg) : Color.FromArgb(175, fg);
            accent = Settings.Parse(c.AccentColor, Color.DeepSkyBlue);
            alert = Settings.Parse(c.AlertColor, Color.Red);
            blinkOn = !c.AlertBlink || (DateTime.Now.Ticks / TimeSpan.TicksPerSecond) % 2 == 0;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            PaintBackground(width, height);
            Picture(width, height);
            secColor = accent; section = "";

            x = 10; w = width - 20;
            using (font = new Font(c.FontName, c.FontSize, GraphicsUnit.Pixel))
            using (bold = new Font(c.FontName, c.FontSize + 1, FontStyle.Bold, GraphicsUnit.Pixel))
            using (small = new Font(c.FontName, Math.Max(9, c.FontSize - 2), GraphicsUnit.Pixel))
            using (title = new Font(c.FontName, c.FontSize, FontStyle.Bold, GraphicsUnit.Pixel))
            using (clock = new Font(c.FontName, c.FontSize * c.ClockSize / 100f, GraphicsUnit.Pixel))
            {
                line = (float)Math.Ceiling(font.GetHeight(g)) + c.RowSpacing;
                if (c.Scanlines)
                    using (Pen scan = new Pen(Color.FromArgb(c.ScanStrength, accent)))
                        for (float sy = 0; sy < height; sy += 4) g.DrawLine(scan, 0, sy, width, sy);
                if (c.EdgeLine) using (Pen edge = new Pen(Color.FromArgb(120, accent))) g.DrawLine(edge, 0.5f, 0, 0.5f, height);
                float menuH = 26;
                bool menu = !c.CollapseMenu || showMenu;
                float top = menu ? menuH : 4;
                GraphicsState state = g.Save();
                g.SetClip(new RectangleF(0, top, width, height - top));
                y = top - scroll;
                if (s != null) Body(s);
                ContentHeight = y + scroll + 10;
                g.Restore(state);
                Hits.RemoveAll(hit => hit.Area.Bottom < top);
                if (menu) Menu(width);
                ViewTop = top; ViewHeight = height - top;
                // The scrollable viewport starts below the menu, so subtract its height, not the full window.
                ScrollRange = Math.Max(0, ContentHeight - ViewHeight);
                ThumbTop = top; ThumbHeight = 0;
                if (ScrollRange > 0)
                {
                    ThumbHeight = Math.Max(30, ViewHeight * ViewHeight / (ViewHeight + ScrollRange));
                    ThumbTop = top + (ViewHeight - ThumbHeight) * Math.Max(0, Math.Min(1, scroll / ScrollRange));
                    using (Brush track = new SolidBrush(Color.FromArgb(30, fg))) g.FillRectangle(track, width - 7, top, 5, ViewHeight);
                    using (Brush thumb = new SolidBrush(Color.FromArgb(150, fg))) g.FillRectangle(thumb, width - 7, ThumbTop, 5, ThumbHeight);
                }
            }
        }

        void PaintBackground(float width, float height)
        {
            Color baseColor = Settings.Parse(c.BackColor, Color.Black);
            int alpha = Math.Max(0, Math.Min(255, c.BlurOpacity * 255 / 100));
            Color top = Color.FromArgb(alpha, baseColor);
            Color bottom = Color.FromArgb(alpha, Darken(baseColor, 0.62f));
            RectangleF bounds = new RectangleF(0, 0, width, height);
            if (c.BackgroundStyle == "Gradient")
            {
                using (LinearGradientBrush b = new LinearGradientBrush(bounds, top, bottom, LinearGradientMode.Vertical)) g.FillRectangle(b, bounds);
            }
            else
            {
                using (Brush b = new SolidBrush(top)) g.FillRectangle(b, bounds);
                if (c.BackgroundStyle == "Glass")
                {
                    using (LinearGradientBrush shine = new LinearGradientBrush(bounds, Color.FromArgb(Math.Min(46, alpha), Color.White), Color.FromArgb(0, Color.White), LinearGradientMode.Vertical)) g.FillRectangle(shine, bounds);
                    using (Pen edge = new Pen(Color.FromArgb(Math.Min(85, alpha), Color.White))) g.DrawLine(edge, 1, 0, 1, height);
                }
            }
        }

        static Color Darken(Color color, float amount)
        {
            return Color.FromArgb((int)(color.R * amount), (int)(color.G * amount), (int)(color.B * amount));
        }

        // Optional background picture, scaled once to fill the bar.
        void Picture(float width, float height)
        {
            if (c.BackImage.Length == 0) return;
            int pw = (int)width, ph = (int)height;
            string key = c.BackImage + "|" + pw + "x" + ph + "|" + c.ImageOpacity;
            if (key != pictureKey)
            {
                pictureKey = key;
                if (picture != null) picture.Dispose();
                picture = null;
                try
                {
                    using (Image src = Image.FromFile(c.BackImage))
                    using (System.Drawing.Imaging.ImageAttributes a = new System.Drawing.Imaging.ImageAttributes())
                    {
                        System.Drawing.Imaging.ColorMatrix m = new System.Drawing.Imaging.ColorMatrix();
                        m.Matrix33 = c.ImageOpacity / 100f;
                        a.SetColorMatrix(m);
                        float f = Math.Max((float)pw / src.Width, (float)ph / src.Height);
                        int dw = (int)(src.Width * f) + 1, dh = (int)(src.Height * f) + 1;
                        picture = new Bitmap(pw, ph);
                        using (Graphics pg = Graphics.FromImage(picture))
                            pg.DrawImage(src, new Rectangle((pw - dw) / 2, (ph - dh) / 2, dw, dh), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, a);
                    }
                }
                catch (Exception ex) { Log.Write("background picture: " + ex.Message); }
            }
            if (picture != null) g.DrawImage(picture, 0, 0, width, height);
        }

        ItemStyle Style(string key)
        {
            ItemStyle st;
            return c.Custom.TryGetValue(key, out st) ? st : null;
        }
        bool Shown(string id) { ItemStyle st = Style(section + "/" + id); return st == null || !st.Hidden; }
        string Label(string id, string fallback)
        {
            ItemStyle st = Style(section + "/" + id);
            return st != null && st.Name.Length > 0 ? st.Name : fallback;
        }
        Color Tint(string id, Color fallback)
        {
            ItemStyle st = Style(section + "/" + id);
            return st != null && st.Color.Length > 0 ? Settings.Parse(st.Color, fallback) : fallback;
        }

        void Menu(float width)
        {
            float bx = width - 24;
            using (Pen p = new Pen(fg, 1.6f))
            {
                // close
                g.DrawLine(p, bx + 5, 8, bx + 15, 18); g.DrawLine(p, bx + 15, 8, bx + 5, 18);
                Hits.Add(new Hit { Area = new RectangleF(bx, 2, 22, 22), Action = "close" });
                // settings
                bx -= 26;
                g.DrawEllipse(p, bx + 6.5f, 9.5f, 7, 7);
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4;
                    g.DrawLine(p, bx + 10 + (float)Math.Cos(a) * 4.5f, 13 + (float)Math.Sin(a) * 4.5f, bx + 10 + (float)Math.Cos(a) * 7, 13 + (float)Math.Sin(a) * 7);
                }
                Hits.Add(new Hit { Area = new RectangleF(bx, 2, 22, 22), Action = "settings" });
                // graph
                bx -= 26;
                g.DrawLines(p, new PointF[] { new PointF(bx + 4, 7), new PointF(bx + 4, 19), new PointF(bx + 17, 19) });
                g.DrawLines(p, new PointF[] { new PointF(bx + 6, 16), new PointF(bx + 10, 11), new PointF(bx + 13, 14), new PointF(bx + 17, 8) });
                Hits.Add(new Hit { Area = new RectangleF(bx, 2, 22, 22), Action = "graph" });
            }
        }

        void Body(Snapshot s)
        {
            if (c.ShowPcName)
            {
                string t = c.TitleText.Replace("{user}", c.PrivacyMode ? "user" : Environment.UserName.ToLowerInvariant())
                    .Replace("{host}", c.PrivacyMode ? "localhost" : s.PcName);
                Text(t, title, accent, line + 6);
            }
            DateTime now = DateTime.Now;
            if (c.ShowClock)
            {
                string format = c.Clock24 ? (c.ShowClockSeconds ? "HH:mm:ss" : "HH:mm") : (c.ShowClockSeconds ? "h:mm:ss tt" : "h:mm tt");
                Text(now.ToString(format), clock, accent, c.FontSize * c.ClockSize / 100f * 1.3f);
            }
            if (c.ShowDate)
            {
                string date;
                try { date = now.ToString(c.DateFormat); } catch (FormatException) { date = now.ToString("yyyy-MM-dd"); }
                Text(date, font, dim, line);
            }
            if (c.ShowUptime) Text("uptime " + Fmt.Span(s.Uptime), small, dim, line);
            if (c.CustomText.Length > 0)
                foreach (string part in c.CustomText.Split('|')) Text(part, font, fg, line);
            foreach (string m in c.Order)
            {
                if (c.Disabled.Contains(m)) continue;
                if (m == "Battery" && !s.HasBattery) continue;
                ItemStyle st = Style(m);
                if (st != null && st.Hidden) continue;
                section = m;
                secColor = st != null && st.Color.Length > 0 ? Settings.Parse(st.Color, accent) : accent;
                bool open = !c.Collapsed.Contains(m);
                Header(m, Summary(m, s), open);
                if (!open) continue;
                if (m == "CPU") Cpu(s);
                else if (m == "RAM") Ram(s);
                else if (m == "GPU") Gpu(s);
                else if (m == "Drives") Drives(s);
                else if (m == "Network") Network(s);
                else if (m == "Battery") Battery(s);
                else if (m == "Processes") Processes(s);
            }
        }

        string Summary(string m, Snapshot s)
        {
            if (m == "CPU") return s.HasCpuLoad ? s.CpuLoad.ToString("0") + "%" : "";
            if (m == "RAM") return s.HasRam ? s.RamLoad.ToString("0") + "%" : "";
            if (m == "GPU") return s.Gpus.Count > 0 && s.Gpus[0].HasLoad ? s.Gpus[0].Load.ToString("0") + "%" : "";
            if (m == "Battery") return s.Battery.ToString("0") + "%";
            if (m == "Processes") return s.HasProcessData ? s.ProcessCount.ToString() : "";
            return "";
        }

        void Header(string name, string right, bool open)
        {
            y += 8;
            float hh = (float)Math.Ceiling(bold.GetHeight(g)) + 3;
            ItemStyle st = Style(name);
            string title = st != null && st.Name.Length > 0 ? st.Name : name;
            if (c.UpperHeaders) title = title.ToUpperInvariant();
            if (c.HeaderStyle == "Brackets" || c.HeaderStyle == "Band") title = "[" + (open ? "-" : "+") + "] " + title;
            if (c.HeaderStyle == "Prompt") title = (open ? "> " : "$ ") + title;
            if (c.HeaderStyle == "Band")
                using (Brush band = new SolidBrush(Color.FromArgb(28, secColor))) g.FillRectangle(band, x - 4, y, w + 8, hh);
            else if (c.HeaderStyle == "Clean")
            {
                using (Brush wash = new SolidBrush(Color.FromArgb(18, secColor))) g.FillRectangle(wash, x - 3, y, w + 6, hh + 2);
                using (Brush marker = new SolidBrush(Color.FromArgb(210, secColor))) g.FillRectangle(marker, x - 3, y + 3, 2, Math.Max(5, hh - 3));
            }
            Put(title, bold, secColor, new RectangleF(x, y + 1, w - 40, hh), StringAlignment.Near);
            Put(right, bold, fg, new RectangleF(x, y + 1, w, hh), StringAlignment.Far);
            if (c.HeaderStyle != "Plain")
            {
                int alpha = c.HeaderStyle == "Clean" ? 72 : 110;
                using (Pen p = new Pen(Color.FromArgb(alpha, secColor))) g.DrawLine(p, x - 4, y + hh + 1, x + w + 4, y + hh + 1);
            }
            Hits.Add(new Hit { Area = new RectangleF(x, y, w, hh + 3), Action = "toggle:" + name });
            y += hh + 6;
        }

        void Cpu(Snapshot s)
        {
            Name(s.CpuName);
            Row("Load", "Load", s.HasCpuLoad ? s.CpuLoad.ToString("0.0") + "%" : "sampling…", s.HasCpuLoad && s.CpuLoad >= c.WarnCpu);
            if (s.HasCpuLoad) Spark("CPU|Load|%", 100);
            Row("Clock", s.ClockIsBase ? "Base clock" : "Clock", s.HasCpuClock ? s.ClockMHz.ToString("#,0") + " MHz" : "unavailable", false);
            if (s.Temp.HasValue) Row("Temp", s.TempSource == "zone" ? "Temp (zone)" : "Temp", s.Temp.Value.ToString("0") + " °C", s.Temp.Value >= c.WarnTemp);
            else Row("Temp", "Temp", "not exposed by hardware", false);
            Row("Voltage", "Voltage", s.Voltage.HasValue ? s.Voltage.Value.ToString("0.00") + " V" : "not exposed by hardware", false);
            if (s.PowerW.HasValue) Row("Power", "Power", s.PowerW.Value.ToString("0.0") + " W", false);
            if (s.FanRpm.HasValue) Row("Fan", "Fan", s.FanRpm.Value.ToString("#,0") + " RPM", false);
            if (!Shown("Cores")) return;
            y += 2;
            int cols = c.CoreColumns > 0 ? c.CoreColumns : s.Cores.Length > 16 ? 4 : 2;
            float cw = (w - 6 * (cols - 1)) / cols;
            string prefix = Label("Cores", "cpu");
            for (int i = 0; i < s.Cores.Length; i++)
            {
                float cx = x + (i % cols) * (cw + 6), v = (float)s.Cores[i];
                Color col = v >= c.WarnCpu ? alert : Tint("Cores", fg);
                Put(cols >= 3 ? i.ToString() : prefix + i, small, dim, new RectangleF(cx, y, cw, line), StringAlignment.Near);
                Put(s.HasCpuLoad ? v.ToString("0") + "%" : "…", small, s.HasCpuLoad ? col : dim, new RectangleF(cx, y, cw, line), StringAlignment.Far);
                if (s.HasCpuLoad) Bar(cx, y + line - 1, cw, Math.Max(2, c.BarHeight / 2), v, v >= c.WarnCpu, Tint("Cores", secColor));
                if (i % cols == cols - 1 || i == s.Cores.Length - 1) y += line + c.BarHeight / 2 + 2;
            }
        }

        void Ram(Snapshot s)
        {
            if (!s.HasRam) { Text("Memory readings unavailable", font, dim, line); return; }
            bool hot = s.RamLoad >= c.WarnRam;
            Row("Load", "Load", s.RamLoad.ToString("0.0") + "%", hot);
            Gauge(s.RamLoad, hot);
            Row("Used", "Used", s.RamUsedGB.ToString("0.00") + " GB", false);
            Row("Free", "Free", s.RamFreeGB.ToString("0.00") + " GB", hot);
            Spark("RAM|Load|%", 100);
        }

        void Gpu(Snapshot s)
        {
            if (s.Gpus.Count == 0) Text("No GPU adapter data available", font, dim, line);
            for (int i = 0; i < s.Gpus.Count; i++)
            {
                GpuInfo gp = s.Gpus[i];
                Name(gp.Name);
                Row("Load", "Load", gp.HasLoad ? gp.Load.ToString("0.0") + "%" : "unavailable", false);
                if (gp.HasLoad) { Gauge(gp.Load, false); Spark("GPU|" + i + " Load|%", 100); }
                Row("Memory", "Memory", gp.HasMemory ? gp.MemUsedGB.ToString("0.0") + " / " + gp.MemTotalGB.ToString("0.0") + " GB" : "unavailable", false);
                if (gp.Temp.HasValue) Row("Temp", "Temp", gp.Temp.Value.ToString("0") + " °C", gp.Temp.Value >= c.WarnTemp);
            }
        }

        void Drives(Snapshot s)
        {
            if (s.Drives.Count == 0) { Text("No ready storage volumes detected", font, dim, line); return; }
            foreach (DriveData d in s.Drives)
            {
                bool hot = d.Load >= c.WarnDisk;
                string driveTitle = d.Name + (d.VolumeLabel.Length > 0 ? " · " + d.VolumeLabel : "");
                Name(driveTitle);
                Row("Type", "Type", d.DriveType + (d.FileSystem.Length > 0 ? " · " + d.FileSystem : ""), false);
                Row("Usage", "Used", d.Load.ToString("0.0") + "%", hot);
                Gauge(d.Load, hot);
                Row("Capacity", "Capacity", d.TotalGB.ToString("0.0") + " GB total", false);
                Row("Used", "Used", d.UsedGB.ToString("0.00") + " GB", false);
                Row("Free", "Free", d.FreeGB.ToString("0.00") + " GB", hot);
                Row("Read", "Read", d.HasRead ? Fmt.Bytes(d.ReadBps) + "/s" : "unavailable", false);
                Row("Write", "Write", d.HasWrite ? Fmt.Bytes(d.WriteBps) + "/s" : "unavailable", false);
                y += 4;
            }
        }

        void Network(Snapshot s)
        {
            if (s.Nets.Count == 0) Text("Not connected", font, alert, line);
            foreach (NetData n in s.Nets)
            {
                Name(n.Name);
                Row("IP", "IP", c.PrivacyMode ? "***.***.***.***" : n.Ip, false);
                Row("In", "↓ In", n.HasRate ? Fmt.Bits(n.InBps) : "sampling…", false);
                Row("Out", "↑ Out", n.HasRate ? Fmt.Bits(n.OutBps) : "sampling…", false);
                Row("Session", "Session", "↓" + Fmt.Bytes(n.SessionIn) + " ↑" + Fmt.Bytes(n.SessionOut), false);
                y += 3;
            }
            Spark("Network|Download|B/s", 0);
            if (c.PingEnabled) Row("Ping", c.PrivacyMode ? "Ping" : "Ping " + c.PingHost, s.PingMs.HasValue ? s.PingMs.Value.ToString("0") + " ms" : "no reply", false);
        }

        void Battery(Snapshot s)
        {
            bool low = s.Battery <= c.WarnBattery && !s.PluggedIn;
            Row("Charge", "Charge", s.Battery.ToString("0") + "%", low);
            Gauge(s.Battery, low);
            Row("State", "State", s.Charging ? "Charging" : s.PluggedIn ? "Plugged in" : "On battery", false);
            if (!s.PluggedIn && s.BatterySeconds > 0) Row("Time left", "Time left", Fmt.Span(TimeSpan.FromSeconds(s.BatterySeconds)), low);
        }

        void Processes(Snapshot s)
        {
            if (!s.HasProcessData) { Text("Collecting process data…", font, dim, line); return; }
            float start = y;
            if (Shown("By CPU"))
            {
                Text(Label("By CPU", "By CPU"), small, Tint("By CPU", secColor), line);
                foreach (ProcData p in s.TopCpu) Line(p.Name, p.HasCpu ? p.Cpu.ToString("0.0") + "%" : "sampling…", false, fg);
            }
            if (Shown("By memory"))
            {
                Text(Label("By memory", "By memory"), small, Tint("By memory", secColor), line);
                foreach (ProcData p in s.TopMem) Line(p.Name, p.MemMB >= 1024 ? (p.MemMB / 1024).ToString("0.00") + " GB" : p.MemMB.ToString("0") + " MB", false, fg);
            }
            Hits.Add(new Hit { Area = new RectangleF(x, start, w, y - start), Action = "taskmgr" });
        }

        StringAlignment Align { get { return c.TextAlign == "Right" ? StringAlignment.Far : c.TextAlign == "Center" ? StringAlignment.Center : StringAlignment.Near; } }

        void Put(string text, Font f, Color col, RectangleF r, StringAlignment a)
        {
            using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
            using (Brush shadow = new SolidBrush(Color.FromArgb(c.TextShadow ? 120 : 0, 0, 0, 0)))
            using (Brush b = new SolidBrush(col))
            {
                sf.Alignment = a;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                RectangleF s = r; s.Offset(0.8f, 0.8f);
                g.DrawString(text, f, shadow, s, sf); // keeps text readable on bright wallpapers
                g.DrawString(text, f, b, r, sf);
            }
        }

        void Text(string t, Font f, Color col, float height)
        {
            Put(t, f, col, new RectangleF(x, y, w, height + 2), Align);
            y += height;
        }

        void Name(string text)
        {
            if (Shown("Name")) Text(text, font, Tint("Name", dim), line);
        }

        void Row(string id, string label, string value, bool hot)
        {
            if (Shown(id)) Line(Label(id, label), value, hot, Tint(id, fg));
        }

        void Line(string label, string value, bool hot, Color normal)
        {
            if (hot) HasAlert = true;
            Color col = hot ? (blinkOn ? alert : fg) : normal;
            float vw = Math.Min(w * 0.72f, g.MeasureString(value, font).Width + 2);
            Put(label, font, hot ? col : dim, new RectangleF(x, y, w - vw - 4, line + 2), StringAlignment.Near);
            Put(value, font, col, new RectangleF(x + w - vw, y, vw, line + 2), StringAlignment.Far);
            y += line;
        }

        void Bar(float bx, float by, float bw, float bh, double pct, bool hot, Color color)
        {
            double f = Math.Max(0, Math.Min(100, pct)) / 100;
            if (c.BarStyle == "Thin") { by += bh / 2 - 1; bh = 2; }
            using (Brush back = new SolidBrush(Color.FromArgb(40, color)))
            using (Brush fill = new SolidBrush(hot ? alert : color))
            {
                if (c.BarStyle != "Segments") { g.FillRectangle(back, bx, by, bw, bh); g.FillRectangle(fill, bx, by, (float)(bw * f), bh); return; }
                int n = Math.Max(4, (int)(bw / 6));
                float step = bw / n;
                int lit = (int)Math.Round(n * f);
                for (int i = 0; i < n; i++) g.FillRectangle(i < lit ? fill : back, bx + i * step, by, step - 1.5f, bh);
            }
        }

        void Gauge(double pct, bool hot)
        {
            if (!Shown("Bar")) return;
            Bar(x, y + 2, w, c.BarHeight, pct, hot, Tint("Bar", secColor));
            y += c.BarHeight + 6;
        }

        // Last 60 samples. max = 0 means scale to the largest value shown.
        void Spark(string key, double max)
        {
            Color col = Tint("Graph", secColor);
            List<Sample> l;
            if (!c.Sparklines || !Shown("Graph") || h == null || !h.Series.TryGetValue(key, out l) || l.Count < 2) return;
            int first = Math.Max(0, l.Count - 60), n = l.Count - first;
            if (max <= 0) { max = 1024; for (int i = first; i < l.Count; i++) max = Math.Max(max, l[i].V); }
            float hgt = c.GraphHeight;
            PointF[] pts = new PointF[n];
            for (int i = 0; i < n; i++)
                pts[i] = new PointF(x + w - (n - 1 - i) * w / 59f, y + 2 + hgt - (float)(Math.Min(max, l[first + i].V) / max) * hgt);
            List<PointF> area = new List<PointF>(pts);
            area.Add(new PointF(pts[n - 1].X, y + 2 + hgt));
            area.Add(new PointF(pts[0].X, y + 2 + hgt));
            if (c.GraphStyle == "Columns")
                using (Brush b = new SolidBrush(col))
                    foreach (PointF pt in pts) g.FillRectangle(b, Math.Min(pt.X, x + w - 2), pt.Y, 2, y + 2 + hgt - pt.Y);
            else
            {
                if (c.GraphStyle == "Area") using (Brush b = new SolidBrush(Color.FromArgb(45, col))) g.FillPolygon(b, area.ToArray());
                using (Pen p = new Pen(col, 1.4f)) g.DrawLines(p, pts);
            }
            y += hgt + 6;
        }
    }
}
