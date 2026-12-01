#!/bin/bash
set -euo pipefail
repo=$(cd "$(dirname "$0")/.." && pwd)
# shellcheck source=inputs.lock
source "$repo/iso/inputs.lock"
if [[ ${1:-} != --inside ]]; then
    [[ -z $(git -C "$repo" status --porcelain --untracked-files=normal) ]] || {
        echo 'Commit source changes before building an ISO with a source-commit identity.' >&2; exit 1;
    }
    command -v docker >/dev/null || { echo 'Install Docker, then run iso/build.sh again.' >&2; exit 1; }
    # Create the bind mount as the caller, not implicitly as Docker's root user.
    mkdir -p "$repo/dist"
    # Build trusted source only: live-build needs mounts and loop devices.
    exec docker run --rm --privileged --platform linux/amd64 \
        -e ANNIMU_OUTPUT_UID="$(id -u)" -e ANNIMU_OUTPUT_GID="$(id -g)" \
        -v "$repo:/source:ro" -v "$repo/dist:/out" \
        "$BUILDER_IMAGE" bash /source/iso/build.sh --inside
fi
[[ $EUID == 0 && $(dpkg --print-architecture) == amd64 && -f /.dockerenv && $repo == /source ]] || {
    echo 'Internal build mode requires the privileged builder container.' >&2; exit 1;
}
[[ ${ANNIMU_OUTPUT_UID:-} =~ ^[0-9]+$ && ${ANNIMU_OUTPUT_GID:-} =~ ^[0-9]+$ ]] || {
    echo 'The builder requires the invoking user output UID/GID.' >&2; exit 1;
}
restore_output_owner() {
    local status=$?
    trap - EXIT
    # Keep logs and artifacts writable on the host, including after a failed build.
    if ! chown -R --no-dereference "$ANNIMU_OUTPUT_UID:$ANNIMU_OUTPUT_GID" /out; then
        echo 'Could not restore ISO output ownership.' >&2
        if (( status == 0 )); then status=1; fi
    fi
    exit "$status"
}
trap restore_output_owner EXIT
export DEBIAN_FRONTEND=noninteractive LC_ALL=C.UTF-8 TZ=UTC
mirror="http://snapshot.debian.org/archive/debian/$DEBIAN_SNAPSHOT"
security="http://snapshot.debian.org/archive/debian-security/$DEBIAN_SNAPSHOT"
rm -f /etc/apt/sources.list.d/debian.sources
cat > /etc/apt/sources.list <<EOF
deb [check-valid-until=no] $mirror $DISTRIBUTION main contrib non-free non-free-firmware
deb [check-valid-until=no] $mirror $DISTRIBUTION-updates main contrib non-free non-free-firmware
deb [check-valid-until=no] $mirror $DISTRIBUTION-backports main contrib non-free non-free-firmware
deb [check-valid-until=no] $security $DISTRIBUTION-security main contrib non-free non-free-firmware
EOF
apt-get update
apt-get install -y --no-install-recommends ca-certificates "live-build=$LIVE_BUILD_VERSION" debootstrap \
    debian-archive-keyring xorriso squashfs-tools isolinux syslinux-common \
    grub-pc-bin grub-efi-amd64-bin mtools dosfstools cpio zstd \
    build-essential debhelper dh-python dh-apparmor devscripts dpkg-dev git python3
mirror=${mirror/http:/https:}
security=${security/http:/https:}
mkdir -p /build/source /build/live /out
commit=$(git -c safe.directory="$repo" -C "$repo" rev-parse HEAD)
export SOURCE_DATE_EPOCH ANNIMU_SOURCE_COMMIT="$commit"
SOURCE_DATE_EPOCH=$(git -c safe.directory="$repo" -C "$repo" show -s --format=%ct HEAD)
git -c safe.directory="$repo" -C "$repo" archive HEAD | tar -C /build/source -xf -
cd /build/source
short=${commit:0:12}
python3 - <<'CHANGELOG'
import os, subprocess
from email.utils import formatdate
from pathlib import Path
p=Path('debian/changelog')
version=subprocess.check_output(['dpkg-parsechangelog','-S','Version'],text=True).strip()
commit=os.environ['ANNIMU_SOURCE_COMMIT']
date=formatdate(int(os.environ['SOURCE_DATE_EPOCH']),usegmt=True)
entry=(f"waydroid ({version}+annimu.iso.{commit[:12]}) trixie; urgency=medium\n\n"
       f"  * Build ANNIMU-DROID ISO from {commit}.\n\n"
       f" -- ANNIMU-DROID maintainers <noreply@users.noreply.github.com>  {date}\n\n")
p.write_text(entry+p.read_text())
CHANGELOG
dpkg-buildpackage --build=binary --no-sign
cd /build/live
cp -a /build/source/iso/config .
mkdir -p config/packages.chroot config/archives
cp /build/waydroid_*_all.deb config/packages.chroot/
cat > config/archives/backports.list.chroot <<EOF
deb [check-valid-until=no] $mirror trixie-backports main
EOF
cat > config/archives/backports.pref.chroot <<'EOF'
Package: python3-gbinder libgbinder1 libglibutil1
Pin: release n=trixie-backports
Pin-Priority: 990
EOF
# Disable expiry for immutable historical metadata, never signature checking.
mkdir -p config/apt
printf 'Acquire::Check-Valid-Until "false";\n' > config/apt/apt.conf
lb config --mode debian --distribution "$DISTRIBUTION" --architectures amd64 \
    --binary-images iso-hybrid --bootloaders 'grub-pc,grub-efi' \
    --debian-installer live --debian-installer-gui false \
    --uefi-secure-boot disable --archive-areas 'main contrib non-free non-free-firmware' \
    --debootstrap-options "--include=ca-certificates" \
    --linux-flavours amd64 --firmware-chroot true --firmware-binary true --apt-recommends false --apt-secure true \
    --chroot-squashfs-compression-type zstd --chroot-squashfs-compression-level 6 \
    --mirror-bootstrap "$mirror" --mirror-chroot "$mirror" --mirror-binary "$mirror" \
    --mirror-chroot-security "$security" --mirror-binary-security "$security" \
    --mirror-debian-installer "$mirror" \
    --iso-volume ANNIMU_DROID --iso-application 'ANNIMU-DROID experimental x64' \
    --bootappend-live 'boot=live components username=annimu hostname=annimu-droid console=tty0 console=ttyS0,115200' \
    --checksums sha256
# Preserve generated installer entries. Only rename live entries and add safe graphics.
python3 /build/source/iso/configure-menus.py
lb build 2>&1 | tee /out/build.log
name="ANNIMU-DROID-Live-amd64-$short"
cp live-image-amd64.hybrid.iso "/out/$name.hybrid.iso"
cp chroot/usr/share/annimu-droid/package-manifest.txt "/out/$name.manifest.txt"
python3 /build/source/iso/tests/validate-image.py "/out/$name.hybrid.iso"
COMMIT="$commit" python3 - <<'PYTHON'
import json,os,subprocess
from pathlib import Path
lock=Path('/build/source/iso/inputs.lock').read_text()
Path('/out/buildinfo.json').write_text(json.dumps(dict(source_commit=os.environ['COMMIT'],
    source_date_epoch=os.environ['SOURCE_DATE_EPOCH'],inputs=lock,
    builder_packages=subprocess.check_output(['dpkg-query','-W','-f=${Package}=${Version}\n'],text=True),
    validation='static ISO inspection passed; runtime/hardware tests required'),indent=2)+'\n')
PYTHON
cp /build/source/LICENSE /out/LICENSE
(cd /out && sha256sum "$name.hybrid.iso" "$name.manifest.txt" buildinfo.json LICENSE > SHA256SUMS)
