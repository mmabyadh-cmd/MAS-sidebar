using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PulseBar
{
    public class SettingsForm : Form
    {
        Settings s;
        readonly Settings original;
        readonly Action<Settings> apply;
        readonly List<Action> writers = new List<Action>();
        List<Control> pageRows = new List<Control>();
        public readonly TabControl Tabs = new TabControl();
        FlowLayoutPanel page;
        CheckedListBox monitors;
        bool saved, cancelled, reopening;
        public Action<Settings> Reopened;

        public SettingsForm(Settings current, Action<Settings> onApply) : this(current, onApply, current) { }

        public SettingsForm(Settings current, Action<Settings> onApply, Settings cancelBaseline)
        {
            s = current.Clone();
            original = (cancelBaseline ?? current).Clone();
            apply = onApply;

            Text = "PulseBar Settings";
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9F);
            ClientSize = new Size(760, 720);
            MinimumSize = new Size(760, 620);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;

            TableLayoutPanel layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(10),
                Margin = new Padding(0)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            Controls.Add(layout);

            Tabs.Dock = DockStyle.Fill;
            layout.Controls.Add(Tabs, 0, 0);
            BuildPages();

            FlowLayoutPanel actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                Padding = new Padding(0, 10, 4, 0),
                Margin = new Padding(0)
            };
            Button cancel = new Button { Text = "Cancel", Width = 96, Height = 30, DialogResult = DialogResult.Cancel };
            Button save = new Button { Text = "Save", Width = 96, Height = 30 };
            Button applyNow = new Button { Text = "Apply", Width = 96, Height = 30 };
            cancel.Click += (o, e) => CancelAndClose();
            save.Click += (o, e) => SaveAndClose();
            applyNow.Click += (o, e) => ApplyChanges();
            actions.Controls.Add(cancel);
            actions.Controls.Add(save);
            actions.Controls.Add(applyNow);
            layout.Controls.Add(actions, 0, 1);
            AcceptButton = save;
            CancelButton = cancel;

            FormClosing += (o, e) =>
            {
                if (!saved && !cancelled && !reopening) RestoreOriginal();
            };
        }

        void BuildPages()
        {
            // THEME: presets and the detailed visual language.
            Page("Theme");
            Note("Choose a preset, then fine-tune the sidebar typography and visual details.");
            string[] names = new string[Settings.Themes.Length];
            for (int i = 0; i < names.Length; i++) names[i] = Settings.Themes[i][0];
            ComboBox theme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
            theme.Items.AddRange(names);
            theme.SelectedItem = s.Theme;
            Row("Theme preset", theme);
            theme.SelectionChangeCommitted += (o, e) =>
            {
                Commit();
                s.ApplyTheme(Convert.ToString(theme.SelectedItem));
                Reopen();
            };
            Combo("Font family", new string[] { "Consolas", "Cascadia Mono", "Lucida Console", "Courier New", "Segoe UI" }, s.FontName, v => s.FontName = v);
            TextRow("Sidebar title ({user} {host})", s.TitleText, v => s.TitleText = v);
            Combo("Section header style", new string[] { "Clean", "Band", "Brackets", "Prompt", "Line", "Plain" }, s.HeaderStyle, v => s.HeaderStyle = v);
            Check("Uppercase section names", s.UpperHeaders, v => s.UpperHeaders = v);
            Combo("Usage bar style", new string[] { "Segments", "Solid", "Thin" }, s.BarStyle, v => s.BarStyle = v);
            Number("Usage bar height", 2, 20, s.BarHeight, v => s.BarHeight = v);
            Combo("Graph style", new string[] { "Area", "Line", "Columns" }, s.GraphStyle, v => s.GraphStyle = v);
            Number("Graph height", 10, 80, s.GraphHeight, v => s.GraphHeight = v);
            Number("Clock size (%)", 100, 400, s.ClockSize, v => s.ClockSize = v);
            Number("Spacing between rows", 0, 12, s.RowSpacing, v => s.RowSpacing = v);
            Number("CPU core columns (0 = auto)", 0, 4, s.CoreColumns, v => s.CoreColumns = v);
            Number("Processes to display", 1, 15, s.ProcessRows, v => s.ProcessRows = v);
            Number("Scanline strength", 1, 80, s.ScanStrength, v => s.ScanStrength = v);
            Check("Subtle text shadow", s.TextShadow, v => s.TextShadow = v);
            Check("Show left edge accent", s.EdgeLine, v => s.EdgeLine = v);
            Check("Scanline overlay", s.Scanlines, v => s.Scanlines = v);
            TextRow("Custom text (use | for a new line)", s.CustomText, v => s.CustomText = v);
            TextRow("Custom label color (blank = automatic)", s.LabelColor, v => s.LabelColor = v);

            Button pick = new Button { Text = "Choose picture…", Width = 150, Height = 28 };
            Button clear = new Button { Text = "Remove picture", Width = 150, Height = 28 };
            pick.Click += (o, e) =>
            {
                using (OpenFileDialog d = new OpenFileDialog { Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp" })
                    if (d.ShowDialog(this) == DialogResult.OK)
                    {
                        Commit(); s.BackImage = d.FileName; apply(s.Clone());
                    }
            };
            clear.Click += (o, e) => { Commit(); s.BackImage = ""; apply(s.Clone()); };
            Row("Background picture", pick);
            Row("", clear);
            Number("Picture opacity (%)", 1, 100, s.ImageOpacity, v => s.ImageOpacity = v);
            Check("Privacy mode (hide user name and IP)", s.PrivacyMode, v => s.PrivacyMode = v);

            Button reset = new Button { Text = "Reset all settings", Width = 150, Height = 28 };
            reset.Click += (o, e) =>
            {
                if (MessageBox.Show(this, "Restore every PulseBar setting to its default?", "PulseBar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Settings d = new Settings { Version = 4 };
                d.Fix(); s = d; Reopen();
            };
            Row("Restore defaults", reset);

            Button export = new Button { Text = "Export theme…", Width = 150, Height = 28 };
            Button import = new Button { Text = "Import theme…", Width = 150, Height = 28 };
            export.Click += (o, e) =>
            {
                Commit();
                using (SaveFileDialog d = new SaveFileDialog { Filter = "PulseBar theme|*.json", FileName = "my-theme.json" })
                    if (d.ShowDialog(this) == DialogResult.OK)
                        try { s.ExportLook(d.FileName); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "Export failed"); }
            };
            import.Click += (o, e) =>
            {
                using (OpenFileDialog d = new OpenFileDialog { Filter = "PulseBar theme|*.json" })
                    if (d.ShowDialog(this) == DialogResult.OK)
                        try { Commit(); s.ImportLook(d.FileName); Reopen(); }
                        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Import failed"); }
            };
            Row("Theme files", export);
            Row("", import);

            // GENERAL: placement and Windows integration.
            Page("General");
            Note("Choose where PulseBar lives and how it behaves with Windows.");
            Combo("Dock side", new string[] { "Left", "Right" }, s.Dock, v => s.Dock = v);
            string[] screens = new string[Math.Max(1, Screen.AllScreens.Length)];
            for (int i = 0; i < screens.Length; i++) screens[i] = "Screen " + (i + 1);
            Combo("Display", screens, "Screen " + (Math.Min(s.Screen, screens.Length - 1) + 1), v => s.Screen = int.Parse(v.Substring(7)) - 1);
            Check("Reserve screen space for sidebar", s.ReserveSpace, v => s.ReserveSpace = v);
            Check("Keep sidebar above other windows", s.AlwaysOnTop, v => s.AlwaysOnTop = v);
            Check("Hide over full-screen applications", s.YieldToFullScreen, v => s.YieldToFullScreen = v);
            Check("Launch PulseBar when Windows starts", s.RunAtStartup, v => s.RunAtStartup = v);

            // ADVANCED: interaction, performance, and positioning.
            Page("Advanced");
            Note("Advanced controls affect rendering, polling, placement and mouse interaction.");
            Number("UI scale (%)", 60, 250, (int)(s.UiScale * 100), v => s.UiScale = v / 100.0);
            Number("Horizontal offset (pixels)", -2000, 2000, s.OffsetX, v => s.OffsetX = v);
            Number("Vertical offset (pixels)", -2000, 2000, s.OffsetY, v => s.OffsetY = v);
            Number("Hardware refresh interval (ms)", 500, 10000, s.PollingMs, v => s.PollingMs = v);
            Check("Show notification-area icon", s.TrayIcon, v => s.TrayIcon = v);
            Check("Hide from Alt+Tab", s.ToolWindow, v => s.ToolWindow = v);
            Check("Click-through mode", s.ClickThrough, v => s.ClickThrough = v);
            Check("Start hidden", s.HideAtStartup, v => s.HideAtStartup = v);
            Check("Collapse top toolbar until hovered", s.CollapseMenu, v => s.CollapseMenu = v);

            // APPEARANCE: the controls users most often need are kept together.
            Page("Appearance");
            Note("Personalize the sidebar background, colors, text alignment and clock.");
            Combo("Background style", new string[] { "Solid", "Gradient", "Glass" }, s.BackgroundStyle, v => s.BackgroundStyle = v);
            ColorPick("Background color", s.BackColor, v => s.BackColor = v);
            TransparencyControls();
            Number("Sidebar width (pixels)", 160, 500, s.Width, v => s.Width = v);
            Combo("Text alignment", new string[] { "Left", "Center", "Right" }, s.TextAlign, v => s.TextAlign = v);
            Number("Text size (pixels)", 9, 20, s.FontSize, v => s.FontSize = v);
            ColorPick("Text color", s.FontColor, v => s.FontColor = v);
            ColorPick("Accent color", s.AccentColor, v => s.AccentColor = v);
            ColorPick("Alert color", s.AlertColor, v => s.AlertColor = v);
            Check("Blink when an alert is active", s.AlertBlink, v => s.AlertBlink = v);
            Check("Show computer name/title", s.ShowPcName, v => s.ShowPcName = v);
            Check("Show clock", s.ShowClock, v => s.ShowClock = v);
            TimeFormatControls();
            Check("Show date", s.ShowDate, v => s.ShowDate = v);
            Combo("Date format", new string[] { "dddd, MMMM d, yyyy", "ddd, d MMM yyyy", "dd-MM-yyyy", "yyyy-MM-dd" }, s.DateFormat, v => s.DateFormat = v);
            Check("Show system uptime", s.ShowUptime, v => s.ShowUptime = v);
            Check("Show live mini graphs", s.Sparklines, v => s.Sparklines = v);

            // MONITORS: enable, disable and reorder the live sections.
            Page("Monitors");
            Note("Tick the sections you want to see. Select a section and move it up or down to change the sidebar order.");
            monitors = new CheckedListBox { Width = 540, Height = 185, CheckOnClick = true, IntegralHeight = false, HorizontalScrollbar = true };
            foreach (string m in s.Order) monitors.Items.Add(m, !s.Disabled.Contains(m));
            Wide(monitors);
            FlowLayoutPanel moves = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            Button up = new Button { Text = "Move up", Width = 92, Height = 28 };
            Button down = new Button { Text = "Move down", Width = 92, Height = 28 };
            Button expand = new Button { Text = "Expand all", Width = 92, Height = 28 };
            Button collapse = new Button { Text = "Collapse all", Width = 100, Height = 28 };
            up.Click += (o, e) => MoveItem(-1);
            down.Click += (o, e) => MoveItem(1);
            expand.Click += (o, e) => { s.Collapsed.Clear(); Commit(); };
            collapse.Click += (o, e) => { s.Collapsed.Clear(); foreach (string item in Settings.AllMonitors) s.Collapsed.Add(item); Commit(); };
            moves.Controls.Add(up); moves.Controls.Add(down); moves.Controls.Add(expand); moves.Controls.Add(collapse);
            Wide(moves);
            writers.Add(() =>
            {
                s.Order.Clear(); s.Disabled.Clear();
                for (int i = 0; i < monitors.Items.Count; i++)
                {
                    string m = Convert.ToString(monitors.Items[i]);
                    s.Order.Add(m);
                    if (!monitors.GetItemChecked(i)) s.Disabled.Add(m);
                }
            });
            Check("Hide disconnected/idle network adapters", s.HideIdleAdapters, v => s.HideIdleAdapters = v);
            Check("Include mapped network drives", s.IncludeNetworkDrives, v => s.IncludeNetworkDrives = v);
            Check("Include optical drives when media is ready", s.IncludeOpticalDrives, v => s.IncludeOpticalDrives = v);

            // ALERTS: thresholds and optional integrations.
            Page("Alerts");
            Note("Set warning thresholds. Temperature and power readings depend on sensor support and LibreHardwareMonitor.");
            Number("CPU load warning (%)", 1, 100, s.WarnCpu, v => s.WarnCpu = v);
            Number("Temperature warning (°C)", 30, 110, s.WarnTemp, v => s.WarnTemp = v);
            Number("RAM usage warning (%)", 1, 100, s.WarnRam, v => s.WarnRam = v);
            Number("Drive usage warning (%)", 1, 100, s.WarnDisk, v => s.WarnDisk = v);
            Number("Low battery warning (%)", 1, 100, s.WarnBattery, v => s.WarnBattery = v);
            Check("Show tray notifications", s.Notify, v => s.Notify = v);
            Check("Log live readings to CSV", s.LogCsv, v => s.LogCsv = v);
            Check("Enable ping monitor", s.PingEnabled, v => s.PingEnabled = v);
            TextRow("Ping host", s.PingHost, v => s.PingHost = v);
            TextRow("LibreHardwareMonitor URL", s.LhmUrl, v => s.LhmUrl = v);

            ItemsPage();

            Page("Hotkeys");
            Note("Select a shortcut field and press a key combination containing Ctrl, Alt or Shift. Backspace/Delete clears it.");
            for (int i = 0; i < Settings.HotkeyNames.Length; i++) HotkeyRow(i);
        }


        void TimeFormatControls()
        {
            ComboBox format = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230, Height = 25 };
            format.Items.AddRange(new object[] { "24-hour (14:30)", "12-hour (2:30 PM)" });
            format.SelectedItem = s.Clock24 ? "24-hour (14:30)" : "12-hour (2:30 PM)";
            Row("Time format", format);
            writers.Add(() => { if (format.SelectedItem != null) s.Clock24 = Convert.ToString(format.SelectedItem).StartsWith("24"); });

            CheckBox seconds = new CheckBox { Checked = s.ShowClockSeconds, AutoSize = true, Height = 24 };
            Row("Show seconds", seconds);
            writers.Add(() => s.ShowClockSeconds = seconds.Checked);

            Label preview = new Label { AutoSize = true, Text = "", ForeColor = SystemColors.ControlText };
            Action refresh = () =>
            {
                bool is24 = format.SelectedItem != null && Convert.ToString(format.SelectedItem).StartsWith("24");
                preview.Text = DateTime.Now.ToString(is24 ? (seconds.Checked ? "HH:mm:ss" : "HH:mm") : (seconds.Checked ? "h:mm:ss tt" : "h:mm tt"));
            };
            format.SelectedIndexChanged += (o, e) => refresh();
            seconds.CheckedChanged += (o, e) => refresh();
            refresh();
            Row("Clock preview", preview);
        }

        void TransparencyControls()
        {
            Label value = new Label { AutoSize = true, Text = (100 - s.BlurOpacity) + "%", TextAlign = ContentAlignment.MiddleLeft };
            TrackBar track = new TrackBar
            {
                Minimum = 0, Maximum = 100, Value = 100 - s.BlurOpacity,
                TickFrequency = 10, SmallChange = 1, LargeChange = 5,
                Width = 250, Height = 42
            };
            Panel editor = new Panel { Width = 370, Height = 44 };
            track.SetBounds(0, 0, 250, 42);
            value.SetBounds(258, 9, 58, 22);
            editor.Controls.Add(track); editor.Controls.Add(value);
            track.ValueChanged += (o, e) => value.Text = track.Value + "%";
            Row("Background transparency", editor);

            FlowLayoutPanel presets = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            Button opaque = new Button { Text = "Opaque", Width = 82, Height = 27 };
            Button half = new Button { Text = "50%", Width = 68, Height = 27 };
            Button clear = new Button { Text = "Clear", Width = 68, Height = 27 };
            opaque.Click += (o, e) => track.Value = 0;
            half.Click += (o, e) => track.Value = 50;
            clear.Click += (o, e) => track.Value = 100;
            presets.Controls.Add(opaque); presets.Controls.Add(half); presets.Controls.Add(clear);
            Row("Quick transparency", presets);
            writers.Add(() => s.BlurOpacity = 100 - track.Value);
        }

        void ItemsPage()
        {
            TabPage t = new TabPage("Items") { UseVisualStyleBackColor = true };
            DataGridView grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = SystemColors.Window,
                EditMode = DataGridViewEditMode.EditOnEnter,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                MultiSelect = false
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Item", ReadOnly = true, FillWeight = 36 });
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Show", FillWeight = 13 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Custom label", FillWeight = 29 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Color (double-click)", FillWeight = 22 });
            foreach (string key in Settings.Items)
            {
                ItemStyle st;
                if (!s.Custom.TryGetValue(key, out st)) st = new ItemStyle();
                grid.Rows.Add(key, !st.Hidden, st.Name, st.Color);
            }
            grid.CellDoubleClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 3) return;
                using (ColorDialog d = new ColorDialog { FullOpen = true })
                    if (d.ShowDialog(this) == DialogResult.OK)
                    {
                        grid.EndEdit();
                        grid.Rows[e.RowIndex].Cells[3].Value = "#" + d.Color.R.ToString("X2") + d.Color.G.ToString("X2") + d.Color.B.ToString("X2");
                    }
            };
            t.Controls.Add(grid);
            Tabs.TabPages.Add(t);
            writers.Add(() =>
            {
                grid.EndEdit();
                s.Custom.Clear();
                foreach (DataGridViewRow r in grid.Rows)
                {
                    ItemStyle st = new ItemStyle
                    {
                        Hidden = !Convert.ToBoolean(r.Cells[1].Value),
                        Name = Convert.ToString(r.Cells[2].Value).Trim(),
                        Color = Convert.ToString(r.Cells[3].Value).Trim()
                    };
                    if (st.Hidden || st.Name.Length > 0 || st.Color.Length > 0) s.Custom[(string)r.Cells[0].Value] = st;
                }
            });
        }

        void Page(string name)
        {
            TabPage tab = new TabPage(name) { UseVisualStyleBackColor = true };
            Panel host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(8) };
            page = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = false,
                Height = 0,
                Dock = DockStyle.Top,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            host.Controls.Add(page);
            FlowLayoutPanel thisPage = page;
            List<Control> thisRows = new List<Control>();
            pageRows = thisRows;
            host.Resize += (o, e) => ResizePageRows(thisPage, thisRows, host);
            tab.Controls.Add(host);
            Tabs.TabPages.Add(tab);
            host.PerformLayout();
            ResizePageRows(thisPage, thisRows, host);
        }

        void ResizePageRows(FlowLayoutPanel targetPage, List<Control> rows, Panel host)
        {
            if (targetPage == null || host == null) return;
            int width = Math.Max(480, host.ClientSize.Width - 34);
            targetPage.Width = width;
            foreach (Control row in rows) row.Width = width - 4;
        }

        Panel NewRow(int height)
        {
            Panel row = new Panel
            {
                Width = Math.Max(500, page.Width - 4),
                Height = height,
                Margin = new Padding(2, 2, 2, 3),
                Padding = new Padding(0)
            };
            page.Controls.Add(row);
            pageRows.Add(row);
            page.Height += row.Height + row.Margin.Vertical;
            return row;
        }

        void Row(string label, Control control)
        {
            int h = Math.Max(42, control.Height + 12);
            Panel row = NewRow(h);
            Label l = new Label
            {
                Text = label,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleLeft,
                Location = new Point(4, 4),
                Size = new Size(250, h - 8),
                ForeColor = SystemColors.ControlText
            };
            control.Margin = new Padding(0);
            control.Anchor = AnchorStyles.Left;
            control.Location = new Point(270, Math.Max(4, (h - control.Height) / 2));
            row.Controls.Add(l);
            row.Controls.Add(control);
        }

        void Wide(Control control)
        {
            Panel row = NewRow(control.Height + 12);
            control.Margin = new Padding(3, 5, 3, 5);
            control.Location = new Point(3, 4);
            row.Controls.Add(control);
        }

        void Note(string text)
        {
            Label l = new Label
            {
                Text = text,
                AutoSize = false,
                Height = 40,
                Width = Math.Max(460, page.Width - 15),
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = SystemColors.GrayText,
                Padding = new Padding(3, 0, 3, 0)
            };
            Wide(l);
        }

        void Check(string label, bool value, Action<bool> set)
        {
            CheckBox c = new CheckBox { Checked = value, AutoSize = true, Height = 24 };
            Row(label, c);
            writers.Add(() => set(c.Checked));
        }

        void Number(string label, int min, int max, int value, Action<int> set)
        {
            NumericUpDown n = new NumericUpDown { Minimum = min, Maximum = max, Width = 180, Height = 25, ThousandsSeparator = true };
            n.Value = Math.Max(min, Math.Min(max, value));
            Row(label, n);
            writers.Add(() => set((int)n.Value));
        }

        void Combo(string label, string[] items, string value, Action<string> set)
        {
            ComboBox c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230, Height = 25 };
            c.Items.AddRange(items);
            c.SelectedItem = value;
            if (c.SelectedIndex < 0 && c.Items.Count > 0) c.SelectedIndex = 0;
            Row(label, c);
            writers.Add(() => { if (c.SelectedItem != null) set(Convert.ToString(c.SelectedItem)); });
        }

        void TextRow(string label, string value, Action<string> set)
        {
            TextBox t = new TextBox { Text = value, Width = 260, Height = 25 };
            Row(label, t);
            writers.Add(() => set(t.Text.Trim()));
        }

        void ColorPick(string label, string value, Action<string> set)
        {
            Button b = new Button { Width = 170, Height = 28, Text = value, BackColor = Settings.Parse(value, Color.Black) };
            Action paint = () => b.ForeColor = b.BackColor.GetBrightness() > 0.55f ? Color.Black : Color.White;
            paint();
            b.Click += (o, e) =>
            {
                using (ColorDialog d = new ColorDialog { Color = b.BackColor, FullOpen = true })
                    if (d.ShowDialog(this) == DialogResult.OK)
                    {
                        b.BackColor = d.Color;
                        b.Text = "#" + d.Color.R.ToString("X2") + d.Color.G.ToString("X2") + d.Color.B.ToString("X2");
                        paint();
                    }
            };
            Row(label, b);
            writers.Add(() => set(b.Text));
        }

        void HotkeyRow(int index)
        {
            TextBox t = new TextBox { Text = s.Hotkeys[index], ReadOnly = true, Width = 230, Height = 25, BackColor = SystemColors.Window };
            t.KeyDown += (o, e) =>
            {
                e.SuppressKeyPress = true;
                if (e.KeyCode == Keys.Back || e.KeyCode == Keys.Delete) { t.Text = "None"; return; }
                if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.Menu || e.KeyCode == Keys.ShiftKey || !(e.Control || e.Alt || e.Shift)) return;
                t.Text = (e.Control ? "Ctrl+" : "") + (e.Alt ? "Alt+" : "") + (e.Shift ? "Shift+" : "") + e.KeyCode;
            };
            Row(Settings.HotkeyNames[index], t);
            writers.Add(() => s.Hotkeys[index] = t.Text);
        }

        void Commit()
        {
            foreach (Action w in writers) w();
            s.Fix();
            apply(s.Clone());
        }

        void ApplyChanges()
        {
            try { Commit(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Could not apply settings", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        void SaveAndClose()
        {
            try
            {
                Commit();
                s.Save();
                saved = true;
                Close();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Could not save settings", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        void CancelAndClose()
        {
            RestoreOriginal();
            cancelled = true;
            Close();
        }

        void RestoreOriginal()
        {
            try { apply(original.Clone()); original.Save(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Could not restore settings", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        void Reopen()
        {
            apply(s.Clone());
            if (Reopened != null)
            {
                reopening = true;
                BeginInvoke((Action)(() => { Close(); Reopened(original.Clone()); }));
            }
        }

        void MoveItem(int dir)
        {
            int i = monitors.SelectedIndex, j = i + dir;
            if (i < 0 || j < 0 || j >= monitors.Items.Count) return;
            object item = monitors.Items[i];
            bool on = monitors.GetItemChecked(i);
            monitors.Items.RemoveAt(i);
            monitors.Items.Insert(j, item);
            monitors.SetItemChecked(j, on);
            monitors.SelectedIndex = j;
        }
    }
}
