# MagicMouseWin

Open-source scrolling and gestures for the **Apple Magic Mouse (2009, model A1296, 2×AA)** on Windows 10/11.

This is a clean-room implementation. It was written from the publicly documented Magic Mouse protocol (as implemented in the Linux kernel's `drivers/hid/hid-magicmouse.c`), not from any commercial product.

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
| Magic Mouse 2 / 3 | ❌ not yet (different touch format) |

> **Status: written but not yet run on real hardware.** The gesture engine is unit-tested (32 tests) and the driver type-checks cleanly against the real WDK headers. Neither has been run against a physical mouse. Expect to debug a little on first install, and read "If something goes wrong" before you start.

---

## How it works

```
 Magic Mouse ──Bluetooth L2CAP──► BthEnum ──► MagicMouseFilter.sys ──► HidBth/HidClass ──► Windows cursor
                                                 │  ▲
                              touch reports ▼   │ "enable multi-touch" (feature 0xD7 0x01)
                                         \\.\MagicMouseFilter
                                                 │
                                         MagicMouseWin.exe (tray app)
                                         gesture engine → SendInput (wheel, keys, clicks)
```

* By default the mouse only sends plain movement and clicks (HID report `0x10`). Windows' built-in driver never asks for anything else, which is why there is no scrolling.
* **`MagicMouseFilter.sys`** is a small KMDF *lower filter* that sits between Windows' Bluetooth HID driver and the Bluetooth stack. It:
  * tracks the HID control and interrupt L2CAP channels;
  * when the app asks, sends `SET_REPORT(Feature) D7 01`, which turns on multi-touch reports (`0x29`: movement, buttons, and 8 bytes per finger);
  * copies every touch report to a queue the app reads;
  * can rewrite each `0x29` report into a normal `0x10` report before Windows sees it (only used when *Move cursor from the app* is off; on some PCs Windows still ignores the rewritten reports);
  * hides the hardware buttons from Windows only while the app needs to own clicks (middle click). This resets automatically if the app exits or crashes.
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

---

## 1. Build

### Option A: GitHub Actions (no local tools needed)
Push this folder to a GitHub repository. `.github/workflows/build.yml` runs the tests, builds the driver with the WDK, publishes the app, and uploads a **MagicMouseWin-x64** artifact containing `MagicMouseFilter.sys`, `MagicMouseWin.exe` and the scripts.

### Option B: locally
1. Install Visual Studio 2022 with **Desktop development with C++**, the **Windows SDK**, and the **Windows Driver Kit (WDK)** extension.
2. Install the **.NET 8 SDK**.
3. Build:
   ```bash
   msbuild driver\MagicMouseFilter\MagicMouseFilter.vcxproj /p:Configuration=Release /p:Platform=x64
   ```
   ```bash
   dotnet publish src\MagicMouse.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o out\app
   ```
   ```bash
   dotnet test tests\MagicMouse.Core.Tests
   ```

`MagicMouseWin.exe` needs the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0). Use `--self-contained true` for a version that doesn't.

---

## 2. Install (on your own PC)

Windows only loads kernel drivers signed by Microsoft. A self-built driver therefore needs **test-signing mode**:

* **Secure Boot must be off** (UEFI/BIOS setting), or Windows ignores test signing.
* The desktop shows a "Test Mode" watermark.
* Some anti-cheat games refuse to run in test mode.
* Shipping this to other people properly needs an EV code-signing certificate and Microsoft attestation signing.

Run these from an **elevated PowerShell** in the folder with the files:

```bash
bcdedit /set testsigning on
```
Reboot, then:
```bash
powershell -ExecutionPolicy Bypass -File .\sign-driver.ps1 -DriverPath .\MagicMouseFilter.sys
```
(Only needed if the driver isn't already test-signed. Visual Studio test-signs its own builds.)
```bash
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

`install.ps1` copies the driver to `System32\drivers`, registers the `MagicMouseFilter` kernel service, adds it to the `LowerFilters` of every paired Magic Mouse (2009) Bluetooth HID device, and restarts the mouse.

Then start **`MagicMouseWin.exe`** as a normal user. The tray tooltip should read **"Magic Mouse: active"**. Left-click the tray icon for settings, and tick **Live touches** to watch your fingers.

If you use Apple's Boot Camp mouse driver or another Magic Mouse utility, uninstall it first.

## 3. Uninstall

```bash
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
```
```bash
bcdedit /set testsigning off
```

---

## If something goes wrong

| Symptom | What to do |
|---|---|
| Mouse shows "driver error", problem code **52** | Windows rejected the driver's signature. Reboot after `bcdedit /set testsigning on` ("Test Mode" must show on the desktop), turn off *Memory integrity*, and run `install.ps1` again (it also trusts the bundled test certificate). |
| Mouse shows "driver error" after removing another Magic Mouse tool | Its filter was left on the device. `install.ps1` / `uninstall.ps1` remove filters whose driver no longer exists. |
| Tray says *driver not installed* | Check `sc query MagicMouseFilter`. If it's `STOPPED`, the device wasn't restarted: turn the mouse off and on. If the service won't start, test signing or Secure Boot is the usual cause. |
| *could not enable multi-touch* | The control channel wasn't found. Turn the mouse off and on so the filter sees the connection being set up. |
| *connected, waiting for touch data* | The enable command was sent but nothing arrived. Please open an issue with the details. |
| Cursor stops moving | Run `uninstall.ps1`. The 0x29 → 0x10 rewrite assumes the standard report layout (buttons, X int16, Y int16). |
| Blue screen / boot loop | Bluetooth (and so the filter) doesn't load in **Safe Mode**. Boot into Safe Mode and run `sc config MagicMouseFilter start= disabled`, reboot normally, then run `uninstall.ps1`. |

## Known limitations

* Magic Mouse 1 only (PID `030D`). Magic Mouse 2/3 use a different touch layout and enable command (`F1 02 01`), and aren't decoded yet.
* Gestures need the tray app running. Without it you have a normal two-button mouse.
* Left-handed mode and pointer speed come from Windows' own mouse settings.
* "Ignore input when lifted" from some commercial tools isn't implemented.
* `\\.\MagicMouseFilter` can be opened by any local user, so any local program could read touch positions. It is single-client.

## Layout

```
driver/MagicMouseFilter/   KMDF lower filter (C) + public IOCTL header
src/MagicMouse.Core/       report parser + gesture engine (portable, tested)
src/MagicMouse.App/        WinForms tray app, driver client, SendInput
tests/                     xUnit tests for the engine
scripts/                   install / uninstall / test-sign (PowerShell)
```
