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

    public static Task<bool> Open(string id) => Sta(() =>
    {
        nint pidl = Parse(id);
        if (pidl == nint.Zero) return false;
        try
        {
            var call = new ShellExecuteInfo
            {
                Size = Marshal.SizeOf<ShellExecuteInfo>(),
                Mask = 0x0000000C | 0x00000400,
                Item = pidl,
                Show = 1
            };
            return ShellExecuteEx(ref call);
        }
        finally { Marshal.FreeCoTaskMem(pidl); }
    });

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
