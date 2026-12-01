#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
set -euo pipefail
[[ $EUID == 0 ]] || { echo 'Setup must run as Linux root.'; exit 1; }
# shellcheck disable=SC1091
source /etc/os-release
[[ ${ID:-} == ubuntu && ${VERSION_ID:-} == 24.04 && $(uname -m) == x86_64 ]] || {
    echo 'This preview requires Ubuntu 24.04 x64 in WSL2.'; exit 1;
}
package=$1
[[ -f $package ]] || { echo 'Embedded Debian package was not found.'; exit 1; }
# Merge systemd into the existing per-distro configuration without discarding settings.
python3 - <<'PY'
from pathlib import Path
import configparser, shutil, time
p = Path('/etc/wsl.conf')
c = configparser.ConfigParser(interpolation=None, strict=True)
if p.exists(): c.read(p)
if c.get('boot', 'systemd', fallback='false').lower() != 'true':
    if p.exists(): shutil.copy2(p, str(p) + '.annimu-' + str(time.time_ns()) + '.bak')
    if not c.has_section('boot'): c.add_section('boot')
    c.set('boot', 'systemd', 'true')
    with p.open('w') as f: c.write(f)
PY
if [[ $(cat /proc/1/comm) != systemd ]]; then
    echo 'Systemd enabled. Use Restart WSL in the launcher, then run setup again.'
    exit 42
fi
export DEBIAN_FRONTEND=noninteractive
apt-get update
apt-get install -y --no-install-recommends ca-certificates curl gpg
install -d -m 755 /usr/share/keyrings
key=$(mktemp)
trap 'rm -f "$key"' EXIT
curl --fail --location --proto '=https' --tlsv1.2 https://repo.waydro.id/waydroid.gpg -o "$key"
gpg --show-keys "$key" >/dev/null
install -m 644 "$key" /usr/share/keyrings/annimu-waydroid.gpg
printf '%s\n' 'deb [signed-by=/usr/share/keyrings/annimu-waydroid.gpg] https://repo.waydro.id/ noble main' > /etc/apt/sources.list.d/annimu-waydroid.list
apt-get update
apt-get install -y dbus-user-session "$package"
echo 'ANNIMU-DROID host installed. Next check Binder, then initialize Android.'
