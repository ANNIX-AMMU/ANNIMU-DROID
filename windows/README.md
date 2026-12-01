# ANNIMU-DROID Windows x64 VM — experimental 0.3.0

A native Windows GUI with the original project icon that runs a separate Android x64 virtual machine using QEMU. This replaces the Windows WSL2 launcher. It does not use WSL, Ubuntu, Binder host drivers, or the Linux Waydroid host package. Linux .deb builds continue separately. The Windows guest is the Android OS supplied by your ISO, rather than the Waydroid container image.

## Requirements

- Windows 10 version 2004 (build 19041) or newer, or Windows 11, on Intel/AMD x64.
- A complete QEMU Windows x64 installation including qemu-system-x86_64.exe, qemu-img.exe, firmware, DLLs and SDL display support. Download using https://www.qemu.org/download/#windows and install the full package. QEMU is a separate runtime dependency, not embedded in this executable.
- A compatible bootable Android x64 PC ISO, such as Android-x86 from https://www.android-x86.org/download.html. Neither Android nor Google apps are bundled. Android-x86 9.0-r2 is an older Android 9 distribution; do not confuse it with a modern Android security release. Other Android PC images need their own compatibility testing and licenses.
- Hardware virtualization enabled in firmware and Windows Hypervisor Platform enabled for accelerated mode. The app's Enable acceleration button invokes Windows DISM with elevation; restart Windows if required. Software mode uses QEMU TCG and is substantially slower.
- Sufficient RAM for Windows plus the guest (default guest RAM 4096 MB) and storage for an expandable virtual disk (8–256 GB, default 32 GB).

## First run

1. Extract the GitHub Actions download and open ANNIMU-DROID-Windows-x64.exe. It is a self-contained .NET Windows GUI, with no separate .NET installation required.
2. Install QEMU and select qemu-system-x86_64.exe using Browse. The default path is C:\Program Files\qemu. Keep its firmware and dependency DLLs in their installed locations.
3. Download a compatible x64 Android ISO from its publisher and choose it using Browse.
4. Select the RAM/core settings and acceleration mode. Enable Windows Hypervisor Platform and restart Windows if using hardware acceleration.
5. Choose a disk size and click Create disk. The sparse qcow2 disk lives at %LOCALAPPDATA%\ANNIMU-DROID\VM\android.qcow2. Existing disks are never overwritten.
6. Click Install / Live ISO. QEMU opens its own display window. In the guest's installer, choose the virtual hard disk, create an appropriate partition, install Android and its BIOS bootloader, then power off. Partitioning affects the virtual disk, not your physical Windows disk. No physical disk passthrough is configured. Android installation is manual and follows the image publisher's instructions.
7. Click Start Android to boot the installed disk with the ISO detached. Booting the live ISO alone does not install Android to the disk.

If the guest has a black screen, try its VESA/nomodeset graphics boot option, or software mode. This preview uses standard VGA with OpenGL disabled; it does not promise hardware-accelerated Android graphics or gaming performance. The default network is QEMU user-mode NAT with no inbound port forwarding.

The launcher uses the project icon in the executable, window and Start Menu shortcut. Install shortcut copies it under the user's VM directory and creates the shortcut; administrator access is not needed for this step. This GUI does not yet install APKs or provide per-app Android windows on the Windows desktop.

## Shutdown and data

Use Shut down to send an ACPI power-button request, or shut down using Android's power menu. Some images show a power menu instead of powering off automatically. Force stop is a confirmed force-stop and can lose unsaved guest data. The launcher asks before force-stopping a running VM on exit. QEMU disk locking and a launcher mutex prevent simultaneous writes to the same disk.

Settings and vm.log are stored beside the qcow2 disk. To back up Android, shut down the VM and copy android.qcow2. To uninstall, remove the shortcut and launcher after backing up your VM; deleting android.qcow2 deletes guest apps and data. QEMU can be removed separately through Windows installed apps.

The old WSL distribution and .wslconfig are not changed by this version. If you previously activated the experimental WSL Binder kernel, use the old launcher's rollback option or its saved configuration backup before removing its files. This version does not automatically remove old WSL data.

## Verification and limitations

GitHub Actions builds on Windows Server 2022, verifies x64 PE/GUI metadata, the original icon, VM boot arguments, comma/space path handling and hardware/software mode selection. Windows 10/11 Android boot, sound, networking and graphics require physical-machine testing and remain experimental. The app is unsigned.

QEMU, Android and their license terms are supplied by their respective publishers. The launcher retains this repository's GPL license. No QEMU or Android binaries are redistributed here.

## 0.2.1 reliability updates

QEMU is detected in the saved location, a portable qemu subfolder, Program Files, or PATH. SDL/GTK display capability is checked before launch. Diagnostics reports QEMU version and available acceleration/display backends. New disk creation uses a unique temporary file and promotes it only after success; a failed creation does not leave a broken primary disk. ISO9660 and qcow2 signatures are checked before boot. The shutdown button uses QMP over redirected process pipes, with no network control port. Disk size selection applies to new disks only; it does not resize existing guest storage.

## 0.3.0 emulator resource and device tuning

Apply preset offers Balanced, Low memory and Performance resource budgets based on host RAM and logical processors. Presets allocate up to half the host physical RAM, with a 2 GB guest minimum; systems below 4 GB are not suitable for these budgets. CPU allocation reserves a logical processor when possible. Performance requests more resources; it does not guarantee higher frame rates. Presets only change guest RAM, vCPU count and the software translation cache; saved custom values remain unchanged until Apply preset is clicked. Restart the VM for changes to take effect.

Software emulation uses multithreaded TCG with a preset-specific translation cache (64/128/256 MB). Hardware mode continues to use WHPX. This does not enable host GPU passthrough.

Sparse disk / TRIM enables zero-write detection and discard forwarding on qcow2, with writeback caching that honors guest flushes. Actual space reclamation depends on guest/controller support and host storage. It is not a substitute for shutting down cleanly.

VirtIO disk, VirtIO network and VirtIO 2D graphics are optional and off by default. QEMU device availability is checked before launching; compatible drivers must also exist in the Android guest. Switching an installed guest from IDE to VirtIO can prevent booting; switch it back if needed, or choose the controller before installing. VirtIO graphics here remains 2D with OpenGL disabled and is not 3D acceleration. Disable Sound to remove the virtual audio devices when unnecessary. These options require guest-specific testing; no frame-rate, battery or temperature improvements have been measured.
