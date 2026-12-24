using System.Runtime.InteropServices;

namespace PCDeck;

internal sealed class AppPicker : Form
{
    private readonly TextBox search = new() { Dock = DockStyle.Fill, PlaceholderText = "Search installed apps" };
    private readonly ListBox results = new() { Dock = DockStyle.Fill, DisplayMember = nameof(WindowsApps.Entry.Label) };
    private readonly PictureBox preview = new() { Size = new Size(44, 44), SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Label details = new() { AutoSize = true, MaximumSize = new Size(340, 0) };
    private readonly Button choose = new() { Text = "Use app", AutoSize = true, Enabled = false };
    private WindowsApps.Entry[] catalog = [];
    private int previewRequest;
    public WindowsApps.Entry? Selected { get; private set; }

    public AppPicker()
    {
        Text = "Choose an installed app";
        ClientSize = new Size(510, 440);
        MinimumSize = new Size(420, 360);
        StartPosition = FormStartPosition.CenterParent;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(12) };
        root.RowStyles.Add(new(SizeType.Absolute, 37));
        root.RowStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Absolute, 58));
        root.RowStyles.Add(new(SizeType.Absolute, 35));
        var description = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        description.Controls.AddRange([preview, details]);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        footer.Controls.AddRange([cancel, choose]);
        root.Controls.Add(search, 0, 0);
        root.Controls.Add(results, 0, 1);
        root.Controls.Add(description, 0, 2);
        root.Controls.Add(footer, 0, 3);
        Controls.Add(root);
        AcceptButton = choose;
        CancelButton = cancel;
        choose.Click += (_, _) => SelectApp();
        results.DoubleClick += (_, _) => SelectApp();
        search.TextChanged += (_, _) => Filter();
        results.SelectedIndexChanged += async (_, _) => await ShowPreview();
        Shown += async (_, _) =>
        {
            details.Text = "Reading Windows apps…";
            search.Focus();
            try { catalog = await WindowsApps.Catalog(); }
            catch (Exception error) when (error is COMException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                if (!IsDisposed) details.Text = "Could not read installed apps. You can browse for an executable.";
                return;
            }
            if (!IsDisposed) Filter();
        };
        Disposed += (_, _) => preview.Image?.Dispose();
    }

    private void Filter()
    {
        var value = search.Text.Trim();
        results.BeginUpdate();
        try
        {
            results.Items.Clear();
            results.Items.AddRange(catalog.Where(item => item.Name.Contains(value, StringComparison.CurrentCultureIgnoreCase)).ToArray());
            if (results.Items.Count > 0) results.SelectedIndex = 0;
            else details.Text = "No matching apps. Try another name or browse for an executable.";
        }
        finally { results.EndUpdate(); }
    }

    private async Task ShowPreview()
    {
        int request = ++previewRequest;
        var old = preview.Image;
        preview.Image = null;
        old?.Dispose();
        choose.Enabled = results.SelectedItem is WindowsApps.Entry;
        if (results.SelectedItem is not WindowsApps.Entry entry) return;
        details.Text = entry.Name;
        var icon = await AppArtwork.Load(entry);
        if (request != previewRequest || IsDisposed) { icon?.Dispose(); return; }
        preview.Image = icon;
    }

    private void SelectApp()
    {
        if (results.SelectedItem is not WindowsApps.Entry entry) return;
        Selected = entry;
        DialogResult = DialogResult.OK;
    }
}

internal static class AppArtwork
{
    public static Task<Bitmap?> Load(WindowsApps.Entry entry) => WindowsApps.Sta(() =>
    {
        try
        {
            if (entry.Executable is { } executable)
            {
                using var icon = Icon.ExtractAssociatedIcon(executable);
                return icon?.ToBitmap();
            }
            if (entry.Id is not { } id) return null;
            var pidl = WindowsApps.Parse(id);
            if (pidl == nint.Zero) return null;
            var info = new ShellFileInfo();
            try
            {
                if (SHGetFileInfo(pidl, 0, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), 0x100 | 0x8) == nint.Zero ||
                    info.Icon == nint.Zero) return null;
                using var icon = Icon.FromHandle(info.Icon);
                return icon.ToBitmap();
            }
            finally
            {
                if (info.Icon != nint.Zero) DestroyIcon(info.Icon);
                Marshal.FreeCoTaskMem(pidl);
            }
        }
        catch (Exception error) when (error is ArgumentException or IOException or COMException or
            System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    });

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public nint Icon;
        public int ImageIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", EntryPoint = "SHGetFileInfoW")]
    private static extern nint SHGetFileInfo(nint item, uint attributes, ref ShellFileInfo info, uint size, uint flags);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
}
