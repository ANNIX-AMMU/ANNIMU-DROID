#!/usr/bin/env python3
"""Boot BIOS and unsigned OVMF UEFI to a serial login; does not validate Android."""
import os
import selectors
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path

iso = str(Path(sys.argv[1]).resolve())
logs = Path(sys.argv[2] if len(sys.argv) > 2 else "dist")
logs.mkdir(parents=True, exist_ok=True)
for mode in ["bios", "uefi"]:
    with tempfile.TemporaryDirectory(prefix="annimu-qemu-") as tmp:
        args = ["qemu-system-x86_64", "-machine", "q35,accel=tcg", "-m", "2048",
                "-cpu", "max", "-smp", "2", "-display", "none", "-serial", "stdio", "-monitor", "none",
                "-no-reboot", "-boot", "d", "-cdrom", iso]
        if mode == "uefi":
            firmware = Path("/usr/share/OVMF")
            shutil.copyfile(firmware / "OVMF_VARS_4M.fd", tmp+"/vars.fd")
            args += ["-drive", f"if=pflash,format=raw,readonly=on,file={firmware}/OVMF_CODE_4M.fd",
                     "-drive", f"if=pflash,format=raw,file={tmp}/vars.fd"]
        proc = subprocess.Popen(args, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        selector = selectors.DefaultSelector()
        selector.register(proc.stdout, selectors.EVENT_READ)
        data = b""
        deadline = time.monotonic() + 600
        try:
            while time.monotonic() < deadline and proc.poll() is None:
                for key, _ in selector.select(timeout=1):
                    chunk = os.read(key.fileobj.fileno(), 65536)
                    if chunk:
                        data += chunk
                if b"annimu-droid login:" in data:
                    break
            else:
                raise RuntimeError(f"{mode}: no live serial login within 600s")
            print(f"PASS: {mode} reached live login")
        finally:
            proc.terminate()
            try:
                proc.wait(timeout=10)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait()
            selector.close()
            (logs / f"boot-{mode}.log").write_bytes(data)
