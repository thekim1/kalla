"""What the dated exceptions in scripts/audit/pip-audit-exceptions.txt rest on: the vulnerable code cannot be reached.

One test for each exception; it goes with the exception. It reads the installed environment: in the image, what the
image ships.
"""

import re
from pathlib import Path

import PIL

import ume_parser


def test_nothing_uses_pillows_imagemath():
    # CVE-2026-137940: ImageMath divides INT32_MIN by -1. Only Pillow's own modules may name it.
    pillow = Path(PIL.__file__).resolve().parent
    own = {pillow / "ImageMath.py", *pillow.glob("_imagingmath*.so")}
    files = [f for kind in ("*.py", "*.so") for f in pillow.parent.rglob(kind)]
    files += [*Path(ume_parser.__file__).resolve().parent.rglob("*.py")]
    assert own <= set(files), "the scan reads the installed packages"
    pattern = re.compile(rb"ImageMath|_imagingmath")
    users = [str(f) for f in files if f not in own and pattern.search(f.read_bytes())]
    assert users == []
