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
    // Commas are QEMU option separators, even when Windows argument quoting is correct.
    internal static string DrivePath(string path) => path.Replace(",", ",,");
    internal static string[] Arguments(Settings s, string disk, bool installer)
    {
        if (s.Memory is < 2048 or > 16384 || s.Cores is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(s));
        var result = new List<string> {
            "-name", "ANNIMU-DROID", "-machine", "pc", "-accel", s.Hardware ? "whpx" : "tcg,thread=multi",
            "-m", s.Memory.ToString(System.Globalization.CultureInfo.InvariantCulture), "-smp", s.Cores.ToString(),
            "-drive", "file=" + DrivePath(disk) + ",if=ide,format=qcow2",
            "-vga", "std", "-display", "sdl,gl=off", "-nic", "user,model=e1000",
            "-usb", "-device", "usb-tablet", "-audiodev", "dsound,id=audio0", "-device", "intel-hda", "-device", "hda-duplex,audiodev=audio0",
            "-boot", installer ? "order=d,menu=on" : "order=c,menu=on"
        };
        if (installer) { if (string.IsNullOrWhiteSpace(s.Iso)) throw new ArgumentException("Choose an Android x64 ISO first."); result.AddRange(new[] { "-cdrom", s.Iso }); }
        return result.ToArray();
    }
    internal static ProcessStartInfo ProcessInfo(string file, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = Path.GetDirectoryName(file)! };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        return info;
    }
    static void SelfTest()
    {
        var s = new Settings { Iso = @"C:\Test User\Android install.iso" };
        var normal = Arguments(s, @"C:\Test User\disk,1.qcow2", false);
        var install = Arguments(s, @"C:\Test User\disk,1.qcow2", true);
        if (normal.Contains("-cdrom") || !install.Contains(s.Iso)) throw new Exception("ISO boot selection failed");
        if (!normal.Contains(@"file=C:\Test User\disk,,1.qcow2,if=ide,format=qcow2")) throw new Exception("Disk path escaping failed");
        if (!normal.Contains("whpx")) throw new Exception("WHPX acceleration missing");
        s.Hardware = false;
        if (!Arguments(s, "disk.qcow2", false).Contains("tcg,thread=multi")) throw new Exception("Software mode missing");
        if (normal.Any(x => x.Contains("wsl", StringComparison.OrdinalIgnoreCase))) throw new Exception("Unexpected WSL dependency");
        var p = ProcessInfo(@"C:\Program Files\qemu\qemu-system-x86_64.exe", install);
        if (p.UseShellExecute || p.ArgumentList.Count != install.Length) throw new Exception("Unsafe argument handling");
        using var icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("Annimu.Icon") ?? throw new Exception("Project icon missing");
        using var image = Image.FromStream(icon);
        if (image.Width < 32) throw new Exception("Invalid icon");
        if (!File.Exists(Environment.ProcessPath!)) throw new Exception("Executable missing");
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
    readonly List<Button> locked = new();
    Process? vm;
    readonly FileStream? diskLock;
    bool busy;

    internal Launcher()
    {
        Text = "ANNIMU-DROID — Android Virtual Machine (experimental)";
        Width = 940; Height = 750; MinimumSize = new Size(880, 650); StartPosition = FormStartPosition.CenterScreen;
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        var panel = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 400, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14), AutoScroll = true };
        var header = new FlowLayoutPanel { AutoSize = true };
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Annimu.Icon")!;
        using var original = Image.FromStream(stream);
        header.Controls.Add(new PictureBox { Image = new Bitmap(original), Size = new Size(64, 64), SizeMode = PictureBoxSizeMode.Zoom });
        header.Controls.Add(new Label { Text = "ANNIMU-DROID\nCommunity fork · Windows x64 VM preview", AutoSize = true, Font = new Font(Font.FontFamily, 14), Padding = new Padding(8) });
        panel.Controls.Add(header);
        panel.Controls.Add(new Label { Text = "Runs an Android x64 guest using QEMU. Linux Waydroid builds remain available separately.", AutoSize = true });
        panel.Controls.Add(Row("QEMU:", qemu, Button("Browse…", () => Browse(qemu, "qemu-system-x86_64.exe|qemu-system-x86_64.exe"))));
        panel.Controls.Add(Row("Android ISO:", iso, Button("Browse…", () => Browse(iso, "Android installation image (*.iso)|*.iso"))));
        qemu.Text = settings.Qemu; iso.Text = settings.Iso;
        memory.Value = Math.Clamp(settings.Memory, 2048, 16384); cores.Value = Math.Clamp(settings.Cores, 1, 8); hardware.Checked = settings.Hardware;
        panel.Controls.Add(Row("RAM (MB):", memory, new Label { Text = "CPU cores:", AutoSize = true }, cores));
        panel.Controls.Add(hardware);
        panel.Controls.Add(Row("", Button("Get QEMU", () => Open("https://www.qemu.org/download/#windows")), Button("Get Android ISO", () => Open("https://www.android-x86.org/download.html")), Button("Enable acceleration…", EnableAcceleration)));
        panel.Controls.Add(Row("", Button("Create 32 GB disk", async () => await CreateDisk()), Button("Install / Live ISO", () => StartVm(true)), Button("Start Android", () => StartVm(false)), Button("Stop VM…", StopVm)));
        panel.Controls.Add(Row("", Button("Open VM folder", () => Open(Program.Home)), Button("Install shortcut", InstallShortcut), Button("Setup guide", () => Open("https://github.com/ANNIX-AMMU/ANNIMU-DROID/blob/main/windows/README.md"))));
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
        locked.Add(button); return button;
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
        settings.Qemu = qemu.Text.Trim(); settings.Iso = iso.Text.Trim(); settings.Memory = (int)memory.Value; settings.Cores = (int)cores.Value; settings.Hardware = hardware.Checked;
        Program.Save(settings);
    }
    void CheckQemu()
    {
        Save();
        if (!File.Exists(settings.Qemu) || !Path.GetFileName(settings.Qemu).Equals("qemu-system-x86_64.exe", StringComparison.OrdinalIgnoreCase)) throw new IOException("Install QEMU for Windows x64, then browse to qemu-system-x86_64.exe.");
    }
    async Task CreateDisk()
    {
        try
        {
            if (busy || vm is { HasExited: false }) throw new IOException("Stop the VM before creating storage.");
            CheckQemu();
            if (File.Exists(Program.Disk)) throw new IOException("The VM disk already exists and will be preserved.");
            string imageTool = Path.Combine(Path.GetDirectoryName(settings.Qemu)!, "qemu-img.exe");
            if (!File.Exists(imageTool)) throw new IOException("qemu-img.exe is missing beside QEMU. Install the complete Windows QEMU distribution.");
            busy = true;
            using var p = new Process { StartInfo = Program.ProcessInfo(imageTool, new[] { "create", "-f", "qcow2", Program.Disk, "32G" }) };
            p.Start();
            Task<string> stdout = p.StandardOutput.ReadToEndAsync(), stderr = p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync(); Append(await stdout); Append(await stderr);
            if (p.ExitCode != 0) throw new IOException("QEMU could not create the virtual disk. Check the log.");
            Append("Created a sparse 32 GB virtual disk. Existing guest disks are never overwritten.");
        }
        catch (Exception e) { Error(e); }
        finally { busy = false; }
    }
    void StartVm(bool installer)
    {
        if (busy || vm is { HasExited: false }) throw new IOException("The virtual machine is already running or storage is busy.");
        CheckQemu();
        if (!File.Exists(Program.Disk)) throw new IOException("Create the virtual disk first.");
        if (installer && !File.Exists(settings.Iso)) throw new IOException("Choose an Android x64 ISO first.");
        vm?.Dispose();
        vm = new Process { StartInfo = Program.ProcessInfo(settings.Qemu, Program.Arguments(settings, Program.Disk, installer)), EnableRaisingEvents = true };
        vm.OutputDataReceived += (_, e) => { if (e.Data is not null) Append(e.Data); };
        vm.ErrorDataReceived += (_, e) => { if (e.Data is not null) Append(e.Data); };
        vm.Exited += (sender, _) => { var process = (Process)sender!; Append("VM exited with code " + process.ExitCode + ". If acceleration failed, enable HypervisorPlatform and restart Windows, or try software mode."); };
        vm.Start(); vm.BeginOutputReadLine(); vm.BeginErrorReadLine(); Append(installer ? "Starting Android ISO installer/live environment…" : "Starting installed Android from its virtual disk…");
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
