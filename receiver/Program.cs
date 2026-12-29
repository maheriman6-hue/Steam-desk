using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Makaretu.Dns;
using QRCoder;

namespace PCDeck;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var singleInstance = new Mutex(true, @"Local\PCDeck.Receiver", out bool first);
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PCDeck.ShowManager");
        if (!first)
        {
            if (args is not ["--signin"]) activate.Set();
            return;
        }
        try { Run(activate, args is ["--signin"]); }
        catch (Exception error) when (error is IOException or CryptographicException or
            JsonException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            MessageBox.Show("QuickDeck could not start. Check whether TCP port 47800 is available and the app data folder is accessible.",
                "QuickDeck", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void Run(EventWaitHandle activate, bool signIn)
    {
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PC Deck");
        Directory.CreateDirectory(directory);
        using var certificate = Certificate(directory);
        var store = new DeckStore(directory);
        store.PersistInitial();
        var icons = new IconRegistry(Path.Combine(directory, "icons"));
        var pairing = new Pairing();
        var obs = new ObsModule(Path.Combine(directory, "obs.dpapi"));
        using var dispatch = new Control();
        _ = dispatch.Handle;
        var server = new DeckServer(store, pairing, (title, body) =>
        {
            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            dispatch.BeginInvoke(() => result.TrySetResult(Approve(title, body)));
            return result.Task;
        }, icons, obs);

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxConcurrentConnections = 64;
            options.Limits.MaxConcurrentUpgradedConnections = 16;
            options.ListenAnyIP(DeckServer.Port, listen => listen.UseHttps(certificate));
        });
        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(30), KeepAliveTimeout = TimeSpan.FromSeconds(90)
        });
        app.Map("/deck", server.Serve);
        app.StartAsync().GetAwaiter().GetResult();

        using var appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        using var tray = new NotifyIcon { Icon = appIcon ?? SystemIcons.Application, Text = "QuickDeck", Visible = true };
        using var routineStop = new CancellationTokenSource();
        var triggered = new HashSet<string>();
        async void RunRoutines(string trigger)
        {
            var token = routineStop.Token;
            foreach (var key in DeckStore.Routines(store.Snapshot, trigger))
            {
                if (token.IsCancellationRequested || !triggered.Add(trigger + "/" + key.Id)) continue;
                try
                {
                    if (!await ActionEngine.Execute(key.Actions["tap"], null, token) && !token.IsCancellationRequested)
                        tray.ShowBalloonTip(5000, key.Title, "Some apps could not open. Check the routine.", ToolTipIcon.Warning);
                }
                catch (OperationCanceledException) { return; }
            }
        }
        server.PhoneConnected += () =>
        {
            try { dispatch.BeginInvoke(() => RunRoutines("connect")); }
            catch (InvalidOperationException) { }
        };
        store.SignInChanged += enabled =>
        {
            try
            {
                using var startup = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run");
                if (enabled) startup.SetValue("QuickDeck", $"\"{Application.ExecutablePath}\" --signin");
                else startup.DeleteValue("QuickDeck", false);
                if (startup.GetValue("PC Deck") is string previous &&
                    previous.EndsWith("PCDeck.Receiver.exe\" --signin", StringComparison.OrdinalIgnoreCase))
                    startup.DeleteValue("PC Deck", false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                dispatch.BeginInvoke(() => MessageBox.Show("The routine was saved, but Windows could not change QuickDeck startup.",
                    "QuickDeck", MessageBoxButtons.OK, MessageBoxIcon.Warning));
            }
        };
        using var menu = new ContextMenuStrip();
        tray.ContextMenuStrip = menu;
        Form? pairingWindow = null;
        bool preparingUsb = false;
        bool exiting = false;
        string fingerprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);

        void Pair(bool usb)
        {
            pairingWindow?.Close();
            pairingWindow = ShowPairing(pairing, fingerprint, usb);
        }

        async void PairUsb()
        {
            if (preparingUsb) return;
            preparingUsb = true;
            try
            {
                string? error = await UsbLink.Map(DeckServer.Port);
                if (exiting) return;
                if (error is null) Pair(usb: true);
                else MessageBox.Show(error, "QuickDeck USB", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            finally { preparingUsb = false; }
        }

        void Exit()
        {
            exiting = true;
            Application.ExitThread();
        }

        using var manager = new DeckManager(store, icons, server.Publish, () => Pair(usb: false), PairUsb, Exit);
        void OpenManager()
        {
            if (!manager.Visible) manager.Show();
            if (manager.WindowState == FormWindowState.Minimized) manager.WindowState = FormWindowState.Normal;
            manager.Activate();
        }

        menu.Items.Add("Manage presets", null, (_, _) => OpenManager());
        menu.Items.Add("Pair over Wi-Fi", null, (_, _) => Pair(usb: false));
        menu.Items.Add("Pair over USB", null, (_, _) => PairUsb());
        tray.DoubleClick += (_, _) => OpenManager();
        var devices = new ToolStripMenuItem("Paired devices");
        menu.Items.Add(devices);
        devices.DropDownOpening += (_, _) =>
        {
            while (devices.DropDownItems.Count > 0) devices.DropDownItems[0].Dispose();
            foreach (var device in store.Devices)
            {
                var item = new ToolStripMenuItem("Revoke device");
                var deviceMenu = new ToolStripMenuItem { Text = device.Name.Replace("&", "&&") };
                devices.DropDownItems.Add(deviceMenu);
                deviceMenu.DropDownItems.Add(item);
                item.Click += (_, _) =>
                {
                    if (MessageBox.Show($"Revoke \"{device.Name}\"?", "QuickDeck", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    try { store.Revoke(device.Id); server.Disconnect(device.Id); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    { MessageBox.Show("The device list could not be saved.", "QuickDeck"); }
                };
            }
            if (devices.DropDownItems.Count == 0) devices.DropDownItems.Add("No paired devices").Enabled = false;
        };
        menu.Items.Add("OBS WebSocket password", null, (_, _) => ConfigureObs(obs));
        menu.Items.Add("Exit", null, (_, _) => Exit());

        using var multicast = new MulticastService();
        using var discovery = new ServiceDiscovery(multicast);
        try
        {
            discovery.Advertise(new ServiceProfile(Environment.MachineName, "_pcdeck._tcp", DeckServer.Port));
            multicast.Start();
        }
        catch (Exception error) when (error is SocketException or InvalidOperationException)
        {
            tray.Text = "QuickDeck (manual pairing)";
        }

        using var focusWatcher = new System.Windows.Forms.Timer { Interval = 400 };
        string? lastProcess = null;
        focusWatcher.Tick += (_, _) =>
        {
            string? process = ActionEngine.ForegroundProcess();
            if (process is null || string.Equals(process, lastProcess, StringComparison.OrdinalIgnoreCase)) return;
            lastProcess = process;
            try
            {
                if (store.FollowProcess(process) is { } layout) server.PublishProfile(layout);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        };
        focusWatcher.Start();
        using var volumeWatcher = new System.Windows.Forms.Timer { Interval = 1_300 };
        volumeWatcher.Tick += async (_, _) =>
        {
            server.ReleaseIdlePointers();
            await server.RefreshLiveVolume();
            await server.RefreshClipboard();
        };
        volumeWatcher.Start();
        using var inputFocusWatcher = new System.Windows.Forms.Timer { Interval = 250 };
        inputFocusWatcher.Tick += async (_, _) => await server.RefreshInputFocus();
        inputFocusWatcher.Start();
        var activation = ThreadPool.RegisterWaitForSingleObject(activate, (_, _) =>
        {
            try { dispatch.BeginInvoke(() => { if (!exiting) OpenManager(); }); }
            catch (InvalidOperationException) { }
        }, null, Timeout.Infinite, executeOnlyOnce: false);
        try
        {
            if (signIn) dispatch.BeginInvoke(() => RunRoutines("signin"));
            else OpenManager();
            Application.Run();
        }
        finally
        {
            routineStop.Cancel();
            activation.Unregister(null);
            pairingWindow?.Dispose();
            tray.Visible = false;
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            app.StopAsync(stop.Token).GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void ConfigureObs(ObsModule obs)
    {
        using var dialog = new Form
        {
            Text = "OBS WebSocket password", StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new Size(390, 141), FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false
        };
        using var help = new Label
        {
            Text = "Enable the OBS WebSocket server on port 4455. Leave this empty to clear a saved password.",
            Bounds = new Rectangle(15, 13, 360, 44)
        };
        using var password = new TextBox
        {
            UseSystemPasswordChar = true, MaxLength = 256, Bounds = new Rectangle(15, 60, 360, 26)
        };
        using var save = new Button { Text = "Save", DialogResult = DialogResult.OK, Bounds = new Rectangle(280, 100, 95, 30) };
        dialog.Controls.AddRange([help, password, save]);
        dialog.AcceptButton = save;
        if (dialog.ShowDialog() == DialogResult.OK)
        {
            try { obs.SetPassword(password.Text); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
            { MessageBox.Show("Could not save OBS settings.", "QuickDeck"); }
        }
    }

    private static bool Approve(string title, string body)
    {
        using var dialog = new Form
        {
            Text = title, StartPosition = FormStartPosition.CenterScreen, TopMost = true,
            ClientSize = new Size(485, 250), MinimizeBox = false, MaximizeBox = false
        };
        using var message = new TextBox
        {
            Text = body.Replace("\n", "\r\n"), ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
            Bounds = new Rectangle(16, 16, 452, 175), TabStop = false, BorderStyle = BorderStyle.None,
            BackColor = SystemColors.Control
        };
        using var deny = new Button { Text = "Deny", DialogResult = DialogResult.No, Bounds = new Rectangle(270, 205, 95, 30) };
        using var allow = new Button { Text = "Allow", DialogResult = DialogResult.Yes, Bounds = new Rectangle(373, 205, 95, 30) };
        using var timer = new System.Windows.Forms.Timer { Interval = 115_000 };
        timer.Tick += (_, _) => dialog.Close();
        dialog.Controls.AddRange([message, deny, allow]);
        dialog.CancelButton = deny;
        dialog.AcceptButton = deny;
        dialog.ActiveControl = deny;
        timer.Start();
        return dialog.ShowDialog() == DialogResult.Yes;
    }

    private static X509Certificate2 Certificate(string directory)
    {
        string file = Path.Combine(directory, "receiver.dpapi");
        if (File.Exists(file))
        {
            byte[] pfx = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
            try { return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet); }
            finally { CryptographicOperations.ZeroMemory(pfx); }
        }
        using var rsa = RSA.Create(3072);
        var request = new CertificateRequest("CN=PC Deck", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        string temp = file + ".tmp";
        byte[] exported = certificate.Export(X509ContentType.Pfx);
        try
        {
            File.WriteAllBytes(temp, ProtectedData.Protect(exported, null, DataProtectionScope.CurrentUser));
            File.Move(temp, file);
            return X509CertificateLoader.LoadPkcs12(exported, null, X509KeyStorageFlags.UserKeySet);
        }
        finally { CryptographicOperations.ZeroMemory(exported); }
    }

    private static Form? ShowPairing(Pairing pairing, string fingerprint, bool usb)
    {
        string[] addresses = usb ? ["127.0.0.1"] : NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up &&
                adapter.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .Select(adapter => adapter.GetIPProperties())
            .OrderByDescending(properties => properties.GatewayAddresses.Any(gateway =>
                gateway.Address.AddressFamily == AddressFamily.InterNetwork && !gateway.Address.Equals(IPAddress.Any)))
            .SelectMany(properties => properties.UnicastAddresses)
            .Select(entry => entry.Address)
            .Where(ip => ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
            .Select(ip => ip.ToString()).Distinct().Take(8).ToArray();
        if (addresses.Length == 0)
        {
            MessageBox.Show("Connect this PC to your private network first.", "QuickDeck");
            return null;
        }

        var (code, expires) = pairing.Open();
        var window = new Form
        {
            Text = usb ? "Pair QuickDeck over USB" : "Pair QuickDeck over Wi-Fi", StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new Size(380, 448), FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false
        };
        var instructions = new Label
        {
            Bounds = new Rectangle(24, 15, 332, 42),
            Text = usb ? "Keep the USB cable plugged in. Scan this code, then approve the request on this PC."
                : "Connect the phone to the same network, scan this code, and approve the request on this PC."
        };
        var hosts = new ComboBox { Bounds = new Rectangle(24, 62, 332, 30), DropDownStyle = ComboBoxStyle.DropDownList };
        hosts.Items.AddRange(addresses);
        hosts.Enabled = !usb && addresses.Length > 1;
        var picture = new PictureBox { Bounds = new Rectangle(45, 98, 290, 290), SizeMode = PictureBoxSizeMode.CenterImage };
        var copy = new Button { Bounds = new Rectangle(24, 398, 180, 34), Text = "Copy pairing details" };
        var status = new Label { Bounds = new Rectangle(215, 405, 145, 23), Text = "Expires in 2 minutes" };
        string details = "";
        hosts.SelectedIndexChanged += (_, _) =>
        {
            details = JsonSerializer.Serialize(new { host = hosts.SelectedItem, port = DeckServer.Port, fingerprint, code,
                name = Environment.MachineName, usb,
                fallbackHosts = usb ? [] : addresses.Where(host => host != hosts.SelectedItem as string).ToArray()
            }, DeckStore.Json);
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(details, QRCodeGenerator.ECCLevel.M);
            using var qr = new PngByteQRCode(data);
            var png = qr.GetGraphic(Math.Max(1, 280 / (data.ModuleMatrix.Count + 8)));
            using var bytes = new MemoryStream(png);
            using var source = new Bitmap(bytes);
            var old = picture.Image;
            picture.Image = new Bitmap(source);
            old?.Dispose();
        };
        hosts.SelectedIndex = 0;
        copy.Click += (_, _) => { Clipboard.SetText(details); status.Text = "Details copied"; };
        window.Controls.AddRange([instructions, hosts, picture, copy, status]);
        var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (_, _) =>
        {
            var remaining = expires - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero) window.Close();
            else status.Text = $"Expires in {Math.Ceiling(remaining.TotalSeconds)}s";
        };
        window.Disposed += (_, _) =>
        {
            timer.Dispose();
            pairing.Close(code);
            picture.Image?.Dispose();
        };
        timer.Start();
        window.Show();
        return window;
    }
}
