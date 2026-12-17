☕ **[Support MagicMouseWin on Ko-fi](https://ko-fi.com/joku157600)**

MagicMouseWin is free and stays free. Contributions fund the **code-signing certificate** Microsoft requires for signing drivers. Once it's funded, installing needs no Secure Boot changes, no Test Mode and no warnings. [Where the money goes](https://github.com/kucerajosef/MagicMouseWin#support-the-project)

## Install

1. Pair your **Magic Mouse (2009, A1296, two AA batteries)** or **Magic Mouse 2 (2015, A1657, Lightning)** in Windows Settings → Bluetooth & devices. Disconnect the charging cable for scrolling and gestures. The 2024 USB-C model is untested.
2. Download **MagicMouseWin-Setup-{{VERSION}}.exe** below and run it.
3. Windows shows **"Windows protected your PC"**: click **More info → Run anyway**. The installer isn't code-signed yet.
4. If Windows isn't in Test Mode yet, Setup explains why it's needed and asks you to agree. Restart when asked: the driver finishes installing after the restart.

**Requirements:** Windows 10/11 x64, **Secure Boot off** and **Windows Test Mode on** (this preview's driver isn't signed by Microsoft yet, so it only loads in Test Mode). These settings reduce system protection. Setup stops without changing anything if Secure Boot is on.

To uninstall: Settings → Apps → MagicMouseWin → Uninstall. It offers to turn Test Mode off again.

🌐 **[Website](https://kucerajosef.github.io/MagicMouseWin/)** · [Watch the setup tutorial for both models](https://youtu.be/-7c-lgVJTjs) · [Full instructions and troubleshooting](https://github.com/kucerajosef/MagicMouseWin#readme)

## Files

| File | For |
|---|---|
| `MagicMouseWin-Setup-{{VERSION}}.exe` | Everyone: installs the app and the driver |
| `MagicMouseWin-v{{VERSION}}-files-x64.zip` | Developers: the bare driver, scripts and app (needs the .NET 8 Desktop Runtime) |

