namespace PCDeck;

internal sealed class RoutineEditor : Form
{
    private sealed record Item(string Name, DeckAction Action)
    {
        public override string ToString() => Name;
    }

    private readonly ListBox apps = new() { Dock = DockStyle.Fill, HorizontalScrollbar = true };
    private readonly ComboBox trigger = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label info = new() { Dock = DockStyle.Fill, ForeColor = Color.DarkGreen };
    public DeckAction? Result { get; private set; }

    public RoutineEditor(Layout layout, DeckAction? existing)
    {
        Text = "Build a routine";
        ClientSize = new Size(566, 464);
        MinimumSize = new Size(565, 485);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 10);
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 8 };
        foreach (int height in new[] { 28, 40, 42, 0, 44, 38, 65, 44 })
            panel.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
        Controls.Add(panel);
        var available = layout.Profiles.SelectMany(p => p.Pages).SelectMany(page => page.Keys)
            .Where(key => key.Actions["tap"].Type is "app" or "launch")
            .Select(key => new Item(key.Title, key.Actions["tap"])).ToArray();
        var picker = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        picker.Items.AddRange(available);
        if (available.Length > 0) picker.SelectedIndex = 0;
        else { picker.Items.Add("No program buttons yet. Choose an installed app below."); picker.SelectedIndex = 0; }
        panel.Controls.Add(new Label { Text = "Choose up to 8 apps from your deck or PC", AutoSize = true });
        panel.Controls.Add(picker);
        var add = new FlowLayoutPanel { Dock = DockStyle.Fill };
        add.Controls.AddRange([Button("Add from deck", () =>
        {
            if (picker.SelectedItem is Item choice) AddApp(choice);
        }), Button("Installed apps", () =>
        {
            using var dialog = new AppPicker();
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Selected is not { } entry) return;
            AddApp(new(entry.Name, entry.Id != null
                ? new("app", null, null, null, null, null, null, Target: entry.Id)
                : new("launch", null, null, entry.Executable, null, null, null)));
        }), Button("Browse .exe", () =>
        {
            using var file = new OpenFileDialog { Filter = "Windows programs|*.exe" };
            if (file.ShowDialog(this) == DialogResult.OK) AddApp(new(Path.GetFileNameWithoutExtension(file.FileName),
                new("launch", null, null, file.FileName, null, null, null)));
        })]);
        panel.Controls.Add(add);
        panel.Controls.Add(apps);
        var edit = new FlowLayoutPanel { Dock = DockStyle.Fill };
        edit.Controls.AddRange([Button("Move up", () => MoveApp(-1)), Button("Move down", () => MoveApp(1)),
            Button("Remove", () => { if (apps.SelectedIndex >= 0) apps.Items.RemoveAt(apps.SelectedIndex); })]);
        panel.Controls.Add(edit);
        trigger.Items.AddRange(["Only when I tap the button", "Also at Windows sign-in", "Also on first phone connection"]);
        trigger.SelectedIndexChanged += (_, _) => info.Text = trigger.SelectedIndex switch
        {
            1 => "Saving enables QuickDeck at sign-in for this Windows user. Apps open even when this page is hidden.",
            2 => "Runs once per receiver session when a paired phone connects, even when this page is hidden.",
            _ => "Tap the button on your phone to open these apps in order. Changes apply after you save the shortcut."
        };
        trigger.SelectedIndex = existing?.Command switch { "signin" => 1, "connect" => 2, _ => 0 };
        panel.Controls.Add(trigger);
        panel.Controls.Add(info);
        var done = new FlowLayoutPanel { Dock = DockStyle.Fill };
        done.Controls.AddRange([Button("Use routine", () =>
        {
            if (apps.Items.Count == 0) { info.Text = "Add at least one app."; return; }
            var steps = apps.Items.Cast<Item>().Select(a => new ActionStep(a.Action, 0)).ToArray();
            Result = new("routine", null, null, null, null, null,
                trigger.SelectedIndex switch { 1 => "signin", 2 => "connect", _ => "manual" }, Steps: steps);
            if (!ActionEngine.Valid(Result)) { info.Text = "Check for missing apps and replace them."; return; }
            DialogResult = DialogResult.OK;
        }), Button("Cancel", Close)]);
        panel.Controls.Add(done);
        foreach (var step in existing?.Steps ?? [])
        {
            var app = step.Action;
            var name = available.FirstOrDefault(item => Matches(item.Action, app))?.Name
                ?? app.Text ?? app.Target ?? Path.GetFileNameWithoutExtension(app.Path) ?? "Missing program";
            apps.Items.Add(new Item(name, app));
        }
    }

    private static Button Button(string label, Action handler)
    {
        var button = new MotionButton { Text = label, AutoSize = true };
        button.Click += (_, _) => handler();
        return button;
    }

    private static bool Matches(DeckAction a, DeckAction b) => a.Type == b.Type &&
        string.Equals(a.Path ?? a.Target, b.Path ?? b.Target, StringComparison.OrdinalIgnoreCase) &&
        (a.Arguments ?? []).SequenceEqual(b.Arguments ?? []);

    private void AddApp(Item item)
    {
        if (!ActionEngine.Valid(item.Action)) { info.Text = "Choose an installed app or a local program."; return; }
        if (apps.Items.Count >= 8) { info.Text = "A routine supports up to eight apps."; return; }
        if (apps.Items.Cast<Item>().Any(old => Matches(item.Action, old.Action)))
        { info.Text = "This app is already in the routine."; return; }
        apps.SelectedIndex = apps.Items.Add(item with { Action = item.Action with { Text = item.Name } });
    }

    private void MoveApp(int direction)
    {
        int index = apps.SelectedIndex, next = index + direction;
        if (index < 0 || next < 0 || next >= apps.Items.Count) return;
        var item = apps.Items[index];
        apps.Items.RemoveAt(index);
        apps.Items.Insert(next, item);
        apps.SelectedIndex = next;
    }
}
