using System.Diagnostics;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NAudio.CoreAudioApi;

namespace PCDeck;

internal record VolumeState(float Value, bool Muted);

internal static class WindowsVolume
{
    public static VolumeState? Change(string? target, int? level = null, int? step = null, bool toggle = false)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var endpoint = devices.GetDefaultAudioEndpoint(target == "mic" ? DataFlow.Capture : DataFlow.Render, Role.Multimedia);
            if (string.IsNullOrEmpty(target) || target == "mic")
            {
                var volume = endpoint.AudioEndpointVolume;
                if (toggle) volume.Mute = !volume.Mute;
                if (level is not null || step is not null)
                    volume.MasterVolumeLevelScalar = Level(volume.MasterVolumeLevelScalar, level, step);
                return new(volume.MasterVolumeLevelScalar * 100, volume.Mute);
            }

            var sessions = endpoint.AudioSessionManager.Sessions;
            VolumeState? value = null;
            for (int index = 0; index < sessions.Count; index++)
            {
                using var session = sessions[index];
                int pid = (int)session.GetProcessID;
                if (pid <= 0) continue;
                string name;
                try { using var process = Process.GetProcessById(pid); name = process.ProcessName; }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException) { continue; }
                if (!string.Equals(name, target, StringComparison.OrdinalIgnoreCase)) continue;
                var volume = session.SimpleAudioVolume;
                if (toggle) volume.Mute = !volume.Mute;
                if (level is not null || step is not null) volume.Volume = Level(volume.Volume, level, step);
                value ??= new(volume.Volume * 100, volume.Mute);
            }
            return value;
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or
            InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static float Level(float current, int? level, int? step) =>
        Math.Clamp((level ?? current * 100) + (step ?? 0), 0, 100) / 100;
}

internal sealed class ObsModule(string passwordFile)
{
    public void SetPassword(string password)
    {
        if (password.Length == 0)
        {
            File.Delete(passwordFile);
            return;
        }
        byte[] plain = Encoding.UTF8.GetBytes(password);
        try
        {
            string temp = passwordFile + ".tmp";
            File.WriteAllBytes(temp, ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser));
            File.Move(temp, passwordFile, overwrite: true);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public async Task<bool> Run(DeckAction action, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(4));
        var token = deadline.Token;

        try
        {
            using var socket = new ClientWebSocket();
            socket.Options.AddSubProtocol("obswebsocket.json");
            await socket.ConnectAsync(new Uri("ws://127.0.0.1:4455"), token);
            var hello = await Receive(socket, 0, token);
            string? authentication = null;
            if (hello.TryGetProperty("authentication", out var auth))
            {
                if (!File.Exists(passwordFile)) return false;
                byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(passwordFile), null, DataProtectionScope.CurrentUser);
                try
                {
                    string secret = Digest(Encoding.UTF8.GetString(plain) + auth.GetProperty("salt").GetString());
                    authentication = Digest(secret + auth.GetProperty("challenge").GetString());
                }
                finally { CryptographicOperations.ZeroMemory(plain); }
            }
            await Send(socket, 1, new { rpcVersion = 1, authentication, eventSubscriptions = 0 }, token);
            await Receive(socket, 2, token);
            string requestId = Guid.NewGuid().ToString("N");
            var command = action.Command switch
            {
                "scene" => "SetCurrentProgramScene",
                "record" => "ToggleRecord",
                "input-mute" => "ToggleInputMute",
                _ => throw new InvalidOperationException()
            };
            object? requestData = action.Command switch
            {
                "scene" => new { sceneName = action.Target },
                "input-mute" => new { inputName = action.Target },
                _ => null
            };
            await Send(socket, 6, new { requestType = command, requestId, requestData }, token);
            var answer = await Receive(socket, 7, token);
            return answer.GetProperty("requestId").GetString() == requestId &&
                answer.GetProperty("requestStatus").GetProperty("result").GetBoolean();
        }
        catch (Exception error) when (error is OperationCanceledException or WebSocketException or
            IOException or InvalidDataException or UnauthorizedAccessException or CryptographicException or JsonException or
            KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    private static string Digest(string text) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static async Task Send<T>(ClientWebSocket socket, int op, T data, CancellationToken ct) =>
        await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { op, d = data }, DeckStore.Json).AsMemory(),
            WebSocketMessageType.Text, true, ct);

    private static async Task<JsonElement> Receive(ClientWebSocket socket, int op, CancellationToken ct)
    {
        using var bytes = new MemoryStream();
        byte[] buffer = new byte[4096];
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(), ct);
            if (part.MessageType != WebSocketMessageType.Text || bytes.Length + part.Count > 16 * 1024)
                throw new InvalidDataException("Invalid OBS message.");
            bytes.Write(buffer.AsSpan(0, part.Count));
            if (part.EndOfMessage) break;
        }
        using var body = JsonDocument.Parse(bytes.ToArray());
        if (body.RootElement.GetProperty("op").GetInt32() != op) throw new InvalidDataException("Unexpected OBS response.");
        return body.RootElement.GetProperty("d").Clone();
    }
}
