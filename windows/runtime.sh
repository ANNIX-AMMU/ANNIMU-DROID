#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
set -euo pipefail
mode=${1:-check}
if [[ $EUID != 0 ]]; then
    bus="/run/user/$(id -u)/bus"
    if [[ -S $bus ]]; then export DBUS_SESSION_BUS_ADDRESS="unix:path=$bus"; fi
fi
check_binder() {
    if ! grep -qw binder /proc/filesystems; then
        if [[ $EUID == 0 ]]; then modprobe binder_linux 2>/dev/null || true; fi
    fi
    grep -qw binder /proc/filesystems || [[ -c /dev/binder && -c /dev/hwbinder && -c /dev/vndbinder ]] || {
        echo 'Binder is missing. Build and activate the Binder kernel, then restart WSL.'; return 1;
    }
}
case "$mode" in
check)
    uname -a
    [[ $(cat /proc/1/comm) == systemd ]] || { echo 'Systemd is not running. Run setup, then restart WSL.'; exit 1; }
    check_binder
    command -v waydroid
    [[ -d /mnt/wslg ]] || { echo 'WSLg is missing. Update WSL and your Windows GPU driver.'; exit 1; }
    echo 'Host prerequisites found. This does not verify Android boot or graphics.'
    ;;
init)
    check_binder
    waydroid init -s VANILLA
    # CPU rendering avoids assuming Android supports a Windows vGPU driver.
    python3 - <<'PY'
import configparser, shutil, time
from pathlib import Path
p = Path('/var/lib/waydroid/waydroid.cfg')
c = configparser.ConfigParser(interpolation=None)
c.read(p)
if not c.has_section('properties'): c.add_section('properties')
c.set('properties', 'ro.hardware.gralloc', 'default')
c.set('properties', 'ro.hardware.egl', 'swiftshader')
shutil.copy2(p, str(p) + '.annimu-' + str(time.time_ns()) + '.bak')
with p.open('w') as f: c.write(f)
PY
    waydroid upgrade -o
    systemctl start waydroid-container
    ;;
start)
    [[ $EUID != 0 ]] || { echo 'Finish Ubuntu first-run setup and create a normal Linux user.'; exit 1; }
    export XDG_RUNTIME_DIR=${XDG_RUNTIME_DIR:-/run/user/$(id -u)}
    export WAYLAND_DISPLAY=${WAYLAND_DISPLAY:-wayland-0}
    if [[ ! -S $XDG_RUNTIME_DIR/$WAYLAND_DISPLAY && -S /mnt/wslg/runtime-dir/wayland-0 ]]; then
        export XDG_RUNTIME_DIR=/mnt/wslg/runtime-dir
        export WAYLAND_DISPLAY=wayland-0
    fi
    [[ -S $XDG_RUNTIME_DIR/$WAYLAND_DISPLAY ]] || { echo 'WSLg Wayland socket missing. Update WSL and restart.'; exit 1; }
    [[ -n ${DBUS_SESSION_BUS_ADDRESS:-} ]] || {
        echo 'User D-Bus is missing. Run host setup, restart WSL, and complete an Ubuntu user login first.'; exit 1;
    }
    exec waydroid show-full-ui
    ;;
stop) exec waydroid session stop ;;
logs) exec waydroid log -n 100 ;;
*) echo 'Unknown runtime action'; exit 2 ;;
esac
