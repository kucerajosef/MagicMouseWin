<img src="assets/MagicMouseWin-256.png" width="96" align="right" alt="">

# MagicMouseWin

Free, open-source Windows 10 and 11 driver and tray app for the **Apple Magic Mouse (A1296, two AA batteries)** and **Magic Mouse 2 (2015, A1657, Lightning)**. Add smooth scrolling, browser gestures and virtual desktop switching. Magic Mouse 2 support starts with **v0.6.0** over Bluetooth. The 2024 USB-C model is untested.

[![Release including previews](https://img.shields.io/github/v/release/kucerajosef/MagicMouseWin?include_prereleases&label=release&color=205cdd)](https://github.com/kucerajosef/MagicMouseWin/releases)
[![Windows build](https://github.com/kucerajosef/MagicMouseWin/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/kucerajosef/MagicMouseWin/actions/workflows/build.yml)
[![Release downloads](https://img.shields.io/github/downloads/kucerajosef/MagicMouseWin/total)](https://github.com/kucerajosef/MagicMouseWin/releases)
[![License MIT](https://img.shields.io/badge/license-MIT-385778)](LICENSE)
[![Support on Ko-fi](https://img.shields.io/badge/Support_on_Ko--fi-ff5e5b?logo=kofi&logoColor=white)](https://ko-fi.com/joku157600)

> [!IMPORTANT]
> **Preview for Windows x64.** Tested on one PC with an A1296 and an A1657. The installer is unsigned and the driver isn't Microsoft-signed. It requires **Secure Boot off and Windows Test Mode**, which reduce system protection. [Review the requirements](#install) before installing.

[![Download for Windows](https://img.shields.io/badge/Download_for_Windows-205cdd?style=for-the-badge)](https://kucerajosef.github.io/MagicMouseWin/#install)
&nbsp; [Watch the setup tutorial for both models](https://youtu.be/-7c-lgVJTjs) · [Interactive gesture guide](https://kucerajosef.github.io/MagicMouseWin/) · [All releases](https://github.com/kucerajosef/MagicMouseWin/releases) · [Troubleshooting](#if-something-goes-wrong)

![Gesture guide showing one-finger scrolling, quick one-finger browser swipes and two-finger desktop switching](assets/gestures.svg)

## Features

| Feature | Status |
|---|---|
| Vertical and horizontal scrolling (speed, acceleration, 1/2-finger, inverse, axis lock) | ✅ |
| Smooth (high-resolution) scrolling and momentum | ✅ |
| No scrolling while the mouse moves | ✅ |
| 1-finger fast swipe → browser Back / Forward (swappable, sensitivity) | ✅ |
| 2-finger fast swipe → switch virtual desktops (swappable, sensitivity) | ✅ |
| 2-finger fast swipe up/down → Task View / Show desktop | ✅ (off by default) |
| Middle click (click in the middle of the mouse) | ✅ |
| Tap to click: 1/2/3 fingers → primary / secondary / middle | ✅ |
| Live touch visualiser | ✅ |
| Battery level | ⚠️ best effort |
| Magic Mouse (2009, A1296) | ✅ |
| Magic Mouse 2 (2015, Lightning, A1657), over Bluetooth | ✅ |
| Magic Mouse with USB-C (2024), over Bluetooth | 🧪 should work, untested |


---

## Install

[Windows setup video on YouTube](https://youtu.be/-7c-lgVJTjs) · 3 min 25 sec · English captions

**You need:**
* Windows 10 or 11, 64-bit (x64).
* A **Magic Mouse (2009, model A1296)** or **Magic Mouse 2 (model A1657)**, paired in *Settings → Bluetooth & devices*. Model number: under the mouse. For Magic Mouse 2, use v0.6.0 or later and disconnect the Lightning cable before using gestures.
* **Secure Boot off** in your PC's UEFI/BIOS settings. This preview's driver isn't signed by Microsoft, and Windows only loads such drivers in Test Mode, which Secure Boot doesn't allow.

**Steps:**
1. Download **`MagicMouseWin-Setup-x.y.z.exe`** from the [latest release](https://github.com/kucerajosef/MagicMouseWin/releases).
2. Run it. Windows shows **"Windows protected your PC"** because the installer isn't code-signed yet: click **More info → Run anyway**.
3. If Windows isn't in Test Mode yet, Setup explains why it's needed and asks you to agree. It then:
   * turns on Test Mode ("Test Mode" appears in the corner of the desktop),
   * pauses BitLocker for one restart if it's on, so Windows doesn't ask for the recovery key,
   * asks you to restart, and finishes installing the driver automatically after the restart.
4. MagicMouseWin starts in the tray (notification area). Its tooltip should say **"Magic Mouse: active"**. Click the icon for settings: hover over any option for an explanation, and tick **Live touches** to watch your fingers.

If Secure Boot is on, Setup says so and stops before changing anything.

**Good to know about Test Mode:** Windows then also accepts other test-signed drivers, which makes the PC somewhat less protected, and some games with anti-cheat refuse to run. A Microsoft-signed release won't need it.

If you use Apple's Boot Camp mouse driver or another Magic Mouse utility, uninstall it first.

## Uninstall

*Settings → Apps → Installed apps → MagicMouseWin → Uninstall.* This removes the driver, its test certificate and the autostart entry, and the mouse goes back to a plain two-button mouse. If Setup turned on Test Mode, it offers to turn it off again (takes effect after a restart).

## If something goes wrong

Not listed below? [Report a bug](https://github.com/kucerajosef/MagicMouseWin/issues/new?template=bug_report.yml) and include **Copy diagnostics** (tray icon → settings) and, for installation problems, the installer's log `C:\ProgramData\MagicMouseWin\install.log`.

| Symptom | What to do |
|---|---|
| "MagicMouseWin can't be installed on this PC yet" | Secure Boot is on. Turn it off in the UEFI/BIOS settings and run Setup again. |
| Tray says *Secure Boot is on, so Windows blocks the preview driver*; the mouse may not work at all | Secure Boot was turned on after installing. Turn it off again in the UEFI/BIOS settings, or uninstall MagicMouseWin to use the Magic Mouse as a normal mouse. |
| Tray says *Test Mode is off*, or problem code 52 although `bcdedit` shows `testsigning Yes` | Windows started without Test Mode, e.g. after Secure Boot was turned on and off again. Turn *Memory integrity* off if it's on, then run `bcdedit /set testsigning on` as administrator (or run Setup again) and restart. "Test Mode" must show on the desktop. |
| Magic Mouse 2 moves but gestures do not work | Check the version in **Copy diagnostics**. Use v0.6.0 or later, unplug the Lightning cable and reconnect over Bluetooth. |
| "No paired Magic Mouse found" | Pair the mouse in *Settings → Bluetooth & devices*, then run Setup again. |
| Mouse shows "driver error", problem code **52** | Windows rejected the driver's signature. Check that "Test Mode" shows on the desktop. If *Memory integrity* is on (*Windows Security → Device security → Core isolation*), turn it off and restart. |
| Mouse shows "driver error" after removing another Magic Mouse tool | Its filter was left on the device. Run Setup again: it removes filters whose driver no longer exists. |
| Tray says *driver not installed* | Turn the mouse off and on. If that doesn't help, check the log above; `sc query MagicMouseFilter` shows whether the driver runs. |
| Tray says *driver and app don't match* | An older driver is still loaded. Turn the mouse off and on, or restart. |
| *could not enable multi-touch* | Turn the mouse off and on so the driver sees the connection being set up. |
| *connected, waiting for touch data* | The enable command was sent but nothing arrived. Please [report a bug](https://github.com/kucerajosef/MagicMouseWin/issues/new?template=bug_report.yml). |
| Another window scrolls when you move the mouse | Windows scrolls the window under the cursor (*Settings → Bluetooth & devices → Mouse → Scroll inactive windows*). Tick **No scrolling while the mouse moves**, or untick **Momentum**. |
| Blue screen / boot loop | Bluetooth (and so the driver) doesn't load in **Safe Mode**. Boot into Safe Mode and run `sc config MagicMouseFilter start= disabled` as administrator, restart normally, then uninstall. |

## Get help

| I want to… | Where |
|---|---|
| Ask a question ("how do I…", "does it work with…") | [Discussions → Q&A](https://github.com/kucerajosef/MagicMouseWin/discussions/categories/q-a) |
| Report something that doesn't work | [Bug report](https://github.com/kucerajosef/MagicMouseWin/issues/new?template=bug_report.yml): the form asks for the diagnostics it needs |
| Suggest a gesture, setting or improvement | [Feature request](https://github.com/kucerajosef/MagicMouseWin/issues/new?template=feature_request.yml) or [Discussions → Ideas](https://github.com/kucerajosef/MagicMouseWin/discussions/categories/ideas) |

**Copy diagnostics** in the settings window (tray icon) copies the app and driver status, detected mouse model, your Windows version and your settings, ready to paste into a report. It contains no personal data. **Show details** below it displays the same numbers.

## Support the project

MagicMouseWin is free and open source, and it will stay that way. Contributions on [Ko-fi](https://ko-fi.com/joku157600) are voluntary and go to one goal first: **making installation easy and safe for everyone.**

**Why it costs money:** Windows only loads drivers that Microsoft has signed. Microsoft signs drivers only for developers verified with an **EV code-signing certificate**, which costs a few hundred euros a year. Without it, the preview needs Secure Boot off and Test Mode on.

**What changes once the certificate is funded:**

| Today (preview) | With the signed release |
|---|---|
| Secure Boot must be off | Secure Boot stays on |
| Windows Test Mode, with the "Test Mode" note on the desktop | Normal Windows, no Test Mode |
| "Windows protected your PC" warning, unknown publisher | Signed installer with a named publisher |
| Restart and settings changes during setup | Next → Next → Finish |

**Where the money goes, in order:**
1. The EV code-signing certificate and Microsoft driver signing for MagicMouseWin.
2. Renewing it each year, so updates stay signed.
3. If there's more: test hardware, such as the USB-C Magic Mouse, to confirm support for newer models.

Progress towards the goal is posted in [Discussions → Announcements](https://github.com/kucerajosef/MagicMouseWin/discussions/categories/announcements). Not able to contribute? Reporting bugs, testing previews and telling others about the project help just as much.

## Known limitations

* Use Bluetooth for Magic Mouse 2 (PID `0269`) gestures. Disconnect the Lightning cable first. The USB-C model (PID `0323`) uses the same touch protocol but is untested on hardware.
* One mouse at a time: with two Magic Mice on, gestures follow the one that connected last.
* Gestures need the tray app running. Without it you have a normal two-button mouse; after exiting the app, switch the mouse off and on.
* Left-handed mode and pointer speed come from Windows' own mouse settings.
* "Ignore input when lifted" from some commercial tools isn't implemented.

## Privacy and security

* No telemetry. Scrolling and gestures work offline. The optional Ko-fi buttons open the support page in your browser. Settings are stored in `%APPDATA%\MagicMouseWin\settings.json`.
* The driver's control device `\\.\MagicMouseFilter` can be opened by users signed in at the PC (not by services, network logons or sandboxed apps), by one program at a time. Changing settings needs write access, and only the known "multi-touch on" commands can be sent to the mouse.

---

## How it works

This is a clean-room implementation. It was written from the publicly documented Magic Mouse protocol (as implemented in the Linux kernel's `drivers/hid/hid-magicmouse.c`), not from any commercial product.

```
 Magic Mouse ──Bluetooth L2CAP──► BthEnum ──► MagicMouseFilter.sys ──► HidBth/HidClass ──► Windows cursor
                                                 │  ▲
                              touch reports ▼   │ "enable multi-touch" (model-specific feature report)
                                         \\.\MagicMouseFilter
                                                 │
                                         MagicMouseWin.exe (tray app)
                                         gesture engine → SendInput (wheel, keys, clicks)
```

* Windows receives movement and clicks by default. The tray app identifies the mouse from incoming reports or the paired Bluetooth device, then asks the driver to enable touch data.

| Model | Plain report | Enable multi-touch | Touch report |
|---|---|---|---|
| Magic Mouse (A1296) | `0x10` | `D7 01` | `0x29` |
| Magic Mouse 2 (A1657) | `0x12` (8 bytes) | `F1 02 01` | `0x12` (14-byte header + 8 bytes per finger) |

* **`MagicMouseFilter.sys`** is a KMDF lower filter between Windows' Bluetooth HID driver and the Bluetooth stack. It tracks the control and interrupt channels, sends the requested feature report and queues incoming reports for the app.
* Before passing touch reports to Windows, the filter converts `0x29` to `0x10` for the original mouse or shortens `0x12` to the plain format for Magic Mouse 2. It suppresses motion or button data when the app handles those inputs to avoid duplicate events.
* By default the **app moves the cursor and clicks** (with `SendInput`) from the touch reports. So once multi-touch is on, the Magic Mouse only moves the cursor while the app runs. After exiting the app, switch the mouse off and on to get the plain mouse back.
* **`MagicMouseWin.exe`** is the tray app. It runs the gesture engine (`src/MagicMouse.Core`, platform-independent and unit-tested) and injects scroll, keys and clicks with `SendInput`.

### Touch report format (Magic Mouse 1, report 0x29)

| Bytes | Meaning |
|---|---|
| 0 | `0x29` |
| 1, 2 | X / Y movement, low 8 bits |
| 3 | bit0 left, bit1 right, bits 2-3 X high, bits 4-5 Y high (10-bit signed) |
| 4, 5 | timestamp |
| 6 + 8·n | finger n: X (12-bit signed), Y (12-bit signed, inverted), touch major/minor, size, id, orientation, state (`0x30` start, `0x40` drag) |

### Touch report format (Magic Mouse 2, report 0x12)

The parser distinguishes the two formats by length. A 14-byte report with no fingers still counts as a touch report. Offsets below include the report ID and exclude the Bluetooth HIDP header.

| Bytes | Meaning |
|---|---|
| 0 | `0x12` |
| 1 | Left and right buttons in bits 0 and 1 |
| 2–3, 4–5 | X and Y movement as signed 16-bit little-endian integers |
| 6–7 (plain) or 6–13 (touch) | Remaining header bytes, ignored by the parser |
| 14 + 8·n (touch only) | Finger n, in the same eight-byte format as the original mouse |

---

## For developers

### Build

**GitHub Actions (no local tools needed):** `.github/workflows/build.yml` runs the tests, builds the driver with the WDK (test-signed), publishes the app and builds the installer with Inno Setup. Artifacts:
* **MagicMouseWin-Setup**: the installer;
* **MagicMouseWin-x64**: `MagicMouseFilter.sys`, its test certificate, `MagicMouseWin.exe` (needs the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)) and the scripts.

**Locally:**
1. Install Visual Studio 2022 with **Desktop development with C++**, the **Windows SDK**, and the **Windows Driver Kit (WDK)** extension, plus the **.NET 8 SDK** and [Inno Setup 6](https://jrsoftware.org/isinfo.php).
2. Build:
   ```bash
   msbuild driver\MagicMouseFilter\MagicMouseFilter.vcxproj /p:Configuration=Release /p:Platform=x64
   ```
   ```bash
   dotnet publish src\MagicMouse.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o out\app
   ```
   ```bash
   dotnet test tests\MagicMouse.Core.Tests
   ```

### Install without the installer

From an **elevated PowerShell** in the folder with the files, with Test Mode on (`bcdedit /set testsigning on`, then restart):

```bash
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

`install.ps1` copies the driver to `System32\drivers`, registers the `MagicMouseFilter` kernel service, adds it to the `LowerFilters` of every paired Magic Mouse (2009, Magic Mouse 2 or USB-C model) Bluetooth HID device, and restarts the mouse. If the driver isn't test-signed yet, sign it first with `sign-driver.ps1 -DriverPath .\MagicMouseFilter.sys`. To remove it: `uninstall.ps1`.

Downloaded scripts are blocked by PowerShell's execution policy; `-ExecutionPolicy Bypass` (or `Unblock-File`) gets around that.

### Release

1. Set `<Version>` in `src/MagicMouse.App/MagicMouse.App.csproj` (for example `0.6.0`) and push to `main`.
2. On GitHub: **Actions → release → Run workflow** (branch `main`).

The workflow builds everything, creates the tag `v0.6.0` on that commit and publishes the GitHub Release with the installer and a zip of the bare files. Versions `0.x` are marked as pre-releases. The text comes from `.github/release-notes.md` plus the list of commits. If that version is already released, it stops and asks you to raise the version.

Pushing a tag `vX.Y.Z` (it must match the version) or creating a release with a new tag on github.com works too.

### Layout

```
driver/MagicMouseFilter/   KMDF lower filter (C) + public IOCTL header
src/MagicMouse.Core/       report parser + gesture engine (portable, tested)
src/MagicMouse.App/        WinForms tray app, driver client, SendInput
tests/                     xUnit tests for the engine
scripts/                   install / uninstall / test-sign, installer helpers (PowerShell)
installer/                 Inno Setup script
assets/                    app icon (drawn by tools/make-icon.py)
```

---

## License

[MIT](LICENSE). The software comes without warranty: it installs a kernel driver, so use it at your own risk.

Apple, Magic Mouse and Boot Camp are trademarks of Apple Inc. This project is not affiliated with or endorsed by Apple.
