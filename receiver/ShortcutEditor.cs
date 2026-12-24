using System.Security.Cryptography;
using System.Text.Json;

namespace PCDeck;

internal sealed class ShortcutEditor : Form
{
    private readonly DeckKey? existing;
    private readonly int slot;
    private readonly IconRegistry icons;
    private readonly TextBox title = new() { Width = 445, MaxLength = 40 };
    private readonly TextBox glyph = new() { Width = 130, MaxLength = 16 };
    private readonly ComboBox action = new() { Width = 445, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox options = new() { Width = 445, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label detailLabel = new() { AutoSize = true };
    private readonly TextBox detail = new() { Width = 445, Height = 64, Multiline = true, ScrollBars = ScrollBars.Vertical };
    private readonly TextBox advanced = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, AcceptsReturn = true, WordWrap = false };
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    private readonly Label iconLabel = new() { AutoSize = true };
    private readonly Label error = new() { Dock = DockStyle.Fill, ForeColor = Color.Firebrick, AutoEllipsis = true };
    private readonly DeckManager.Choice[] destinations;
    private readonly DeckAction? previous;
    private readonly FlowLayoutPanel launchTools = new() { Width = 450, Height = 42, WrapContents = false };
    private readonly Button pickApp = new() { Text = "Choose installed app…", AutoSize = true, Height = 30 };
    private readonly Label appLabel = new() { AutoSize = true };
    private readonly Button capture = new() { Text = "Record shortcut…", AutoSize = true, Height = 30 };
    private string? appId;
    private AppMenu? customMenu;
    private string? menuTarget;
    private DeckAction? routine;
    private readonly Label routineSummary = new() { Width = 440, Height = 54 };
    private string? suggestedTitle;
    private bool artworkPending;
    private int appSelection;
    private string? image;
    private byte[]? png;

    public DeckKey? Shortcut { get; private set; }
    public int Destination { get; private set; }

    public ShortcutEditor(Layout layout, Selection selection, int slot, DeckKey? existing, IconRegistry icons)
    {
        this.slot = slot;
        this.existing = existing;
        this.icons = icons;
        previous = existing?.Actions.GetValueOrDefault("tap");
        routine = previous?.Type == "routine" ? previous : null;
        customMenu = existing?.Menu;
        menuTarget = previous?.Path ?? previous?.Target;
        appId = previous?.Type == "app" ? previous.Target : null;
        appLabel.Text = appId is null ? "" : "Installed app: " + (existing?.Title ?? appId);
        destinations = layout.Profiles.SelectMany(profile => profile.Pages.Select(page =>
            new DeckManager.Choice(page.Id, profile.Name + " / " + (page.Name ?? "Home")))).ToArray();
        Text = existing is null ? $"Add shortcut · Position {slot + 1}" : "Edit " + existing.Title;
        ClientSize = new Size(510, 477);
        MinimumSize = new Size(510, 477);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        title.Text = existing?.Title ?? "";
        image = existing?.Icon?.StartsWith("png:", StringComparison.Ordinal) == true ? existing.Icon : null;
        glyph.Text = image is null ? existing?.Icon ?? "" : "";
        UpdateIconLabel();

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1, Padding = new Padding(12) };
        root.RowStyles.Add(new(SizeType.Absolute, 108));
        root.RowStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Absolute, 26));
        root.RowStyles.Add(new(SizeType.Absolute, 43));
        var fields = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill };
        var artwork = new FlowLayoutPanel { Width = 470, Height = 38, WrapContents = false };
        artwork.Controls.AddRange([Label("Icon text"), glyph, Button("Choose image", ChooseImage), Button("Clear image", ClearImage)]);
        fields.Controls.AddRange([Label("Button title"), title, artwork, iconLabel]);
        root.Controls.Add(fields, 0, 0);

        var simpleTab = new TabPage("Action");
        var config = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoScroll = true, Padding = new Padding(9) };
        pickApp.Click += async (_, _) => await ChooseInstalledApp();
        capture.Click += (_, _) => RecordKeys();
        launchTools.Controls.AddRange([pickApp, Button("Browse for .exe…", () => _ = BrowseExecutable())]);
        var menuButton = Button("Double-tap shortcuts…", EditMenu);
        var routineButton = Button("Choose apps and trigger…", () =>
        {
            using var editor = new RoutineEditor(layout, routine);
            if (editor.ShowDialog(this) != DialogResult.OK) return;
            routine = editor.Result;
            if (string.IsNullOrWhiteSpace(title.Text)) title.Text = "Start my day";
            if (string.IsNullOrWhiteSpace(glyph.Text) && image == null) glyph.Text = "▶";
            ShowRoutine();
        });
        action.SelectedIndexChanged += (_, _) => routineButton.Visible = routineSummary.Visible = Type == "routine";
        action.SelectedIndexChanged += (_, _) => menuButton.Visible = Type == "launch";
        config.Controls.AddRange([Label("Action"), action, launchTools, menuButton, routineButton, routineSummary,
            appLabel, detailLabel, detail, options, capture]);
        simpleTab.Controls.Add(config);
        var advancedTab = new TabPage("Advanced actions") { Padding = new Padding(6) };
        var advancedExample = new Label { Text = "JSON bindings for tap, double, hold, or down.", Dock = DockStyle.Top, Height = 28 };
        advancedTab.Controls.Add(advanced);
        advancedTab.Controls.Add(advancedExample);
        tabs.TabPages.AddRange([simpleTab, advancedTab]);
        root.Controls.Add(tabs, 0, 1);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill };
        var save = Button("Save shortcut", Save);
        footer.Controls.AddRange([save, Button("Cancel", () => DialogResult = DialogResult.Cancel)]);
        if (existing is not null)
        {
            var targetProfile = layout.Profiles.First(profile => profile.Id == selection.ProfileId);
            footer.Controls.Add(Button("Move / swap", () => MoveShortcut(targetProfile.Grid)));
            footer.Controls.Add(Button("Remove", () =>
            {
                if (MessageBox.Show(this, "Remove this shortcut?", "Remove shortcut", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    DialogResult = DialogResult.Abort;
            }));
        }
        root.Controls.Add(error, 0, 2);
        root.Controls.Add(footer, 0, 3);
        Controls.Add(root);
        AcceptButton = save;

        var types = new DeckManager.Choice[]
        {
            new("hotkey", "Keyboard shortcut"), new("text", "Type text"), new("launch", "Open program"),
            new("routine", "Routine • Open a group of apps"),
            new("url", "Open website"), new("media", "Media key"), new("navigate", "Open page"),
            new("volume", "Change volume or mute"), new("obs", "OBS Studio"), new("advanced", "Multi-action / random / gestures")
        };
        action.Items.AddRange(types);
        var bindings = existing?.Actions ?? new() { ["tap"] = new("hotkey", ["CTRL", "S"], null, null, null, null, null) };
        advanced.Text = JsonSerializer.Serialize(bindings, new JsonSerializerOptions(DeckStore.Json) { WriteIndented = true });
        action.SelectedIndexChanged += (_, _) => ConfigureAction();
        action.SelectedIndex = Math.Max(0, Array.FindIndex(types, item => item.Id == (previous?.Type ?? "hotkey")));
        if (previous?.Type == "app") action.SelectedIndex = 2;
        else if (previous is not null && !types.Any(item => item.Id == previous.Type)) action.SelectedIndex = types.Length - 1;
        if (existing?.Actions.Count > 1) tabs.SelectedTab = advancedTab;
    }

    internal void SelectAction(string type)
    {
        if (existing != null) return;
        var choice = action.Items.OfType<DeckManager.Choice>().FirstOrDefault(item => item.Id == type);
        if (choice != null) action.SelectedItem = choice;
    }

    private string Type => ((DeckManager.Choice)action.SelectedItem!).Id;
    private static Label Label(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 5, 3, 0) };
    private static Button Button(string text, Action handler)
    {
        var button = new Button { Text = text, Height = 30, AutoSize = true };
        button.Click += (_, _) => handler();
        return button;
    }

    private void ShowRoutine()
    {
        routineSummary.Text = routine?.Steps is not { } steps ? "Select one or more apps to launch together." :
            $"{steps.Length} app(s) · " + (routine.Command switch
            {
                "signin" => "Tap or Windows sign-in",
                "connect" => "Tap or first phone connection",
                _ => "Tap to run"
            }) + Environment.NewLine + string.Join(", ", steps.Select(s => s.Action.Text ?? s.Action.Target ?? s.Action.Path));
    }

    private void ConfigureAction()
    {
        var old = previous?.Type == Type ? previous : null;
        detail.Visible = true;
        detailLabel.Visible = true;
        options.Visible = false;
        options.Items.Clear();
        launchTools.Visible = Type == "launch";
        appLabel.Visible = Type == "launch" && appId is not null;
        capture.Visible = Type == "hotkey";
        var (label, value) = Type switch
        {
            "hotkey" => ("Keys, for example CTRL + S", old?.Keys is { } keys ? string.Join(" + ", keys) : ""),
            "text" => ("Text to type", old?.Text ?? ""),
            "launch" => ("Executable (first line) and optional arguments below", old is null ? "" :
                string.Join(Environment.NewLine, new[] { old.Path ?? "" }.Concat(old.Arguments ?? []))),
            "url" => ("Website address (https://…)", old?.Url ?? ""),
            "volume" => ("Process name, mic, or empty for the default output", old?.Target ?? ""),
            "obs" => ("OBS scene or input name", old?.Target ?? ""),
            _ => ("", "")
        };
        detailLabel.Text = label;
        detail.Text = value.ReplaceLineEndings(Environment.NewLine);
        if (Type == "launch" && appId is not null) detail.Visible = detailLabel.Visible = false;
        switch (Type)
        {
            case "routine":
                detail.Visible = detailLabel.Visible = false;
                ShowRoutine();
                break;
            case "media":
                detail.Visible = detailLabel.Visible = false;
                SetOptions([new("play", "Play / pause"), new("next", "Next track"), new("previous", "Previous track"),
                    new("mute", "Mute")], old?.Command);
                break;
            case "navigate":
                detail.Visible = detailLabel.Visible = false;
                SetOptions(destinations, old?.Target);
                break;
            case "volume":
                var option = old?.Command == "mute" ? "mute" : old?.Step is int step ? $"step:{step}" :
                    old?.Level is int level ? $"level:{level}" : "step:5";
                var supported = new List<DeckManager.Choice>
                {
                    new("step:5", "Volume up 5%"), new("step:-5", "Volume down 5%"), new("mute", "Toggle mute")
                };
                if (supported.All(item => item.Id != option)) supported.Add(new(option, "Existing volume setting"));
                SetOptions([.. supported], option);
                break;
            case "obs":
                SetOptions([new("scene", "Switch scene"), new("record", "Toggle recording"), new("input-mute", "Toggle input mute")],
                    old?.Command);
                break;
            case "advanced":
                detail.Visible = false;
                detailLabel.Text = "Use the Advanced actions tab to configure the bindings.";
                tabs.SelectedIndex = 1;
                break;
        }
    }

    private void SetOptions(DeckManager.Choice[] choices, string? selected)
    {
        options.Visible = true;
        options.Items.AddRange(choices);
        if (choices.Length > 0) options.SelectedIndex = Math.Max(0, Array.FindIndex(choices, item => item.Id == selected));
    }

    private void EditMenu()
    {
        var current = MakeAction();
        string? target = current.Path ?? current.Target;
        var preset = AppMenu.For(current, suggestedTitle ?? title.Text);
        var menu = target == menuTarget ? customMenu ?? preset : preset;
        using var dialog = new Form { Text = "Double-tap shortcuts", ClientSize = new Size(480, 450),
            StartPosition = FormStartPosition.CenterParent, Font = Font, MinimizeBox = false, MaximizeBox = false };
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var process = new TextBox { Width = 430, MaxLength = 100,
            Text = menu?.Process ?? Path.GetFileNameWithoutExtension(current.Path) ?? "" };
        var lines = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true,
            Width = 430, Height = 250, Lines = menu?.Lines ?? [] };
        var message = new Label { Width = 435, Height = 36, Text = "Only works while this process is in front. Save the shortcut afterwards." };
        var buttons = new FlowLayoutPanel { Width = 440, Height = 42 };
        buttons.Controls.AddRange([Button("Use menu", () =>
        {
            var name = process.Text.Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            var edited = new AppMenu(name, lines.Lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToArray());
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                edited.Lines.Length is 0 or > 24)
            { message.Text = "Enter a process name and 1 to 24 commands."; return; }
            for (int i = 0; i < edited.Lines.Length; i++)
                if (edited.Command(i) is null) { message.Text = $"Check command {i + 1}. Example: New tab=Ctrl+T"; return; }
            customMenu = edited;
            menuTarget = target;
            dialog.Close();
        }), Button("Restore preset", () =>
        {
            process.Text = preset?.Process ?? Path.GetFileNameWithoutExtension(current.Path) ?? "";
            lines.Lines = preset?.Lines ?? [];
        }), Button("Cancel", dialog.Close)]);
        panel.Controls.AddRange([Label("Windows process name (for example, chrome.exe)"), process,
            Label("One command per line, such as New tab=Ctrl+T"), lines, message, buttons]);
        dialog.Controls.Add(panel);
        dialog.ShowDialog(this);
    }

    private void Save()
    {
        if (tabs.SelectedIndex == 0 && Type == "routine" && routine == null)
        { error.Text = "Choose apps for this routine first."; return; }
        if (artworkPending) { error.Text = "Wait for the app icon to load."; return; }
        if (string.IsNullOrWhiteSpace(title.Text)) { error.Text = "Enter a button title."; return; }
        Dictionary<string, DeckAction>? bindings;
        if (tabs.SelectedIndex == 1 || Type == "advanced")
        {
            try { bindings = JsonSerializer.Deserialize<Dictionary<string, DeckAction>>(advanced.Text, DeckStore.Json); }
            catch (JsonException) { error.Text = "The advanced actions must contain valid JSON."; return; }
        }
        else
        {
            var primary = MakeAction();
            bindings = existing?.Actions.ToDictionary() ?? new();
            bindings["tap"] = primary;
        }
        if (bindings is not { Count: >= 1 and <= 4 } || !bindings.ContainsKey("tap") ||
            bindings.Any(item => item.Key is not ("tap" or "double" or "hold" or "down") ||
                !ActionEngine.Valid(item.Value) || (item.Key == "down" && item.Value.Type != "hotkey") ||
                (item.Value.Type == "navigate" && !destinations.Any(page => page.Id == item.Value.Target))))
        { error.Text = "Check the action and its settings before saving."; return; }

        if (bindings["tap"] is { Type: "routine", Command: "signin" } && previous?.Command != "signin" &&
            MessageBox.Show(this, "Start QuickDeck and open this routine’s apps whenever you sign in to Windows?",
                "Enable sign-in routine", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        if (png is not null && image is not null)
        {
            try
            {
                if (!icons.Put(image[4..], Convert.ToBase64String(png)))
                { error.Text = "QuickDeck could not store that image or the icon library is full."; return; }
            }
            catch (Exception storageError) when (storageError is IOException or UnauthorizedAccessException)
            { error.Text = "Windows could not save the icon."; return; }
        }
        Shortcut = new(existing?.Id ?? Guid.NewGuid().ToString("N"), slot, title.Text.Trim(),
            image ?? (glyph.Text.Trim().Length > 0 ? glyph.Text.Trim() : null), bindings);
        var tap = bindings["tap"];
        if (tap.Type is "app" or "launch" && customMenu != null && (tap.Path ?? tap.Target) == menuTarget)
            Shortcut = Shortcut with { Menu = customMenu };
        else if (tap.Type == "app" && suggestedTitle != null)
            Shortcut = Shortcut with { Menu = AppMenu.For(tap, suggestedTitle) };
        DialogResult = DialogResult.OK;
    }

    private DeckAction MakeAction()
    {
        var value = detail.Text;
        var option = (options.SelectedItem as DeckManager.Choice)?.Id;
        var lines = value.ReplaceLineEndings("\n").Split('\n');
        string? target = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (Type == "volume" && target?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true) target = target[..^4];
        return Type switch
        {
            "routine" => routine!,
            "hotkey" => new(Type, value.Split(['+', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                null, null, null, null, null),
            "text" => new(Type, null, value.ReplaceLineEndings("\n"), null, null, null, null),
            "launch" when appId is not null => new("app", null, null, null, null, null, null, Target: appId),
            "launch" => new(Type, null, null, lines[0].Trim(), lines.Skip(1).Where(line => line.Length > 0).ToArray(), null, null),
            "url" => new(Type, null, null, null, null, target, null),
            "media" => new(Type, null, null, null, null, null, option),
            "navigate" => new(Type, null, null, null, null, null, null, Target: option),
            "obs" => new(Type, null, null, null, null, null, option, target),
            "volume" when option == "mute" => new(Type, null, null, null, null, null, "mute", target),
            "volume" when option?.StartsWith("level:", StringComparison.Ordinal) == true =>
                new(Type, null, null, null, null, null, null, target, Level: int.Parse(option[6..])),
            _ => new(Type, null, null, null, null, null, null, target, Step: int.TryParse(option?[5..], out int step) ? step : null)
        };
    }

    private void MoveShortcut(Grid size)
    {
        using var form = new Form { Text = "Move or swap shortcut", ClientSize = new Size(270, 110),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog };
        using var position = new NumericUpDown { Minimum = 1, Maximum = size.Cols * size.Rows, Value = slot + 1,
            Location = new Point(17, 36) };
        using var label = new Label { Text = "Destination position", AutoSize = true, Location = new Point(16, 12) };
        using var move = Button("Move / swap", () => { if (position.Value != slot + 1) form.DialogResult = DialogResult.OK; });
        move.Location = new Point(145, 34);
        form.Controls.AddRange([label, position, move]);
        if (form.ShowDialog(this) != DialogResult.OK) return;
        Destination = (int)position.Value - 1;
        DialogResult = DialogResult.Retry;
    }

    private async Task ChooseInstalledApp()
    {
        using var dialog = new AppPicker();
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Selected is not { } app) return;
        await SetApp(app);
    }

    private async Task BrowseExecutable()
    {
        using var picker = new OpenFileDialog { Title = "Choose a program", Filter = "Windows programs|*.exe" };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        if (!ActionEngine.IsLocalExecutable(picker.FileName))
        {
            error.Text = "Choose a program executable on a local drive.";
            return;
        }
        var name = System.Diagnostics.FileVersionInfo.GetVersionInfo(picker.FileName).FileDescription;
        await SetApp(new(string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(picker.FileName) : name,
            null, picker.FileName));
    }

    private async Task SetApp(WindowsApps.Entry app)
    {
        int request = ++appSelection;
        appId = app.Id;
        appLabel.Visible = appId is not null;
        appLabel.Text = appId is null ? "" : "Installed app: " + app.Name;
        detail.Visible = detailLabel.Visible = appId is null;
        detail.Text = app.Executable ?? "";
        if (title.Text.Length == 0 || title.Text == suggestedTitle ||
            (existing?.Title == title.Text && previous?.Type is "launch" or "app"))
            title.Text = app.Name[..Math.Min(app.Name.Length, title.MaxLength)];
        suggestedTitle = app.Name[..Math.Min(app.Name.Length, title.MaxLength)];
        image = null;
        png = null;
        UpdateIconLabel();
        artworkPending = true;
        error.Text = "Reading the app icon…";
        try
        {
            using var bitmap = await AppArtwork.Load(app);
            if (!IsDisposed && request == appSelection && Type == "launch" && bitmap is not null) SetArtwork(bitmap, true);
        }
        finally
        {
            if (!IsDisposed && request == appSelection) { artworkPending = false; error.Text = ""; }
        }
    }

    private void RecordKeys()
    {
        using var dialog = new Form { Text = "Record keyboard shortcut", KeyPreview = true, StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, ClientSize = new Size(400, 142), MinimizeBox = false, MaximizeBox = false };
        using var instructions = new Label { Text = "Press the key combination you want to use.", AutoSize = true, Location = new Point(14, 12) };
        using var chord = new Label { Text = "Waiting for keys…", Location = new Point(14, 47), AutoSize = true };
        using var use = Button("Use shortcut", () => dialog.DialogResult = DialogResult.OK);
        using var cancel = Button("Cancel", () => dialog.DialogResult = DialogResult.Cancel);
        use.Location = new Point(14, 88);
        cancel.Location = new Point(145, 88);
        use.Enabled = false;
        dialog.Controls.AddRange([instructions, chord, use, cancel]);
        dialog.KeyDown += (_, args) =>
        {
            var key = args.KeyCode switch
            {
                Keys.Return => "ENTER", Keys.Escape => "ESC", Keys.Back => "BACKSPACE",
                >= Keys.D0 and <= Keys.D9 => ((int)args.KeyCode - (int)Keys.D0).ToString(),
                _ => args.KeyCode.ToString().ToUpperInvariant()
            };
            if (args.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu) return;
            var keys = new List<string>();
            if (args.Control) keys.Add("CTRL");
            if (args.Shift) keys.Add("SHIFT");
            if (args.Alt) keys.Add("ALT");
            keys.Add(key);
            args.SuppressKeyPress = true;
            bool valid = ActionEngine.Valid(new("hotkey", [.. keys], null, null, null, null, null));
            chord.Text = valid ? string.Join(" + ", keys) : "That key is unavailable. Try another combination.";
            use.Enabled = valid;
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) detail.Text = chord.Text;
    }

    private void ChooseImage()
    {
        using var picker = new OpenFileDialog { Title = "Choose shortcut image", Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif" };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            using var original = Image.FromFile(picker.FileName);
            ++appSelection;
            artworkPending = false;
            SetArtwork(original);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or OutOfMemoryException or
            System.Runtime.InteropServices.ExternalException)
        { error.Text = "Windows could not open that image."; }
    }

    private void SetArtwork(Image original, bool program = false)
    {
        png = AppArtwork.Encode(original, program);
        image = "png:" + Convert.ToHexStringLower(SHA256.HashData(png));
        UpdateIconLabel();
    }

    private void ClearImage() { ++appSelection; artworkPending = false; image = null; png = null; UpdateIconLabel(); }
    private void UpdateIconLabel() => iconLabel.Text = image is null ? "Use an icon character or choose an image." : "Image selected";
}
