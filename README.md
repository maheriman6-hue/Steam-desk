# PC Deck

PC Deck (Steam-desk) turns an Android phone into a shortcut deck and trackpad for Windows. Create presets on Windows, then use the phone as the controller. The receiver supplies the active preset and its buttons, icons, and pages when the phone connects.

## Set up

1. Build the two apps using the instructions below. Open the generated Windows receiver and install the generated debug APK on Android 8 or newer.
2. In the Windows window, choose a preset and click **Show on phone**. A fresh install comes with **Starter shortcuts**. If you already have decks, use **Add starter preset** to add those sample keys without changing your existing decks.
3. Choose **Pair over Wi-Fi** or **Pair over USB** on Windows. In the Android app, open **Connect → Scan pairing code** and scan the Windows QR code.
4. Approve the device on Windows. The active deck appears on the phone automatically. Tap a shortcut to run it on Windows. For example, try the starter media keys, or make an **Open program** shortcut and choose an installed app from the Windows picker.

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

## Build on another PC

Clone this repository, or run git pull from your existing checkout. Install the .NET 10 SDK on Windows. For Android, install JDK 17 and Android SDK Platform 35, or open the android folder in Android Studio so it can configure the SDK. For command-line builds, set JAVA_HOME and ANDROID_HOME to your installed tools.

Run these commands from the repository root in PowerShell.

    dotnet build .\PCDeck.slnx
    dotnet run --project .\checks\PCDeck.Checks.csproj
    dotnet publish .\receiver\PCDeck.Receiver.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\dist\windows
    Set-Location .\android
    .\gradlew.bat :app:assembleDebug :app:lintDebug

The Windows executable is generated at dist/windows/PCDeck.Receiver.exe. Gradle writes the APK to android/app/build/outputs/apk/debug/app-debug.apk. Keep the Gradle wrapper checked in so the Android build can download the pinned Gradle version.

The integration checks cover secure pairing, preset sync, phone edits, action execution, icon transfer, and trackpad release on disconnect. Test QR scanning, USB, rotation, and vibration on your phone.

Receiver presets, paired-device credentials, and TLS keys are local to each Windows user. Clone the source and set up each PC and phone connection separately.
