using System.ComponentModel;
using System.Diagnostics;

namespace PCDeck;

internal static class UsbLink
{
    public static async Task<string?> Map(int port)
    {
        string? adb = FindAdb();
        if (adb is null) return "Android Platform-Tools was not found. Install it or add adb.exe to PATH.";
        try
        {
            var endpoint = $"tcp:{port}";
            var listing = await Run(adb, "-d", "reverse", "--list");
            if (listing.ExitCode != 0) return DescribeError(listing.Error);
            foreach (var line in listing.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (columns.Length >= 2 && columns[^2] == endpoint)
                    return columns[^1] == endpoint ? null : "Another USB tunnel already uses the QuickDeck port on this phone.";
            }
            var result = await Run(adb, "-d", "reverse", "--no-rebind", endpoint, endpoint);
            return result.ExitCode == 0 ? null : DescribeError(result.Error);
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            return "Windows could not start Android Platform-Tools.";
        }
        catch (OperationCanceledException)
        {
            return "USB setup timed out. Keep the phone unlocked and accept its USB debugging prompt.";
        }
    }

    private static string? FindAdb()
    {
        var candidates = new List<string> { Path.Combine(AppContext.BaseDirectory, "platform-tools", "adb.exe") };
        foreach (var name in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } sdk)
                candidates.Add(Path.Combine(sdk, "platform-tools", "adb.exe"));
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Android", "Sdk", "platform-tools", "adb.exe"));
        // The development workspace also has a local Android SDK.
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            candidates.Add(Path.Combine(directory.FullName, ".tools", "android-sdk", "platform-tools", "adb.exe"));
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator,
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (Path.IsPathFullyQualified(folder))
                candidates.Add(Path.Combine(folder, "adb.exe"));
        return candidates.FirstOrDefault(File.Exists);
    }

    private static async Task<(int ExitCode, string Output, string Error)> Run(string adb, params string[] arguments)
    {
        var start = new ProcessStartInfo(adb)
        {
            WorkingDirectory = Path.GetDirectoryName(adb)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Could not start adb.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
            }
            throw;
        }
    }

    private static string DescribeError(string message)
    {
        if (message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase))
            return "Unlock the phone and approve the USB debugging prompt, then try again.";
        if (message.Contains("more than one", StringComparison.OrdinalIgnoreCase))
            return "Connect one Android phone by USB, then try again.";
        if (message.Contains("no devices", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("offline", StringComparison.OrdinalIgnoreCase))
            return "Connect an unlocked Android phone with a data cable and enable USB debugging.";
        return "Could not create the USB tunnel. Reconnect the data cable and try again.";
    }
}
