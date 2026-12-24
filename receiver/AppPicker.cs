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
    internal static byte[] Encode(Image original, bool program)
    {
        // Stay within the existing phone protocol's 128px / 32 KiB limits.
        foreach (int edge in program ? new[] { 128, 112, 96, 80, 64 } : new[] { 64 })
        {
            float scale = (float)edge / Math.Max(original.Width, original.Height);
            if (program) scale = Math.Min(1, scale);
            var size = new Size(Math.Max(1, (int)(original.Width * scale)), Math.Max(1, (int)(original.Height * scale)));
            using var resized = program ? new Bitmap(size.Width, size.Height) : new Bitmap(original, size);
            if (program)
            {
                using var g = Graphics.FromImage(resized);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(original, new Rectangle(Point.Empty, size));
            }
            using var output = new MemoryStream();
            resized.Save(output, System.Drawing.Imaging.ImageFormat.Png);
            if (output.Length <= 32 * 1024) return output.ToArray();
        }
        throw new InvalidOperationException("Could not fit the shortcut image.");
    }

    private static readonly SemaphoreSlim Reads = new(2);

    // Only replace artwork that matches a QuickDeck import, never a user image.
    public static async Task<byte[]?> Resolve(WindowsApps.Entry entry, string hash)
    {
        static bool Matches(byte[] data, string hash) =>
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data)) == hash;
        await Reads.WaitAsync().ConfigureAwait(false);
        try
        {
            using var full = await Load(entry).ConfigureAwait(false);
            if (full == null || Math.Max(full.Width, full.Height) <= 64) return null;
            if (!Matches(Encode(full, true), hash))
            {
                using var old = await Load(entry, true).ConfigureAwait(false);
                if (old == null || !Matches(Encode(old, false), hash)) return null;
            }
            using var output = new MemoryStream();
            full.Save(output, System.Drawing.Imaging.ImageFormat.Png);
            return output.ToArray();
        }
        catch (Exception e) when (e is ExternalException or IOException or ArgumentException or
            InvalidOperationException or UnauthorizedAccessException) { return null; }
        finally { Reads.Release(); }
    }

    public static Task<Bitmap?> Load(WindowsApps.Entry entry, bool legacy = false) => WindowsApps.Sta(() =>
    {
        try
        {
            if (entry.Executable is { } executable)
            {
                if (!legacy && Jumbo(executable, 0) is { } large) return large;
                using var icon = Icon.ExtractAssociatedIcon(executable);
                return icon?.ToBitmap();
            }
            if (entry.Id is not { } id) return null;
            var pidl = WindowsApps.Parse(id);
            if (pidl == nint.Zero) return null;
            var info = new ShellFileInfo();
            try
            {
                if (!legacy && Jumbo(null, pidl) is { } large) return large;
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

    // Use the shell's 256px icon list. Some entries only contain a small
    // legacy icon in a transparent corner, so trim the unused padding.
    private static Bitmap? Jumbo(string? file, nint pidl)
    {
        var info = new ShellFileInfo();
        uint size = (uint)Marshal.SizeOf<ShellFileInfo>();
        var result = file == null ? SHGetFileInfo(pidl, 0, ref info, size, 0x4000 | 0x8)
            : SHGetFileInfo(file, 0, ref info, size, 0x4000);
        var iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
        if (result == 0 || SHGetImageList(4, ref iid, out var list) < 0 || list == 0) return null;
        try
        {
            nint handle = ImageList_GetIcon(list, info.ImageIndex, 1);
            if (handle == 0) return null;
            try
            {
                using var icon = Icon.FromHandle(handle);
                using var bitmap = icon.ToBitmap();
                int left = bitmap.Width, top = bitmap.Height, right = -1, bottom = -1;
                for (int y = 0; y < bitmap.Height; y++)
                    for (int x = 0; x < bitmap.Width; x++)
                        if (bitmap.GetPixel(x, y).A > 0)
                        {
                            left = Math.Min(left, x); top = Math.Min(top, y);
                            right = Math.Max(right, x); bottom = Math.Max(bottom, y);
                        }
                if (Math.Max(right - left, bottom - top) < 32) return null;
                return bitmap.Clone(Rectangle.FromLTRB(left, top, right + 1, bottom + 1), bitmap.PixelFormat);
            }
            finally { DestroyIcon(handle); }
        }
        finally { Marshal.Release(list); }
    }

    [DllImport("shell32.dll", EntryPoint = "SHGetFileInfoW", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfo(string path, uint attributes, ref ShellFileInfo info, uint size, uint flags);
    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int kind, ref Guid iid, out nint list);
    [DllImport("comctl32.dll")]
    private static extern nint ImageList_GetIcon(nint list, int index, uint flags);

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
