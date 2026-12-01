# ANNIMU-DROID Windows x64 — experimental 0.1.0

This is a self-contained Windows console setup/launcher for the ANNIMU-DROID Linux host application under WSL2. It is not a native Windows Android emulator. Windows 10 build 19044+ (21H2/22H2) and Windows 11 on Intel/AMD x64 are targeted. WSL2, current Store WSL with systemd/WSLg, hardware virtualization and a suitable Windows GPU driver are required. Windows 10 releases before build 19044, x86 and ARM64 Windows are not targeted.

The first CI build verifies the executable and packaging; it does not boot Android. Both Windows versions remain experimental until tested on physical machines. The executable is unsigned. No signing certificate or Microsoft certification is implied.

## Download and setup

Download the `ANNIMU-DROID-Windows-x64-Experimental-*` artifact from the successful Windows build run in GitHub Actions, extract the ZIP and run `ANNIMU-DROID-Windows-x64.exe`. It embeds the fork's Debian host package, setup scripts, source commit and GPL license. A separate .NET installation is unnecessary.

Follow the numbered menu:

1. Install WSL/Ubuntu. Accept Windows elevation if needed, restart Windows if requested, and reopen the launcher. If WSL is already installed, update it first with `wsl --update` in an administrator terminal. Use `wsl -l -v` to confirm Ubuntu-24.04 is version 2; convert an existing WSL1 installation explicitly with `wsl --set-version Ubuntu-24.04 2` if necessary.
2. Open Ubuntu and finish its first-run username/password setup. Exit the Linux shell to return to the menu.
3. Install the host package. This modifies the existing Ubuntu-24.04 distro if present, enables systemd while backing up wsl.conf and adds the official signed Waydroid apt repository for runtime dependencies. If prompted to restart WSL, save other WSL work, use option 7, then run option 3 again.
4. Check prerequisites. If Binder is missing, use option 5 to compile the pinned official Microsoft WSL kernel with Binder/Binderfs built in, then option 6 to activate it. Compilation needs substantial CPU time and at least 20 GB free space; internet access to Ubuntu/Microsoft GitHub is required. Compilation is resumable. The source and module installation remain in Ubuntu; the kernel image, checksum, config and source commit are saved under `%LOCALAPPDATA%\ANNIMU-DROID\kernel`. No prebuilt third-party kernel is downloaded.
5. Activation backs up `.wslconfig` and changes its kernel path for ALL WSL2 distros under your Windows account, including Docker workloads. Other WSL distros may need matching modules. Activation refuses configurations with `kernelModules` because an existing VHD may not match. Existing custom kernel setups need manual planning. Restarting WSL is a separate action that stops all WSL distributions and asks for confirmation.
6. After prerequisites pass, initialize Android using option 8. This downloads the configured Waydroid VANILLA x64 Android images; Google apps and Android 17 images are not included. SwiftShader software rendering is selected for this preview; performance and application compatibility vary.
7. Launch Android with option 9. Run it as the normal Ubuntu user, not Linux root. The console remains attached; close Android or stop the session from a second launcher window to return. Option I installs the executable locally and creates a Start Menu shortcut.

WSLg, the custom kernel and software rendering are necessary components, but do not establish that Android can boot on every PC. If initialization or LXC fails, use option L for Waydroid logs and report the Windows build, WSL version, kernel release and failure text. The launcher log only records launcher exceptions; subprocess output stays in the console.

## Rollback / remove

Option R restores the exact prior WSL configuration, or removes the configuration created by this app when there was none. It refuses to overwrite later manual changes; in that case restore the saved `.annimu-*.bak` yourself. Restart WSL when ready. Rollback does not delete Android data, distro files, kernel source or modules.

To remove the host package in Ubuntu, use `sudo apt remove waydroid`. The original Waydroid command/service/package names are retained for compatibility. Remove the `ANNIMU-DROID Experimental` Start Menu shortcut and `%LOCALAPPDATA%\ANNIMU-DROID` only after restoring the previous kernel configuration. Do not delete a kernel image while `.wslconfig` points to it. Do not unregister Ubuntu to uninstall the launcher; unregistering erases all data in that distro.

## Build

The Windows workflow first builds the fork's Debian host payload on Ubuntu, then publishes a self-contained .NET 8 `win-x64` executable on Windows Server 2022. CI checks the AMD64 PE header, embedded Debian archive/scripts and WSL configuration merge behavior. This build runner is not a Windows 10/11 Android runtime test.

The Binder build is pinned to Microsoft's `linux-msft-wsl-6.18.64.1` release tag. Kernel upgrades require updating `kernel.sh`, rebuilding and retesting; it does not track an unreviewed branch automatically. Microsoft kernel sources retain their own GPL licensing and attribution.

References:

- https://learn.microsoft.com/windows/wsl/tutorials/gui-apps
- https://learn.microsoft.com/windows/wsl/wsl-config
- https://github.com/microsoft/WSL2-Linux-Kernel
- https://docs.waydro.id/
