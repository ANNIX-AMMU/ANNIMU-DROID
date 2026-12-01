#!/usr/bin/env python3
"""Regression: Docker must receive an existing caller-owned writable output mount."""
import os
import shutil
import subprocess
import tempfile
from pathlib import Path

source = Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory(prefix="annimu-output-test-") as tmp:
    root = Path(tmp)
    (root / "iso").mkdir()
    shutil.copyfile(source / "build.sh", root / "iso/build.sh")
    shutil.copyfile(source / "inputs.lock", root / "iso/inputs.lock")
    # Fake only the clean-checkout query and Docker invocation: no daemon/root required.
    bin_dir = root / "bin"
    bin_dir.mkdir()
    (bin_dir / "git").write_text("#!/bin/sh\nexit 0\n")
    (bin_dir / "docker").write_text('''#!/usr/bin/env python3
import os
import sys
from pathlib import Path
args = sys.argv[1:]
mounts = [args[i+1] for i, arg in enumerate(args) if arg == '-v']
output = Path(next(m[:-5] for m in mounts if m.endswith(':/out')))
assert output.is_dir(), 'Docker would create a root-owned output directory'
assert output.stat().st_uid == os.getuid(), 'output must belong to the caller'
assert f'ANNIMU_OUTPUT_UID={os.getuid()}' in args
assert f'ANNIMU_OUTPUT_GID={os.getgid()}' in args
(output / 'boot-bios.log').write_text('host log write succeeded\\n')
''')
    for script in bin_dir.iterdir():
        script.chmod(0o755)
    subprocess.run(["bash", str(root / "iso/build.sh")],
                   env=dict(os.environ, PATH=str(bin_dir)+os.pathsep+os.environ["PATH"]), check=True)
    assert (root / "dist/boot-bios.log").read_text() == "host log write succeeded\n"
print("PASS: caller-owned output mount and UID/GID forwarding")
