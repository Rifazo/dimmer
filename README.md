<p align="center">
  <img src="docs/banners/dimmer.png" alt="Dimmer: a brightness agent that lives in your system tray" width="100%">
</p>

<p align="center">
  <a href="../../releases/latest"><img alt="Download for Windows" src="https://img.shields.io/badge/download-Windows%2010%20%2F%2011-00ff66?style=for-the-badge&labelColor=040805"></a>
  <img alt="Version 1.0.0" src="https://img.shields.io/badge/version-1.0.0-00ff66?style=for-the-badge&labelColor=040805">
  <img alt="Network: none" src="https://img.shields.io/badge/network-none-00ff66?style=for-the-badge&labelColor=040805">
</p>

```text
> Dimmer v1.0.0 .......................... online
> host ................................... Windows 10 / 11
> mode ................................... system tray, silent
> signal ................................. DDC/CI, laptop panel, gamma
> network ................................ none
> footprint .............................. 112 KB, one exe, no install
```

The screen is the brightest thing in the room, and Windows hides the one setting you
need behind three menus. Dimmer puts it one click away. It sits in the system tray as a
small sun. Click it, and a panel rises from the taskbar: one slider, five presets, and
the level glowing in green. Drag, scroll or tap an arrow key, and the monitor itself
turns down its backlight. Click away, and it sinks back into the system.

No accounts. No installer. No telemetry. Nothing leaves the machine.

<p align="center">
  <img src="docs/screenshots/popup.png" alt="The Dimmer panel at 62% brightness" width="480">
</p>

<img src="docs/banners/core-systems.png" alt="Core systems" width="100%">

| System | What it does |
|---|---|
| **Panel** | A custom-drawn popup with live code rain, a glowing readout that decodes when it opens, a slider, presets and a startup toggle. It closes as soon as you click anywhere else |
| **Signal** | Real hardware brightness. External monitors over **DDC/CI**, laptop panels over **WMI**, both at once if you have both. Software dimming is only the fallback |
| **Tray icon** | A sun whose eight rays light up with the level, so you can read the brightness from the taskbar. It has a dark outline, so it shows on light taskbars too |
| **Autostart** | Registers itself to start with Windows on first launch. One click turns it off |
| **Footprint** | A single 112 KB exe on the .NET Framework that ships with Windows. The rain animates only while the panel is open, so it uses no CPU when closed |
| **Smooth input** | Slider changes go to the monitor about 120 ms after you stop moving, on a background thread. The panel never stalls while a slow monitor answers |

Written in **C#** with **WinForms and GDI+**. No frameworks, no packages, no runtime to install.

<img src="docs/banners/install.png" alt="Install" width="100%">

Download **`Dimmer.exe`** from the [latest release](../../releases/latest) and run it.
That's the whole install. It needs no admin rights.

> **Windows SmartScreen:** the exe is not code-signed, so Windows may show
> *"Windows protected your PC"*. Click **More info → Run anyway**, or right-click the
> file, choose **Properties**, and tick **Unblock** first.

Put the exe wherever you want it to live, for example `%LOCALAPPDATA%\Programs\Dimmer\`,
and run it from there. On first launch Dimmer adds itself to Windows startup. If you
move the exe later, run it once from its new place and the startup entry follows it.

**Uninstall:** right-click the tray icon, untick **Start with Windows**, choose **Exit**,
then delete `Dimmer.exe`. To remove its two settings as well, delete the registry key
`HKCU\Software\Dimmer`.

<img src="docs/banners/using-it.png" alt="Using it" width="100%">

| Action | Result |
|---|---|
| **Left-click** the tray icon | Opens the panel above the taskbar. Click it again, or anywhere else, to close it |
| Drag or click the **slider** | Sets the brightness from 0 to 100% |
| **Mouse wheel** over the panel | 2% per notch |
| **← → ↑ ↓** | 1% per press. **Page Up / Page Down** move 10%, **Home / End** go to 0% / 100% |
| **10 · 25 · 50 · 75 · MAX** | Jumps straight to that level |
| **Start with Windows** toggle | Adds or removes the startup entry |
| **Esc** | Closes the panel |
| **Right-click** the tray icon | Open, Start with Windows, Exit |

The panel shows what Dimmer is driving. **SIGNAL** is how it talks to the screen
(`DDC/CI`, `PANEL`, `PANEL+DDC` or `GAMMA`). **OUTPUT** is what actually changes:
`BACKLIGHT` for real hardware brightness, `SOFTWARE` for the gamma fallback.
While it probes your displays at startup, the panel reads `SCANNING`.

<img src="docs/banners/tray-icon.png" alt="Tray icon" width="100%">

<p align="center">
  <img src="docs/screenshots/tray-icons.png" alt="The tray icon at 100, 75, 50, 25 and 0 percent, on dark and light taskbars" width="700">
</p>

Each of the eight rays stands for 12.5%. They light up clockwise from twelve o'clock,
so a full sun is 100% and a bare core is 0%. Hover the icon for the exact number.

If Windows hides the icon behind the **^** arrow, drag it onto the taskbar, or turn it on
under *Settings > Personalization > Taskbar > Other system tray icons*.

<img src="docs/banners/how-it-dims.png" alt="How it dims" width="100%">

At startup Dimmer probes your displays and picks the best way to dim them.

| Signal | Used for | How |
|---|---|---|
| **DDC/CI** | External monitors | Sends brightness commands down the video cable (`dxva2.dll`, `SetMonitorBrightness`). The monitor lowers its own backlight, exactly like its front buttons do |
| **WMI** | Laptop and tablet panels | `WmiMonitorBrightnessMethods`, the same call the Windows brightness slider uses |
| **Gamma** | Anything else | Darkens the picture through the graphics card's gamma ramp. The backlight stays the same |

- With a laptop and an external monitor, both are set together.
- Each monitor's own range is respected. 50% means halfway between that monitor's minimum and maximum.
- **Gamma is a fallback.** Windows refuses gamma ramps that are too dark, so 0% in software mode is dim, not black. Dimmer re-applies it after display changes and puts gamma back to normal when you exit.
- Brightness set over DDC/CI or WMI is kept by the screen itself, so it stays after Dimmer exits.

<img src="docs/banners/data-and-privacy.png" alt="Data and privacy" width="100%">

| What | Where |
|---|---|
| Last level (used only by the gamma fallback) and first-run flag | `HKCU\Software\Dimmer` |
| Startup entry, while *Start with Windows* is on | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `Dimmer` |

- Dimmer makes **no network requests**. There is no networking code in it at all.
- No accounts, no analytics, no telemetry, no update checks, no log files.
- It writes nothing to disk. The two registry values above are all it keeps.
- The source is two C# files in `src/`, short enough to read in one sitting.

<img src="docs/banners/troubleshooting.png" alt="Troubleshooting" width="100%">

| Problem | What to do |
|---|---|
| The slider moves but the monitor doesn't change | Turn on **DDC/CI** in the monitor's own on-screen menu, then restart Dimmer. Some docks, KVM switches and HDMI adapters don't pass DDC/CI through; a direct DisplayPort or HDMI cable usually does |
| SIGNAL shows `GAMMA` | No hardware control was found, so Dimmer is dimming in software. See *How it dims* |
| Software dimming stops at a dim grey | That's Windows' safety limit on gamma ramps |
| The dimming vanishes after a while | Night light and some graphics-driver tools also use the gamma ramp and can overwrite it. Dimmer re-applies it after display changes |
| The level is off after using the monitor's buttons | Dimmer reads the level when it starts. Restart it, or just set the level from the slider |
| The icon isn't in the tray | See *Tray icon* above |
| SmartScreen blocks the exe | See *Install* above |

<img src="docs/banners/build-from-source.png" alt="Build from source" width="100%">

Requirements: Windows 10/11. That's all: the build uses the C# compiler (`csc.exe`) that
comes with the .NET Framework 4.x built into Windows.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1    # dist\Dimmer.exe + assets\Dimmer.ico
```

The build runs in two passes. The first compiles Dimmer and uses its own icon artwork
to render `assets\Dimmer.ico` and `assets\icon.png`. The second embeds that icon in the exe.
The build timestamp in the exe header is zeroed.

README images:

```powershell
powershell -File scripts/make-banner.ps1 -Text "Install" -Out docs/banners/install.png
powershell -File scripts/screenshot.ps1               # popup + tray icons, drawn by the app itself
```

<img src="docs/banners/project-layout.png" alt="Project layout" width="100%">

```
src/
  Dimmer.cs                  entry point, settings, brightness backends (WMI, DDC/CI, gamma)
  Ui.cs                      the panel, tray controller, dark menu, icon artwork
assets/                      app icon (.ico, .png), generated by build.ps1
build.ps1                    builds dist\Dimmer.exe with the built-in C# compiler
scripts/
  banner-template.html       README banner design
  make-banner.ps1            renders banners with headless Edge
  screenshot.ps1             README screenshots, drawn by the app's own code
docs/
  banners/                   README section banners
  screenshots/               README screenshots
```
