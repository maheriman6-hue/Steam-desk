using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PCDeck;

internal static class ActionEngine
{
    private static readonly Dictionary<string, ushort> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CTRL"] = 0x11, ["SHIFT"] = 0x10, ["ALT"] = 0x12, ["WIN"] = 0x5B,
        ["ENTER"] = 0x0D, ["ESC"] = 0x1B, ["SPACE"] = 0x20, ["TAB"] = 0x09,
        ["BACKSPACE"] = 0x08, ["DELETE"] = 0x2E, ["UP"] = 0x26, ["DOWN"] = 0x28,
        ["LEFT"] = 0x25, ["RIGHT"] = 0x27, ["HOME"] = 0x24, ["END"] = 0x23
    };
    private static readonly Dictionary<string, ushort> Media = new()
    {
        ["play"] = 0xB3, ["next"] = 0xB0, ["previous"] = 0xB1, ["mute"] = 0xAD
    };

    public static bool Valid(DeckAction? action, bool nested = false) => action?.Type switch
    {
        "hotkey" => action.Keys is { Length: >= 1 and <= 8 } && action.Keys.All(key => VirtualKey(key) != 0) &&
            action.Keys.Select(VirtualKey).Distinct().Count() == action.Keys.Length,
        "text" => action.Text is { Length: > 0 and <= 512 } && !action.Text.Contains('\0'),
        "launch" => action.Path is { Length: > 0 and <= 260 } &&
            IsLocalExecutable(action.Path) &&
            (action.Arguments is null || (action.Arguments.Length <= 16 &&
                action.Arguments.All(value => value is { Length: <= 256 } && !value.Any(char.IsControl)))),
        "app" => WindowsApps.ValidId(action.Target),
        "url" => action.Url is { Length: > 0 and <= 1024 } &&
            Uri.TryCreate(action.Url, UriKind.Absolute, out var address) && address.Host.Length > 0 &&
            address.Scheme is "https" or "http",
        "media" => action.Command is not null && Media.ContainsKey(action.Command),
        "navigate" => !nested && action.Target is { Length: > 0 and <= 64 },
        "volume" => ValidTarget(action.Target) &&
            (action.Command == "mute" && action.Level is null && action.Step is null ||
                action.Command is null && (action.Level is >= 0 and <= 100 && action.Step is null ||
                    action.Level is null && action.Step is >= -100 and <= 100 and not 0)),
        "obs" => action.Command == "record" ||
            (action.Command is "scene" or "input-mute" && action.Target is { Length: > 0 and <= 120 } &&
                !action.Target.Any(char.IsControl)),
        "routine" => !nested && action.Command is "manual" or "signin" or "connect" &&
            action.Steps is { Length: >= 1 and <= 8 } &&
            action.Steps.All(step => step is { DelayMs: 0, Action.Type: "app" or "launch" } && Valid(step.Action, true)),
        "multi" => !nested && action.Steps is { Length: >= 1 and <= 8 } &&
            action.Steps.All(step => step is not null && step.DelayMs is >= 0 and <= 5_000 && Valid(step.Action, true)) &&
            action.Steps.Sum(step => step.DelayMs) <= 15_000,
        "random" => !nested && action.Choices is { Length: >= 2 and <= 8 } && action.Choices.All(choice => Valid(choice, true)),
        _ => false
    };

    public static bool ValidTarget(string? target) =>
        target is null || target.Length <= 100 && !target.Any(c => char.IsControl(c) || c is '/' or '\\' or ':');

    public static string[] LaunchSignatures(IEnumerable<DeckAction> actions) =>
        actions.SelectMany(Launches).Select(action =>
            System.Text.Json.JsonSerializer.Serialize(new { action.Path, Arguments = action.Arguments ?? [] })).Distinct().ToArray();

    private static IEnumerable<DeckAction> Launches(DeckAction action)
    {
        if (action.Type == "launch") yield return action;
        if (action.Type is "multi" or "routine")
            foreach (var step in action.Steps!)
                foreach (var launch in Launches(step.Action)) yield return launch;
        if (action.Type == "random")
            foreach (var choice in action.Choices!)
                foreach (var launch in Launches(choice)) yield return launch;
    }

    public static async Task<bool> Execute(DeckAction action, ObsModule? obs, CancellationToken ct, bool maximize = false)
    {
        ct.ThrowIfCancellationRequested();
        if (action.Type == "routine")
        {
            if (action.Steps is not { Length: >= 1 and <= 8 } ||
                action.Steps.Any(step => step?.Action?.Type is not ("launch" or "app"))) return false;
            bool complete = true;
            foreach (var step in action.Steps)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (!Valid(step.Action, true) || !await Execute(step.Action, obs, ct)) complete = false;
                }
                catch (Exception e) when (e is System.Runtime.InteropServices.COMException or
                    System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
                { complete = false; }
            }
            return complete;
        }
        if (action.Type == "multi")
        {
            foreach (var step in action.Steps!)
            {
                await Task.Delay(step.DelayMs, ct);
                if (!await Execute(step.Action, obs, ct)) return false;
            }
            return true;
        }
        if (action.Type == "random") return await Execute(action.Choices![Random.Shared.Next(action.Choices.Length)], obs, ct);
        if (action.Type == "obs") return obs is not null && await obs.Run(action, ct);
        if (action.Type == "app") return await WindowsApps.Open(action.Target!, maximize, ct);
        return Run(action, maximize, ct);
    }

    public static bool Run(DeckAction action, bool maximize = false, CancellationToken ct = default)
    {
        try
        {
            return action.Type switch
            {
                "hotkey" => Chord(action.Keys!.Select(VirtualKey).ToArray()),
                "text" => SendText(action.Text!),
                "media" => Chord([Media[action.Command!]]),
                "volume" => WindowsVolume.Change(action.Target, action.Level, action.Step, action.Command == "mute") is not null,
                "url" => Open(new(action.Url!) { UseShellExecute = true }),
                "launch" => Launch(action, maximize, ct),
                _ => false
            };
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or
            InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static bool Open(ProcessStartInfo info)
    {
        using var process = Process.Start(info);
        return process is not null || info.UseShellExecute;
    }

    internal static bool IsLocalExecutable(string path)
    {
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path[3..].Contains(':') || path.Any(char.IsControl) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            return new DriveInfo(path[..3]).DriveType == DriveType.Fixed && File.Exists(path);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool Launch(DeckAction action, bool maximize, CancellationToken ct)
    {
        if (!IsLocalExecutable(action.Path!)) return false;
        long request = maximize ? WindowsApps.BeginActivation() : 0;
        // Explicit arguments may request a specific file or operation.
        if (maximize && action.Arguments is not { Length: > 0 } &&
            WindowsApps.ActivateExisting(action.Path, null, ct, request)) return true;
        var info = new ProcessStartInfo(action.Path!)
        {
            UseShellExecute = false,
            WindowStyle = maximize ? ProcessWindowStyle.Maximized : ProcessWindowStyle.Normal,
            WorkingDirectory = Path.GetDirectoryName(action.Path!)!
        };
        foreach (var argument in action.Arguments ?? []) info.ArgumentList.Add(argument);
        using var process = Process.Start(info);
        if (process == null) return false;
        if (maximize) _ = WindowsApps.ActivateWhenReady(process.Id, action.Path, null, ct, request);
        return true;
    }

    private static ushort VirtualKey(string? name)
    {
        if (name is null) return 0;
        if (NamedKeys.TryGetValue(name, out var key)) return key;
        if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0])) return char.ToUpperInvariant(name[0]);
        if (name.Length is 2 or 3 && name[0] is 'F' or 'f' &&
            int.TryParse(name.AsSpan(1), out int function) && function is >= 1 and <= 24)
            return (ushort)(0x6F + function);
        return 0;
    }

    private static readonly object heldGate = new();
    private static readonly Dictionary<ushort, int> heldKeys = new();

    public static ushort[]? Hold(string[] names)
    {
        var keys = names.Select(VirtualKey).ToArray();
        lock (heldGate)
        {
            var press = keys.Where(key => !heldKeys.ContainsKey(key)).ToArray();
            var inputs = press.Select(key => Key(key, 0)).ToArray();
            if (inputs.Length > 0)
            {
                var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
                if (sent != inputs.Length)
                {
                    var release = press.Take((int)sent).Reverse().Select(key => Key(key, 2)).ToArray();
                    if (release.Length > 0) SendInput((uint)release.Length, release, Marshal.SizeOf<Input>());
                    return null;
                }
            }
            foreach (var key in keys) heldKeys[key] = heldKeys.GetValueOrDefault(key) + 1;
            return keys;
        }
    }

    public static void Release(ushort[] keys)
    {
        lock (heldGate)
        {
            var release = new List<Input>();
            foreach (var key in keys.Reverse())
            {
                if (!heldKeys.TryGetValue(key, out int count)) continue;
                if (count == 1) { heldKeys.Remove(key); release.Add(Key(key, 2)); }
                else heldKeys[key] = count - 1;
            }
            if (release.Count > 0) SendInput((uint)release.Count, [.. release], Marshal.SizeOf<Input>());
        }
    }

    private static bool Chord(ushort[] keys)
    {
        lock (heldGate)
        {
            keys = keys.Where(key => !heldKeys.ContainsKey(key)).ToArray();
            return keys.Length == 0 || ChordUnlocked(keys);
        }
    }

    private static bool ChordUnlocked(ushort[] keys)
    {
        var inputs = keys.Select(key => Key(key, 0))
            .Concat(keys.Reverse().Select(key => Key(key, 2))).ToArray();
        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        if (sent == inputs.Length) return true;
        var release = keys.Take((int)sent).Reverse().Select(key => Key(key, 2)).ToArray();
        if (release.Length > 0) SendInput((uint)release.Length, release, Marshal.SizeOf<Input>());
        return false;
    }

    public static bool SendText(string text)
    {
        var inputs = text.SelectMany(character => character is '\n' or '\b'
            ? new[] { Key((ushort)(character == '\n' ? 0x0D : 0x08), 0), Key((ushort)(character == '\n' ? 0x0D : 0x08), 2) }
            : new[] { Key(0, 4, character), Key(0, 6, character) }).ToArray();
        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        if (sent % 2 == 1)
            SendInput(1, [inputs[(int)sent]], Marshal.SizeOf<Input>());
        return sent == inputs.Length;
    }

    public static bool ExecuteTextKeys(string[] names)
    {
        if (names.Length is < 1 or > 8) return false;
        var keys = names.Select(VirtualKey).ToArray();
        if (keys.Any(key => key == 0) || keys.Distinct().Count() != keys.Length) return false;
        return Chord(keys);
    }

    internal static bool Mouse(int x, int y, uint data, uint flags) => SendInput(1,
        [new Input { Type = 0, Data = new() { Mouse = new() { X = x, Y = y, Data = data, Flags = flags } } }],
        Marshal.SizeOf<Input>()) == 1;

    private static Input Key(ushort key, uint flags, ushort scan = 0)
    {
        if (key is 0x5B or 0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2E)
            flags |= 1;
        return new() { Type = 1, Data = new() { Keyboard = new() { Key = key, Scan = scan, Flags = flags } } };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public InputData Data; }
    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput { public ushort Key, Scan; public uint Flags, Time; public nuint Extra; }

    public static string? ForegroundProcess()
    {
        var window = GetForegroundWindow();
        if (window == nint.Zero) return null;
        GetWindowThreadProcessId(window, out uint process);
        if (process == 0 || process == Environment.ProcessId) return null;
        try
        {
            using var foreground = Process.GetProcessById((int)process);
            return foreground.ProcessName;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);
}
