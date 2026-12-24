# PC Deck

Create presets on Windows, then use an Android phone as the controller. The receiver supplies the active preset and its buttons, icons, and pages when the phone connects.

## Set up

1. Open the [Windows receiver](dist/windows/PCDeck.Receiver.exe). Install the [Android APK](dist/android/PCDeck-debug.apk) on Android 8 or newer.
2. In the Windows window, choose a preset and click **Show on phone**. A fresh install comes with **Starter shortcuts**. If you already have decks, use **Add starter preset** to add those sample keys without changing your existing decks.
3. Choose **Pair over Wi-Fi** or **Pair over USB** on Windows. In the Android app, open **Connect → Scan pairing code** and scan the Windows QR code.
4. Approve the device on Windows. The active deck appears on the phone automatically. Tap a shortcut to run it on Windows. For example, try the starter media keys, or make an **Open program** shortcut and browse to a local executable path by pasting it into the action editor.

If the Windows window is hidden, double-click the PC Deck tray icon, or start the receiver again to reopen the window.

## Wi-Fi and USB

- **Wi-Fi** requires both devices on the same private network. The QR code supplies the address and certificate fingerprint. The phone tries the alternate addresses from the code when the first is unreachable. Choose the network adapter’s address on the PC if needed.
- **USB** uses a data cable and Android Platform-Tools (`adb`). The receiver can find the SDK in this workspace, the standard Android Studio SDK location, or on PATH. Enable **USB debugging** in Android Developer options, plug in the phone, and approve Windows on the phone. **Pair over USB** creates a tunnel and shows its QR code. Wi-Fi and manual IP entry are unnecessary for USB mode. After unplugging, use **Pair over USB** to restore the tunnel. A previously paired phone can reconnect with its saved credentials as soon as the tunnel is restored.
- Wi-Fi and USB connections for the same PC can be saved separately. Both use the same PC presets.

## Manage presets on Windows

- Select a preset and page, then click a tile. For **Open program**, choose **Choose installed app** to use its name and Windows icon, or use **Browse for .exe**. For **Keyboard shortcut**, choose **Record shortcut**.
- Use **Show on phone** to switch the active preset or page. Edits to the active deck appear on connected phones after saving. On Android, **Edit** lets you add, copy, rename, move, or remove buttons. Windows saves those edits and sends the layout to connected phones.
- Windows supports keyboard shortcuts, text, local executables, websites, media keys, volume, page shortcuts, and OBS. **Advanced actions** accepts JSON bindings for multi-actions, random actions, double press, hold, and push-to-talk. You can find the editable JSON for an existing shortcut there.
- To use OBS, enable its WebSocket server on port 4455. The PC Deck tray menu has **OBS WebSocket password** for OBS credentials.
- Device revocation is available under **Paired devices** in the Windows tray menu.

The receiver stores your data under `%LOCALAPPDATA%\PC Deck`. TCP port 47800 uses TLS. If asked to allow network access through Windows Firewall, select the private network profile.

## Trackpad and rotation

- Open **Trackpad** to move or click with one finger. Tap with two fingers for a right click, or slide two fingers to scroll.
- **Drag** uses the left mouse button, **Orbit** uses the middle mouse button, and **Pan** uses Shift plus the middle mouse button for Blender navigation.
- Turn on **Settings → Haptic feedback** for distinct pulses on clicks, wheel steps, drag pickup and release, orbit, and pan. **Test vibration** checks whether your phone can vibrate. Physical feedback depends on the phone motor.
- Rotate the phone with Android auto-rotate enabled. Landscape moves navigation to the side and gives the trackpad more room. The button grid adjusts its columns to fit without changing button order.

## Build and verify

Open [PCDeck.slnx](PCDeck.slnx) with .NET 10 and open `android` in Android Studio, or use JDK 17 and Android SDK Platform 35 with the Gradle wrapper.

```powershell
dotnet build .\PCDeck.slnx
dotnet run --project .\checks\PCDeck.Checks.csproj
dotnet publish .\receiver\PCDeck.Receiver.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\dist\windows
Set-Location .\android
.\gradlew.bat :app:assembleDebug :app:lintDebug
```

The Windows integration check exercises secure pairing, PC-only edits, preset delivery to connected clients, and a synced key launching its assigned Windows program. Test scanning and USB reconnection on a physical Android phone.
