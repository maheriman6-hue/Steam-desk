# QuickDeck

## QuickDeck 0.3.13

- Portrait phones show the live trackpad directly in the deck instead of extra Trackpad/Desktop buttons or a volume dial.
- Trackpad and Desktop controls include a live PC keyboard field. Tapping the Desktop view focuses it and opens the Android keyboard immediately.
- Portrait Trackpad shows only the full-size touch surface. Mouse buttons, mode chips, and the permanent keyboard box are removed.
- The PC keyboard opens automatically only while Windows has a text caret/focus.
- PC clipboard text syncs to the phone clipboard. Phone clipboard text syncs to Windows.
- Trackpad pointer-session closure no longer appears as device revocation.
- Trackpad sensitivity panel with cursor, scroll, acceleration, smoothing, and tap time.
- Clipboard sync with foreground service, selection menu, notification button, and resume sync.
- Same-device reconnect uses the existing credential and returns the layout without authorization failure.
- Ping interval is 60 seconds with 45-second authentication/layout grace.
- Reconnect backoff starts at 2 seconds and reaches 30 seconds.
- Header shows the active PC and page, such as IMAN.Home.
- Key guide button removed from the default deck.
- Two-finger vertical scroll direction is reversed.
- Files copied on Windows are sent to the phone Downloads/QuickDeck folder.
- Files selected on the phone Transfer screen are saved to Windows Downloads/QuickDeck.
- Trackpad motion uses velocity smoothing, short directional prediction, 16 ms motion flushing, and longer Wi-Fi keepalive/retry handling.
- Android TV and Leanback devices can launch QuickDeck and use D-pad navigation, Trackpad mode, keyboard shortcuts, and text typing.
- Desktop view streams a selectable Windows monitor to the phone at adjustable quality. Use Trackpad mode for mouse movement and clicks beside the stream.
- Antigravity shortcut panels include quick open, command palette, search, navigation, editor, terminal, and debug actions.

QuickDeck (Steam-desk) turns an Android phone into a shortcut deck and trackpad for Windows. Create presets on Windows, then use the phone as the controller. The receiver supplies the active preset and its buttons, icons, and pages when the phone connects.

## Set up

1. Build the two apps using the instructions below. Open the generated Windows receiver and install the generated debug APK on Android 8 or newer.
2. The grid starts empty. Choose **+ Add** to create a shortcut or **Add starter preset** for sample keys. Click **Show on phone** to activate the selected page. QuickDeck saves changes automatically.
3. Choose **Pair over Wi-Fi** or **Pair over USB** on Windows. In the Android app, open **Connect → Scan pairing code** and scan the Windows QR code.
4. Approve the device on Windows. The active deck appears on the phone automatically. Tap a shortcut to run it on Windows. For example, try the starter media keys, or make an **Open program** shortcut and choose an installed app from the Windows picker.

### Background clipboard copy setup

On Android 10+, QuickDeck cannot read the clipboard while it has no focus. To copy text in another app and paste it on Windows without opening QuickDeck:

1. Connect the phone by USB and run:

       adb shell pm grant dev.pcdeck android.permission.READ_LOGS
       adb shell appops set dev.pcdeck SYSTEM_ALERT_WINDOW allow
       adb shell am force-stop dev.pcdeck

2. Open QuickDeck once and tap **Allow** on the device-log access message.
3. In QuickDeck Settings, turn on **Copy in background**.

The status should become **On**. If setup is incomplete, it shows **Needs setup**. The manual "Copy to PC" and "Send clipboard" actions remain available.

If the Windows window is hidden, double-click the QuickDeck tray icon, or start the receiver again to reopen the window.

## App shortcuts

Choose **Open program** in the Windows editor. QuickDeck includes presets for Chrome, Edge, Firefox, Visual Studio Code, Excel, and Word. On the phone, tap once to launch. Double-tap a tile marked **•••** to open its command panel. Bring the target program to the foreground on Windows before using a command. The panel stays open until you choose **Done**, open the app, or change layouts.

Choose **Double-tap shortcuts** in the Windows editor to customize a preset or create one for another app. Enter the foreground executable name from Task Manager and up to 24 lines such as `New tab=Ctrl+T`. Choose **Use menu**, then **Save shortcut**. Use the key combinations configured in your app. Existing advanced double-tap and key-down bindings take priority over the panel.

## Routines

On Windows choose **+ Add → Routine • Open a group of apps → Choose apps and trigger**. Add up to eight programs from existing deck buttons, installed apps, or local executables. Existing deck buttons are copied into the routine, so later changes to those buttons do not change the routine. Reorder the apps, choose **Use routine**, name the button, then **Save shortcut**.

Tap the button on a connected phone to start the programs in order. Windows can finish opening them in a different order. If a program fails, QuickDeck still tries the remaining apps.

Manual launch is the default. Each routine can also have one of these triggers, even on an inactive page.

- **Windows sign-in** starts the receiver in the tray for your Windows account and runs the routine after login. Saving the first sign-in routine enables startup. Removing the last one disables it. Keep the receiver at the same path.
- **First phone connection** runs once when an authenticated phone connects after the receiver starts. Reconnecting during the same receiver session won't repeat it.

To disable automation, edit the routine, choose **Only when I tap the button**, then **Use routine → Save shortcut**. Copies made on the phone are manual by default.

## Wi-Fi and USB

- **Wi-Fi** requires both devices on the same private network. The QR code supplies the address and certificate fingerprint. The phone tries the alternate addresses from the code when the first is unreachable. Choose the network adapter’s address on the PC if needed.
- **USB** uses a data cable and Android Platform-Tools (`adb`). The receiver can find the SDK in this workspace, the standard Android Studio SDK location, or on PATH. Enable **USB debugging** in Android Developer options, plug in the phone, and approve Windows on the phone. **Pair over USB** creates a tunnel and shows its QR code. Wi-Fi and manual IP entry are unnecessary for USB mode. After unplugging, use **Pair over USB** to restore the tunnel. A previously paired phone can reconnect with its saved credentials as soon as the tunnel is restored.
- Wi-Fi and USB connections for the same PC can be saved separately. Both use the same PC presets.

## Manage presets on Windows

- Select a preset and page, then click a tile. For **Open program**, choose **Choose installed app** to use its name and Windows icon, or use **Browse for .exe**. For **Keyboard shortcut**, choose **Record shortcut**.
- Use **Show on phone** to switch the active preset or page. Edits to the active deck appear on connected phones after saving. On Android, **Edit** lets you add, copy, rename, move, or remove buttons. Windows saves those edits and sends the layout to connected phones.
- Windows supports keyboard shortcuts, text, local executables, websites, media keys, volume, page shortcuts, and OBS. **Advanced actions** accepts JSON bindings for multi-actions, random actions, double press, hold, and push-to-talk. You can find the editable JSON for an existing shortcut there.
- To use OBS, enable its WebSocket server on port 4455. The QuickDeck tray menu has **OBS WebSocket password** for OBS credentials.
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

The Windows executable is generated at dist/windows/QuickDeck.exe. Gradle writes the APK to android/app/build/outputs/apk/debug/app-debug.apk. Keep the Gradle wrapper checked in so the Android build can download the pinned Gradle version.

The integration checks cover secure pairing, preset sync, phone edits, action execution, icon transfer, and trackpad release on disconnect. Test QR scanning, USB, rotation, and vibration on your phone.

Receiver presets, paired-device credentials, and TLS keys are local to each Windows user. Clone the source and set up each PC and phone connection separately.
