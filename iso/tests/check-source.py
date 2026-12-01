#!/usr/bin/env python3
"""Fast checks before privileged builds; no root or container required."""
import ast
import subprocess
import tomllib
from pathlib import Path

root = Path(__file__).resolve().parents[2]
for path in (root / "iso").rglob("*"):
    if not path.is_file() or "__pycache__" in path.parts:
        continue
    text = path.read_text()
    assert "\r" not in text, f"CRLF: {path}"
    assert text.endswith("\n"), f"missing final newline: {path}"
    if path.suffix == ".py":
        ast.parse(text, filename=str(path))
    if text.startswith(("#!/bin/bash", "#!/bin/sh")):
        subprocess.run(["bash" if text.startswith("#!/bin/bash") else "sh", "-n", str(path)], check=True)
        subprocess.run(["shellcheck", "-x", "-P", str(root / "iso"), str(path)], check=True)
    if path.suffix == ".toml":
        tomllib.loads(text)

# Verify privileged storage gating before image download and service start.
init = (root / "iso/config/includes.chroot/usr/local/sbin/annimu-initialize").read_text()
assert init.index('case "$fstype"') < init.index('waydroid init') < init.index('systemctl start')
# Weston allows repeated [launcher] sections, so don't use ConfigParser here.
weston = (root / "iso/config/includes.chroot/etc/xdg/weston/weston.ini").read_text()
assert "[autolaunch]" in weston and "annimu-session" in weston
subprocess.run(["python3", str(root / "iso/tests/test-builder-output.py")], check=True)
print("PASS: Python/shell/TOML syntax, ShellCheck and initialization storage gate")
