#!/usr/bin/env python3
"""Use the pinned live-build templates and retain its installer/loopback handling."""
from pathlib import Path
import shutil
import sys

def configure(target, templates):
    target = Path(target)
    shutil.copytree(Path(templates) / "grub-pc", target, dirs_exist_ok=True)
    cfg = target / "grub.cfg"
    text = cfg.read_text()
    marker = "@LINUX_LIVE@"
    assert marker in text, "live-build template format changed"
    entries = '''menuentry "Boot ANNIMU-DROID (Intel/AMD)" --hotkey=l {
    linux @KERNEL_LIVE@ @APPEND_LIVE@
    initrd @INITRD_LIVE@
}
menuentry "ANNIMU-DROID safe software graphics" {
    linux @KERNEL_LIVE@ @APPEND_LIVE@ annimu.software=1
    initrd @INITRD_LIVE@
}'''
    cfg.write_text(text.replace(marker, entries))
    installer = target / "install_start_text.cfg"
    text = installer.read_text()
    assert "Start installer" in text
    installer.write_text(text.replace("Start installer", "Install ANNIMU-DROID"))
    cfg = target / "config.cfg"
    cfg.write_text(cfg.read_text() + "\nset timeout=5\n")

if __name__ == "__main__":
    configure("config/bootloaders/grub-pc", sys.argv[1] if len(sys.argv) > 1
              else "/usr/share/live/build/bootloaders")
