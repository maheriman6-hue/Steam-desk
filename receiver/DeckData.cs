using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCDeck;

internal record Grid(int Cols, int Rows)
{
    [JsonIgnore]
    public bool Supported => (Cols, Rows) is (3, 2) or (5, 3) or (8, 4) or (9, 4);
}
internal record DeckAction(string Type, string[]? Keys, string? Text, string? Path,
    string[]? Arguments, string? Url, string? Command, string? Target = null,
    int? Level = null, int? Step = null, ActionStep[]? Steps = null, DeckAction[]? Choices = null);
internal record ActionStep(DeckAction Action, int DelayMs);
internal record DeckKey(string Id, int Slot, string Title, string? Icon, Dictionary<string, DeckAction> Actions)
{
    public AppMenu? Menu { get; init; } = AppMenu.For(Actions?.GetValueOrDefault("tap"), Title);
}
internal record Page(string Id, DeckKey[] Keys, string? Name = null, string? ParentId = null);
internal record Profile(string Id, string Name, string? MatchProcess, Grid Grid, Page[] Pages);
internal record Layout(long Revision, Profile[] Profiles, string? ActiveProfileId = null, string? ActivePageId = null)
{
    public static Layout Empty => new(0, [new("p-default", "Default", null, new(5, 3), [new("pg-1", [], "Home")])]);

    [JsonIgnore]
    public Profile Profile => Profiles.FirstOrDefault(profile => profile.Id == ActiveProfileId) ?? Profiles[0];
    [JsonIgnore]
    public Page Page => Profile.Pages.FirstOrDefault(page => page.Id == ActivePageId) ?? Profile.Pages[0];
}
internal record ProfileChange(string Id, string? Name, string? MatchProcess, bool Remove = false);
internal record PageChange(string Id, string? Name, string? ParentId, bool Remove = false);
internal record Selection(string ProfileId, string? PageId);
internal record Changes(DeckKey? Upsert = null, string? RemoveId = null, Grid? Grid = null, int? SwapFrom = null, int? SwapTo = null,
    ProfileChange? Profile = null, PageChange? Page = null, Selection? Selection = null);
internal record PhoneEdit(long? Revision, string? ProfileId, string? PageId, string? Operation, int? Slot,
    int? Destination, string? KeyId, string? Title, string? SourceId, DeckAction? Action);
internal record PairedDevice(string Id, string Name, string TokenHash);
internal record NewDevice(string DeviceId, string Token);

internal sealed class DeckStore(string directory, Layout? initial = null)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private readonly object gate = new();
    private Layout layout = Read("layout.json", initial ?? Layout.Empty, directory);
    private PairedDevice[] devices = Read<PairedDevice[]>("devices.json", [], directory);
    private string? manualProfile;

    public void PersistInitial()
    {
        lock (gate)
        {
            var path = Path.Combine(directory, "layout.json");
            if (File.Exists(path))
            {
                // Older versions saved a generated preset before the first edit.
                if (layout.Revision != 0 || layout.Profiles.Length != 1 ||
                    layout.Profile.Pages.Length != 1 || layout.Profile.Name != "Starter shortcuts") return;
                var preset = Starter();
                var page = preset.Pages[0];
                if (layout.Page.Keys.Length != page.Keys.Length) return;
                var keys = page.Keys.Select((key, i) => key with { Id = layout.Page.Keys[i].Id }).ToArray();
                var expected = new Layout(0, [preset with { Id = layout.Profile.Id,
                    Pages = [page with { Id = layout.Page.Id, Keys = keys }] }]);
                if (!File.ReadAllBytes(path).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(expected, Json))) return;
                var backup = path + ".starter.bak";
                if (!File.Exists(backup)) File.Copy(path, backup);
                layout = Layout.Empty;
            }
            Write("layout.json", JsonSerializer.SerializeToUtf8Bytes(layout, Json));
        }
    }

    public Layout Snapshot { get { lock (gate) return layout; } }
    public event Action<bool>? SignInChanged;

    public static IEnumerable<DeckKey> Routines(Layout snapshot, string trigger) =>
        snapshot.Profiles.SelectMany(p => p.Pages).SelectMany(p => p.Keys)
            .Where(k => k.Actions.GetValueOrDefault("tap") is { Type: "routine" } routine && routine.Command == trigger);
    public PairedDevice[] Devices { get { lock (gate) return devices; } }
    public bool IsPaired(string id) { lock (gate) return devices.Any(device => device.Id == id); }

    public NewDevice Pair(string name)
    {
        lock (gate)
        {
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var device = new PairedDevice(Guid.NewGuid().ToString("N"), name, Convert.ToHexString(Hash(token)));
            PairedDevice[] next = [.. devices, device];
            Write("devices.json", JsonSerializer.SerializeToUtf8Bytes(next, Json));
            devices = next;
            return new(device.Id, token);
        }
    }

    public bool Authenticate(string id, string token)
    {
        lock (gate)
        {
            var device = devices.FirstOrDefault(candidate => candidate.Id == id);
            return device is not null && token.Length == 64 &&
                CryptographicOperations.FixedTimeEquals(Hash(token), Convert.FromHexString(device.TokenHash));
        }
    }

    public void Revoke(string id)
    {
        lock (gate)
        {
            var next = devices.Where(device => device.Id != id).ToArray();
            Write("devices.json", JsonSerializer.SerializeToUtf8Bytes(next, Json));
            devices = next;
        }
    }

    public (Layout? Layout, string? Error) UpdateLocal(long revision, Changes changes, Selection? editing = null)
    {
        lock (gate)
        {

            if (revision != layout.Revision) return (null, "REVISION_CONFLICT");
            int operations = (changes.Grid is null ? 0 : 1) + (changes.Upsert is null ? 0 : 1)
                + (changes.RemoveId is null ? 0 : 1) + (changes.SwapFrom is null && changes.SwapTo is null ? 0 : 1)
                + (changes.Profile is null ? 0 : 1) + (changes.Page is null ? 0 : 1) + (changes.Selection is null ? 0 : 1);
            if (operations != 1) return (null, "INVALID_LAYOUT");
            if (changes.Selection is { } selection)
            {
                var result = Select(selection);
                if (result.Layout is { } next) manualProfile = next.Profile.Id;
                return result;
            }
            if (changes.Profile is { } profileChange) return EditProfile(profileChange);
            var profile = editing is null ? layout.Profile : layout.Profiles.FirstOrDefault(item => item.Id == editing.ProfileId);
            if (profile is null) return (null, "INVALID_LAYOUT");
            if (changes.Page is { } pageChange) return EditPage(profile, pageChange);
            var page = editing?.PageId is { } pageId
                ? profile.Pages.FirstOrDefault(item => item.Id == pageId)
                : profile.Id == layout.Profile.Id ? layout.Page : profile.Pages[0];
            if (page is null) return (null, "UNKNOWN_PAGE");
            var grid = changes.Grid ?? profile.Grid;
            if (!grid.Supported) return (null, "INVALID_LAYOUT");
            int capacity = grid.Cols * grid.Rows;
            var keys = page.Keys.ToList();
            if (changes.RemoveId is string removeId) keys.RemoveAll(key => key.Id == removeId);
            if (changes.Upsert is { } key)
            {
                if (!ValidId(key.Id) || !ValidName(key.Title) || !ValidIcon(key.Icon) ||
                    key.Slot < 0 || key.Slot >= capacity ||
                    key.Actions is not { Count: >= 1 and <= 4 } || !key.Actions.ContainsKey("tap") ||
                    key.Actions.Any(item => !ValidBinding(item.Key, item.Value)))
                    return (null, "INVALID_LAYOUT");

                var previous = keys.Find(existing => existing.Id == key.Id);
                if (previous is null && layout.Profiles.SelectMany(profile => profile.Pages)
                    .SelectMany(page => page.Keys).Any(existing => existing.Id == key.Id))
                    return (null, "INVALID_LAYOUT");
                if (keys.Any(existing => existing.Slot == key.Slot && existing.Id != key.Id))
                    return (null, "INVALID_LAYOUT");
                keys.RemoveAll(existing => existing.Id == key.Id);
                keys.Add(key);
            }
            if (changes.SwapFrom is not null || changes.SwapTo is not null)
            {
                if (changes.SwapFrom is not int from || changes.SwapTo is not int to ||
                    from < 0 || from >= capacity || to < 0 || to >= capacity || from == to)
                    return (null, "INVALID_LAYOUT");
                keys = keys.Select(key => key with { Slot = key.Slot == from ? to : key.Slot == to ? from : key.Slot }).ToList();
            }

            var pages = profile.Pages.Select(other => other.Id == page.Id ? page with { Keys = [.. keys] } : other).ToArray();
            if (pages.SelectMany(other => other.Keys).Any(key => key.Slot >= capacity)) return (null, "GRID_OCCUPIED");
            return Save(Replace(profile with { Grid = grid, Pages = pages }));
        }
    }

    public (Layout? Layout, string? Error) EditFromPhone(string deviceId, PhoneEdit edit)
    {
        lock (gate)
        {
            if (!IsPaired(deviceId)) return (null, "AUTH_FAILED");
            if (edit.Revision != layout.Revision || edit.ProfileId != layout.Profile.Id || edit.PageId != layout.Page.Id)
                return (null, "REVISION_CONFLICT");
            int capacity = layout.Profile.Grid.Cols * layout.Profile.Grid.Rows;
            if (edit.Slot is not int slot || slot < 0 || slot >= capacity) return (null, "INVALID_LAYOUT");
            var existing = layout.Page.Keys.FirstOrDefault(key => key.Slot == slot);
            if (existing?.Id != edit.KeyId) return (null, "REVISION_CONFLICT");
            if (edit.Operation == "update" && existing is not null && ValidName(edit.Title) &&
                edit.Destination is int destination && destination >= 0 && destination < capacity)
            {
                var page = layout.Page;
                var updated = page with { Keys = page.Keys.Select(key =>
                    key.Id == existing.Id ? key with { Title = edit.Title!, Slot = destination }
                    : key.Slot == destination ? key with { Slot = slot } : key).ToArray() };
                return Save(Replace(layout.Profile with
                { Pages = layout.Profile.Pages.Select(item => item.Id == page.Id ? updated : item).ToArray() }));
            }
            Changes? changes = edit.Operation switch
            {
                "rename" when existing is not null && ValidName(edit.Title) => new(Upsert: existing with { Title = edit.Title! }),
                "remove" when existing is not null => new(RemoveId: existing.Id),
                "move" when existing is not null => new(SwapFrom: slot, SwapTo: edit.Destination),
                "add" when existing is null && ValidName(edit.Title) => QuickKey(edit, slot),
                _ => null
            };
            return changes is null ? (null, "INVALID_LAYOUT") : UpdateLocal(layout.Revision, changes);
        }
    }

    private Changes? QuickKey(PhoneEdit edit, int slot)
    {
        string id = Guid.NewGuid().ToString("N");
        if (edit.SourceId is { } source)
        {
            var template = layout.Profiles.SelectMany(profile => profile.Pages).SelectMany(page => page.Keys)
                .FirstOrDefault(key => key.Id == source);
            if (template == null) return null;
            var actions = template.Actions.ToDictionary();
            if (actions.GetValueOrDefault("tap") is { Type: "routine" } routine)
                actions["tap"] = routine with { Command = "manual" };
            return new(Upsert: template with { Id = id, Slot = slot, Title = edit.Title!, Actions = actions });
        }
        if (edit.Action is not { } action || action.Type is not ("hotkey" or "text" or "url" or "media") ||
            !ActionEngine.Valid(action)) return null;
        // Rebuild the action from its permitted values, discarding unrelated fields.
        var simple = action.Type switch
        {
            "hotkey" => new DeckAction("hotkey", action.Keys, null, null, null, null, null),
            "text" => new DeckAction("text", null, action.Text, null, null, null, null),
            "url" => new DeckAction("url", null, null, null, null, action.Url, null),
            _ => new DeckAction("media", null, null, null, null, null, action.Command)
        };
        return new(Upsert: new(id, slot, edit.Title!, null, new() { ["tap"] = simple }));
    }

    public (Layout? Layout, string? Error) OpenPage(string deviceId, string pageId)
    {
        lock (gate)
        {
            if (!IsPaired(deviceId)) return (null, "AUTH_FAILED");
            return Select(new(layout.Profile.Id, pageId));
        }
    }

    public (Layout? Layout, string? Error) AddStarter(long revision)
    {
        lock (gate)
        {
            if (revision != layout.Revision) return (null, "REVISION_CONFLICT");
            if (layout.Profiles.Length >= 12) return (null, "LAYOUT_LIMIT");
            var starter = Starter();
            var next = Save(layout with { Profiles = [.. layout.Profiles, starter],
                ActiveProfileId = starter.Id, ActivePageId = starter.Pages[0].Id });
            if (next.Item1 is not null) manualProfile = starter.Id;
            return next;
        }
    }

    public static Profile Starter()
    {
        static DeckKey Key(int slot, string title, string glyph, DeckAction action) =>
            new(Guid.NewGuid().ToString("N"), slot, title, glyph, new() { ["tap"] = action });
        static DeckAction Chord(params string[] keys) => new("hotkey", keys, null, null, null, null, null);
        static DeckAction Media(string command) => new("media", null, null, null, null, null, command);
        return new(Guid.NewGuid().ToString("N"), "Starter shortcuts", null, new(5, 3),
            [new(Guid.NewGuid().ToString("N"), [
                Key(0, "Copy", "C", Chord("CTRL", "C")),
                Key(1, "Paste", "V", Chord("CTRL", "V")),
                Key(2, "Undo", "Z", Chord("CTRL", "Z")),
                Key(3, "Save", "S", Chord("CTRL", "S")),
                Key(4, "Switch app", "↔", Chord("ALT", "TAB")),
                Key(5, "Previous", "⏮", Media("previous")),
                Key(6, "Play / pause", "⏯", Media("play")),
                Key(7, "Next", "⏭", Media("next")),
                Key(8, "Volume down", "−", new("volume", null, null, null, null, null, null, Step: -5)),
                Key(9, "Volume up", "+", new("volume", null, null, null, null, null, null, Step: 5))
            ], "Home")]);
    }

    public (Layout? Layout, string? Error, DeckAction? Action) Resolve(string deviceId, string keyId, string gesture, long? revision = null)
    {
        lock (gate)
        {
            if (!IsPaired(deviceId)) return (null, "AUTH_FAILED", null);
            var key = layout.Page.Keys.FirstOrDefault(key => key.Id == keyId);
            if (key is null) return (null, "UNKNOWN_KEY", null);
            if (gesture.StartsWith('m'))
            {
                if (revision != layout.Revision) return (null, "REVISION_CONFLICT", null);
                if (key.Actions["tap"].Type is not ("launch" or "app") || key.Menu is not { } menu ||
                    !int.TryParse(gesture.AsSpan(1), out int index) || menu.Command(index) is not { } command)
                    return (null, "INVALID_INPUT", null);
                if (!string.Equals(menu.Process, ActionEngine.ForegroundProcess(), StringComparison.OrdinalIgnoreCase))
                    return (null, "APP_NOT_ACTIVE", null);
                return (null, null, command);
            }
            if (!key.Actions.TryGetValue(gesture, out var action)) return (null, "INVALID_INPUT", null);
            if (action.Type == "navigate")
            {
                var destination = layout.Profiles.FirstOrDefault(profile => profile.Pages.Any(page => page.Id == action.Target));
                if (destination is null) return (null, "UNKNOWN_PAGE", null);
                var result = Select(new(destination.Id, action.Target));
                if (result.Layout is { } next) manualProfile = next.Profile.Id;
                return (result.Layout, result.Error, null);
            }
            return (null, null, action);
        }
    }

    public Layout? FollowProcess(string? process)
    {
        lock (gate)
        {
            manualProfile ??= layout.Profile.Id;
            var matched = process is null ? null : layout.Profiles.FirstOrDefault(profile =>
                string.Equals(profile.MatchProcess, process, StringComparison.OrdinalIgnoreCase));
            var next = matched ?? layout.Profiles.FirstOrDefault(profile => profile.Id == manualProfile) ?? layout.Profiles[0];
            return next.Id == layout.Profile.Id ? null : Select(new(next.Id, null)).Layout;
        }
    }

    private (Layout?, string?) EditProfile(ProfileChange change)
    {
        if (!ValidId(change.Id)) return (null, "INVALID_LAYOUT");
        var existing = layout.Profiles.FirstOrDefault(profile => profile.Id == change.Id);
        if (change.Remove)
        {
            if (existing is null || layout.Profiles.Length <= 1) return (null, "INVALID_LAYOUT");
            var remaining = layout.Profiles.Where(profile => profile.Id != change.Id).ToArray();
            var next = layout with { Profiles = remaining };
            if (layout.Profile.Id == change.Id) next = next with { ActiveProfileId = remaining[0].Id, ActivePageId = null };
            var result = Save(next);
            if (result.Item1 is not null && manualProfile == change.Id) manualProfile = next.Profile.Id;
            return result;
        }
        if (!ValidName(change.Name) || (change.MatchProcess is { Length: > 0 } process &&
            (process.Length > 100 || process.Any(c => char.IsControl(c) || c is '/' or '\\' or ':'))))
            return (null, "INVALID_LAYOUT");
        var match = string.IsNullOrWhiteSpace(change.MatchProcess) ? null : change.MatchProcess;
        if (match is not null && layout.Profiles.Any(profile => profile.Id != change.Id &&
            string.Equals(profile.MatchProcess, match, StringComparison.OrdinalIgnoreCase)))
            return (null, "DUPLICATE_PROCESS");
        if (existing is not null) return Save(Replace(existing with { Name = change.Name!, MatchProcess = match }));
        if (layout.Profiles.Length >= 12) return (null, "LAYOUT_LIMIT");
        var created = new Profile(change.Id, change.Name!, match, new(5, 3), [new(Guid.NewGuid().ToString("N"), [], "Home")]);
        return Save(layout with { Profiles = [.. layout.Profiles, created] });
    }

    private (Layout?, string?) EditPage(Profile profile, PageChange change)
    {
        if (!ValidId(change.Id)) return (null, "INVALID_LAYOUT");
        var existing = profile.Pages.FirstOrDefault(page => page.Id == change.Id);
        if (change.Remove)
        {
            if (existing is null || existing.Id == profile.Pages[0].Id ||
                profile.Pages.Any(page => page.ParentId == existing.Id) || existing.Keys.Length > 0)
                return (null, "FOLDER_OCCUPIED");
            var next = Replace(profile with { Pages = profile.Pages.Where(page => page.Id != change.Id).ToArray() });
            if (layout.Page.Id == change.Id) next = next with { ActivePageId = existing.ParentId };
            return Save(next);
        }
        if (!ValidName(change.Name)) return (null, "INVALID_LAYOUT");
        if (existing is not null)
            return Save(Replace(profile with
            {
                Pages = profile.Pages.Select(page => page.Id == change.Id ? page with { Name = change.Name } : page).ToArray()
            }));
        if (profile.Pages.Length >= 24) return (null, "LAYOUT_LIMIT");
        if (layout.Profiles.SelectMany(profile => profile.Pages).Any(page => page.Id == change.Id) ||
            (change.ParentId is not null && !profile.Pages.Any(page => page.Id == change.ParentId)))
            return (null, "INVALID_LAYOUT");
        return Save(Replace(profile with { Pages = [.. profile.Pages, new(change.Id, [], change.Name, change.ParentId)] }));
    }

    private (Layout? Layout, string? Error) Select(Selection selection)
    {
        var profile = layout.Profiles.FirstOrDefault(profile => profile.Id == selection.ProfileId);
        if (profile is null) return (null, "INVALID_LAYOUT");
        var page = selection.PageId is null ? profile.Pages[0] : profile.Pages.FirstOrDefault(page => page.Id == selection.PageId);
        if (page is null) return (null, "UNKNOWN_PAGE");
        if (profile.Id == layout.Profile.Id && page.Id == layout.Page.Id) return (layout, null);
        return Save(layout with { ActiveProfileId = profile.Id, ActivePageId = page.Id });
    }

    private Layout Replace(Profile replacement) => layout with
    {
        Profiles = layout.Profiles.Select(profile => profile.Id == replacement.Id ? replacement : profile).ToArray()
    };

    private (Layout?, string?) Save(Layout next)
    {
        next = next with { Revision = layout.Revision + 1 };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(next, Json);
        if (bytes.Length > 120 * 1024) return (null, "LAYOUT_LIMIT");
        Write("layout.json", bytes);
        bool hadSignIn = Routines(layout, "signin").Any();
        layout = next;
        bool hasSignIn = Routines(next, "signin").Any();
        if (hadSignIn != hasSignIn) SignInChanged?.Invoke(hasSignIn);
        return (next, null);
    }

    private bool ValidBinding(string gesture, DeckAction? action)
    {
        if (action is null || !ActionEngine.Valid(action)) return false;
        return gesture switch
        {
            "down" => action.Type == "hotkey",
            "tap" or "double" or "hold" => action.Type != "navigate" ||
                layout.Profiles.SelectMany(profile => profile.Pages).Any(page => page.Id == action.Target),
            _ => false
        };
    }

    private bool ValidIcon(string? icon)
    {
        if (icon is null || icon.Length <= 16) return true;
        return icon.StartsWith("png:", StringComparison.Ordinal) && IconRegistry.ValidHash(icon[4..]) &&
            File.Exists(Path.Combine(directory, "icons", icon[4..] + ".png"));
    }

    private static bool ValidId(string? id) => id is { Length: > 0 and <= 64 } &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    private static bool ValidName(string? name) => name is { Length: > 0 and <= 40 } && !string.IsNullOrWhiteSpace(name) &&
        !name.Any(char.IsControl);
    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private static T Read<T>(string name, T fallback, string directory) where T : class
    {
        var path = Path.Combine(directory, name);
        if (!File.Exists(path)) return fallback;
        return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Json)
            ?? throw new InvalidDataException($"Invalid {name}.");
    }

    private void Write(string name, byte[] value)
    {
        string path = Path.Combine(directory, name);
        string temp = path + ".tmp";
        using (var stream = File.Create(temp))
        {
            stream.Write(value);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }
}
