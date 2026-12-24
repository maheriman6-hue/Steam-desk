using System.Runtime.InteropServices;

namespace PCDeck;

internal sealed partial class DeckManager
{
    private readonly Panel stage = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly Label pageNumber = Caption("1 / 1");
    private readonly Label detailTitle = Caption("");
    private readonly Label detailHint = Caption("");
    private readonly DeckControl earlier = new("", DeckStyle.Tool, "\uE76B") { AccessibleName = "Previous page" };
    private readonly DeckControl later = new("", DeckStyle.Tool, "\uE76C") { AccessibleName = "Next page" };
    private readonly ToolTip tips = new() { InitialDelay = 450 };
    private readonly TextBox search = new() { BorderStyle = BorderStyle.None, PlaceholderText = "Search actions",
        AccessibleName = "Search actions", BackColor = DeckControl.Raised, ForeColor = Color.WhiteSmoke };
    private readonly HashSet<string> types = [];
    private readonly Panel commands = new() { Margin = Padding.Empty };

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;
        int dark = 1;
        DwmSetWindowAttribute(Handle, OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18985) ? 20 : 19, ref dark, 4);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            int noBorder = -2;
            DwmSetWindowAttribute(Handle, 34, ref noBorder, sizeof(int));
        }
    }

    private static Label Caption(string text) => new() { Text = text, AutoEllipsis = true, Margin = Padding.Empty,
        TextAlign = ContentAlignment.MiddleCenter, ForeColor = DeckControl.Muted };
    private static Panel Strip() => new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private static DeckControl Tool(string name, Action handler, string? icon = null, bool primary = false)
    {
        var button = new DeckControl(icon == null ? name : "", primary ? DeckStyle.Primary : DeckStyle.Tool, icon)
            { AccessibleName = name };
        button.Click += (_, _) => handler();
        return button;
    }

    private void BuildWorkspace(Action wifi, Action usb, Action exit)
    {
        BackColor = DeckControl.Canvas;
        ForeColor = Color.WhiteSmoke;
        DoubleBuffered = true;
        Disposed += (_, _) => tips.Dispose();
        var rail = new Panel { Dock = DockStyle.Right, Width = 294, BackColor = DeckControl.Rail,
            Padding = new Padding(12, 16, 12, 10) };
        var main = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = DeckControl.Canvas };
        foreach (int height in new[] { 102, 0, 68, 140 })
            main.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
        Controls.Add(main);
        Controls.Add(rail);
        AddWindowBar();
        var top = Strip();
        var logo = new Panel();
        logo.Paint += (_, e) =>
        {
            using var brush = new SolidBrush(DeckControl.Accent);
            for (int i = 0; i < 4; i++)
                e.Graphics.FillRectangle(brush, 3 + i % 2 * 14, 3 + i / 2 * 14, 10, 10);
        };
        var title = Caption("QuickDeck");
        title.Font = new Font("Segoe UI Semibold", 16);
        title.ForeColor = Color.White;
        title.TextAlign = ContentAlignment.MiddleLeft;
        var preset = Caption("Preset");
        var grid = Caption("Grid");
        profiles.AccessibleName = "Preset";
        pages.AccessibleName = "Page";
        grids.AccessibleName = "Grid size";
        var show = Tool("Show on phone", () => Apply(new(Selection: Editing())), primary: true);
        var pair = Tool("Pair over Wi-Fi", wifi, "\uE701");
        var cable = Tool("Pair over USB", usb, "\uE88E");
        tips.SetToolTip(pair, pair.AccessibleName);
        tips.SetToolTip(cable, cable.AccessibleName);
        tips.SetToolTip(show, "Make this preset and page active on connected phones");
        top.Controls.AddRange([logo, title, preset, profiles, grid, grids, show, pair, cable]);
        top.Resize += (_, _) =>
        {
            int edge = top.Width - 30;
            logo.SetBounds(29, 18, 30, 30);
            title.SetBounds(65, 14, 165, 36);
            preset.SetBounds(28, 60, 48, 26);
            profiles.SetBounds(84, 60, Math.Clamp(edge - 260, 115, 208), 28);
            grid.SetBounds(edge - 132, 60, 40, 26);
            grids.SetBounds(edge - 86, 60, 86, 28);
            show.SetBounds(edge - 138, 14, 138, 36);
            cable.SetBounds(edge - 184, 14, 36, 36);
            pair.SetBounds(edge - 226, 14, 36, 36);
        };
        main.Controls.Add(top, 0, 0);
        buttons.Dock = DockStyle.None;
        buttons.Margin = buttons.Padding = Padding.Empty;
        buttons.BackColor = DeckControl.Canvas;
        stage.Controls.Add(buttons);
        stage.Resize += (_, _) => ArrangeKeys();
        main.Controls.Add(stage, 0, 1);

        var nav = Strip();
        var page = Caption("Page");
        var add = Tool("New page", () => EditPage(true, false), "\uE710");
        tips.SetToolTip(add, "New page");
        tips.SetToolTip(earlier, "Previous page");
        tips.SetToolTip(later, "Next page");
        earlier.Click += (_, _) => { if (pages.SelectedIndex > 0) pages.SelectedIndex--; };
        later.Click += (_, _) => { if (pages.SelectedIndex + 1 < pages.Items.Count) pages.SelectedIndex++; };
        nav.Controls.AddRange([page, pages, earlier, pageNumber, later, add]);
        nav.Resize += (_, _) =>
        {
            int x = (nav.Width - 398) / 2;
            page.SetBounds(x, 19, 42, 28);
            pages.SetBounds(x + 48, 21, 164, 26);
            earlier.SetBounds(x + 229, 16, 35, 35);
            pageNumber.SetBounds(x + 264, 16, 54, 35);
            later.SetBounds(x + 318, 16, 35, 35);
            add.SetBounds(x + 362, 16, 35, 35);
        };
        main.Controls.Add(nav, 0, 2);

        var inspector = Strip();
        inspector.BackColor = Color.FromArgb(37, 38, 41);
        var divider = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Color.FromArgb(23, 24, 26) };
        detailTitle.Font = new Font("Segoe UI Semibold", 12);
        detailTitle.ForeColor = Color.WhiteSmoke;
        status.Dock = DockStyle.None;
        status.TextAlign = ContentAlignment.MiddleCenter;
        status.ForeColor = DeckControl.Muted;
        status.Font = new Font("Segoe UI", 9);
        inspector.Controls.AddRange([divider, detailTitle, detailHint, status]);
        main.Controls.Add(inspector, 0, 3);
        void ArrangeDetails()
        {
            bool compact = inspector.Height < 120;
            detailTitle.SetBounds(16, compact ? 3 : 21, inspector.Width - 32, 29);
            detailHint.SetBounds(16, compact ? 30 : 52, inspector.Width - 32, 32);
            status.SetBounds(16, compact ? 60 : 91, inspector.Width - 32, 32);
        };
        inspector.Resize += (_, _) => ArrangeDetails();
        ArrangeDetails();
        main.Resize += (_, _) => main.RowStyles[3].Height = main.Height < 640 ? 100 : 140;
        BuildRail(rail, wifi, usb, exit);
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.F) { search.Show(); search.Focus(); search.SelectAll(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape && search.Focused) { search.Clear(); e.SuppressKeyPress = true; }
        };
    }

    private void ArrangeKeys()
    {
        if (buttons.ColumnCount < 1 || buttons.RowCount < 1) return;
        int cell = Math.Min(156, Math.Min((stage.Width - 46) / buttons.ColumnCount, (stage.Height - 4) / buttons.RowCount));
        if (cell < 1) return;
        int w = cell * buttons.ColumnCount, h = cell * buttons.RowCount;
        buttons.SetBounds((stage.Width - w) / 2, (stage.Height - h) / 2, w, h);
        foreach (Control tile in buttons.Controls)
        {
            var margin = new Padding(Math.Clamp(cell / 18, 2, 7));
            if (tile.Margin != margin) tile.Margin = margin;
        }
    }

    private void ShowDetails(DeckKey? key, int index)
    {
        detailTitle.Text = key?.Title ?? (index < 0 ? "Select a key to configure it" : $"Key {index + 1}   ·   Empty");
        detailHint.Text = key == null ? "Click an empty key or drag an action from the sidebar." :
            key.Menu != null && !key.Actions.ContainsKey("double") && !key.Actions.ContainsKey("down")
                ? "Click to edit. Double-tap on your phone for app shortcuts."
                : key.Actions["tap"].Type == "routine" ? $"Routine   ·   {key.Actions["tap"].Steps?.Length} apps   ·   Click to edit"
                : $"Key {index + 1}   ·   Click to edit this shortcut";
    }

    private void ConnectTile(DeckControl tile, DeckKey? key, int slot)
    {
        tile.MouseEnter += (_, _) => ShowDetails(key, slot);
        tile.MouseLeave += (_, _) => ShowDetails(null, -1);
        tile.GotFocus += (_, _) => ShowDetails(key, slot);
        tile.LostFocus += (_, _) => ShowDetails(null, -1);
        if (key != null) { tips.SetToolTip(tile, key.Title); return; }
        tile.DragEnter += (_, e) =>
        {
            if (e.Data?.GetData("PCDeck.Action") is not string type || !types.Contains(type)) return;
            e.Effect = DragDropEffects.Copy;
            tile.Fade(1);
            ShowDetails(null, slot);
        };
        tile.DragLeave += (_, _) => { tile.Fade(0); ShowDetails(null, -1); };
        tile.DragDrop += (_, e) =>
        {
            tile.Fade(0);
            if (e.Data?.GetData("PCDeck.Action") is string type && types.Contains(type))
                BeginInvoke(() => EditKey(slot, type));
        };
    }

    private void BuildRail(Panel rail, Action wifi, Action usb, Action exit)
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 86 };
        var title = Caption("Actions");
        title.Font = new Font("Segoe UI Semibold", 13);
        title.TextAlign = ContentAlignment.MiddleLeft;
        title.ForeColor = Color.White;
        title.SetBounds(6, 0, 150, 28);
        var find = new Panel { BackColor = DeckControl.Raised };
        find.SetBounds(2, 38, rail.Width - 28, 36);
        var magnifier = Caption("\uE721");
        magnifier.Font = new Font("Segoe MDL2 Assets", 11);
        magnifier.SetBounds(3, 0, 34, 36);
        search.SetBounds(40, 8, find.Width - 80, 24);
        var reset = Tool("Clear search", search.Clear, "\uE711");
        reset.SetBounds(find.Width - 34, 2, 32, 32);
        reset.Visible = false;
        var placeholder = Caption("Search actions    Ctrl+F");
        placeholder.TextAlign = ContentAlignment.MiddleLeft;
        placeholder.SetBounds(40, 3, find.Width - 78, 30);
        void FocusSearch(object? sender, EventArgs e) { search.Show(); search.Focus(); }
        placeholder.Click += FocusSearch;
        magnifier.Click += FocusSearch;
        find.Click += FocusSearch;
        placeholder.Cursor = Cursors.IBeam;
        search.Hide();
        search.GotFocus += (_, _) => placeholder.Visible = false;
        search.LostFocus += (_, _) =>
        {
            placeholder.Visible = search.TextLength == 0;
            if (search.TextLength == 0) search.Hide();
        };
        search.PlaceholderText = "";
        find.Controls.AddRange([placeholder, magnifier, search, reset]);
        header.Controls.AddRange([title, find]);
        // Move the list within a fixed viewport without creating a native scrollbar.
        var viewport = Strip();
        viewport.Controls.Add(commands);
        rail.Controls.Add(viewport);
        rail.Controls.Add(header);
        var groups = new List<(DeckControl Header, List<DeckControl> Rows)>();
        var noResults = Caption("No matching actions");
        commands.Controls.Add(noResults);
        void ScrollTo(int offset) =>
            commands.Top = -Math.Clamp(offset, 0, Math.Max(0, commands.Height - viewport.ClientSize.Height));
        void Reveal(Control row)
        {
            int top = commands.Top + row.Top;
            if (top < 0) ScrollTo(row.Top);
            else if (top + row.Height > viewport.ClientSize.Height)
                ScrollTo(row.Bottom - viewport.ClientSize.Height);
        }
        double remainder = 0;
        void ScrollList(object? sender, MouseEventArgs e)
        {
            if (e is HandledMouseEventArgs { Handled: true }) return;
            int lines = SystemInformation.MouseWheelScrollLines;
            int distance = lines < 0 ? viewport.Height : 36 * lines;
            remainder += e.Delta * (double)distance / SystemInformation.MouseWheelScrollDelta;
            int pixels = (int)remainder;
            remainder -= pixels;
            ScrollTo(-commands.Top - pixels);
            if (e is HandledMouseEventArgs handled) handled.Handled = true;
        }
        commands.MouseWheel += ScrollList;
        header.MouseWheel += ScrollList;
        void RegisterRow(DeckControl row)
        {
            row.Enter += (_, _) => Reveal(row);
            row.KeyDown += (_, e) =>
            {
                if (e.KeyCode is not (Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End)) return;
                ScrollTo(e.KeyCode switch
                {
                    Keys.Home => 0, Keys.End => commands.Height,
                    Keys.PageUp => -commands.Top - viewport.Height,
                    _ => -commands.Top + viewport.Height
                });
                e.SuppressKeyPress = true;
            };
            commands.Controls.Add(row);
        }
        void Arrange()
        {
            commands.SuspendLayout();
            int y = 0, width = Math.Max(1, viewport.ClientSize.Width - 2);
            var query = search.Text.Trim();
            foreach (var (group, rows) in groups)
            {
                bool all = group.Text.Contains(query, StringComparison.OrdinalIgnoreCase);
                bool Match(DeckControl row) => all || row.Text.Contains(query, StringComparison.OrdinalIgnoreCase);
                group.Visible = rows.Any(Match);
                group.Expanded = query.Length > 0 || group.Tag is true;
                group.Invalidate();
                if (!rows.Any(Match)) { foreach (var row in rows) row.Visible = false; continue; }
                group.SetBounds(0, y, width, 41);
                y += 42;
                foreach (var row in rows)
                {
                    bool show = group.Expanded && Match(row);
                    row.Visible = show;
                    if (!show) continue;
                    row.SetBounds(0, y, width, 36);
                    y += 36;
                }
                y += 5;
            }
            noResults.SetBounds(0, 5, width, 50);
            noResults.Visible = y == 0;
            commands.Size = new Size(viewport.ClientSize.Width, Math.Max(viewport.Height, y));
            ScrollTo(-commands.Top);
            commands.ResumeLayout();
        }
        void Group(string name, string icon, bool open = false)
        {
            var button = new DeckControl(name, DeckStyle.Group, icon) { Tag = open, Font = new Font("Segoe UI Semibold", 10) };
            button.Click += (_, _) =>
            {
                if (search.TextLength != 0) search.Clear();
                button.Tag = !button.Expanded;
                Arrange();
                Reveal(button);
            };
            RegisterRow(button);
            groups.Add((button, []));
        }
        void Row(string name, string icon, Action click, string? type = null)
        {
            var row = new DeckControl(name, DeckStyle.Action, icon) { DragType = type };
            row.Click += (_, _) => click();
            groups[^1].Rows.Add(row);
            RegisterRow(row);
        }
        void Shortcut(string name, string icon, string type)
        {
            types.Add(type);
            Row(name, icon, () =>
            {
                var grid = Profile().Grid;
                var used = Page().Keys.Select(k => k.Slot).ToHashSet();
                int slot = Enumerable.Range(0, grid.Cols * grid.Rows).FirstOrDefault(i => !used.Contains(i), -1);
                if (slot < 0) status.Text = "This page is full. Add a page or edit an existing key.";
                else EditKey(slot, type);
            }, type);
        }
        Group("Receiver", "\uE950");
        groups[^1].Header.HighlightReceiver = true;
        groups[^1].Header.AccessibleName = "Receiver, pair phone and manage connection";
        Row("Pair over Wi-Fi", "\uE701", wifi);
        Row("Pair over USB", "\uE88E", usb);
        Row("Show on phone", "\uE8EA", () => Apply(new(Selection: Editing())));
        Row("Exit receiver", "\uE7E8", exit);
        Group("Shortcuts", "\uE8B3", true);
        Shortcut("Open program", "\uE8A7", "launch");
        Shortcut("Keyboard shortcut", "\uE765", "hotkey");
        Shortcut("Type text", "\uE8D2", "text");
        Shortcut("Open website", "\uE774", "url");
        Group("Automation", "\uE945", true);
        Shortcut("Routine", "\uE768", "routine");
        Shortcut("Multi-action & gestures", "\uE8FD", "advanced");
        Group("Navigation", "\uE8B7");
        Shortcut("Go to page", "\uE8A0", "navigate");
        Row("New page", "\uE710", () => EditPage(true, false));
        Row("New folder", "\uE8F4", () => EditPage(true, true));
        Row("Rename page", "\uE70F", () => EditPage(false, false));
        Row("Remove page", "\uE74D", RemovePage);
        Group("Media & audio", "\uE767");
        Shortcut("Media key", "\uE768", "media");
        Shortcut("Volume & mute", "\uE995", "volume");
        Shortcut("OBS Studio", "\uE714", "obs");
        Group("Presets", "\uE8A9");
        Row("New preset", "\uE710", () => EditProfile(true));
        Row("Rename / app", "\uE70F", () => EditProfile(false));
        Row("Add starter preset", "\uE8E5", AddStarter);
        Row("Remove preset", "\uE74D", RemoveProfile);
        search.TextChanged += (_, _) =>
        {
            bool empty = !search.Focused && search.TextLength == 0;
            placeholder.Visible = empty;
            search.Visible = !empty;
            reset.Visible = search.TextLength > 0;
            ScrollTo(0);
            Arrange();
        };
        viewport.Resize += (_, _) => Arrange();
        Arrange();
    }
}
