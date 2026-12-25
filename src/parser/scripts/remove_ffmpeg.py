"""Take FFmpeg out of the installed OpenCV wheel (parser design §12).

opencv-python-headless bundles FFmpeg to read and write video. The parser never does: Docling's table model uses cv2 to
resize, dilate and pad pictures. FFmpeg gets new vulnerabilities all the time and a wheel with the fix comes months
later, so the image ships OpenCV without it.

cv2's extension module links to FFmpeg's libraries and does not load when they are gone. Each is therefore replaced by
an empty library: the same file name and the function names cv2 asks it for, and no code. The libraries that only
FFmpeg used (its video codecs) are deleted. OpenCV's own files are not changed. The Dockerfile's build stage runs this
before the venv is copied to the runtime image. Standard library only.

    python scripts/remove_ffmpeg.py /opt/venv/lib/python3.12/site-packages

With OPENCV_VIDEOIO_PRIORITY_FFMPEG=0, which the image sets, cv2.VideoCapture and cv2.VideoWriter answer that they
cannot open the file. Without it a call to one ends the process: the names lead to memory that is not executable.
"""

import argparse
import re
import struct
import sys
from collections.abc import Iterator
from pathlib import Path

FFMPEG = re.compile(r"lib(avcodec|avdevice|avfilter|avformat|avutil|swresample|swscale)\b")

# The section types and dynamic tags of the ELF format (System V ABI, and GNU's symbol versions).
SECTION_DYNAMIC, SECTION_DYNSYM = 6, 11
SECTION_VERNEED, SECTION_VERSYM = 0x6FFFFFFE, 0x6FFFFFFF
NEEDED, HASH, STRTAB, SYMTAB, STRSZ, SYMENT, SONAME = 1, 4, 5, 6, 10, 11, 14
VERSYM, VERDEF, VERDEFNUM = 0x6FFFFFF0, 0x6FFFFFFC, 0x6FFFFFFD
GLOBAL_FUNCTION = 0x12
READ_WRITE = 6


class Library:
    """What the dynamic linker reads in a shared library: the libraries it needs and the names it asks them for."""

    def __init__(self, path: Path) -> None:
        self.data = path.read_bytes()
        if self.data[:6] != b"\x7fELF\x02\x01":
            raise SystemExit(f"{path} is not a 64-bit little-endian ELF file")
        (self.machine,) = struct.unpack_from("<H", self.data, 18)
        (table,) = struct.unpack_from("<Q", self.data, 40)
        size, count = struct.unpack_from("<HH", self.data, 58)
        self.sections = [struct.unpack_from("<IIQQQQIIQQ", self.data, table + n * size) for n in range(count)]

    def _section(self, kind: int) -> tuple[int, int, int]:
        """The section's offset and size, and the offset of its strings."""
        for _, section, _, _, offset, size, link, *_ in self.sections:
            if section == kind:
                return offset, size, self.sections[link][4]
        raise SystemExit(f"the ELF file has no section of type {kind:#x}")

    def _text(self, offset: int) -> str:
        return self.data[offset : self.data.index(b"\0", offset)].decode("ascii")

    def needed(self) -> list[str]:
        offset, size, strings = self._section(SECTION_DYNAMIC)
        entries = struct.iter_unpack("<QQ", self.data[offset : offset + size])
        return [self._text(strings + value) for tag, value in entries if tag == NEEDED]

    def _versions(self) -> Iterator[tuple[int, str, str]]:
        """Every version asked for: its index in the symbols, the library's file name, the version's name."""
        offset, _, strings = self._section(SECTION_VERNEED)
        step = -1
        while step:
            _, count, file, first, step = struct.unpack_from("<HHIII", self.data, offset)
            entry = offset + first
            for _ in range(count):
                _, _, index, name, following = struct.unpack_from("<IHHII", self.data, entry)
                yield index, self._text(strings + file), self._text(strings + name)
                entry += following
            offset += step

    def asks_for(self) -> dict[str, dict[str, list[str]]]:
        """Library file name → version → the names asked for."""
        wanted: dict[str, dict[str, list[str]]] = {}
        versions = {index: wanted.setdefault(file, {}).setdefault(name, []) for index, file, name in self._versions()}
        symbols, size, strings = self._section(SECTION_DYNSYM)
        indexes, _, _ = self._section(SECTION_VERSYM)
        for n in range(1, size // 24):
            name, _, _, section = struct.unpack_from("<IBBH", self.data, symbols + 24 * n)
            (index,) = struct.unpack_from("<H", self.data, indexes + 2 * n)
            if section == 0 and index in versions:
                versions[index].append(self._text(strings + name))
        return wanted


def _elf_hash(name: str) -> int:
    value = 0
    for byte in name.encode("ascii"):
        value = (value << 4) + byte
        value = (value ^ (value >> 24 & 0xF0)) & 0x0FFFFFFF
    return value


def empty_library(machine: int, file_name: str, versions: dict[str, list[str]]) -> bytes:
    """A shared library that defines the names of each version, all at one address in memory that is not executable."""
    strings = bytearray(b"\0")

    def text(value: str) -> int:
        strings.extend(value.encode("ascii") + b"\0")
        return len(strings) - len(value) - 1

    file = bytearray(232)  # the ELF header (64 bytes) and three program headers (56 each), filled in last

    def add(part: bytes) -> int:
        file.extend(bytes(-len(file) % 8))
        file.extend(part)
        return len(file) - len(part)

    names = [(text(name), index) for index, version in enumerate(versions, 2) for name in versions[version]]
    nowhere = add(bytes(8))
    symbol = struct.Struct("<IBBHQQ")
    symbols = add(bytes(24) + b"".join(symbol.pack(name, GLOBAL_FUNCTION, 0, 1, nowhere, 0) for name, _ in names))
    # One bucket whose chain runs through every symbol.
    chain = [0, *range(2, len(names) + 1), 0]
    hashes = add(struct.pack(f"<{3 + len(chain)}I", 1, len(chain), 1, *chain))
    version_of = add(struct.pack(f"<{1 + len(names)}H", 0, *(index for _, index in names)))
    # The versions defined: the first is the library itself. Each entry but the last gives the step to the next.
    definitions = b""
    for index, name in enumerate([file_name, *versions], 1):
        step = 28 if index <= len(versions) else 0
        definitions += struct.pack("<HHHHIIIII", 1, index == 1, index, 1, _elf_hash(name), 20, step, text(name), 0)
    own_name = text(file_name)
    string_table = add(bytes(strings))
    entries = [
        (SONAME, own_name),
        (HASH, hashes),
        (STRTAB, string_table),
        (SYMTAB, symbols),
        (STRSZ, len(strings)),
        (SYMENT, 24),
        (VERSYM, version_of),
        (VERDEF, add(definitions)),
        (VERDEFNUM, 1 + len(versions)),
        (0, 0),
    ]
    dynamic = add(b"".join(struct.pack("<QQ", *entry) for entry in entries))

    # The header of a shared library (3) whose three program headers follow it, without sections.
    file[:64] = struct.pack(
        "<16sHHIQQQIHHHHHH", b"\x7fELF\x02\x01\x01", 3, machine, 1, 0, 64, 0, 0, 64, 56, 3, 64, 0, 0
    )
    size = 16 * len(entries)
    program_header = struct.Struct("<IIQQQQQQ")
    file[64:232] = b"".join(
        [
            program_header.pack(1, READ_WRITE, 0, 0, 0, len(file), len(file), 0x10000),  # the whole file, in memory
            program_header.pack(2, READ_WRITE, dynamic, dynamic, dynamic, size, size, 8),  # the entries above
            program_header.pack(0x6474E551, READ_WRITE, 0, 0, 0, 0, 0, 16),  # asks for no executable stack
        ]
    )
    return bytes(file)


def remove_ffmpeg(site_packages: Path) -> list[str]:
    """Replace FFmpeg's libraries and delete those that only they used. The names of the files changed."""
    [module] = (site_packages / "cv2").glob("cv2*.so")
    libraries = site_packages / "opencv_python_headless.libs"
    cv2 = Library(module)
    ffmpeg = {name: versions for name, versions in cv2.asks_for().items() if FFMPEG.match(name)}
    if not ffmpeg:
        raise SystemExit(f"{module} links to no FFmpeg library: has the wheel changed?")
    changed = []
    for name, versions in ffmpeg.items():
        empty = empty_library(cv2.machine, name, versions)
        if (libraries / name).read_bytes() != empty:
            (libraries / name).write_bytes(empty)
            changed.append(name)

    loaded, queue = set(ffmpeg), [cv2]
    while queue:
        for name in queue.pop().needed():
            if name not in loaded and (libraries / name).is_file():
                loaded.add(name)
                queue.append(Library(libraries / name))
    for path in sorted(libraries.iterdir()):
        if path.name not in loaded:
            path.unlink()
            changed.append(path.name)
    left = [name for name in loaded if FFMPEG.match(name) and name not in ffmpeg]
    if left:
        raise SystemExit(f"FFmpeg is still there: {', '.join(left)}")
    return changed


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("site_packages", type=Path, help="the directory that holds cv2/")
    for name in remove_ffmpeg(parser.parse_args().site_packages):
        print(name)
    return 0


if __name__ == "__main__":
    sys.exit(main())
