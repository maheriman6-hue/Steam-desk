using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using PCDeck;

if (args is ["--record-button-press", var marker])
{
    StartupWindow.GetStartupInfoW(out var startup);
    bool maximized = (startup.Flags & 1) != 0 && startup.ShowWindow == 3;
    if (maximized != (Path.GetFileName(marker) == "button-pressed.txt"))
    {
        File.WriteAllText(marker, "Unexpected startup window state.");
        return;
    }
    File.WriteAllText(marker, "Shortcut executed on Windows.");
    return;
}

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
var ct = deadline.Token;
var data = Path.Combine(Path.GetTempPath(), $"pcdeck-check-{Guid.NewGuid():N}");
Directory.CreateDirectory(data);
try
{
    using var rsa = RSA.Create(2048);
    var certificateRequest = new CertificateRequest("CN=PC Deck loopback", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    certificateRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
    certificateRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
    using var selfSigned = certificateRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1));
    using var cert = X509CertificateLoader.LoadPkcs12(selfSigned.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet);
    var fingerprint = cert.GetCertHashString(HashAlgorithmName.SHA256);
    var pairing = new Pairing();
    var store = new DeckStore(data);
    DeckKey App(string name) => new("program", 0, name, null,
        new() { ["tap"] = new("app", null, null, null, null, null, null, name) });
    var chrome = App("Chrome");
    var vscode = App("Microsoft.VisualStudioCode");
    var antigravity = App("Antigravity");
    if (chrome.Menu?.Command(0)?.Keys is not ["Ctrl", "T"] ||
        vscode.Menu?.Command(0)?.Keys is not ["Ctrl", "Shift", "P"] ||
        antigravity.Menu?.Command(0)?.Keys is not ["Ctrl", "Shift", "P"] || App("unknown").Menu != null)
        throw new Exception("Incorrect app menu selection.");
    foreach (var id in new[] { "Chrome", "Microsoft.VisualStudioCode", "msedge", "firefox", "excel", "winword" })
    {
        var menu = App(id).Menu!;
        if (Enumerable.Range(0, menu.Lines.Length).Any(i => menu.Command(i) == null) || menu.Command(-1) != null ||
            menu.Command(menu.Lines.Length) != null) throw new Exception($"Invalid menu for {id}");
    }
    var testLayout = Layout.Empty with { Profiles = [Layout.Empty.Profile with { Pages = [new("page", [chrome])] }] };
    var testStore = new DeckStore(data, testLayout);
    var testDevice = testStore.Pair("menu test");
    var customized = App("unknown") with { Menu = new("PCDeckTestOnly", ["Search=Ctrl+F"]) };
    var saved = JsonSerializer.Serialize(customized, DeckStore.Json);
    var restored = JsonSerializer.Deserialize<DeckKey>(saved, DeckStore.Json)!;
    var customStore = new DeckStore(data, Layout.Empty with
        { Profiles = [Layout.Empty.Profile with { Pages = [new("pg-1", [restored])] }] });
    if (restored.Menu?.Command(0)?.Keys is not ["Ctrl", "F"] ||
        customStore.Resolve(testDevice.DeviceId, restored.Id, "m0", 0).Error != "APP_NOT_ACTIVE")
        throw new Exception("Menu persistence or foreground guard failed.");
    if (testStore.Resolve(testDevice.DeviceId, chrome.Id, "m0", -1).Error != "REVISION_CONFLICT" ||
        testStore.Resolve(testDevice.DeviceId, chrome.Id, "m99", 0).Error != "INVALID_INPUT")
        throw new Exception("Invalid or stale menu command accepted.");
    File.Delete(Path.Combine(data, "devices.json"));
    store.PersistInitial();
    if (new DeckStore(data).Snapshot.Page.Keys.Length != 0) throw new Exception("Expected empty initial grid.");
    var legacy = Path.Combine(data, "legacy");
    Directory.CreateDirectory(legacy);
    new DeckStore(legacy, new Layout(0, [DeckStore.Starter()])).PersistInitial();
    new DeckStore(legacy).PersistInitial();
    if (new DeckStore(legacy).Snapshot.Page.Keys.Length != 0 ||
        !File.Exists(Path.Combine(legacy, "layout.json.starter.bak"))) throw new Exception("Starter migration failed.");
    var mouseEvents = new System.Collections.Concurrent.ConcurrentQueue<(int, int, uint, uint)>();
    var modifiers = new System.Collections.Concurrent.ConcurrentQueue<string>();
    var pointer = new RemotePointer((x, y, amount, flags) => { mouseEvents.Enqueue((x, y, amount, flags)); return true; },
        () => { modifiers.Enqueue("shift down"); return [0x10]; }, _ => modifiers.Enqueue("shift up"));
    var closedPointer = pointer.CreateSession();
    closedPointer.Close();
    var closedPayload = JsonSerializer.SerializeToElement(new { kind = "move", x = 1, y = 1 });
    if (closedPointer.Handle(closedPayload) != "CONNECTION_CLOSED")
        throw new Exception("A closed pointer session was not separated from authorization failure.");
    var icons = new IconRegistry(Path.Combine(data, "icons"));
    var server = new DeckServer(store, pairing, async (title, _) =>
    {
        if (title != "Pair new device") return false;
        // A person can take longer than the socket's unauthenticated idle limit to approve.
        await Task.Delay(10_100, ct);
        return true;
    }, icons, pointerInput: pointer);
    var builder = WebApplication.CreateSlimBuilder();
    builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
    builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, server => server.UseHttps(cert)));
    await using var app = builder.Build();
    app.UseWebSockets(new WebSocketOptions
    {
        KeepAliveInterval = TimeSpan.FromSeconds(10), KeepAliveTimeout = TimeSpan.FromSeconds(10)
    });
    app.Map("/deck", server.Serve);
    await app.StartAsync(ct);
    var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
    var uri = new UriBuilder(addresses.Addresses.Single()) { Scheme = "wss", Path = "deck" }.Uri;

    using (var mismatched = Socket("00"))
    {
        try
        {
            await mismatched.ConnectAsync(uri, ct);
            throw new Exception("A wrong certificate pin was accepted.");
        }
        catch (WebSocketException) { }
    }

    using (var unpaired = await Connect())
    {
        var rejected = await Request(unpaired, "pointer", new { kind = "click", button = "left" });
        Check(rejected, "result", "AUTH_FAILED");
    }

    string code = pairing.Open().Code;
    using var phone = await Connect();
    var pair = await Request(phone, "pair.request", new { code, deviceName = "Phone one" });
    Check(pair, "pair.ok");
    var firstId = pair.GetProperty("payload").GetProperty("deviceId").GetString()!;
    var firstToken = pair.GetProperty("payload").GetProperty("token").GetString()!;
    await SignIn(phone, firstId, firstToken);

    using (var reuse = await Connect())
        Check(await Request(reuse, "pair.request", new { code, deviceName = "Phone reuse" }), "result", "PAIR_DENIED");

    var second = store.Pair("Phone two");
    using var otherPhone = await Connect();
    await SignIn(otherPhone, second.DeviceId, second.Token);

    var tinyPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aWZkAAAAASUVORK5CYII=";
    var hash = Convert.ToHexStringLower(SHA256.HashData(Convert.FromBase64String(tinyPng)));
    Check(await Request(phone, "icon.put", new { hash, png = tinyPng }), "result", "PC_MANAGED");
    if (!icons.Put(hash, tinyPng)) throw new Exception("The Windows icon store rejected its PNG.");
    var downloaded = await Request(otherPhone, "icon.get", new { hash });
    Check(downloaded, "icon.get");
    if (downloaded.GetProperty("payload").GetProperty("png").GetString() != tinyPng)
        throw new Exception("PNG changed during transfer.");

    var key = new DeckKey("k-test", 0, "Test", "png:" + hash, new()
    {
        ["tap"] = new("hotkey", ["CTRL", "SHIFT", "M"], null, null, null, null, null)
    });
    Check(await Request(phone, "layout.update", new { baseRevision = 0, changes = new { upsert = key } }), "result", "PC_MANAGED");
    if (store.Snapshot.Revision != 0) throw new Exception("A phone edited the deck.");
    var authored = store.UpdateLocal(0, new(Upsert: key));
    server.Publish(authored.Layout ?? throw new Exception("The Windows edit was rejected."));
    foreach (var connected in new[] { phone, otherPhone })
    {
        var broadcast = await Read(connected);
        Check(broadcast, "layout");
        var snapshot = broadcast.GetProperty("payload").Deserialize<Layout>(DeckStore.Json);
        if (snapshot?.Revision != 1 || snapshot.Page.Keys.Single().Id != key.Id)
            throw new Exception("A phone did not receive the Windows-authored button.");
    }

    var stale = store.UpdateLocal(0, new(RemoveId: key.Id));
    if (stale.Error != "REVISION_CONFLICT") throw new Exception("A stale Windows edit was accepted.");
    Check(await Request(otherPhone, "input", new { keyId = "missing", gesture = "tap" }), "result", "UNKNOWN_KEY");
    Check(await Request(otherPhone, "page.open", new { pageId = "missing" }), "result", "UNKNOWN_PAGE");

    var reopened = new DeckStore(data);
    reopened.PersistInitial();
    if (!reopened.Authenticate(firstId, firstToken) || reopened.Snapshot.Revision != 1 ||
        reopened.Snapshot.Profiles[0].Pages[0].Keys[0].Id != key.Id)
        throw new Exception("Receiver data did not survive reloading from disk.");

    store.Revoke(firstId);
    server.Disconnect(firstId);
    using var revoked = await Connect();
    Check(await Request(revoked, "hello", new { deviceId = firstId, token = firstToken }), "result", "AUTH_FAILED");

    var profile = store.UpdateLocal(1, new(Profile: new("p-editor", "Editor", "notepad")));
    if (profile.Layout?.Profiles.Length != 2) throw new Exception("Profile was not added.");
    var smart = store.FollowProcess("NOTEPAD");
    if (smart?.Profile.Id != "p-editor") throw new Exception("Smart profile did not follow the foreground process.");
    var folder = store.UpdateLocal(smart.Revision, new(Page: new("pg-folder", "Folder", smart.Page.Id)));
    if (folder.Layout?.Profile.Pages.SingleOrDefault(page => page.Id == "pg-folder")?.ParentId != smart.Page.Id)
        throw new Exception("Folder parent was lost.");
    var away = store.FollowProcess("explorer");
    if (away?.Profile.Id != "p-default") throw new Exception("Leaving the program did not restore the prior profile.");

    var starter = store.AddStarter(store.Snapshot.Revision).Layout ?? throw new Exception("Starter preset could not be created.");
    if (starter.Page.Keys.Length == 0) throw new Exception("Starter preset was empty.");
    server.Publish(starter);
    var starterPush = await Read(otherPhone);
    Check(starterPush, "layout");
    if (starterPush.GetProperty("payload").Deserialize<Layout>(DeckStore.Json)?.Page.Keys.Length != starter.Page.Keys.Length)
        throw new Exception("The starter preset did not sync.");
    await SignInOnNewConnection();
    await VerifyButtonExecutes();
    await VerifyPhoneEditsAndPointer();
    if (WindowsApps.ValidId("..") || WindowsApps.ValidId(@"shell:AppsFolder\fake") ||
        !WindowsApps.ValidId("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"))
        throw new Exception("Windows app target validation failed.");
    var installed = await WindowsApps.Catalog();
    Console.WriteLine($"Windows catalog returned {installed.Length} launchable app entries.");
    if (installed.Length == 0) throw new Exception("No Windows app entries were found on this PC.");
    bool resolvable = await WindowsApps.Sta(() =>
    {
        foreach (var item in installed.Where(entry => entry.Id is not null))
        {
            var pidl = WindowsApps.Parse(item.Id!);
            if (pidl == nint.Zero) continue;
            System.Runtime.InteropServices.Marshal.FreeCoTaskMem(pidl);
            return true;
        }
        return false;
    });
    if (!resolvable) throw new Exception("No Start menu shell app could be resolved.");

    otherPhone.Abort();
    await app.StopAsync(ct);
    Console.WriteLine("Passed certificate pin, authentication, delayed pairing approval, one-time code, Windows-only layout edits, automatic preset sync, a synced button launching its Windows program, phone editing, trackpad control and disconnect release, revision conflicts, icon transfer, persistence, revocation, folders, and Smart Profiles.");

    async Task SignInOnNewConnection()
    {
        using var fresh = await Connect();
        Check(await Request(fresh, "hello", new { deviceId = second.DeviceId, token = second.Token }), "welcome");
        var initialPush = await Read(fresh);
        Check(initialPush, "layout");
        if (initialPush.GetProperty("payload").Deserialize<Layout>(DeckStore.Json)?.Page.Keys.Length != starter.Page.Keys.Length)
            throw new Exception("The starter preset was not supplied on reconnect.");
        fresh.Abort();
        using var reconnect = await Connect();
        Check(await Request(reconnect, "hello", new { deviceId = second.DeviceId, token = second.Token }), "welcome");
        Check(await Read(reconnect), "layout");
        reconnect.Abort();
    }

    async Task VerifyButtonExecutes()
    {
        string marker = Path.Combine(data, "button-pressed.txt");
        var launch = new DeckAction("launch", null, null, Environment.ProcessPath!,
            ["--record-button-press", marker], null, null);
        var button = new DeckKey("verify-win-launch", 10, "Verify launch", null, new() { ["tap"] = launch });
        var applied = store.UpdateLocal(store.Snapshot.Revision, new(Upsert: button));
        if (applied.Layout is null) throw new Exception("Could not create the Windows launch button.");

        using var fresh = await Connect();
        Check(await Request(fresh, "hello", new { deviceId = second.DeviceId, token = second.Token }), "welcome");
        var initial = await Read(fresh);
        Check(initial, "layout");
        var received = initial.GetProperty("payload").Deserialize<Layout>(DeckStore.Json)?.Page.Keys
            .Single(key => key.Id == button.Id) ?? throw new Exception("The Windows launch button did not sync.");
        var reply = await Request(fresh, "input", new { keyId = received.Id, gesture = "tap" });
        Check(reply, "result");
        if (!reply.GetProperty("payload").GetProperty("ok").GetBoolean())
            throw new Exception("The receiver did not launch the Windows program.");
        for (int attempt = 0; attempt < 30 && !File.Exists(marker); attempt++) await Task.Delay(100, ct);
        if (!File.Exists(marker) || await File.ReadAllTextAsync(marker, ct) != "Shortcut executed on Windows.")
            throw new Exception("The launched program did not write its expected marker.");
        string first = Path.Combine(data, "routine-1.txt");
        string last = Path.Combine(data, "routine-2.txt");
        ActionStep Step(string file) => new(launch with { Arguments = ["--record-button-press", file] }, 0);
        var routine = new DeckAction("routine", null, null, null, null, null, "manual", Steps: [Step(first), Step(last)]);
        if (ActionEngine.Valid(routine with { Steps = [] }) ||
            ActionEngine.Valid(routine with { Steps = [new(routine, 0)] }) ||
            ActionEngine.Valid(routine with { Steps = Enumerable.Repeat(Step(first), 9).ToArray() }))
            throw new Exception("Invalid routine accepted.");
        var startupChanges = new List<bool>();
        store.SignInChanged += startupChanges.Add;
        Layout SetRoutine(string trigger)
        {
            var edit = button with { Actions = new() { ["tap"] = routine with { Command = trigger } } };
            return store.UpdateLocal(store.Snapshot.Revision, new(Upsert: edit)).Layout ??
                throw new Exception("Could not save the routine.");
        }
        SetRoutine("signin");
        if (!DeckStore.Routines(new DeckStore(data).Snapshot, "signin").Any()) throw new Exception("Lost sign-in setting.");
        if (DeckStore.Routines(SetRoutine("connect"), "connect").Count() != 1 || !startupChanges.SequenceEqual([true, false]))
            throw new Exception("Routine triggers did not update.");
        server.Publish(SetRoutine("manual"));
        Check(await Read(fresh), "layout");
        var result = await Request(fresh, "input", new { keyId = button.Id, gesture = "tap" });
        Check(result, "result");
        if (!result.GetProperty("payload").GetProperty("ok").GetBoolean()) throw new Exception("Routine launch failed.");
        for (int i = 0; i < 60 && (!File.Exists(first) || !File.Exists(last)); i++) await Task.Delay(100, ct);
        if (!File.Exists(first) || !File.Exists(last) ||
            new[] { first, last }.Any(path => File.ReadAllText(path) != "Shortcut executed on Windows."))
            throw new Exception("Routine skipped a program or changed its window state.");
        Console.WriteLine("Confirmed Windows received SW_MAXIMIZE for the direct phone tap only.");
        Console.WriteLine("Passed routine validation, trigger changes, saved settings and two launches from one tap.");
        fresh.Abort();
    }

    async Task VerifyPhoneEditsAndPointer()
    {
        using var controller = await Connect();
        using var observer = await Connect();
        await SignIn(controller, second.DeviceId, second.Token);
        await SignIn(observer, second.DeviceId, second.Token);
        var previous = store.Snapshot;
        var target = new { revision = previous.Revision, profileId = previous.Profile.Id, pageId = previous.Page.Id };
        var request = new { target.revision, target.profileId, target.pageId, operation = "add", slot = 11, title = "Phone text",
            action = new { type = "text", text = "Example" } };
        var requestId = await SendRequest(controller, "deck.edit", request);
        var local = await Read(observer);
        Check(local, "layout");
        var changed = local.GetProperty("payload").Deserialize<Layout>(DeckStore.Json)!;
        var created = changed.Page.Keys.Single(key => key.Slot == 11);
        if (created.Title != "Phone text" || store.Snapshot.Page.Keys.All(key => key.Id != created.Id))
            throw new Exception("The phone edit did not reach the persisted Windows deck.");
        await ReadTrackedReply(controller, requestId);
        Check(await Request(controller, "deck.edit", request), "result", "REVISION_CONFLICT");

        var identity = new { revision = changed.Revision, profileId = changed.Profile.Id, pageId = changed.Page.Id };
        Check(await Request(controller, "deck.edit", new { identity.revision, identity.profileId, identity.pageId,
            operation = "add", slot = 12, title = "Refuse unsanctioned executable",
            action = new { type = "launch", path = Environment.ProcessPath } }), "result", "INVALID_LAYOUT");
        requestId = await SendRequest(controller, "deck.edit", new { identity.revision, identity.profileId, identity.pageId,
            operation = "update", slot = 11, destination = 12, keyId = created.Id, title = "Phone renamed" });
        changed = (await Read(observer)).GetProperty("payload").Deserialize<Layout>(DeckStore.Json)!;
        if (changed.Page.Keys.Single(key => key.Id == created.Id) is not { Title: "Phone renamed", Slot: 12 })
            throw new Exception("Phone rename and move did not synchronize together.");
        await ReadTrackedReply(controller, requestId);

        await SendRequest(controller, "pointer", new { kind = "move", x = 18, y = -9 });
        await SendRequest(controller, "pointer", new { kind = "scroll", x = 0, y = 120 });
        await SendRequest(controller, "pointer", new { kind = "click", button = "right" });
        await SendRequest(controller, "pointer", new { kind = "down", button = "middle", shift = true });
        Check(await Request(controller, "pointer", new { kind = "move", x = 5120, y = 0 }), "result", "INVALID_POINTER");
        controller.Abort();
        for (int i = 0; i < 20 && !modifiers.Contains("shift up"); i++) await Task.Delay(50, ct);
        if (!mouseEvents.ToArray().SequenceEqual(new (int, int, uint, uint)[]
            { (18, -9, 0, 1), (0, 0, 120, 0x0800), (0, 0, 0, 0x8), (0, 0, 0, 0x10),
              (0, 0, 0, 0x20), (0, 0, 0, 0x40) }) ||
            !modifiers.ToArray().SequenceEqual(new[] { "shift down", "shift up" }))
            throw new Exception("Trackpad input or release-on-disconnect was incorrect.");
        observer.Abort();
    }

    async Task ReadTrackedReply(ClientWebSocket socket, string id)
    {
        for (int i = 0; i < 2; i++)
        {
            var reply = await Read(socket);
            if (reply.GetProperty("type").GetString() == "layout") continue;
            if (reply.GetProperty("id").GetString() != id ||
                !reply.GetProperty("payload").GetProperty("ok").GetBoolean()) throw new Exception("Phone edit was not acknowledged.");
            // Both the layout broadcast and its acknowledgement must drain before the next test request.
            if (i == 0) Check(await Read(socket), "layout");
            return;
        }
        throw new Exception("Phone edit acknowledgement is missing.");
    }

    async Task<string> SendRequest<T>(ClientWebSocket socket, string type, T payload)
    {
        var id = Guid.NewGuid().ToString("N");
        await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { v = 1, type, id, payload }, DeckStore.Json).AsMemory(),
            WebSocketMessageType.Text, true, ct);
        return id;
    }

    ClientWebSocket Socket(string expected)
    {
        var socket = new ClientWebSocket();
        socket.Options.RemoteCertificateValidationCallback = (_, seen, _, _) =>
            seen?.GetCertHashString(HashAlgorithmName.SHA256) == expected;
        return socket;
    }
    async Task<ClientWebSocket> Connect()
    {
        var socket = Socket(fingerprint);
        await socket.ConnectAsync(uri, ct);
        return socket;
    }
    async Task SignIn(ClientWebSocket socket, string deviceId, string token)
    {
        Check(await Request(socket, "hello", new { deviceId, token, appVersion = "check" }), "welcome");
        Check(await Read(socket), "layout");
    }
    async Task<JsonElement> Request<T>(ClientWebSocket socket, string type, T payload)
    {
        var id = Guid.NewGuid().ToString("N");
        await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { v = 1, type, id, payload }, DeckStore.Json).AsMemory(),
            WebSocketMessageType.Text, true, ct);
        var reply = await Read(socket);
        if (reply.GetProperty("id").GetString() != id) throw new Exception("Unexpected response ID.");
        return reply;
    }
    async Task<JsonElement> Read(ClientWebSocket socket)
    {
        using var body = new MemoryStream();
        byte[] chunk = new byte[4096];
        while (true)
        {
            var part = await socket.ReceiveAsync(chunk.AsMemory(), ct);
            if (part.MessageType != WebSocketMessageType.Text) throw new Exception("Unexpected socket close.");
            body.Write(chunk.AsSpan(0, part.Count));
            if (part.EndOfMessage) break;
        }
        using var parsed = JsonDocument.Parse(body.ToArray());
        return parsed.RootElement.Clone();
    }
}
finally
{
    // Remove only the three files the check can write.
    foreach (var file in new[] { "layout.json", "devices.json", "layout.json.tmp", "devices.json.tmp", "button-pressed.txt",
        "routine-1.txt", "routine-2.txt" })
        File.Delete(Path.Combine(data, file));
    var iconFolder = Path.Combine(data, "icons");
    if (Directory.Exists(iconFolder))
    {
        foreach (var icon in Directory.EnumerateFiles(iconFolder, "*.png")) File.Delete(icon);
        Directory.Delete(iconFolder);
    }
    var legacyFolder = Path.Combine(data, "legacy");
    if (Directory.Exists(legacyFolder))
    {
        File.Delete(Path.Combine(legacyFolder, "layout.json"));
        File.Delete(Path.Combine(legacyFolder, "layout.json.starter.bak"));
        Directory.Delete(legacyFolder);
    }
    Directory.Delete(data);
}

static void Check(JsonElement envelope, string type, string? code = null)
{
    if (envelope.GetProperty("type").GetString() != type ||
        (code is not null && envelope.GetProperty("payload").GetProperty("errorCode").GetString() != code))
        throw new Exception($"Expected {type} with code {code}.");
}

[StructLayout(LayoutKind.Sequential)]
internal struct StartupWindow
{
    public uint Size;
    public nint Reserved, Desktop, Title;
    public uint X, Y, Width, Height, Columns, Rows, Fill, Flags;
    public ushort ShowWindow, ReservedSize;
    public nint ReservedData, Input, Output, Error;

    [DllImport("kernel32.dll", ExactSpelling = true)]
    internal static extern void GetStartupInfoW(out StartupWindow startup);
}
