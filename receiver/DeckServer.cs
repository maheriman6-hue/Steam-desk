using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.RateLimiting;
using System.Threading.Channels;

namespace PCDeck;

internal sealed class DeckServer(DeckStore store, Pairing pairing, Func<string, string, Task<bool>> approve, IconRegistry? icons = null, ObsModule? obs = null, RemotePointer? pointerInput = null)
{
    public const int Port = 47800;
    public event Action? PhoneConnected;
    private const int MaxMessage = 128 * 1024;
    private readonly ConcurrentDictionary<Connection, string> authenticated = new();
    private bool textInputActive;
    private bool checkingInputFocus;
    private long resendInputFocusAt;
    private long initialInputFocusAt;
    private readonly SemaphoreSlim approvalGate = new(1);
    private int refreshingVolume;
    private string? clipboardText;
    private string clipboardFiles = "";
    private readonly Dictionary<string, string[]> offeredFiles = new();
    private readonly Dictionary<string, (FileStream Stream, long Size)> incomingFiles = new();
    private readonly RemotePointer pointer = pointerInput ?? new(ActionEngine.Mouse, () => ActionEngine.Hold(["SHIFT"]), ActionEngine.Release);

    public void ReleaseIdlePointers()
    {
        foreach (var session in authenticated.Keys) session.Pointer.ReleaseIfIdle();
    }

    public async Task RefreshInputFocus()
    {
        if (checkingInputFocus || authenticated.IsEmpty) return;
        checkingInputFocus = true;
        try
        {
            bool active = await Task.Run(InputFocus.TextInputActive);
            long due = Interlocked.Read(ref resendInputFocusAt);
            bool resend = due != 0 && Environment.TickCount64 >= due;
            if (resend) Interlocked.CompareExchange(ref resendInputFocusAt, 0, due);
            long initialDue = Interlocked.Read(ref initialInputFocusAt);
            bool initial = initialDue != 0 && Environment.TickCount64 >= initialDue;
            if (initial) Interlocked.CompareExchange(ref initialInputFocusAt, 0, initialDue);
            if (active == textInputActive && !(resend && active)) return;
            textInputActive = active;
            foreach (var peer in authenticated.Keys)
                await TrySend(peer, active ? "input_focus" : "input_blur",
                    active ? (object)new { initial } : new { });
        }
        finally { checkingInputFocus = false; }
    }

    public async Task RefreshClipboard()
        {
            var snapshot = WindowsClipboard.Read();
            if (!snapshot.Ok) return;
            if (snapshot.Text != clipboardText)
            {
                clipboardText = snapshot.Text;
                if (snapshot.Text is { } text)
                    foreach (var peer in authenticated.Keys)
                        await TrySend(peer, "clipboard", new { text });
            }
            string signature = string.Join("\n", snapshot.Files);
            if (signature != clipboardFiles)
            {
                clipboardFiles = signature;
                if (snapshot.Files.Length > 0)
                {
                    string id = Guid.NewGuid().ToString("N");
                    offeredFiles[id] = snapshot.Files;
                    var files = snapshot.Files.Select(path => new
                    {
                        name = Path.GetFileName(path),
                        size = File.Exists(path) ? new FileInfo(path).Length : 0
                    }).ToArray();
                    foreach (var peer in authenticated.Keys)
                        await TrySend(peer, "file.offer", new { id, files });
                }

            }
        }

    private static async Task TrySend<T>(Connection peer, string type, T payload)
    {
        try { await peer.Send(type, Guid.NewGuid().ToString("N"), payload); }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            Log($"send {type}: {error.GetType().Name}: {error.Message}");
            peer.Abort();
        }
    }

    public async Task Serve(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest || context.Request.Headers.ContainsKey("Origin"))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        using var session = new Connection(socket, context.RequestAborted, pointer.CreateSession());
        var messages = Channel.CreateBounded<JsonDocument>(new BoundedChannelOptions(256)
        {
            SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait
        });
        var pump = Pump(socket, session, messages.Writer);


        string? deviceId = null;
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                JsonDocument message;
                if (deviceId is null)
                {
                    using var handshake = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
                    handshake.CancelAfter(TimeSpan.FromSeconds(10));
                    message = await messages.Reader.ReadAsync(handshake.Token);
                }
                else
                {
                    message = await messages.Reader.ReadAsync(session.Token);
                }

                using var document = message;
                var root = document.RootElement;
                var id = ReadString(root, "id", 64);
                if (id is null) break;
                var type = ReadString(root, "type", 32);
                bool isPointer = deviceId is not null && type is "pointer" or "keyboard";
                if (!session.TakeRequest(isPointer))
                {
                    if (!isPointer)
                    {
                        Log("closing: RATE_LIMITED");
                        await session.Result(id, "RATE_LIMITED");
                        break;
                    }
                    if (root.TryGetProperty("payload", out var extra) && ReadString(extra, "kind", 8) is "move" or "scroll")
                        continue;
                }
                if (!root.TryGetProperty("v", out var version) || version.ValueKind != JsonValueKind.Number ||
                    !version.TryGetInt32(out int number) || number != 1)
                {
                    await session.Result(id, "VERSION_UNSUPPORTED");
                    break;
                }
                root.TryGetProperty("payload", out var payload);

                if (deviceId is null)
                {
                    if (type == "pair.request")
                    {
                        await Pair(session, id, payload);
                        continue;
                    }
                    var candidate = ReadString(payload, "deviceId", 64);
                    var token = ReadString(payload, "token", 64);
                    if (type != "hello" || candidate is null || token is null || !store.Authenticate(candidate, token))
                    {
                        await session.Result(id, "AUTH_FAILED");
                        break;
                    }
                    deviceId = candidate;
                    authenticated[session] = deviceId;
                    if (!store.IsPaired(deviceId))
                    {
                        await session.Result(id, "AUTH_FAILED");
                        break;
                    }
                    await session.Send("welcome", id, new { pcName = Environment.MachineName, store.Snapshot.Revision, trackpad = true, quickEdit = true });
                    // Covers layout edits made while welcome and registration race.
                    await session.Send("layout", Guid.NewGuid().ToString("N"), store.Snapshot);
                    PhoneConnected?.Invoke();
                    Interlocked.Exchange(ref resendInputFocusAt, Environment.TickCount64);
                    Interlocked.Exchange(ref initialInputFocusAt, Environment.TickCount64);
                    continue;
                }

                if (!store.IsPaired(deviceId))
                {
                    await session.Result(id, "AUTH_FAILED");
                    break;
                }
                if (type == "layout.get")
                    await session.Send("layout", id, store.Snapshot);
                else if (type is "layout.update" or "icon.put")
                    await session.Result(id, "PC_MANAGED");
                else if (type == "page.open")
                {
                    var pageId = ReadString(payload, "pageId", 64);
                    var outcome = pageId is null ? (null, "UNKNOWN_PAGE") : store.OpenPage(deviceId, pageId);
                    if (outcome.Item1 is { } next) Publish(next);
                    await session.Result(id, outcome.Item2);
                }
                else if (type == "input")
                {
                    var keyId = ReadString(payload, "keyId", 64);
                    var gesture = ReadString(payload, "gesture", 8);
                    if (keyId is null || gesture is null ||
                        (gesture is not ("tap" or "double" or "hold" or "down" or "up") && !gesture.StartsWith('m')))
                        await session.Result(id, "INVALID_INPUT");
                    else if (gesture == "up")
                    {
                        session.Release(keyId);
                        await session.Result(id, null);
                    }
                    else
                    {
                        long? revision = payload.TryGetProperty("revision", out var rev) &&
                            rev.ValueKind == JsonValueKind.Number && rev.TryGetInt64(out var value) ? value : null;
                        var outcome = store.Resolve(deviceId, keyId, gesture, revision);
                        if (outcome.Layout is { } updated) Publish(updated);
                        if (outcome.Action is null) await session.Result(id, outcome.Error);
                        else if (gesture == "down")
                            await session.Result(id, session.Hold(keyId, outcome.Action.Keys!) ? null : "ACTION_FAILED");
                        else if (session.InFlight is { IsCompleted: false })
                            await session.Result(id, "ACTION_BUSY");
                        else
                            session.InFlight = RunAction(session, id, keyId, outcome.Action);
                    }
                }
                else if (type == "dial") await Dial(session, id, payload);
                else if (type == "clipboard.put")
                {
                    var text = payload.TryGetProperty("text", out var textValue) &&
                        textValue.ValueKind == JsonValueKind.String ? textValue.GetString() : null;
                    if (text is { Length: > 0 })
                    {
                        clipboardText = text;
                        WindowsClipboard.SetText(text);
                    }
                    await session.Result(id, text is null ? "INVALID_CLIPBOARD" : null);
                }
                else if (type == "file.start")
                {
                    var name = ReadString(payload, "name", 256);
                    var transfer = ReadString(payload, "transferId", 64);
                    long size = payload.TryGetProperty("size", out var sizeValue) &&
                        sizeValue.ValueKind == JsonValueKind.Number && sizeValue.TryGetInt64(out var value) ? value : -1;
                    if (name is null || transfer is null || size is < 0 or > 100_000_000)
                    {
                        await session.Result(id, "INVALID_FILE");
                    }
                    else
                    {
                        var directory = Path.Combine(Environment.GetFolderPath(
                            Environment.SpecialFolder.UserProfile), "Downloads", "QuickDeck");
                        Directory.CreateDirectory(directory);
                        var safeName = string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
                        var path = Path.Combine(directory, safeName);
                        var stream = File.Create(path);
                        incomingFiles[transfer] = (stream, size);
                        await session.Result(id, null);
                    }
                }
                else if (type == "file.chunk")
                {
                    var transfer = ReadString(payload, "transferId", 64);
                    var data = ReadString(payload, "data", 100_000);
                    if (transfer is null || data is null || !incomingFiles.TryGetValue(transfer, out var incoming))
                        await session.Result(id, "INVALID_FILE");
                    else
                    {
                        try
                        {
                            var bytes = Convert.FromBase64String(data);
                            await incoming.Stream.WriteAsync(bytes, session.Token);
                            await session.Result(id, null);
                        }
                        catch (FormatException) { await session.Result(id, "INVALID_FILE"); }
                    }
                }
                else if (type == "file.end")
                {
                    var transfer = ReadString(payload, "transferId", 64);
                    if (transfer is null || !incomingFiles.Remove(transfer, out var incoming))
                        await session.Result(id, "INVALID_FILE");
                    else
                    {
                        await incoming.Stream.DisposeAsync();
                        await session.Result(id, null);
                    }
                }
                else if (type == "file.get")
                {
                    var offer = ReadString(payload, "id", 64);
                    int index = payload.TryGetProperty("index", out var indexValue) &&
                        indexValue.ValueKind == JsonValueKind.Number && indexValue.TryGetInt32(out var value) ? value : -1;
                    if (offer is null || !offeredFiles.TryGetValue(offer, out var paths) ||
                        index < 0 || index >= paths.Length)
                        await session.Result(id, "UNKNOWN_FILE");
                    else
                    {
                        await SendFile(session, id, paths[index]);
                    }
                }
                else if (type == "file.request")
                {
                    if (clipboardFiles.Length == 0 || offeredFiles.Count == 0)
                    {
                        await session.Result(id, "NO_FILES");
                    }
                    else
                    {
                        var offer = offeredFiles.Last();
                        var paths = offer.Value;
                        var files = paths.Select(path => new
                        {
                            name = Path.GetFileName(path),
                            size = File.Exists(path) ? new FileInfo(path).Length : 0
                        }).ToArray();
                        await session.Send("file.offer", id, new { id = offer.Key, files });
                    }
                }
                else if (type == "pointer")
                {
                    if (session.Pointer.Handle(payload) is { } error) await session.Result(id, error);
                    else if (ReadString(payload, "kind", 8) == "click")
                        Interlocked.Exchange(ref resendInputFocusAt, Environment.TickCount64 + 300);
                }
                else if (type == "display")
                {
                    var action = ReadString(payload, "action", 16);
                    if (action == "stop")
                    {
                        await session.StopDisplay();
                        await session.Result(id, null);
                    }
                    else if (action == "start")
                    {
                        var started = await session.StartDisplay(payload);
                        await session.Result(id, started ? null : "DISPLAY_FAILED");
                    }
                    else await session.Result(id, "INVALID_DISPLAY");
                }
                else if (type == "keyboard")
                {
                    var text = ReadString(payload, "text", 512);
                    var keys = payload.TryGetProperty("keys", out var keyValues) &&
                        keyValues.ValueKind == JsonValueKind.Array
                        ? keyValues.EnumerateArray().Select(item => item.GetString()).Where(item => item is not null).ToArray()
                        : null;
                    bool ok = text is not null
                        ? ActionEngine.SendText(text)
                        : keys is { Length: >= 1 and <= 8 }
                            ? ActionEngine.ExecuteTextKeys(keys!)
                            : false;
                    await session.Result(id, ok ? null : "KEYBOARD_FAILED");
                }
                else if (type == "deck.edit")
                {
                    var outcome = EditFromPhone(deviceId, payload);
                    if (outcome.Layout is { } next) Publish(next);
                    await session.Result(id, outcome.Error);
                }
                else if (type == "icon.get")
                {
                    string? hash = ReadString(payload, "hash", 64);
                    string? png = hash is null ? null : icons?.Get(hash);
                    if (png is not null) await session.Send("icon.get", id, new { hash, png });
                    else await session.Result(id, "UNKNOWN_ICON");
                }
                else
                    await session.Result(id, "UNKNOWN_MESSAGE");
            }
        }
        catch (Exception error) when (error is OperationCanceledException or WebSocketException or JsonException or
            InvalidDataException or IOException or ChannelClosedException) { Log($"session: {error.GetType().Name}: {error.Message}"); }
        finally
        {
            authenticated.TryRemove(session, out _);
            await session.StopDisplay();
            session.ReleaseAll();
            await session.CloseOutput();
            await Task.WhenAny(pump, Task.Delay(300));
            session.Finish();
            if (session.InFlight is { } action) await action;
            await pump;
            while (messages.Reader.TryRead(out var discarded)) discarded.Dispose();
        }
    }

    private (Layout? Layout, string? Error) EditFromPhone(string deviceId, JsonElement payload)
    {
        try
        {
            var edit = payload.Deserialize<PhoneEdit>(DeckStore.Json);
            return edit is null ? (null, "INVALID_LAYOUT") : store.EditFromPhone(deviceId, edit);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return (null, "INVALID_LAYOUT"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return (null, "SAVE_FAILED"); }
    }

    public void Disconnect(string deviceId)
    {
        foreach (var entry in authenticated)
            if (entry.Value == deviceId) entry.Key.Abort();
    }

    private async Task RunAction(Connection session, string id, string keyId, DeckAction action)
    {
        try
        {
            bool ok = await ActionEngine.Execute(action, obs, session.Token, maximize: true);
            await session.Result(id, ok ? null : "ACTION_FAILED");
            if (ok && action.Type == "volume" && WindowsVolume.Change(action.Target) is { } state)
            {
                foreach (var peer in authenticated.Keys) _ = PublishKeyState(peer, keyId, state);
            }
        }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            session.Abort();
        }
    }

    private static async Task SendFile(Connection session, string id, string path)
    {
        if (!File.Exists(path)) { await session.Result(id, "UNKNOWN_FILE"); return; }
        var transfer = Guid.NewGuid().ToString("N");
        var info = new FileInfo(path);
        await session.Send("file.start", id, new { name = info.Name, size = info.Length, transferId = transfer });
        await using var stream = File.OpenRead(path);
        var buffer = new byte[48 * 1024];
        int count;
        while ((count = await stream.ReadAsync(buffer)) > 0)
        {
            var data = Convert.ToBase64String(buffer, 0, count);
            await session.Send("file.chunk", Guid.NewGuid().ToString("N"), new { transferId = transfer, data });
        }
        await session.Send("file.end", Guid.NewGuid().ToString("N"), new { transferId = transfer });
    }

    public async Task RefreshLiveVolume()
    {
        if (authenticated.IsEmpty || Interlocked.Exchange(ref refreshingVolume, 1) != 0) return;
        try
        {
            await Task.Run(() =>
            {
                var active = store.Snapshot.Page.Keys;
                foreach (var group in active.Where(key => key.Actions["tap"].Type == "volume")
                    .GroupBy(key => key.Actions["tap"].Target))
                {
                    if (WindowsVolume.Change(group.Key) is not { } state) continue;
                    foreach (var key in group)
                        foreach (var peer in authenticated.Keys)
                            _ = PublishKeyState(peer, key.Id, state);
                }
            });
        }
        finally { Volatile.Write(ref refreshingVolume, 0); }
    }

    public void PublishProfile(Layout layout)
    {
        Publish(layout);
        foreach (var peer in authenticated.Keys) _ = SendProfile(peer, layout.Profile.Id);
    }

    private static async Task SendProfile(Connection peer, string profileId)
    {
        try { await peer.Send("profile.active", Guid.NewGuid().ToString("N"), new { profileId }); }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or ObjectDisposedException) { peer.Abort(); }
    }

    private static async Task PublishKeyState(Connection peer, string keyId, VolumeState state)
    {
        var displayed = state with { Value = MathF.Round(state.Value) };
        if (!peer.UpdateLive(keyId, displayed)) return;
        try { await peer.Send("state", Guid.NewGuid().ToString("N"), new { keyId, displayed.Value, displayed.Muted }); }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or ObjectDisposedException) { peer.Abort(); }
    }

    private static async Task Dial(Connection session, string id, JsonElement payload)
    {
        if (ReadString(payload, "dialId", 16) != "audio")
        {
            await session.Result(id, "INVALID_DIAL");
            return;
        }
        int? delta = null;
        if (payload.TryGetProperty("delta", out var part))
        {
            if (part.ValueKind != JsonValueKind.Number || !part.TryGetInt32(out int step) || step is < -20 or > 20)
            {
                await session.Result(id, "INVALID_DIAL");
                return;
            }
            delta = step;
        }
        if (payload.TryGetProperty("push", out var push) && push.ValueKind == JsonValueKind.True)
            session.DialMic = !session.DialMic;
        bool mute = payload.TryGetProperty("mute", out var toggle) && toggle.ValueKind == JsonValueKind.True;
        var state = WindowsVolume.Change(session.DialMic ? "mic" : null, step: delta, toggle: mute);
        await session.Send("dial.state", id, new
        {
            dialId = "audio", label = session.DialMic ? "Microphone" : "Output", mic = session.DialMic,
            value = state?.Value, muted = state?.Muted, available = state is not null
        });
    }

    private async Task Pair(Connection session, string id, JsonElement payload)
    {
        var name = ReadString(payload, "deviceName", 60)?.Trim();
        var code = ReadString(payload, "code", 8);
        if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) || code is null ||
            !await approvalGate.WaitAsync(0, session.Token))
        {
            await session.Result(id, "PAIR_DENIED");
            return;
        }
        try
        {
            var expires = pairing.Consume(code);
            if (expires is null) { await session.Result(id, "PAIR_DENIED"); return; }
            bool allowed = await approve("Pair new device", $"Allow \"{name}\" to control this PC?");
            session.Token.ThrowIfCancellationRequested();
            if (!allowed || !pairing.IsOpen(code)) { await session.Result(id, "PAIR_DENIED"); return; }
            await session.Send("pair.ok", id, store.Pair(name));
        }
        finally { approvalGate.Release(); }
    }

    public void Publish(Layout layout)
    {
        foreach (var peer in authenticated.Keys) _ = Broadcast(peer, layout);
    }

    private static async Task Broadcast(Connection peer, Layout layout)
    {
        try { await peer.Send("layout", Guid.NewGuid().ToString("N"), layout); }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            peer.Abort();
        }
    }

    private static string? ReadString(JsonElement map, string field, int max)
    {
        if (map.ValueKind != JsonValueKind.Object || !map.TryGetProperty(field, out var item) ||
            item.ValueKind != JsonValueKind.String) return null;
        string? value = item.GetString();
        return value is { Length: > 0 } && value.Length <= max ? value : null;
    }

    private static async Task Pump(WebSocket socket, Connection session, ChannelWriter<JsonDocument> output)
    {
        try
        {
            while (!session.Token.IsCancellationRequested && await Receive(socket, session.Token) is { } message)
            {
                try { await output.WriteAsync(message, session.Token); }
                catch { message.Dispose(); throw; }
            }
        }
        catch (Exception error) when (error is OperationCanceledException or WebSocketException or
            JsonException or InvalidDataException or IOException)
        {
            Log($"receive: {error.GetType().Name}: {error.Message}");
            session.Abort();
        }
        finally
        {
            output.TryComplete();
            session.Finish();
        }
    }

    private static async Task<JsonDocument?> Receive(WebSocket socket, CancellationToken ct)
    {
        using var body = new MemoryStream();
        byte[] buffer = new byte[8192];
        ValueWebSocketReceiveResult part;
        do
        {
            part = await socket.ReceiveAsync(buffer.AsMemory(), ct);
            if (part.MessageType == WebSocketMessageType.Close) return null;
            if (part.MessageType != WebSocketMessageType.Text || body.Length + part.Count > MaxMessage)
                throw new InvalidDataException("Invalid message.");
            body.Write(buffer.AsSpan(0, part.Count));
        } while (!part.EndOfMessage);
        return JsonDocument.Parse(body.GetBuffer().AsMemory(0, (int)body.Length));
    }

    private static void Log(string text)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "quickdeck-connection.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {text}{Environment.NewLine}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private sealed class Connection(WebSocket socket, CancellationToken requestToken, RemotePointer.Session pointer) : IDisposable
    {
        private readonly SemaphoreSlim sendGate = new(1);
        private readonly object displayGate = new();
        private CancellationTokenSource? displayCancellation;
        private Task? displayTask;
        private readonly CancellationTokenSource abort = CancellationTokenSource.CreateLinkedTokenSource(requestToken);
        private readonly Dictionary<string, ushort[]> held = new();
        private readonly Dictionary<string, VolumeState> live = new();
        public bool UpdateLive(string keyId, VolumeState state)
        {
            lock (live)
            {
                if (live.TryGetValue(keyId, out var previous) && previous == state) return false;
                live[keyId] = state;
                if (live.Count > 256) live.Remove(live.Keys.First());
                return true;
            }
        }
        public Task? InFlight { get; set; }
        public bool DialMic { get; set; }
        private readonly FixedWindowRateLimiter limit = new(new()
        {
            PermitLimit = 40, Window = TimeSpan.FromSeconds(1), AutoReplenishment = true, QueueLimit = 0
        });

        public CancellationToken Token => abort.Token;
        public RemotePointer.Session Pointer => pointer;
        private readonly TokenBucketRateLimiter pointerLimit = new(new()
        {
            TokenLimit = 600, TokensPerPeriod = 200, ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            AutoReplenishment = true, QueueLimit = 0
        });
        public bool TakeRequest(bool motion)
        {
            using var lease = motion ? pointerLimit.AttemptAcquire() : limit.AttemptAcquire();
            return lease.IsAcquired;
        }
        public bool Hold(string id, string[] names)
        {
            lock (held)
            {
                if (Token.IsCancellationRequested) return false;
                if (held.ContainsKey(id)) return true;
                if (held.Count >= 8 || ActionEngine.Hold(names) is not { } keys) return false;
                held[id] = keys;
                return true;
            }
        }

        public void Release(string id)
        {
            lock (held)
                if (held.Remove(id, out var keys)) ActionEngine.Release(keys);
        }

        public void ReleaseAll()
        {
            pointer.Close();
            lock (held)
            {
                foreach (var keys in held.Values) ActionEngine.Release(keys);
                held.Clear();
            }
        }

        public void Finish()
        {
            lock (held)
            {
                if (!abort.IsCancellationRequested) abort.Cancel();
                ReleaseAll();
            }
        }

        public void Abort()
        {
            Finish();
            socket.Abort();
        }

        public async Task CloseOutput()
        {
            if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived)) return;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try
            {
                await sendGate.WaitAsync(deadline.Token);
                try { await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, deadline.Token); }
                finally { sendGate.Release(); }
            }
            catch (Exception error) when (error is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        }

        public async Task<bool> StartDisplay(JsonElement payload)
        {
            await StopDisplay();
            int monitor = payload.TryGetProperty("monitor", out var monitorValue) &&
                monitorValue.ValueKind == JsonValueKind.Number ? monitorValue.GetInt32() : 0;
            int width = payload.TryGetProperty("width", out var widthValue) &&
                widthValue.ValueKind == JsonValueKind.Number ? widthValue.GetInt32() : 1280;
            int height = payload.TryGetProperty("height", out var heightValue) &&
                heightValue.ValueKind == JsonValueKind.Number ? heightValue.GetInt32() : 720;
            int quality = payload.TryGetProperty("quality", out var qualityValue) &&
                qualityValue.ValueKind == JsonValueKind.Number ? qualityValue.GetInt32() : 55;
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
            lock (displayGate)
            {
                displayCancellation = cancellation;
                displayTask = StreamDisplay(cancellation.Token, monitor, width, quality);
            }
            await Task.Yield();
            return true;
        }

        public async Task StopDisplay()
        {
            Task? task;
            CancellationTokenSource? cancellation;
            lock (displayGate)
            {
                cancellation = displayCancellation;
                task = displayTask;
                displayCancellation = null;
                displayTask = null;
            }
            if (cancellation is null) return;
            cancellation.Cancel();
            if (task is not null)
            {
                try { await task.WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (Exception error) when (error is TimeoutException or OperationCanceledException) { }
            }
            cancellation.Dispose();
        }

        private async Task StreamDisplay(CancellationToken token, int monitor, int width, int quality)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var jpeg = await Task.Run(() => DisplayStreamer.Capture(monitor, width, quality), token);
                    if (jpeg is not null)
                        await SendBinary(jpeg, token);
                    await Task.Delay(120, token);
                }
            }
            catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException or WebSocketException) { }
        }

        private async Task SendBinary(byte[] bytes, CancellationToken token)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(2));
            await sendGate.WaitAsync(deadline.Token);
            try
            {
                await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Binary, true, deadline.Token);
            }
            finally { sendGate.Release(); }
        }

        public void Dispose() { limit.Dispose(); pointerLimit.Dispose(); }

        public Task Result(string id, string? error) => Send("result", id, new { ok = error is null, errorCode = error });

        public async Task Send<T>(string type, string id, T payload)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(60));
            await sendGate.WaitAsync(deadline.Token);
            try
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(new { v = 1, type, id, payload }, DeckStore.Json);
                await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, deadline.Token);
            }
            finally { sendGate.Release(); }
        }
    }
}

internal sealed class Pairing
{
    private readonly object gate = new();
    private string? code;
    private DateTimeOffset expires;
    private int attempts;
    private bool consumed;

    public bool IsOpen(string expected)
    {
        lock (gate) return code == expected && DateTimeOffset.UtcNow < expires;
    }

    public (string Code, DateTimeOffset Expiry) Open()
    {
        lock (gate)
        {
            code = RandomNumberGenerator.GetInt32(100_000_000).ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
            expires = DateTimeOffset.UtcNow.AddMinutes(2);
            attempts = 0; consumed = false;
            return (code, expires);
        }
    }

    public void Close(string expected)
    {
        lock (gate) if (code == expected) code = null;
    }

    public DateTimeOffset? Consume(string supplied)
    {
        lock (gate)
        {
            if (code is null || consumed || DateTimeOffset.UtcNow >= expires || attempts >= 8) return null;
            attempts++;
            if (!CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(code), System.Text.Encoding.UTF8.GetBytes(supplied))) return null;
            consumed = true;
            return expires;
        }
    }
}
