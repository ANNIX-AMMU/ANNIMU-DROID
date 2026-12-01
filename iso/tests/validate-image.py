#!/usr/bin/env python3
"""Inspect real build output; fail before uploading an incorrectly packaged ISO."""
import re
import subprocess
import sys
import tempfile
from pathlib import Path

def run(*args):
    return subprocess.check_output(args, text=True, stderr=subprocess.STDOUT)

iso = str(Path(sys.argv[1]).resolve())
report = run("xorriso", "-indev", iso, "-report_el_torito", "plain",
             "-report_system_area", "plain")
assert "BIOS" in report and "UEFI" in report, report
assert "MBR" in report, report
with tempfile.TemporaryDirectory(prefix="annimu-inspect-") as tmp:
    run("xorriso", "-osirrox", "on", "-indev", iso, "-extract", "/boot/grub", tmp+"/grub")
    configs = list(Path(tmp+"/grub").glob("*.cfg"))
    text = "\n".join(p.read_text() for p in configs)
    for label in ["Boot ANNIMU-DROID", "Install ANNIMU-DROID", "annimu.software=1"]:
        assert label in text, label
    assert not re.search(r"@[A-Z_]+@", text), "unexpanded boot template"
    run("grub-script-check", tmp+"/grub/grub.cfg")
    for path in set(re.findall(r"^\s*(?:linux|initrd)\s+(/[^\s]+)", text, re.M)):
        run("xorriso", "-osirrox", "on", "-indev", iso, "-extract", path,
            tmp+"/"+Path(path).name)
    run("xorriso", "-osirrox", "on", "-indev", iso, "-extract", "/live/filesystem.squashfs", tmp+"/root.squashfs")
    def cat(path):
        return run("unsquashfs", "-cat", tmp+"/root.squashfs", path)
    assert "waydroid=" in cat("usr/share/annimu-droid/package-manifest.txt")
    assert "zstd" in cat("etc/systemd/zram-generator.conf")
    assert "devices=binder,hwbinder,vndbinder" in cat("etc/modprobe.d/annimu-binder.conf")
    assert "waydroid init -s VANILLA" in cat("usr/local/sbin/annimu-initialize")
print("PASS: BIOS/UEFI hybrid image, GRUB entries/payloads and fork runtime files")
