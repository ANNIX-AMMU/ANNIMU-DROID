#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
set -euo pipefail
[[ $EUID == 0 ]] || exit 1
[[ $(uname -m) == x86_64 ]] || { echo 'x64 is required.'; exit 1; }
output=$1
export DEBIAN_FRONTEND=noninteractive
apt-get update
apt-get install -y --no-install-recommends build-essential flex bison libssl-dev libelf-dev bc dwarves git cpio rsync python3 kmod
# Official Microsoft release tag. Full source/provenance accompanies the built kernel.
tag=linux-msft-wsl-6.18.64.1
commit=4ee82e228f384c4335f6b2048af72d6956f74c21
base=/var/cache/annimu-droid/kernel
mkdir -p "$base"
if [[ ! -d $base/source/.git ]]; then
    git clone --depth 1 --branch "$tag" https://github.com/microsoft/WSL2-Linux-Kernel.git "$base/source"
fi
cd "$base/source"
[[ $(git describe --tags --exact-match HEAD) == "$tag" ]] || { echo 'Unexpected kernel source checkout.'; exit 1; }
[[ $(git rev-parse HEAD) == "$commit" ]] || { echo 'Kernel source commit mismatch.'; exit 1; }
cp arch/x86/configs/config-wsl .config
scripts/config --enable ANDROID_BINDER_IPC --enable ANDROID_BINDERFS --set-str ANDROID_BINDER_DEVICES 'binder,hwbinder,vndbinder' --set-str LOCALVERSION '-annimu-WSL2' --disable LOCALVERSION_AUTO
make olddefconfig
grep -qx CONFIG_ANDROID_BINDER_IPC=y .config
grep -qx CONFIG_ANDROID_BINDERFS=y .config
# Limit parallel compilation to avoid exhausting WSL memory.
jobs=$(nproc)
(( jobs <= 4 )) || jobs=4
make -j"$jobs" bzImage modules
make modules_install
mkdir -p "$output"
install -m 644 arch/x86/boot/bzImage "$output/bzImage"
cp .config "$output/kernel.config"
git rev-parse HEAD > "$output/KERNEL_SOURCE_COMMIT.txt"
printf '%s\n' "https://github.com/microsoft/WSL2-Linux-Kernel/tree/$tag" > "$output/KERNEL_SOURCE_URL.txt"
(cd "$output" && sha256sum bzImage > SHA256SUMS)
echo 'Kernel built; use Activate Binder kernel in the Windows launcher next.'
