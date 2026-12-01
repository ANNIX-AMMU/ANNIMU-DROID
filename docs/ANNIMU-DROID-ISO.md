# ANNIMU-DROID experimental x64 live/install ISO

This builds a Linux host ISO for Intel/AMD x64 PCs. Boot it directly on the PC;
Windows, WSL2 and hardware virtualization are not needed. Android x86_64
requires an SSSE3/SSE4.2-capable CPU; setup checks these flags. It contains this fork's
host package, not a native Android-x86 OS or an Android 17 image. The command,
package, D-Bus and container service retain the compatible `waydroid` names.

**Status:** experimental builder. Artifact upload requires static ISO inspection
and BIOS/UEFI boots to a live serial login. Android boot, disk installation,
physical GPU acceleration, suspend and persistence require the acceptance tests
below. A passing desktop boot is not a passing Android test.

## Build and download

In GitHub Actions, open **Build ANNIMU-DROID experimental x64 ISO**, select
**Run workflow**, and select `main`. Pull requests run unprivileged source checks
only; the privileged ISO build runs only on explicit manual dispatch. Download
and extract the `ANNIMU-DROID-Live-amd64-Experimental-<run>-<attempt>` artifact.
This is an Actions artifact, not a published GitHub Release.

Local build on an x64 Linux host with Docker, sufficient free disk space
(plan for at least 25 GiB), internet access and a clean trusted checkout:

```sh
bash iso/build.sh
```

The container needs `--privileged` for live-build mounts and loop devices.
The launcher creates `dist` as the calling user and restores ownership of output
files on container exit, so the host can write boot-test logs after the root build.
This also applies to diagnostics from failed builds.
`iso/inputs.lock` pins the amd64 builder digest and Debian/backports/security
snapshot date. APT continues to verify archive signatures; only historical
metadata expiration is disabled. No third-party shell repository installer is
executed. The fork DEB is built from the same checkout and installed via
`config/packages.chroot`, with `python3-gbinder` from signed Debian backports.
Build logs, full package manifest, source commit and builder versions accompany
the ISO. `SOURCE_DATE_EPOCH` comes from the source commit. Identical input locks
are intended to make repeat builds reproducible; bit-for-bit identity is not
claimed until two clean builds are compared. Android images downloaded later
are outside this ISO reproducibility boundary.

Output:

```text
dist/ANNIMU-DROID-Live-amd64-<12-character-commit>.hybrid.iso
dist/ANNIMU-DROID-Live-amd64-<12-character-commit>.manifest.txt
dist/buildinfo.json
dist/SHA256SUMS
dist/LICENSE
```

## Write the installer USB

Check `sha256sum -c SHA256SUMS` in the extracted download directory first.
On Windows, use Rufus and choose **DD Image mode** if asked. On Linux, inspect
`lsblk -o NAME,SIZE,MODEL,TRAN,MOUNTPOINTS`, unmount the selected USB partitions,
and replace `/dev/sdX` with the USB's **whole device**:

```sh
sudo dd if=ANNIMU-DROID-Live-amd64-<commit>.hybrid.iso of=/dev/sdX bs=4M status=progress conv=fsync
sync
```

Writing destroys the selected USB's existing data. Boot its UEFI entry from the
firmware boot menu. The ISO also contains GRUB for legacy BIOS boot.

## GRUB choices and installation

- **Boot ANNIMU-DROID (Intel/AMD):** live Linux desktop with Mesa acceleration.
- **ANNIMU-DROID safe software graphics:** Weston Pixman rendering; initializing
  Android selects SwiftShader. This reduces compatibility requirements, not CPU
  cost. It keeps kernel modesetting enabled because Weston still needs a display.
- **Install ANNIMU-DROID:** Debian Installer in live-installer mode copies the
  customized Linux filesystem, then configures users and the target bootloader.

For a portable installed USB, use **two USB drives**: the installer and the target.
Select the target by model/capacity; use ext4 for Linux storage. For UEFI include
an EFI System Partition on the target; for legacy BIOS/GPT include a BIOS boot
partition. Select the target USB for GRUB, not an internal disk. Partitioning and
formatting are interactive; no unattended disk-erasing preseed is supplied.
Choose no root password if you want Debian's first user configured for sudo.
After installation shut down, remove the installer and boot the target USB.
For portable UEFI fallback boot, boot the installed system and run:

```sh
sudo grub-install --target=x86_64-efi --efi-directory=/boot/efi --removable --no-nvram
sudo update-grub
```

Confirm `/boot/efi` is the target USB's EFI partition before doing this. This
creates `EFI/BOOT/BOOTX64.EFI` so another PC need not have an NVRAM boot entry.
The installed GRUB uses the ANNIMU-DROID title and a five-second menu timeout.
To select software graphics on an installed boot, press `e` in GRUB and append
`annimu.software=1` to the Linux line for that boot.

## First desktop and Android startup

The lightweight text login starts Weston after authentication. In the live
system the username is `annimu` and the default live-config password is `live`.
Use your chosen account/password after installation. Click the ANNIMU-DROID icon
in Weston's panel to open setup. The terminal launcher also allows:

```sh
nmcli device status
nmcli device wifi list
nmcli --ask device wifi connect YOUR_SSID
annimu-doctor
annimu-setup
```

The explicit setup prompt downloads upstream matching x86_64 VANILLA Android
system/vendor images, loads Binder and starts the root container service. The
Wayland session/UI run as your ordinary user. No Google apps are bundled and
Android version is determined by the selected upstream images. ARM-only Android
apps are not guaranteed to work on this x64 image.

The container is not enabled at boot: this avoids downloading images or spending
RAM/CPU before you choose to start Android. Hardware acceleration uses the host
Intel/AMD DRM/Mesa stack. NVIDIA and other unsupported graphics may need the
software option. Software selection writes Android's rendering properties; to
restore acceleration, stop Android, remove `ro.hardware.gralloc=default` and
`ro.hardware.egl=swiftshader` from `[properties]` in
`/var/lib/waydroid/waydroid.cfg`, then run `sudo waydroid upgrade -o` and restart.

## Performance and kernel choices

- Zstd level 6 SquashFS balances image size and decompression work.
- Zram uses half of RAM capped at 4 GiB, with zstd and swap priority 100.
- A small Weston desktop and explicit Android startup limit idle services.
- Distribution CPU microcode, Intel/AMD graphics and common Wi-Fi firmware are
  included; NetworkManager handles host networking, Waydroid handles its bridge/NAT.
- Keep normal CPU power management and thermal controls. No forced performance
  governor, mitigation disabling, RAM reservation or clock modification.

The build checks the installed generic amd64 kernel for Binder and memfd support
and checks that its matching `binder_linux` module exists when modular. Static
`binder,hwbinder,vndbinder` nodes are requested at load time; Binderfs is optional
for this repository's existing driver helper. No DKMS, custom kernel build or old
ashmem module is required. The host also needs namespaces/cgroups, bridge/veth,
netfilter, loop, ext4, SquashFS and OverlayFS; runtime checks remain mandatory.
Systemd, D-Bus, polkit, LXC and AppArmor remain enabled.

## Persistence and live-mode limitation

Upstream Waydroid does not support ordinary live sessions. The default live root
is an overlay; `annimu-initialize` refuses to initialize Android on that storage.
**An ext4 installed system, including a full install to USB, is the recommended
persistent mode.** Android lives in `/var/lib/waydroid` and the user's
`~/.local/share/waydroid`; both survive an installed-system reboot.

Advanced experimental testing may mount a separately prepared Linux filesystem
at `/var/lib/waydroid` and persist the user's Android data on Linux storage too.
The launcher accepts ext4, XFS or Btrfs container storage, but this is not a claim
that the live runtime works. Test mounts, container boot and reboot durability
before relying on it. This builder intentionally creates no persistence partition
and never formats a disk during live boot. Ordinary `persistence` boot flags do
not prove Waydroid's nested mounts are compatible with the live root.

## Boot an ISO file from an existing GRUB

Copy the ISO onto a local filesystem that GRUB and live-boot can both read. Use
an unencrypted ext4 partition for initial testing. Obtain its filesystem UUID
with `lsblk -f`. Add this entry to the existing Linux installation's
`/etc/grub.d/40_custom`, replacing the UUID and filename, then run
`sudo update-grub` on that existing installation:

```grub
menuentry "ANNIMU-DROID ISO (experimental loopback)" {
    insmod part_gpt
    insmod ext2
    search --no-floppy --fs-uuid --set=isodev YOUR_FILESYSTEM_UUID
    set iso_path="/iso/ANNIMU-DROID-Live-amd64-COMMIT.hybrid.iso"
    loopback loop ($isodev)$iso_path
    set root=(loop)
    set prefix=(loop)/boot/grub
    configfile (loop)/boot/grub/loopback.cfg
}
```

The generated live-build menu passes `findiso=${iso_path}` to live-boot. This
entry is for booting the live system; use a physically written installer USB for
disk installation. Loopback installation and ISO files on encrypted/LVM/RAID
storage are not validated. Editing GRUB changes the existing Linux boot menu;
it does not convert a Windows EXE into a native bootable system.

## Secure Boot already disabled

The ISO sets `--uefi-secure-boot disable`. Skip custom PK/KEK/db key generation,
MOK import/enrollment, shim trust enrollment, `sbsign`/`pesign` of GRUB or kernels,
and Secure Boot module-signing steps. No `mokutil --disable-validation` step is
needed when firmware Secure Boot is already off. Keep UEFI boot files/EFI
partitions, APT signature checks and SHA256 verification. Do not enable
`module.sig_enforce=1` or use an independently signature-enforcing custom kernel
if you expect unsigned modules to load. Changing firmware settings does not
require clearing platform keys.

## Validation and release acceptance

`python3 iso/tests/check-source.py` checks syntax, ShellCheck and storage gating.
The builder's `validate-image.py` checks the real ISO for BIOS/UEFI boot records,
a hybrid MBR, resolved GRUB entries and payload files, plus the packaged fork,
Binder configuration and zram settings. The workflow then boots both SeaBIOS and
unsigned OVMF under QEMU TCG until a live serial login is observed. It uploads no
successful ISO artifact if either smoke test fails; failure logs are retained.

Before describing a release as working, record these separate results:

1. Install interactively onto disposable BIOS and UEFI virtual disks, remove the
   ISO and boot each installed disk; verify target bootloader and fork files.
2. Initialize Android; check `waydroid status`, Binder nodes, container logs,
   Android networking/DNS, audio and application launch.
3. Reboot the installed disk/USB and verify Android apps and data remain.
4. Boot physical Intel and AMD machines; verify GPU rendering, Wi-Fi, sound,
   shutdown/reboot, USB portability and existing-disk preservation.
5. Boot the ISO through the documented existing-GRUB loopback entry; separately
   test the safe graphics path and measure boot time/idle memory.
6. Compare SHA256 outputs from two clean builds; use diffoscope if they differ.

Builder snapshots are intentionally frozen. After installing, review and switch
APT sources to current signed Debian trixie/trixie-security/trixie-backports
repositories and run updates before regular use. A newer kernel must retain
Binder support. Refresh `inputs.lock` and rebuild to deliver updated ISO packages.

References: [Debian Live Manual](https://live-team.pages.debian.net/live-manual/html/live-manual.en.html),
[live installer](https://live-team.pages.debian.net/live-manual/html/live-manual/customizing-installer.en.html),
[live-build options](https://manpages.debian.org/trixie/live-build/lb_config.1.en.html),
[Waydroid](https://waydro.id/), [software rendering](https://docs.waydro.id/faq/get-waydroid-to-work-through-a-vm).
