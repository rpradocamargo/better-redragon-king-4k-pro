<p align="center">
  <img src="docs/logo.png" width="96" alt="Better Redragon logo">
</p>

<h1 align="center">Better Redragon King 4K Pro Software</h1>

<p align="center">
  A tiny, open-source Windows app that replaces the official Redragon software for the <b>Redragon K1ng M916 Pro 4K</b>.<br>
  It sits in the tray, shows your battery at a glance, and opens a fast native control panel. No bloat, telemetry, services or admin rights.
</p>

<p align="center">
  <a href="../../releases/latest"><b>⬇ Download the latest release</b></a>
</p>

<p align="center">
  <img src="docs/screenshots/overview.png" width="820" alt="Overview">
</p>

## Why

The official Redragon driver is heavy, slow and noticeably drags the PC down while it runs. The mouse keeps every
setting in its **own onboard memory**, so a driver only has to talk to it now and then. Better Redragon does exactly that:

| | Redragon software | Better Redragon |
|---|---|---|
| Download | ~100 MB+ installer | **one ~350 KB exe** |
| Runtime needed | bundled | none (.NET Framework 4.8 ships with Windows 10/11) |
| Background services | yes | **none**, one tray process |
| Admin rights | yes | **no** |
| Idle CPU | noticeable | ~0% (one HID read per minute) |
| Telemetry / network | ? | **none, no network code at all** |

## Features

- **Tray battery indicator.** The battery level is drawn live into the tray icon (glyph or number), with a charging
  bolt and a sleep indicator. Click it for a quick flyout; double-click to open the full app.
- **Starts with Windows**, quietly in the tray. Closing the window (✕) keeps it running; *Quit* lives in the tray menu.
- **Low-battery and fully-charged notifications** (threshold configurable).
- **Wired *and* 2.4 GHz.** It detects the USB-C cable (`0x3554:0xF54D`) and the 4K receiver (`0x3554:0xF54F`),
  follows hot-plugging, and prefers the cable when both are connected.
- **Performance:** up to 8 DPI stages (50–26,000 DPI in 50-step increments), active stage, polling rate
  (125 Hz to 1 kHz wired, up to 4 kHz on the receiver) and lift-off distance (Low/Medium/High).
- **Buttons:** remap all six buttons (left, right, wheel click, two side buttons, DPI button) to clicks, back/forward,
  DPI loop/+/− or disable.
- **Advanced:** click debounce (0–15 ms), Motion Sync, angle snapping, ripple control, high-performance mode and the sleep timer.
- **Verified writes.** Every change is read back from the mouse's flash and reported if it didn't stick.
- **Remembers the last battery reading**, so the tray stays useful while the mouse sleeps.
- **Windows 11 Fluent look, light and dark.** Follows the Windows app mode by default; pick Light or Dark in *Settings → Appearance*.

| Performance | Buttons |
|---|---|
| <img src="docs/screenshots/performance.png" alt="Performance"> | <img src="docs/screenshots/buttons.png" alt="Buttons"> |
| **Advanced** | **Tray flyout** |
| <img src="docs/screenshots/advanced.png" alt="Advanced"> | <img src="docs/screenshots/tray-flyout.png" width="380" alt="Tray flyout"> |
| **Light mode** | **Settings** |
| <img src="docs/screenshots/overview-light.png" alt="Overview in light mode"> | <img src="docs/screenshots/settings.png" alt="Settings"> |

## Support

Better Redragon is free and open source. If it helped you, you can
[**donate with PayPal**](https://www.paypal.com/donate/?hosted_button_id=7V8NP5HAPYMB6). The app also has a *Donate* button in the sidebar and the tray menu.

## Install

1. Download **`BetterRedragonKing4KPro.exe`** from the [latest release](../../releases/latest).
2. Run it. On first launch it installs itself **for your user only** into `%LOCALAPPDATA%\Programs\BetterRedragonKing4KPro`,
   adds a Start-menu shortcut and an *Apps & features* entry, and turns on *Start with Windows*.
3. Uninstall the Redragon software (or at least stop it from starting with Windows), so two apps don't talk to the mouse at once.

**Updating:** download the new exe and run it. It replaces the installed copy and restarts.
**Uninstalling:** *Settings → Apps → Installed apps → Better Redragon King 4K Pro Software → Uninstall*. The mouse keeps all its settings.

> Windows SmartScreen may warn about an unsigned app the first time ("More info → Run anyway").
> The exe is built by GitHub Actions from this repository, and each release ships a SHA-256 checksum.
> Release builds are moving to free code signing: see the [code signing policy](CODE_SIGNING.md).

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

Command-line switches: `--tray` (start hidden), `--portable` (run without installing), `--uninstall`.

## How it works

The M916 Pro 4K uses the Pulsar/VGN-style **"report 8"** configuration protocol on its vendor HID collection
`0xFF02:0x0002`: 16-byte packets with a `0x55`-based checksum. Settings live in a small flash map:

| Address | Setting | Encoding |
|---|---|---|
| `0x00` | polling rate | `1000/Hz` (≤1 kHz) or `Hz/2000·16`, byte + `0x55-byte` check |
| `0x02` | DPI stage count | 1–8 |
| `0x04` | active DPI stage | 0–7 |
| `0x0A` | lift-off distance | Low = 3, Medium = 1, High = 2 |
| `0x0C` + 4·n | DPI of stage n | `[raw, raw, hi<<2|hi<<6, check]`, `raw = dpi/50 − 1` |
| `0x60` + 4·n | button n action | `[class, param hi, param lo, check]` |
| `0xA9` | debounce (ms) | 0–15 |
| `0xAB` / `0xAF` / `0xB1` / `0xB5` | motion sync / angle snap / ripple / performance | 0/1 |
| `0xAD` + `0xB7` | sleep timer | units of 10 s |

Commands used: `0x01` identify, `0x03` host-control on/off, `0x04` battery, `0x07`/`0x08` flash write/read,
`0x12` firmware version. Every access is wrapped in host-control mode and released right after, so normal tracking is unaffected.

The protocol was ported from the hardware-verified driver in the earlier OpenMouse project: the
[OpenMouse web app](https://github.com/rpradocamargo/openmouse-m916-test) and the
[OpenMouse bridge](https://github.com/rpradocamargo/openmouse-bridge-m916-test).

### Project layout

```
src/BetterRedragonKing4KPro/
  Hid/HidNative.cs       Win32 HID (SetupAPI + overlapped ReadFile/WriteFile), no third-party libs
  Hid/M916Device.cs      protocol: packets, flash map, encoders, read/verify/write
  Core/DeviceService.cs  single worker thread, hot-plug, sleep detection, background polling
  Core/TrayIcon.cs       live battery icon, tray menu, WM_DEVICECHANGE watcher
  Core/Installer.cs      per-user install / update / uninstall
  Views/                 WPF main window + tray flyout
```

## Build

Requires the .NET SDK (any recent version; it builds the `net48` target with reference assemblies from NuGet).

```powershell
dotnet build src/BetterRedragonKing4KPro/BetterRedragonKing4KPro.csproj -c Release -o publish
publish\BetterRedragonKing4KPro.exe --portable
```

## Disclaimer

Community project, **not affiliated with or endorsed by Redragon**. "Redragon" and "K1ng M916" are trademarks of
their owners; the product image is used only to identify the supported device. Use at your own risk: the app only
writes the documented settings and verifies each write, but you are writing to your mouse's flash.

MIT licensed.
