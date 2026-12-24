using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.CSharp.RuntimeBinder;
using Microsoft.Win32;

namespace PCDeck;

[SupportedOSPlatform("windows")]
internal static class WindowsApps
{
    private const string Folder = "shell:::{4234d49b-0245-4df3-b780-3893943456e1}";

    public sealed record Entry(string Name, string? Id, string? Executable)
    {
        public string Label => Name;
    }

    public static bool ValidId(string? id) => id is { Length: > 0 and <= 260 } && id is not "." and not ".." &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '!' or '{' or '}');

    public static Task<Entry[]> Catalog() => Sta(() =>
    {
        var entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        object? shell = null, folder = null, items = null;
        try
        {
            if (Type.GetTypeFromProgID("Shell.Application") is { } type)
            {
                shell = Activator.CreateInstance(type);
                if (shell is not null) folder = ((dynamic)shell).NameSpace(Folder);
                if (folder is not null) items = ((dynamic)folder).Items();
                if (items is not null)
                {
                    int count = Math.Min((int)((dynamic)items).Count, 3000);
                    for (int index = 0; index < count; index++)
                    {
                        object? item = null;
                        try
                        {
                            item = ((dynamic)items).Item(index);
                            if (item is null) continue;
                            string? id = (string?)((dynamic)item).Path;
                            string? name = (string?)((dynamic)item).Name;
                            if (ValidId(id) && !string.IsNullOrWhiteSpace(name)) entries.TryAdd(id!, new(name, id, null));
                        }
                        catch (Exception error) when (error is COMException or RuntimeBinderException or InvalidCastException) { }
                        finally { Release(item); }
                    }
                }
            }
        }
        catch (Exception error) when (error is COMException or RuntimeBinderException or InvalidCastException) { }
        finally { Release(items); Release(folder); Release(shell); }

        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var registryView in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, registryView);
                using var paths = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
                if (paths is null) continue;
                foreach (var name in paths.GetSubKeyNames())
                {
                    using var item = paths.OpenSubKey(name);
                    if (item?.GetValue(null) is not string path) continue;
                    path = Path.TrimEndingDirectorySeparator(path.Trim().Trim('"'));
                    if (!ActionEngine.IsLocalExecutable(path)) continue;
                    var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
                    var label = string.IsNullOrWhiteSpace(info.FileDescription) ? Path.GetFileNameWithoutExtension(path) : info.FileDescription;
                    if (entries.Values.Any(existing => string.Equals(existing.Name, label, StringComparison.CurrentCultureIgnoreCase))) continue;
                    entries.TryAdd(path, new(label, null, path));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                System.Security.SecurityException or ArgumentException or System.ComponentModel.Win32Exception) { }
        }
        return entries.Values.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    });

    public static Task<bool> Open(string id, bool maximize, CancellationToken ct) => Sta(() =>
    {
        var request = maximize ? BeginActivation() : 0;
        var path = maximize ? ResolvePath(id) : null;
        if (maximize && ActivateExisting(path, id, ct, request)) return true;
        nint pidl = Parse(id);
        if (pidl == nint.Zero) return false;
        try
        {
            var call = new ShellExecuteInfo
            {
                Size = Marshal.SizeOf<ShellExecuteInfo>(),
                Mask = 0x0000000C | 0x00000400 | (maximize ? 0x40u : 0u), // SEE_MASK_NOCLOSEPROCESS
                Item = pidl,
                Show = maximize ? 3 : 1
            };
            if (!ShellExecuteEx(ref call)) return false;
            if (maximize)
            {
                using var handle = new Microsoft.Win32.SafeHandles.SafeProcessHandle(call.Process, ownsHandle: true);
                int pid = handle.IsInvalid ? 0 : GetProcessId(handle);
                _ = ActivateWhenReady(pid, path, id, ct, request);
            }
            return true;
        }
        finally { Marshal.FreeCoTaskMem(pidl); }
    });

    private static long latest;
    internal static long BeginActivation() => Interlocked.Increment(ref latest);

    // Resolve the same AppsFolder entry used by the picker, including existing saved IDs.
    private static string? ResolvePath(string id)
    {
        object? shell = null, folder = null, item = null;
        try
        {
            if (Type.GetTypeFromProgID("Shell.Application") is not { } type) return null;
            shell = Activator.CreateInstance(type);
            if (shell == null) return null;
            folder = ((dynamic)shell).NameSpace(Folder);
            if (folder == null) return null;
            item = ((dynamic)folder).ParseName(id);
            if (item == null) return null;
            string? path = ((dynamic)item).ExtendedProperty("System.Link.TargetParsingPath") as string;
            return path != null && ActionEngine.IsLocalExecutable(path) ? path : null;
        }
        catch (Exception error) when (error is COMException or RuntimeBinderException or InvalidCastException)
        { return null; }
        finally { Release(item); Release(folder); Release(shell); }
    }

    private static bool Matches(int owner, int pid, string? path, string? id)
    {
        if (owner <= 0 || owner == Environment.ProcessId) return false;
        if (owner == pid) return true;
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(owner);
            if (path != null && path.Equals(process.MainModule?.FileName, StringComparison.OrdinalIgnoreCase))
                return true;
            if (id == null) return false;
            uint length = 131;
            var name = new System.Text.StringBuilder((int)length);
            return GetApplicationUserModelId(process.SafeHandle, ref length, name) == 0 &&
                name.ToString().Equals(id, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        { return false; }
    }

    // EnumWindows visits windows in Z order, including minimized windows.
    private static nint FindWindow(int pid, string? path, string? id)
    {
        nint found = 0;
        var processes = new Dictionary<int, bool>();
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || GetWindow(window, 4) != 0 ||
                (GetWindowLong(window, -20) & 0x08000080) != 0 || GetWindowTextLengthW(window) == 0)
                return true; // Skip tools, owned popups and non-activating helper windows.
            if (DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;
            GetWindowThreadProcessId(window, out int owner);
            if (!processes.TryGetValue(owner, out bool matches))
                processes[owner] = matches = Matches(owner, pid, path, id);
            if (!matches) return true;
            found = window;
            return false;
        }, 0);
        return found;
    }

    internal static bool ActivateExisting(string? path, string? id, CancellationToken ct, long request)
    {
        var window = FindWindow(0, path, id);
        if (window == 0) return false;
        _ = BringForward(window, ct, request);
        return true;
    }

    private static async Task BringForward(nint window, CancellationToken ct, long request)
    {
        GetWindowThreadProcessId(window, out int owner);
        for (int i = 0; i < 4; i++)
        {
            if (ct.IsCancellationRequested || request != Interlocked.Read(ref latest)) return;
            GetWindowThreadProcessId(window, out int current);
            if (owner == 0 || owner != current) return;
            bool canMaximize = (GetWindowLong(window, -16) & 0x10000) != 0;
            if (canMaximize && (!IsZoomed(window) || IsIconic(window))) ShowWindowAsync(window, 3);
            else if (IsIconic(window)) ShowWindowAsync(window, 9);
            var popup = GetLastActivePopup(window);
            var target = popup != 0 && IsWindowVisible(popup) && !IsWindowEnabled(window) ? popup : window;
            if (GetForegroundWindow() != target)
            {
                if (i == 0) SetForegroundWindow(target);
                else ActivateFromBackground(target);
            }
            if (GetForegroundWindow() == target && !IsIconic(window) && (!canMaximize || IsZoomed(window))) return;
            await Task.Delay(75).ConfigureAwait(false);
        }
    }

    internal static async Task ActivateWhenReady(int pid, string? path, string? id, CancellationToken ct, long request)
    {
        try
        {
            for (int i = 0; i < 32; i++)
            {
                await Task.Delay(i < 5 ? 100 : 300, ct).ConfigureAwait(false);
                if (request != Interlocked.Read(ref latest)) return;
                var window = FindWindow(pid, path, id);
                if (window == 0) continue;
                await BringForward(window, ct, request).ConfigureAwait(false);
                return;
            }
        }
        catch (OperationCanceledException) { }
    }

    private static void ActivateFromBackground(nint target)
    {
        // A phone tap doesn't give the tray process keyboard focus. Share the
        // active desktop queue only during the requested window switch.
        uint current = GetCurrentThreadId();
        uint foreground = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        if (foreground == 0 || foreground == current || !AttachThreadInput(current, foreground, true)) return;
        try { BringWindowToTop(target); SetForegroundWindow(target); }
        finally { AttachThreadInput(current, foreground, false); }
    }

    private delegate bool WindowCallback(nint window, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] private static extern nint GetLastActivePopup(nint window);
    [DllImport("user32.dll")] private static extern int GetWindowTextLengthW(nint window);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(nint hwnd);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint first, uint second, bool attach);

    [DllImport("kernel32.dll")]
    private static extern int GetProcessId(Microsoft.Win32.SafeHandles.SafeProcessHandle handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetApplicationUserModelId(Microsoft.Win32.SafeHandles.SafeProcessHandle process,
        ref uint length, System.Text.StringBuilder id);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, int command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint hwnd, int command);

    internal static nint Parse(string id) => ValidId(id) &&
        SHParseDisplayName(Folder + "\\" + id, nint.Zero, out nint pidl, 0, out _) >= 0 ? pidl : nint.Zero;

    internal static Task<T> Sta<T>(Func<T> action)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { result.TrySetResult(action()); }
            catch (Exception error) { result.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        public int Size;
        public uint Mask;
        public nint Window;
        public string? Verb, File, Parameters, Directory;
        public int Show;
        public nint Instance, Item;
        public string? Class;
        public nint ClassKey;
        public uint Hotkey;
        public nint Icon, Process;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, nint bindContext, out nint item, uint attributes, out uint foundAttributes);
    [DllImport("shell32.dll", EntryPoint = "ShellExecuteExW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellExecuteEx(ref ShellExecuteInfo info);
}
