using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PulseBar
{
    // Live graphs: one panel per unit, so MHz, %, volts and bytes are never squeezed onto one axis.
    public class GraphForm : Form
    {
        static readonly Color[] Palette = {
            Color.FromArgb(0, 255, 102), Color.FromArgb(0, 217, 255), Color.FromArgb(255, 176, 0), Color.FromArgb(255, 43, 214),
            Color.FromArgb(255, 82, 82), Color.FromArgb(189, 147, 249), Color.FromArgb(255, 240, 80), Color.FromArgb(64, 156, 255),
            Color.FromArgb(255, 138, 101), Color.FromArgb(160, 255, 210), Color.FromArgb(200, 200, 200), Color.FromArgb(170, 220, 50) };
        static readonly int[] Seconds = { 15, 60, 300, 900, 3600 };

        readonly History h;
        readonly ComboBox group = new ComboBox(), duration = new ComboBox();
        readonly CheckedListBox metrics = new CheckedListBox();
        readonly Canvas canvas = new Canvas();
        int mouseX = -1;

        class Canvas : Panel { public Canvas() { DoubleBuffered = true; ResizeRedraw = true; } }

        readonly Color back, ink;

        public GraphForm(History history, Settings look)
        {
            back = Settings.Parse(look.BackColor, Color.Black);
            ink = Settings.Parse(look.FontColor, Color.White);
            h = history;
            SuspendLayout();
            Text = "PulseBar Graphs";
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9);
            ClientSize = new Size(780, 520);
            MinimumSize = new Size(520, 360);
            StartPosition = FormStartPosition.CenterScreen;

            Panel side = new Panel { Dock = DockStyle.Left, Width = 180, Padding = new Padding(8) };
            group.DropDownStyle = duration.DropDownStyle = ComboBoxStyle.DropDownList;
            group.Dock = duration.Dock = DockStyle.Top;
            metrics.Dock = DockStyle.Fill;
            metrics.CheckOnClick = true;
            metrics.IntegralHeight = false;
            Button export = new Button { Text = "Export CSV…", Dock = DockStyle.Bottom, Height = 28 };
            export.Click += (o, e) => Export();
            side.Controls.Add(metrics);
            side.Controls.Add(duration);
            side.Controls.Add(group);
            side.Controls.Add(export);
            canvas.Dock = DockStyle.Fill;
            canvas.BackColor = back;
            Controls.Add(canvas);
            Controls.Add(side);

            duration.Items.AddRange(new object[] { "15 Seconds", "1 Minute", "5 Minutes", "15 Minutes", "1 Hour" });
            duration.SelectedIndex = 1;
            duration.SelectedIndexChanged += (o, e) => canvas.Invalidate();
            group.SelectedIndexChanged += (o, e) => { metrics.Items.Clear(); Sync(); canvas.Invalidate(); };
            metrics.ItemCheck += (o, e) => { if (IsHandleCreated) BeginInvoke((Action)(() => canvas.Invalidate())); };
            canvas.Paint += (o, e) => Plot(e.Graphics, canvas.ClientSize);
            canvas.MouseMove += (o, e) => { mouseX = e.X; canvas.Invalidate(); };
            canvas.MouseLeave += (o, e) => { mouseX = -1; canvas.Invalidate(); };
            ResumeLayout(false);
            PerformLayout();
            Sync();
        }

        static string[] Parts(string key) { return key.Split('|'); }

        // Picks up metrics that appeared since the window was opened.
        public void Sync()
        {
            foreach (string k in h.Keys)
                if (!group.Items.Contains(Parts(k)[0])) group.Items.Add(Parts(k)[0]);
            if (group.SelectedIndex < 0 && group.Items.Count > 0) { group.SelectedIndex = 0; return; }
            foreach (string k in h.Keys)
            {
                string[] p = Parts(k);
                if (p[0] != (string)group.SelectedItem) continue;
                string item = p[1] + " (" + p[2] + ")";
                if (!metrics.Items.Contains(item)) metrics.Items.Add(item, !p[1].StartsWith("Core "));
            }
            canvas.Invalidate();
        }

        List<string> Selected()
        {
            List<string> keys = new List<string>();
            foreach (object o in metrics.CheckedItems)
            {
                string item = (string)o;
                int at = item.LastIndexOf(" (");
                keys.Add(group.SelectedItem + "|" + item.Substring(0, at) + "|" + item.Substring(at + 2, item.Length - at - 3));
            }
            return keys;
        }

        void Plot(Graphics g, Size size)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            SortedDictionary<string, List<string>> units = new SortedDictionary<string, List<string>>();
            foreach (string k in Selected())
            {
                string u = Parts(k)[2];
                if (!units.ContainsKey(u)) units[u] = new List<string>();
                units[u].Add(k);
            }
            if (units.Count == 0) { g.DrawString("Tick a metric on the left.", Font, Brushes.Gray, 20, 20); return; }

            float dpi = g.DpiX / 96f;
            using (Pen grid = new Pen(Color.FromArgb(40, ink)))
            using (Brush text = new SolidBrush(Color.FromArgb(180, ink)))
            {
            int seconds = Seconds[Math.Max(0, duration.SelectedIndex)];
            DateTime end = DateTime.MinValue;
            foreach (List<Sample> l in h.Series.Values) if (l.Count > 0 && l[l.Count - 1].T > end) end = l[l.Count - 1].T;
            float left = 70 * dpi, right = 12 * dpi, ph = (size.Height - 20 * dpi) / units.Count;
            float pw = size.Width - left - right, top = 6 * dpi;
            int color = 0;
            foreach (KeyValuePair<string, List<string>> panel in units)
            {
                double max = panel.Key == "%" ? 100 : 0;
                if (max == 0)
                {
                    foreach (string k in panel.Value)
                        foreach (Sample p in h.Series[k])
                            if ((end - p.T).TotalSeconds <= seconds) max = Math.Max(max, p.V);
                    max = max <= 0 ? 1 : max * 1.1;
                }
                float legendH = 18 * dpi, y0 = top + legendH, gh = Math.Max(20, ph - legendH - 10 * dpi);
                for (int i = 0; i <= 4; i++)
                {
                    float gy = y0 + gh - gh * i / 4;
                    g.DrawLine(grid, left, gy, left + pw, gy);
                    if (i % 2 == 0) g.DrawString(Fmt.Value(max * i / 4, panel.Key), Font, text, 4, gy - 8 * dpi);
                }
                float lx = left;
                foreach (string k in panel.Value)
                {
                    Color c = Palette[color++ % Palette.Length];
                    List<PointF> pts = new List<PointF>();
                    Sample? hover = null;
                    double best = 1e9;
                    foreach (Sample p in h.Series[k])
                    {
                        double age = (end - p.T).TotalSeconds;
                        if (age > seconds) continue;
                        float px = left + pw - (float)(age / seconds) * pw;
                        pts.Add(new PointF(px, y0 + gh - (float)(Math.Min(max, p.V) / max) * gh));
                        if (mouseX >= 0 && Math.Abs(px - mouseX) < best) { best = Math.Abs(px - mouseX); hover = p; }
                    }
                    using (Pen pen = new Pen(c, 1.6f * dpi)) if (pts.Count > 1) g.DrawLines(pen, pts.ToArray());
                    double now = h.Series[k].Count > 0 ? h.Series[k][h.Series[k].Count - 1].V : 0;
                    string label = Parts(k)[1] + " " + Fmt.Value(hover.HasValue ? hover.Value.V : now, panel.Key);
                    float lw = g.MeasureString(label, Font).Width + 8 * dpi;
                    if (lx + lw <= left + pw) // extra series are still drawn; the legend shows what fits
                    {
                        using (Brush b = new SolidBrush(c)) g.DrawString(label, Font, b, lx, top);
                        lx += lw;
                    }
                }
                top += ph;
            }
            if (mouseX >= left && mouseX <= left + pw)
            {
                g.DrawLine(grid, mouseX, 0, mouseX, size.Height - 18 * dpi);
                g.DrawString(end.AddSeconds(-(left + pw - mouseX) / pw * seconds).ToString("HH:mm:ss"), Font, text, Math.Min(mouseX, size.Width - 60 * dpi), size.Height - 18 * dpi);
            }
            else
            {
                g.DrawString(end.AddSeconds(-seconds).ToString("HH:mm:ss"), Font, text, left, size.Height - 18 * dpi);
                g.DrawString(end.ToString("HH:mm:ss"), Font, text, size.Width - 62 * dpi, size.Height - 18 * dpi);
            }
            }
        }

        void Export()
        {
            using (SaveFileDialog d = new SaveFileDialog { Filter = "CSV file|*.csv", FileName = "pulsebar-history.csv" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                StringBuilder sb = new StringBuilder("time,metric,unit,value\r\n");
                foreach (string k in Selected())
                    foreach (Sample p in h.Series[k])
                    {
                        string[] parts = Parts(k);
                        sb.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "{0:s},{1} {2},{3},{4:0.###}\r\n", p.T, parts[0], parts[1], parts[2], p.V);
                    }
                try { File.WriteAllText(d.FileName, sb.ToString(), Encoding.UTF8); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "Export failed"); }
            }
        }
    }
}
