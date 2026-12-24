using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text.Json;

namespace PCDeck;

internal sealed partial class DeckManager : Form
{
    private readonly DeckStore store;
    private readonly IconRegistry icons;
    private readonly Action<Layout> publish;
    private readonly ComboBox profiles = Picker();
    private readonly ComboBox pages = Picker();
    private readonly ComboBox grids = Picker();
    private readonly TableLayoutPanel buttons = new() { Dock = DockStyle.Fill, Padding = new Padding(8) };
    private readonly Label status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private Layout layout;
    private bool rendering;
    private readonly System.Windows.Forms.Timer syncTimer = new() { Interval = 750 };
    private static readonly Grid[] Sizes = [new(3, 2), new(5, 3), new(8, 4), new(9, 4)];

    public DeckManager(DeckStore store, IconRegistry icons, Action<Layout> publish, Action pairWifi, Action pairUsb, Action exit)
    {
        this.store = store;
        this.icons = icons;
        this.publish = publish;
        layout = store.Snapshot;
        Text = "QuickDeck";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(1070, 720);
        MinimumSize = new Size(820, 590);
        BuildWorkspace(pairWifi, pairUsb, exit);
        profiles.SelectedIndexChanged += (_, _) => { if (!rendering) Render(Profile().Id, null); };
        pages.SelectedIndexChanged += (_, _) => { if (!rendering) RenderGrid(); };
        grids.SelectionChangeCommitted += (_, _) =>
        {
            if (grids.SelectedItem is GridOption option && option.Size != Profile().Grid) Apply(new(Grid: option.Size), Editing());
        };
        FormClosing += (_, eventArgs) =>
        {
            if (eventArgs.CloseReason != CloseReason.UserClosing) return;
            eventArgs.Cancel = true;
            Hide();
        };
        Activated += (_, _) => RefreshSnapshot();
        syncTimer.Tick += (_, _) => { if (Visible && !profiles.DroppedDown && !pages.DroppedDown && !grids.DroppedDown) RefreshSnapshot(); };
        syncTimer.Start();
        Disposed += (_, _) => syncTimer.Dispose();
        Render(layout.Profile.Id, layout.Page.Id);
    }

    private static ComboBox Picker() => new DeckPicker();
    private static Button Button(string title, Action action)
    {
        var button = new MotionButton { Text = title, AutoSize = true, Height = 33, Margin = new Padding(3, 4, 4, 0) };
        button.Click += (_, _) => action();
        return button;
    }

    private Profile Profile() => (profiles.SelectedItem as Choice)?.Id is { } id
        ? layout.Profiles.FirstOrDefault(item => item.Id == id) ?? layout.Profile : layout.Profile;
    private Page Page() => (pages.SelectedItem as Choice)?.Id is { } id
        ? Profile().Pages.FirstOrDefault(item => item.Id == id) ?? Profile().Pages[0] : Profile().Pages[0];
    private Selection Editing() => new(Profile().Id, Page().Id);

    private void RefreshSnapshot()
    {
        var current = store.Snapshot;
        if (layout.Revision == current.Revision) return;
        var selected = Editing();
        layout = current;
        Render(selected.ProfileId, selected.PageId);
    }

    private void Render(string? profileId, string? pageId)
    {
        rendering = true;
        try
        {
            profiles.Items.Clear();
            profiles.Items.AddRange(layout.Profiles.Select(item => new Choice(item.Id, item.Name)).ToArray());
            var selected = layout.Profiles.FirstOrDefault(item => item.Id == profileId) ?? layout.Profile;
            profiles.SelectedIndex = Array.FindIndex(layout.Profiles, item => item.Id == selected.Id);
            pages.Items.Clear();
            pages.Items.AddRange(selected.Pages.Select(item =>
                new Choice(item.Id, item.ParentId is null ? item.Name ?? "Home" : "↳ " + item.Name)).ToArray());
            pages.SelectedIndex = Math.Max(0, Array.FindIndex(selected.Pages, item => item.Id == pageId));
            grids.Items.Clear();
            grids.Items.AddRange(Sizes.Select(size => new GridOption(size)).ToArray());
            grids.SelectedIndex = Array.IndexOf(Sizes, selected.Grid);
        }
        finally { rendering = false; }
        RenderGrid();
    }

    private void RenderGrid()
    {
        var size = Profile().Grid;
        var page = Page();
        buttons.SuspendLayout();
        while (buttons.Controls.Count > 0) buttons.Controls[0].Dispose();
        buttons.ColumnStyles.Clear();
        buttons.RowStyles.Clear();
        buttons.ColumnCount = size.Cols;
        buttons.RowCount = size.Rows;
        for (int i = 0; i < size.Cols; i++) buttons.ColumnStyles.Add(new(SizeType.Percent, 100f / size.Cols));
        for (int i = 0; i < size.Rows; i++) buttons.RowStyles.Add(new(SizeType.Percent, 100f / size.Rows));
        for (int slot = 0; slot < size.Cols * size.Rows; slot++)
        {
            int index = slot;
            var key = page.Keys.FirstOrDefault(item => item.Slot == index);
            var tile = new DeckControl(key?.Title ?? "", DeckStyle.Key)
            {
                Dock = DockStyle.Fill, Margin = new Padding(6), AllowDrop = key == null,
                HasMenu = key?.Menu != null && !key.Actions.ContainsKey("double") && !key.Actions.ContainsKey("down")
            };
            tile.Click += (_, _) => EditKey(index);
            ConnectTile(tile, key, index);
            if (key?.Icon is { } icon)
            {
                tile.Image = ReadArtwork(icon);
                if (tile.Image != null)
                {
                    tile.Disposed += (_, _) => tile.Image?.Dispose();
                    if (key.Actions["tap"] is { Type: "app" or "launch" } app)
                        RefreshAppIcon(tile, new(key.Title, app.Type == "app" ? app.Target : null,
                            app.Type == "launch" ? app.Path : null), icon[4..]);
                }
                else if (!icon.StartsWith("png:", StringComparison.Ordinal)) tile.Symbol = icon;
            }
            if (key != null && tile.Image == null && string.IsNullOrWhiteSpace(tile.Symbol))
                tile.Symbol = key.Actions["tap"].Type switch
                {
                    "routine" or "media" => "▶", "launch" or "app" => "\uE8A7",
                    "url" => "\uE774", "hotkey" => "\uE765", "text" => "\uE8D2",
                    "volume" => "\uE767", "obs" => "\uE714", "navigate" => "\uE8B7",
                    _ => "\uE8FD"
                };
            tile.AccessibleName = key is null ? $"Add shortcut in position {slot + 1}" : $"Edit {key.Title}";
            buttons.Controls.Add(tile, slot % size.Cols, slot / size.Cols);
        }
        buttons.ResumeLayout();
        ArrangeKeys();
        ShowDetails(null, -1);
        pageNumber.Text = $"{pages.SelectedIndex + 1} / {pages.Items.Count}";
        earlier.Enabled = pages.SelectedIndex > 0;
        later.Enabled = pages.SelectedIndex + 1 < pages.Items.Count;
        status.Text = layout.Profile.Id == Profile().Id && layout.Page.Id == page.Id
            ? "Active page on connected phones"
            : "Previewing a different page. Choose Show on phone to activate it.";
    }

    private readonly Dictionary<(string?, string?, string), Task<byte[]?>> artworkCache = new();

    private async void RefreshAppIcon(DeckControl tile, WindowsApps.Entry app, string hash)
    {
        var id = (app.Id, app.Executable, hash);
        if (!artworkCache.TryGetValue(id, out var task))
        {
            if (artworkCache.Count >= 128) artworkCache.Clear();
            artworkCache[id] = task = AppArtwork.Resolve(app, hash);
        }
        var png = await task;
        if (tile.IsDisposed || png == null) return;
        using var input = new MemoryStream(png);
        using var image = Image.FromStream(input);
        var old = tile.Image;
        tile.Image = new Bitmap(image);
        old?.Dispose();
    }

    private Bitmap? ReadArtwork(string reference)
    {
        if (!reference.StartsWith("png:", StringComparison.Ordinal)) return null;
        try
        {
            if (icons.Get(reference[4..]) is not { } encoded) return null;
            using var input = new MemoryStream(Convert.FromBase64String(encoded));
            using var bitmap = Image.FromStream(input);
            return new Bitmap(bitmap);
        }
        catch (Exception error) when (error is IOException or ArgumentException or FormatException) { return null; }
    }

    private bool Apply(Changes change, Selection? editing = null, Selection? nextView = null, long? revision = null)
    {
        try
        {
            var result = store.UpdateLocal(revision ?? layout.Revision, change, editing);
            if (result.Layout is { } saved)
            {
                var selected = nextView ?? Editing();
                layout = saved;
                Render(selected.ProfileId, selected.PageId);
                publish(saved);
                return true;
            }
            RefreshSnapshot();
            status.Text = ErrorText(result.Error);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            status.Text = "Windows could not save this change. Check the QuickDeck data folder.";
        }
        return false;
    }

    private void AddStarter()
    {
        try
        {
            var result = store.AddStarter(layout.Revision);
            if (result.Layout is not { } next) { RefreshSnapshot(); status.Text = ErrorText(result.Error); return; }
            layout = next;
            Render(next.Profile.Id, next.Page.Id);
            publish(next);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { status.Text = "Windows could not save the starter preset."; }
    }

    private void EditProfile(bool create)
    {
        RefreshSnapshot();
        var current = Profile();
        var id = create ? Guid.NewGuid().ToString("N") : current.Id;
        long revision = layout.Revision;
        using var dialog = new Fields(create ? "New preset" : "Edit preset",
            ("Name", create ? "" : current.Name), ("Switch to this preset when this app is active", create ? "" : current.MatchProcess ?? ""));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var process = dialog[1].Trim();
        if (process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) process = process[..^4];
        Apply(new(Profile: new(id, dialog[0].Trim(), process)), nextView: new(id, null), revision: revision);
    }

    private void RemoveProfile()
    {
        RefreshSnapshot();
        var selected = Profile();
        if (layout.Profiles.Length <= 1) { status.Text = "Keep at least one preset."; return; }
        if (MessageBox.Show(this, $"Remove “{selected.Name}” and all of its pages?", "Remove preset", MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            Apply(new(Profile: new(selected.Id, null, null, Remove: true)));
    }

    private void EditPage(bool create, bool folder)
    {
        RefreshSnapshot();
        var selection = Editing();
        var current = Page();
        var id = create ? Guid.NewGuid().ToString("N") : current.Id;
        long revision = layout.Revision;
        using var dialog = new Fields(create ? (folder ? "New folder" : "New page") : "Rename page",
            ("Name", create ? "" : current.Name ?? "Home"));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        Apply(new(Page: new(id, dialog[0].Trim(), folder ? current.Id : current.ParentId)), selection,
            new(selection.ProfileId, id), revision);
    }

    private void RemovePage()
    {
        RefreshSnapshot();
        var selection = Editing();
        if (Page().Id == Profile().Pages[0].Id) { status.Text = "Keep the first page of the preset."; return; }
        if (MessageBox.Show(this, $"Remove “{Page().Name}”?", "Remove page", MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            Apply(new(Page: new(Page().Id, null, null, Remove: true)), selection);
    }

    private void EditKey(int slot, string? actionType = null)
    {
        RefreshSnapshot();
        var profile = Profile();
        if (slot >= profile.Grid.Cols * profile.Grid.Rows) return;
        var target = Editing();
        var key = Page().Keys.FirstOrDefault(item => item.Slot == slot);
        if (actionType != null && key != null) return;
        long revision = layout.Revision;
        using var dialog = new ShortcutEditor(layout, target, slot, key, icons);
        if (actionType != null) dialog.SelectAction(actionType);
        switch (dialog.ShowDialog(this))
        {
            case DialogResult.OK:
                Apply(new(Upsert: dialog.Shortcut), target, revision: revision);
                break;
            case DialogResult.Abort when key is not null:
                Apply(new(RemoveId: key.Id), target, revision: revision);
                break;
            case DialogResult.Retry:
                Apply(new(SwapFrom: slot, SwapTo: dialog.Destination), target, revision: revision);
                break;
        }
    }

    private static string ErrorText(string? code) => code switch
    {
        "REVISION_CONFLICT" => "The deck changed while you were editing. Open the editor again to apply your change.",
        "GRID_OCCUPIED" => "Move or remove shortcuts that would be outside the smaller grid.",
        "LAYOUT_LIMIT" => "The deck is full. Remove unused presets or pages.",
        "DUPLICATE_PROCESS" => "Another preset already follows that Windows process.",
        "FOLDER_OCCUPIED" => "Remove all keys and child folders before removing this page.",
        _ => "That change is invalid. Check the name, page, action, and available slots."
    };

    internal sealed record Choice(string Id, string Label) { public override string ToString() => Label; }
    private sealed record GridOption(Grid Size) { public override string ToString() => $"{Size.Cols} × {Size.Rows}"; }

    private sealed class Fields : Form
    {
        private readonly TextBox[] inputs;
        public string this[int index] => inputs[index].Text;

        public Fields(string title, params (string Label, string Value)[] fields)
        {
            Text = title;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ClientSize = new Size(470, 38 + fields.Length * 64);
            MinimizeBox = MaximizeBox = false;
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, Padding = new Padding(10) };
            inputs = new TextBox[fields.Length];
            for (int index = 0; index < fields.Length; index++)
            {
                flow.Controls.Add(new Label { Text = fields[index].Label, AutoSize = true });
                inputs[index] = new TextBox { Text = fields[index].Value, Width = 430, MaxLength = index == 0 ? 40 : 100,
                    Margin = new Padding(3, 1, 3, 13) };
                flow.Controls.Add(inputs[index]);
            }
            var ok = Button("Save", () => DialogResult = DialogResult.OK);
            flow.Controls.Add(ok);
            AcceptButton = ok;
            Controls.Add(flow);
        }
    }
}
