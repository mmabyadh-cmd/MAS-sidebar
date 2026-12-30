PulseBar - live hardware sidebar for Windows 10 / 11, laptops and desktops
It reads the hardware of the computer it runs on. It does not generate demo or simulated sensor values.

START
1. Right-click the zip > Extract All. (It will not work from inside the zip.)
2. Exit your current sidebar first (and untick its "Run at Startup"), or you will get two.
3. Double-click "Build and Run.bat". It compiles the source with the compiler that
   comes with Windows, then starts PulseBar.exe. Nothing is downloaded.
4. To start with Windows: gear icon > General > Run at Startup > Save.

TEMPERATURE, VOLTAGE, POWER, FAN (optional)
Windows does not give these to ordinary apps.
1. Get LibreHardwareMonitor 0.9.6 or newer:
   https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases
2. Run it as administrator. Install the PawnIO driver if it asks.
3. Options > Remote Web Server > Run (port 8085). If you can pick an address,
   pick 127.0.0.1. If Windows Firewall asks, you can Cancel: PulseBar is on the same PC.
4. Keep it running (it has its own "start with Windows" and "minimize to tray" options).
If it listens on another address, change the URL under gear > Alerts.
Without it, "Temp (zone)" may appear: a rough system reading, not the CPU sensor.
Which values show up depends on what your laptop exposes.

SETTINGS BUTTONS
- Apply updates the running sidebar for the current session without saving settings.json.
- Save applies the current choices and stores them for the next launch.
- Cancel (or the window X) restores the settings that were active when the Settings window was opened.

CUSTOMIZATION
- Gear > Appearance: background color, transparency (0% = opaque; 100% = clear background), quick transparency presets,
  Solid / Gradient / Glass style, font/accent/alert colors, sidebar width, text alignment, and clock/date settings.
- Time format supports 12-hour (AM/PM) and 24-hour display, with optional seconds and a live format preview.
- Gear > Theme: clean section header style, font, bar and graph styles, spacing, clock size, scanlines and custom text.
- The default sidebar uses compact title-case section headers with subtle accent markers and consistent dividers.
- The clock and date refresh every second. Hardware readings refresh at the configured Polling Interval
  (default 1000 ms; Gear > Advanced).
- Gear > Monitors: enable/disable sections and reorder them. Drive settings let you optionally include
  mapped network drives and ready optical drives.

LIVE DATA NOTES
- Storage lists ready fixed, removable, and RAM volumes. Network drives are optional; optical drives
  appear only when media is ready. Read/write activity is shown only when Windows supplies a matching
  per-volume performance counter.
- A metric displayed as unavailable is not being replaced with a fabricated zero. CPU / GPU counters,
  sensor access and some battery details vary by hardware and Windows configuration.
- Graphs record only readings that were actually available.

USING IT
- Scroll with the mouse wheel, touchpad, or by dragging the bar at the right.
- With Reserve Space and Always On Top on (default), maximised windows stop beside it. Click a section title to collapse it.
- Icons at the top: graphs, settings, close. Right-click for the menu.
- Ctrl+Alt+S shows or hides the bar. Change hotkeys in settings.
- Click through: turn it off again from the tray icon near the clock.
- Click the process list to open Task Manager.
- The ping test is off by default. If on, it contacts 1.1.1.1 once per refresh.

FILES
Settings and error log: %APPDATA%\PulseBar
CSV logs (if enabled):  Documents\PulseBar

IF SOMETHING IS WRONG
- Windows blocks the file: Smart App Control or your antivirus may block newly built,
  unsigned programs. Do not switch protection off just for this; tell me the message.
- A value is blank or odd: send me %APPDATA%\PulseBar\error.log and a screenshot.

REMOVE
Untick Run at Startup, exit, delete this folder and %APPDATA%\PulseBar.
