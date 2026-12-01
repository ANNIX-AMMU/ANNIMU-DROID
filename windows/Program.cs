// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class Program
{
    const string Distro = "Ubuntu-24.04";
    static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ANNIMU-DROID");
    static readonly string Config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wslconfig");
    static readonly string StatePath = Path.Combine(Home, "kernel-state.json");
    static readonly Assembly AppAssembly = Assembly.GetExecutingAssembly();
    static readonly UTF8Encoding Utf8 = new(false);

    static int Main(string[] args)
    {
        try
        {
            if (args.Contains("--self-test")) return SelfTest();
            Console.Title = "ANNIMU-DROID Windows x64 — experimental";
            Console.WriteLine("ANNIMU-DROID 0.1.0 — experimental Windows x64 / WSL2 preview");
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19044) || RuntimeInformation.OSArchitecture != Architecture.X64)
                throw new InvalidOperationException("Windows 10 build 19044+ or Windows 11 on an x64 PC is required.");
            Directory.CreateDirectory(Home);
            Extract();
            Console.WriteLine("Uses Ubuntu 24.04, WSLg and Android VANILLA. Android boot/graphics are not hardware-tested.");
            Console.WriteLine("First installation needs internet, virtualization, disk space for Android and optionally a kernel build.");
            Console.WriteLine("Log: " + Path.Combine(Home, "launcher.log"));
            while (true)
            {
                Console.WriteLine("\n1 Install WSL/Ubuntu (may require Windows restart)\n2 Open Ubuntu to complete first-run user setup\n3 Install/update ANNIMU-DROID host\n4 Check prerequisites\n5 Build Binder kernel (source build, can take hours)\n6 Activate built Binder kernel\n7 Restart all WSL distributions\n8 Initialize Android (large download)\n9 Launch Android\nS Stop Android session\nL Show Android logs\nR Restore previous WSL kernel configuration\nI Install this launcher and Start Menu shortcut\nQ Quit");
                Console.Write("> ");
                var choice = Console.ReadLine()?.Trim().ToUpperInvariant();
                if (choice is null or "Q") return 0;
                try
                {
                    int code = 0;
                    switch (choice)
                    {
                        case "1":
                            if (Confirm("Install/update the Windows WSL feature and Ubuntu-24.04 using Microsoft's wsl.exe? Windows may request administrator access and a reboot."))
                            {
                                var p = Process.Start(new ProcessStartInfo("wsl.exe") { Arguments = "--install -d Ubuntu-24.04 --no-launch", UseShellExecute = true, Verb = "runas" });
                                p?.WaitForExit();
                                Console.WriteLine("After any required Windows restart, reopen this launcher and select 2.");
                            }
                            break;
                        case "2": code = Wsl(false, Array.Empty<string>()); break;
                        case "3":
                            if (Confirm("Install ANNIMU-DROID and its runtime dependencies in Ubuntu-24.04? This enables systemd, adds the official Waydroid apt repository and replaces any existing Waydroid host package in that distro."))
                                code = Script(true, "setup.sh", LinuxPath(Path.Combine(Home, "waydroid.deb")));
                            if (code == 42) Console.WriteLine("Select 7 to restart WSL, then select 3 again.");
                            break;
                        case "4": code = Script(true, "runtime.sh", "check"); break;
                        case "5":
                            if (Confirm("Download Microsoft's pinned WSL kernel source, install build tools and compile/install kernel modules in Ubuntu-24.04? Allow at least 20 GB of free Linux disk space and several hours. This does not activate the kernel."))
                                code = Script(true, "kernel.sh", LinuxPath(Path.Combine(Home, "kernel")));
                            break;
                        case "6": ActivateKernel(); break;
                        case "7":
                            if (Confirm("Stop ALL running WSL distributions, including Docker/other WSL applications? Save your work first.")) code = Run("wsl.exe", "--shutdown");
                            break;
                        case "8":
                            if (Confirm("Download and initialize Android VANILLA using Waydroid's configured image servers? Existing Android data is retained; software rendering is configured for this preview."))
                                code = Script(true, "runtime.sh", "init");
                            break;
                        case "9":
                            code = Wsl(true, new[] { "systemctl", "start", "waydroid-container" });
                            if (code == 0) code = Script(false, "runtime.sh", "start");
                            break;
                        case "S": code = Script(false, "runtime.sh", "stop"); break;
                        case "L": code = Script(true, "runtime.sh", "logs"); break;
                        case "R": RestoreKernel(); break;
                        case "I": InstallLauncher(); break;
                        default: Console.WriteLine("Choose one of the listed actions."); break;
                    }
                    if (code != 0 && code != 42) Console.WriteLine($"Action failed (exit {code}). Read the output above; check WSL/Ubuntu setup before retrying.");
                }
                catch (Exception e) { Report(e); }
            }
        }
        catch (Exception e) { Report(e); return 1; }
    }

    static bool Confirm(string text)
    {
        Console.WriteLine(text + "\nType YES to continue:");
        return Console.ReadLine() == "YES";
    }
    static void Report(Exception e)
    {
        Console.Error.WriteLine(e.Message);
        try { Directory.CreateDirectory(Home); File.AppendAllText(Path.Combine(Home, "launcher.log"), $"{DateTimeOffset.Now:O} {e}\n"); } catch { }
    }
    static int Run(string file, params string[] args)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var p = Process.Start(info) ?? throw new IOException("Could not start " + file);
        p.WaitForExit();
        return p.ExitCode;
    }
    static int Wsl(bool root, IEnumerable<string> command)
    {
        var args = new List<string> { "-d", Distro };
        if (root) args.AddRange(new[] { "-u", "root" });
        var cmd = command.ToArray();
        if (cmd.Length > 0) { args.Add("--exec"); args.AddRange(cmd); }
        return Run("wsl.exe", args.ToArray());
    }
    static string LinuxPath(string windowsPath)
    {
        var info = new ProcessStartInfo("wsl.exe") { UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var arg in new[] { "-d", Distro, "--exec", "wslpath", "-u", windowsPath }) info.ArgumentList.Add(arg);
        using var p = Process.Start(info) ?? throw new IOException("WSL could not start. Select 1 first.");
        string result = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit();
        if (p.ExitCode != 0 || !result.StartsWith('/')) throw new IOException("Cannot map the payload path. Complete Ubuntu first-run setup and confirm WSL2 is installed.");
        return result;
    }
    static int Script(bool root, string name, params string[] args) => Wsl(root, new[] { "bash", LinuxPath(Path.Combine(Home, name)) }.Concat(args));
    static void Extract()
    {
        foreach (string name in new[] { "setup.sh", "kernel.sh", "runtime.sh" })
        {
            string resource = AppAssembly.GetManifestResourceNames().Single(x => x.EndsWith("." + name, StringComparison.Ordinal));
            using var input = AppAssembly.GetManifestResourceStream(resource)!;
            using var output = File.Create(Path.Combine(Home, name));
            input.CopyTo(output);
        }
        foreach (var pair in new[] { ("Annimu.Package", "waydroid.deb"), ("Annimu.SourceCommit", "SOURCE_COMMIT.txt"), ("Annimu.License", "LICENSE") })
        {
            using var input = AppAssembly.GetManifestResourceStream(pair.Item1) ?? throw new IOException("Missing build payload: " + pair.Item1);
            using var output = File.Create(Path.Combine(Home, pair.Item2));
            input.CopyTo(output);
        }
    }
    // Preserve unrelated sections, comments and options. A preexisting module VHD requires manual handling.
    internal static string MergeKernel(string original, string path)
    {
        if (path.Contains('\n') || path.Contains('\r')) throw new ArgumentException("Invalid kernel path");
        var lines = original.Replace("\r\n", "\n").Split('\n').ToList();
        var wsl = lines.Select((line, i) => (line, i)).Where(x => x.line.Trim().Equals("[wsl2]", StringComparison.OrdinalIgnoreCase)).Select(x => x.i).ToList();
        if (wsl.Count > 1) throw new IOException("Multiple [wsl2] sections found. Repair .wslconfig before proceeding.");
        if (wsl.Count == 0) { lines.Add("[wsl2]"); wsl.Add(lines.Count - 1); }
        int end = lines.FindIndex(wsl[0] + 1, x => x.TrimStart().StartsWith('['));
        if (end == -1) end = lines.Count;
        for (int i = end - 1; i > wsl[0]; i--)
        {
            if (Regex.IsMatch(lines[i], @"^\s*kernelModules\s*=", RegexOptions.IgnoreCase))
                throw new IOException("Your WSL config sets kernelModules. Use a separate test Windows account or configure matching kernel modules manually; automatic activation was stopped.");
            if (Regex.IsMatch(lines[i], @"^\s*kernel\s*=", RegexOptions.IgnoreCase)) lines.RemoveAt(i);
        }
        lines.Insert(wsl[0] + 1, "kernel=" + path.Replace("\\", "\\\\"));
        return string.Join("\r\n", lines).TrimEnd('\r', '\n') + "\r\n";
    }
    sealed record KernelState(bool Existed, string Backup, string AppliedHash);
    static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    static void ActivateKernel()
    {
        string kernel = Path.Combine(Home, "kernel", "bzImage");
        if (!File.Exists(kernel)) throw new IOException("Build the Binder kernel using option 5 first.");
        if (File.Exists(StatePath)) throw new IOException("A previous activation is recorded. Restore it using R before activating another kernel.");
        var bytes = File.ReadAllBytes(kernel);
        if (bytes.Length < 1024 || Encoding.ASCII.GetString(bytes, 0x202, 4) != "HdrS") throw new IOException("Invalid Linux x64 kernel image.");
        string sums = File.ReadAllText(Path.Combine(Home, "kernel", "SHA256SUMS"));
        if (!sums.StartsWith(Hash(bytes), StringComparison.OrdinalIgnoreCase)) throw new IOException("Kernel checksum does not match the completed build.");
        bool existed = File.Exists(Config);
        string merged = MergeKernel(existed ? File.ReadAllText(Config) : "", kernel);
        if (!Confirm("Activate the experimental Binder kernel for ALL WSL2 distributions under your Windows account? This may affect Docker and other WSL workloads. The current configuration will be backed up. WSL is not restarted automatically.")) return;
        string backup = Config + ".annimu-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff") + ".bak";
        if (existed) File.Copy(Config, backup, false);
        var applied = Utf8.GetBytes(merged);
        File.WriteAllText(StatePath, JsonSerializer.Serialize(new KernelState(existed, backup, Hash(applied))));
        string temp = Config + ".annimu.tmp";
        File.WriteAllBytes(temp, applied);
        File.Move(temp, Config, true);
        Console.WriteLine("Configuration saved. Select 7 to restart WSL, then 4 to check prerequisites. Rollback: option R.");
    }
    static void RestoreKernel()
    {
        if (!File.Exists(StatePath)) throw new IOException("No kernel configuration saved by this launcher.");
        var state = JsonSerializer.Deserialize<KernelState>(File.ReadAllText(StatePath)) ?? throw new IOException("Invalid rollback state.");
        if (!File.Exists(Config) || Hash(File.ReadAllBytes(Config)) != state.AppliedHash)
            throw new IOException("WSL configuration changed since activation. Restore the saved backup manually: " + state.Backup);
        if (!Confirm("Restore the WSL configuration saved before ANNIMU-DROID activation? WSL is not restarted automatically.")) return;
        if (state.Existed) File.Copy(state.Backup, Config, true);
        else File.Delete(Config);
        File.Delete(StatePath);
        Console.WriteLine("Previous configuration restored. Select 7 to restart WSL when ready. Android data was retained.");
    }
    static void InstallLauncher()
    {
        string target = Path.Combine(Home, "ANNIMU-DROID-Windows-x64.exe");
        if (!Path.GetFullPath(Environment.ProcessPath!).Equals(target, StringComparison.OrdinalIgnoreCase)) File.Copy(Environment.ProcessPath!, target, true);
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new IOException("Windows Script Host unavailable; launch " + target + " directly.");
        dynamic shell = Activator.CreateInstance(type)!;
        string shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "ANNIMU-DROID Experimental.lnk");
        dynamic link = shell.CreateShortcut(shortcut);
        link.TargetPath = target;
        link.WorkingDirectory = Home;
        link.Description = "Experimental ANNIMU-DROID WSL2 setup and launcher";
        link.Save();
        Console.WriteLine("Installed Start Menu shortcut: " + shortcut);
    }
    static int SelfTest()
    {
        string sample = "# keep me\n[wsl2]\nmemory=4GB\nkernel=C:\\\\old\\\\bzImage\n[experimental]\nsparseVhd=true\n";
        string result = MergeKernel(sample, @"C:\Users\Test User\kernel\bzImage");
        if (!result.Contains("memory=4GB") || !result.Contains("[experimental]\r\nsparseVhd=true") || result.Contains("old") || !result.Contains(@"kernel=C:\\Users\\Test User\\kernel\\bzImage")) throw new Exception("Config merge failed");
        if (MergeKernel(result, @"C:\new\bzImage").Split("kernel=").Length != 2) throw new Exception("Duplicate kernel key");
        foreach (string bad in new[] { "[wsl2]\nkernelModules=C:\\modules.vhdx", "[wsl2]\n[wsl2]" })
        {
            bool rejected = false;
            try { MergeKernel(bad, @"C:\kernel"); } catch (IOException) { rejected = true; }
            if (!rejected) throw new Exception("Unsafe config accepted");
        }
        foreach (string name in new[] { "Annimu.Package", "Annimu.SourceCommit", "Annimu.License" })
        {
            using var stream = AppAssembly.GetManifestResourceStream(name) ?? throw new Exception("Missing " + name);
            if (stream.Length == 0) throw new Exception("Empty " + name);
        }
        using (var package = AppAssembly.GetManifestResourceStream("Annimu.Package")!)
        {
            byte[] header = new byte[8]; package.ReadExactly(header);
            if (Encoding.ASCII.GetString(header) != "!<arch>\n") throw new Exception("Invalid embedded Debian archive");
        }
        foreach (string name in new[] { "setup.sh", "kernel.sh", "runtime.sh" })
        {
            string resource = AppAssembly.GetManifestResourceNames().Single(x => x.EndsWith("." + name));
            using var reader = new StreamReader(AppAssembly.GetManifestResourceStream(resource)!);
            if (reader.ReadToEnd().Contains('\r')) throw new Exception("CRLF shell script: " + name);
        }
        Console.WriteLine("Self-test passed: embedded package/scripts, config preservation, duplicate keys and rollback guards.");
        return 0;
    }
}
