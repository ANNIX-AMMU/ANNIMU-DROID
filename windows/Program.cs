// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Drawing;
using System.Windows.Forms;

internal static class Program
{
    internal static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ANNIMU-DROID", "VM");
    internal static readonly string Disk = Path.Combine(Home, "android.qcow2");
    internal static readonly string SettingsFile = Path.Combine(Home, "settings.json");
    internal sealed class Settings
    {
        public string Qemu { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "qemu", "qemu-system-x86_64.exe");
        public string Iso { get; set; } = "";
        public int Memory { get; set; } = 4096;
        public int Cores { get; set; } = 2;
        public bool Hardware { get; set; } = true;
        public int DiskGB { get; set; } = 32;
        public string Display { get; set; } = "sdl";
        public bool OptimizeDisk { get; set; } = true;
        public bool VirtioDisk { get; set; }
        public bool VirtioNetwork { get; set; }
        public bool VirtioGraphics { get; set; }
        public bool Sound { get; set; } = true;
        public int TranslationCacheMB { get; set; } = 128;
    }
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--self-test"))
        {
            try { SelfTest(); return 0; }
            catch (Exception e) { File.WriteAllText("self-test-error.txt", e.ToString()); return 1; }
        }
        ApplicationConfiguration.Initialize();
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) || RuntimeInformation.OSArchitecture != Architecture.X64)
        {
            MessageBox.Show("Windows 10 version 2004+ or Windows 11 on an Intel/AMD x64 PC is required.", "ANNIMU-DROID"); return 1;
        }
        using var singleton = new Mutex(true, @"Local\ANNIMU-DROID-VM-Launcher", out bool created);
        if (!created) { MessageBox.Show("ANNIMU-DROID is already open."); return 1; }
        Directory.CreateDirectory(Home);
        Application.Run(new Launcher());
        return 0;
    }
    internal static Settings Load()
    {
        if (!File.Exists(SettingsFile)) return new();
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsFile)) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException) { MessageBox.Show("Saved settings could not be loaded. Your VM disk is unchanged.\n" + e.Message); return new(); }
    }
    internal static void Save(Settings s)
    {
        File.WriteAllText(SettingsFile + ".tmp", JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(SettingsFile + ".tmp", SettingsFile, true);
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    internal static int HostMemoryMB()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? (int)Math.Min(status.TotalPhysical / (1024 * 1024), int.MaxValue) : 8192;
    }
    internal static (int Memory, int Cores, int Cache) Profile(string name, int hostMB, int processors)
    {
        int budget = Math.Clamp((hostMB / 2 / 512) * 512, 2048, 16384);
        int spareCores = Math.Clamp(processors - 1, 1, 8);
        return name switch
        {
            "Low memory" => (2048, Math.Min(2, spareCores), 64),
            "Performance" => (Math.Min(8192, budget), spareCores, 256),
            _ => (Math.Min(4096, budget), Math.Min(4, Math.Max(1, processors / 2)), 128)
        };
    }
    internal static string FindQemu(string saved)
    {
        var candidates = new List<string> { saved, Path.Combine(AppContext.BaseDirectory, "qemu", "qemu-system-x86_64.exe"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "qemu", "qemu-system-x86_64.exe") };
        candidates.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Select(x => Path.Combine(x.Trim('"'), "qemu-system-x86_64.exe")));
        return candidates.FirstOrDefault(File.Exists) ?? saved;
    }
    internal static void ValidateImage(string path, bool iso)
    {
        using var file = File.OpenRead(path);
        if (iso)
        {
            if (file.Length < 32774) throw new IOException("The ISO file is incomplete or is not an ISO9660 Android installation image.");
            file.Position = 32769;
            byte[] magic = new byte[5]; file.ReadExactly(magic);
            if (System.Text.Encoding.ASCII.GetString(magic) != "CD001") throw new IOException("Choose an extracted Android x64 .iso file, not a ZIP or a download page.");
        }
        else
        {
            byte[] magic = new byte[4]; file.ReadExactly(magic);
            if (!magic.SequenceEqual(new byte[] { 0x51, 0x46, 0x49, 0xfb })) throw new IOException("The VM disk is not a valid qcow2 file. Restore your backup or move the damaged file aside before creating a new disk.");
        }
    }
    internal static async Task<string> Capture(string exe, params string[] args)
    {
        using var process = new Process { StartInfo = ProcessInfo(exe, args) };
        process.Start();
        Task<string> output = process.StandardOutput.ReadToEndAsync(), error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); throw new IOException("QEMU did not respond within 15 seconds."); }
        string text = (await output) + (await error);
        if (process.ExitCode != 0) throw new IOException("QEMU failed its capability check: " + text);
        return text;
    }
    // Commas are QEMU option separators, even when Windows argument quoting is correct.
    internal static string DrivePath(string path) => path.Replace(",", ",,");
    internal static string[] Arguments(Settings s, string disk, bool installer)
    {
        if (s.Display is not ("sdl" or "gtk")) throw new ArgumentException("Unsupported QEMU display backend.");
        if (s.TranslationCacheMB is < 32 or > 512) throw new ArgumentException("TCG cache must be 32–512 MB.");
        if (s.Memory is < 2048 or > 16384 || s.Cores is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(s));
        var result = new List<string> {
            "-name", "ANNIMU-DROID", "-machine", "pc", "-accel", s.Hardware ? "whpx" : "tcg,thread=multi,tb-size=" + s.TranslationCacheMB,
            "-m", s.Memory.ToString(System.Globalization.CultureInfo.InvariantCulture), "-smp", "cpus=" + s.Cores + ",sockets=1,cores=" + s.Cores + ",threads=1",
            "-drive", "file=" + DrivePath(disk) + (s.VirtioDisk ? ",if=virtio" : ",if=ide") + ",format=qcow2" + (s.OptimizeDisk ? ",cache=writeback,discard=unmap,detect-zeroes=unmap" : ""),
            "-qmp", "stdio", "-vga", s.VirtioGraphics ? "virtio" : "std", "-display", s.Display + ",gl=off", "-nic", s.VirtioNetwork ? "user,model=virtio-net-pci" : "user,model=e1000",
            "-usb", "-device", "usb-tablet",
            "-boot", installer ? "order=d,menu=on" : "order=c,menu=on"
        };
        if (s.Sound) result.AddRange(new[] { "-audiodev", "dsound,id=audio0", "-device", "intel-hda", "-device", "hda-duplex,audiodev=audio0" });
        if (installer) { if (string.IsNullOrWhiteSpace(s.Iso)) throw new ArgumentException("Choose an Android x64 ISO first."); result.AddRange(new[] { "-cdrom", s.Iso }); }
        return result.ToArray();
    }
    internal static ProcessStartInfo ProcessInfo(string file, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, RedirectStandardInput = true, WorkingDirectory = Path.GetDirectoryName(file)! };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        return info;
    }
    static void SelfTest()
    {
        var s = new Settings { Iso = @"C:\Test User\Android install.iso" };
        var normal = Arguments(s, @"C:\Test User\disk,1.qcow2", false);
        var install = Arguments(s, @"C:\Test User\disk,1.qcow2", true);
        if (normal.Contains("-cdrom") || !install.Contains(s.Iso)) throw new Exception("ISO boot selection failed");
        if (!normal.Any(x => x.StartsWith(@"file=C:\Test User\disk,,1.qcow2,if=ide,format=qcow2", StringComparison.Ordinal))) throw new Exception("Disk path escaping failed");
        if (!normal.Contains("whpx")) throw new Exception("WHPX acceleration missing");
        s.Hardware = false;
        if (!Arguments(s, "disk.qcow2", false).Contains("tcg,thread=multi,tb-size=128")) throw new Exception("Software mode missing");
        if (normal.Any(x => x.Contains("wsl", StringComparison.OrdinalIgnoreCase))) throw new Exception("Unexpected WSL dependency");
        var p = ProcessInfo(@"C:\Program Files\qemu\qemu-system-x86_64.exe", install);
        if (p.UseShellExecute || p.ArgumentList.Count != install.Length) throw new Exception("Unsafe argument handling");
        using var icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("Annimu.Icon") ?? throw new Exception("Project icon missing");
        using var image = Image.FromStream(icon);
        if (image.Width < 32) throw new Exception("Invalid icon");
        if (!File.Exists(Environment.ProcessPath!)) throw new Exception("Executable missing");
        if (!normal.Contains("-qmp") || !normal.Contains("stdio")) throw new Exception("QMP shutdown channel missing");
        s.Display = "gtk";
        if (!Arguments(s, "disk.qcow2", false).Contains("gtk,gl=off")) throw new Exception("GTK fallback missing");
        string sample = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".img");
        try
        {
            File.WriteAllBytes(sample, new byte[] { 0x51, 0x46, 0x49, 0xfb }); ValidateImage(sample, false);
            var isoBytes = new byte[40000]; System.Text.Encoding.ASCII.GetBytes("CD001").CopyTo(isoBytes, 32769);
            File.WriteAllBytes(sample, isoBytes); ValidateImage(sample, true);
            File.WriteAllText(sample, "<html>not an Android image</html>");
            bool rejected = false;
            try { ValidateImage(sample, true); } catch (IOException) { rejected = true; }
            if (!rejected) throw new Exception("Invalid ISO accepted");
        }
        finally { File.Delete(sample); }
        foreach (var host in new[] { (4096, 1), (8192, 8), (65536, 32) })
        foreach (var profile in new[] { "Low memory", "Balanced", "Performance" })
        {
            var values = Profile(profile, host.Item1, host.Item2);
            if (values.Memory > host.Item1 / 2 || values.Cores > Math.Max(1, host.Item2 - 1) || values.Memory < 2048) throw new Exception("Resource preset exceeds host budget");
        }
        s.VirtioDisk = true; s.VirtioNetwork = true; s.VirtioGraphics = true; s.Sound = false;
        var optimized = Arguments(s, "guest.qcow2", false);
        if (!optimized.Any(x => x.Contains("if=virtio,format=qcow2,cache=writeback,discard=unmap,detect-zeroes=unmap")) || !optimized.Contains("user,model=virtio-net-pci") || !optimized.Contains("virtio") || optimized.Contains("-audiodev")) throw new Exception("Optional device optimization configuration failed");
        if (optimized.Any(x => x.Contains("cache=unsafe"))) throw new Exception("Unsafe disk cache configured");
        File.WriteAllText("self-test-passed.txt", "VM argument handling, install/boot selection, acceleration options and embedded icon passed.");
    }
}

internal sealed class Launcher : Form
{
    readonly Program.Settings settings = Program.Load();
    readonly TextBox qemu = new() { Width = 620 };
    readonly TextBox iso = new() { Width = 620 };
    readonly NumericUpDown memory = new() { Minimum = 2048, Maximum = 16384, Increment = 512, Width = 100 };
    readonly NumericUpDown cores = new() { Minimum = 1, Maximum = 8, Width = 60 };
    readonly CheckBox hardware = new() { Text = "Hardware acceleration (Windows Hypervisor Platform)", AutoSize = true };
    readonly TextBox log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, WordWrap = false };
    readonly NumericUpDown diskSize = new() { Minimum = 8, Maximum = 256, Increment = 8, Width = 80 };
    readonly Label state = new() { Text = "Stopped", AutoSize = true };
    volatile bool qmpReady;
    Process? vm;
    readonly FileStream? diskLock;
    bool busy;
    readonly ComboBox profiles = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    readonly CheckBox optimizeDisk = new() { Text = "Sparse disk / TRIM", AutoSize = true };
    readonly CheckBox virtioDisk = new() { Text = "VirtIO disk", AutoSize = true };
    readonly CheckBox virtioNetwork = new() { Text = "VirtIO network", AutoSize = true };
    readonly CheckBox virtioGraphics = new() { Text = "VirtIO 2D graphics", AutoSize = true };
    readonly CheckBox sound = new() { Text = "Sound", AutoSize = true };

    internal Launcher()
    {
        Text = "ANNIMU-DROID — Android Virtual Machine (experimental)";
        Width = 940; Height = 750; MinimumSize = new Size(880, 650); StartPosition = FormStartPosition.CenterScreen;
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        var panel = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 475, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14), AutoScroll = true };
        var header = new FlowLayoutPanel { AutoSize = true };
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Annimu.Icon")!;
        using var original = Image.FromStream(stream);
        header.Controls.Add(new PictureBox { Image = new Bitmap(original), Size = new Size(64, 64), SizeMode = PictureBoxSizeMode.Zoom });
        header.Controls.Add(new Label { Text = "ANNIMU-DROID\nCommunity fork · Windows x64 VM preview", AutoSize = true, Font = new Font(Font.FontFamily, 14), Padding = new Padding(8) });
        panel.Controls.Add(header);
        panel.Controls.Add(new Label { Text = "Runs an Android x64 guest using QEMU. Linux Waydroid builds remain available separately.", AutoSize = true });
        panel.Controls.Add(Row("QEMU:", qemu, Button("Browse…", () => Browse(qemu, "qemu-system-x86_64.exe|qemu-system-x86_64.exe"))));
        panel.Controls.Add(Row("Android ISO:", iso, Button("Browse…", () => Browse(iso, "Android installation image (*.iso)|*.iso"))));
        qemu.Text = Program.FindQemu(settings.Qemu); iso.Text = settings.Iso;
        diskSize.Value = Math.Clamp(settings.DiskGB, 8, 256);
        memory.Value = Math.Clamp(settings.Memory, 2048, 16384); cores.Value = Math.Clamp(settings.Cores, 1, 8); hardware.Checked = settings.Hardware;
        panel.Controls.Add(Row("RAM (MB):", memory, new Label { Text = "CPU cores:", AutoSize = true }, cores));
        panel.Controls.Add(Row("Disk (GB):", diskSize, new Label { Text = "New disks only", AutoSize = true }, state));
        panel.Controls.Add(hardware);
        profiles.Items.AddRange(new object[] { "Balanced", "Low memory", "Performance" }); profiles.SelectedIndex = 0;
        panel.Controls.Add(Row("Preset:", profiles, Button("Apply preset", ApplyProfile)));
        optimizeDisk.Checked = settings.OptimizeDisk; virtioDisk.Checked = settings.VirtioDisk; virtioNetwork.Checked = settings.VirtioNetwork; virtioGraphics.Checked = settings.VirtioGraphics; sound.Checked = settings.Sound;
        panel.Controls.Add(Row("Devices:", optimizeDisk, virtioDisk, virtioNetwork, virtioGraphics, sound));
        panel.Controls.Add(new Label { Text = "VirtIO needs Android guest drivers. Keep device choices consistent with the installed guest.", AutoSize = true });
        panel.Controls.Add(Row("", Button("Get QEMU", () => Open("https://www.qemu.org/download/#windows")), Button("Get Android ISO", () => Open("https://www.android-x86.org/download.html")), Button("Enable acceleration…", EnableAcceleration)));
        panel.Controls.Add(Row("", Button("Create disk", async () => await CreateDisk()), Button("Install / Live ISO", async () => await StartVm(true)), Button("Start Android", async () => await StartVm(false)), Button("Shut down", RequestShutdown), Button("Force stop…", StopVm)));
        panel.Controls.Add(Row("", Button("Diagnostics", async () => await Diagnostics()), Button("Open VM folder", () => Open(Program.Home)), Button("Install shortcut", InstallShortcut), Button("Setup guide", () => Open("https://github.com/ANNIX-AMMU/ANNIMU-DROID/blob/main/windows/README.md"))));
        panel.Controls.Add(new Label { Text = "Guest installation is manual. Shut down Android from its power menu to save data safely.", AutoSize = true });
        Controls.Add(log); Controls.Add(panel);
        FormClosing += Closing;
        Append("Choose your installed QEMU executable and a compatible bootable Android x64 ISO.\r\nCreate disk → Install / Live ISO → install Android to the virtual disk → power off → Start Android.\r\nNo Android image or QEMU binaries are bundled.\r\nVM storage: " + Program.Home);
        // Hold a launcher lock in the user VM directory; QEMU also locks the disk while running.
        try { diskLock = new FileStream(Path.Combine(Program.Home, "launcher.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new IOException("Another launcher is using this VM directory."); }
    }
    static FlowLayoutPanel Row(string label, params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        if (label != "") row.Controls.Add(new Label { Text = label, Width = 95, Padding = new Padding(0, 6, 0, 0) });
        row.Controls.AddRange(controls); return row;
    }
    Button Button(string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true, Height = 30 };
        button.Click += (_, _) => { try { action(); } catch (Exception e) { Error(e); } };
        return button;
    }
    void Error(Exception e) { Append(e.ToString()); MessageBox.Show(this, e.Message, "ANNIMU-DROID", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    void Append(string text)
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired) { try { BeginInvoke((Action)(() => Append(text))); } catch (InvalidOperationException) { } return; }
        log.AppendText(text + Environment.NewLine);
        try { File.AppendAllText(Path.Combine(Program.Home, "vm.log"), DateTimeOffset.Now.ToString("O") + " " + text + Environment.NewLine); } catch (IOException) { }
    }
    static void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    void Browse(TextBox box, string filter)
    {
        using var dialog = new OpenFileDialog { Filter = filter, CheckFileExists = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) box.Text = dialog.FileName;
    }
    void Save()
    {
        settings.Qemu = qemu.Text.Trim(); settings.Iso = iso.Text.Trim(); settings.Memory = (int)memory.Value; settings.Cores = (int)cores.Value; settings.Hardware = hardware.Checked; settings.DiskGB = (int)diskSize.Value;
        settings.OptimizeDisk = optimizeDisk.Checked; settings.VirtioDisk = virtioDisk.Checked; settings.VirtioNetwork = virtioNetwork.Checked; settings.VirtioGraphics = virtioGraphics.Checked; settings.Sound = sound.Checked;
        Program.Save(settings);
    }
    void ApplyProfile()
    {
        if (busy || vm is { HasExited: false }) throw new IOException("Stop the VM before applying a resource preset.");
        var values = Program.Profile(profiles.SelectedItem?.ToString() ?? "Balanced", Program.HostMemoryMB(), Environment.ProcessorCount);
        memory.Value = values.Memory; cores.Value = values.Cores; settings.TranslationCacheMB = values.Cache;
        Save(); Append("Applied " + profiles.SelectedItem + ": " + values.Memory + " MB RAM, " + values.Cores + " cores, " + values.Cache + " MB software translation cache. Takes effect on next launch.");
    }
    void CheckQemu()
    {
        Save();
        if (!File.Exists(settings.Qemu) || !Path.GetFileName(settings.Qemu).Equals("qemu-system-x86_64.exe", StringComparison.OrdinalIgnoreCase)) throw new IOException("Install QEMU for Windows x64, then browse to qemu-system-x86_64.exe.");
    }
    async Task CreateDisk()
    {
        if (busy || vm is { HasExited: false }) { Error(new IOException("Stop the VM before creating storage.")); return; }
        try
        {
            CheckQemu();
            if (File.Exists(Program.Disk)) throw new IOException("The VM disk already exists and will be preserved.");
            string imageTool = Path.Combine(Path.GetDirectoryName(settings.Qemu)!, "qemu-img.exe");
            if (!File.Exists(imageTool)) throw new IOException("qemu-img.exe is missing beside QEMU. Install the complete Windows QEMU distribution.");
            busy = true; state.Text = "Creating disk…";
            string pending = Path.Combine(Program.Home, "creating-" + Guid.NewGuid() + ".qcow2");
            try
            {
                using var p = new Process { StartInfo = Program.ProcessInfo(imageTool, new[] { "create", "-f", "qcow2", pending, settings.DiskGB + "G" }) };
                p.Start();
                Task<string> stdout = p.StandardOutput.ReadToEndAsync(), stderr = p.StandardError.ReadToEndAsync();
                await p.WaitForExitAsync(); Append(await stdout); Append(await stderr);
                if (p.ExitCode != 0) throw new IOException("QEMU could not create the virtual disk. Check the log.");
                Program.ValidateImage(pending, false);
                File.Move(pending, Program.Disk, false);
                Append("Created a sparse " + settings.DiskGB + " GB virtual disk. Existing guest disks are never overwritten.");
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }
        catch (Exception e) { Error(e); }
        finally { busy = false; state.Text = "Stopped"; }
    }
    async Task StartVm(bool installer)
    {
        if (busy || vm is { HasExited: false }) { Error(new IOException("The VM is already running or storage is busy.")); return; }
        busy = true; state.Text = "Checking runtime…";
        try
        {
        CheckQemu();
        if (!File.Exists(Program.Disk)) throw new IOException("Create the virtual disk first.");
        if (installer && !File.Exists(settings.Iso)) throw new IOException("Choose an Android x64 ISO first.");
        Program.ValidateImage(Program.Disk, false);
        if (installer) Program.ValidateImage(settings.Iso, true);
        string displays = await Program.Capture(settings.Qemu, "-display", "help");
        settings.Display = displays.Split('\n').Any(x => x.Trim().Split(' ')[0] == "sdl") ? "sdl" : displays.Split('\n').Any(x => x.Trim().Split(' ')[0] == "gtk") ? "gtk" : throw new IOException("This QEMU build has no SDL or GTK desktop display. Install the full Windows QEMU package.");
        if (settings.VirtioDisk || settings.VirtioNetwork || settings.VirtioGraphics)
        {
            string devices = await Program.Capture(settings.Qemu, "-device", "help");
            foreach (string device in new[] { settings.VirtioDisk ? "virtio-blk-pci" : "", settings.VirtioNetwork ? "virtio-net-pci" : "", settings.VirtioGraphics ? "virtio-vga" : "" })
                if (device != "" && !devices.Contains(device, StringComparison.Ordinal)) throw new IOException("This QEMU build lacks " + device + ". Disable the corresponding VirtIO option.");
        }
        Append("Launch resources: " + settings.Memory + " MB, " + settings.Cores + " cores; " + (settings.Hardware ? "WHPX" : "TCG cache " + settings.TranslationCacheMB + " MB") + ".");
        qmpReady = false;
        vm?.Dispose();
        vm = new Process { StartInfo = Program.ProcessInfo(settings.Qemu, Program.Arguments(settings, Program.Disk, installer)), EnableRaisingEvents = true };
        vm.OutputDataReceived += (sender, e) =>
        {
            if (e.Data is null) return;
            try
            {
                using var message = JsonDocument.Parse(e.Data);
                if (message.RootElement.TryGetProperty("QMP", out _))
                {
                    ((Process)sender!).StandardInput.WriteLine("{\"execute\":\"qmp_capabilities\",\"id\":\"annimu-capabilities\"}");
                    ((Process)sender!).StandardInput.Flush();
                }
                else if (message.RootElement.TryGetProperty("id", out var id) && id.GetString() == "annimu-capabilities" && message.RootElement.TryGetProperty("return", out _))
                {
                    qmpReady = true;
                }
            }
            catch (Exception error) when (error is JsonException or IOException or InvalidOperationException) { }
            Append(e.Data);
        };
        vm.ErrorDataReceived += (_, e) => { if (e.Data is not null) Append(e.Data); };
        vm.Exited += (sender, _) => { var process = (Process)sender!;
            int code;
            try { code = process.ExitCode; } catch (InvalidOperationException) { return; }
            qmpReady = false;
            if (!IsDisposed && IsHandleCreated)
            {
                try { BeginInvoke((Action)(() => state.Text = "Stopped")); } catch (InvalidOperationException) { }
            }
            Append("VM exited with code " + code + ". If acceleration failed, enable HypervisorPlatform and restart Windows, or try software mode."); };
        vm.Start(); vm.BeginOutputReadLine(); vm.BeginErrorReadLine(); state.Text = "Running"; Append(installer ? "Starting Android ISO installer/live environment…" : "Starting installed Android from its virtual disk…");
        }
        catch (Exception e) { state.Text = "Start failed"; Error(e); }
        finally { busy = false; }
    }
    void RequestShutdown()
    {
        if (vm is not { HasExited: false }) { Append("The VM is stopped."); return; }
        if (!qmpReady) throw new IOException("The VM control channel is not ready. Wait briefly and try again.");
        vm.StandardInput.WriteLine("{\"execute\":\"system_powerdown\"}"); vm.StandardInput.Flush();
        Append("Requested guest power-down. Android may show its power menu; wait for shutdown before closing the launcher.");
    }
    async Task Diagnostics()
    {
        try
        {
            CheckQemu();
            Append("Windows: " + Environment.OSVersion.VersionString + "; CPU: " + RuntimeInformation.OSArchitecture + "; logical processors: " + Environment.ProcessorCount + "; physical RAM: " + Program.HostMemoryMB() + " MB");
            Append(await Program.Capture(settings.Qemu, "--version"));
            Append(await Program.Capture(settings.Qemu, "-accel", "help"));
            Append(await Program.Capture(settings.Qemu, "-display", "help"));
            Append("Diagnostics describe compiled capabilities; they do not prove WHPX is enabled or Android can boot.");
        }
        catch (Exception e) { Error(e); }
    }
    void StopVm()
    {
        if (vm is not { HasExited: false }) return;
        if (MessageBox.Show(this, "Use Android's power menu for a clean shutdown. Force-stop the VM now? Unsaved guest data may be lost.", "Stop VM", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) { vm.Kill(true); vm.WaitForExit(); }
    }
    void EnableAcceleration()
    {
        if (MessageBox.Show(this, "Enable Windows Hypervisor Platform? This changes a Windows optional feature, requests administrator access and may require a restart. WSL is not installed.", "Enable virtualization", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        Process.Start(new ProcessStartInfo("dism.exe", "/online /Enable-Feature /FeatureName:HypervisorPlatform /All /NoRestart") { UseShellExecute = true, Verb = "runas" });
        Append("Complete the Windows feature installation and restart Windows before using hardware acceleration.");
    }
    void InstallShortcut()
    {
        // Keep the binary next to its own installed copy, independent of the guest disk.
        string target = Path.Combine(Program.Home, "ANNIMU-DROID-Windows-x64.exe");
        if (!Path.GetFullPath(Environment.ProcessPath!).Equals(target, StringComparison.OrdinalIgnoreCase)) File.Copy(Environment.ProcessPath!, target, true);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic shortcut = shell.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "ANNIMU-DROID.lnk"));
        shortcut.TargetPath = target; shortcut.WorkingDirectory = Program.Home; shortcut.IconLocation = target + ",0"; shortcut.Save();
        Append("Installed ANNIMU-DROID in the Start Menu with the project icon.");
    }
    void Closing(object? sender, FormClosingEventArgs e)
    {
        if (busy) { e.Cancel = true; return; }
        if (vm is { HasExited: false }) { StopVm(); if (!vm.HasExited) { e.Cancel = true; return; } }
        Save(); diskLock?.Dispose(); vm?.Dispose();
    }
}
