"""OpenCV without FFmpeg (scripts/remove_ffmpeg.py, parser design §12).

On the installed wheel, copied: on a runner that is the wheel as published, in the image what the Dockerfile made of it.
"""

import os
import shutil
import subprocess
import sys
from importlib import util
from pathlib import Path

import pytest

from scripts import remove_ffmpeg

pytestmark = pytest.mark.skipif(sys.platform != "linux", reason="the Linux wheel, which the image installs")

SITE_PACKAGES = Path(util.find_spec("cv2").origin).resolve().parent.parent
IN_IMAGE = Path(__file__).resolve().parent.parent == Path("/app")

# What Docling's table model calls, and the codecs of pictures.
PICTURES = """
import hashlib, sys
import cv2, numpy
picture = numpy.random.default_rng(1).integers(0, 255, (431, 617, 3), dtype=numpy.uint8)
gray = cv2.cvtColor(picture, cv2.COLOR_BGR2GRAY)
results = [cv2.resize(picture, (448, 448), interpolation=way) for way in (cv2.INTER_LINEAR, cv2.INTER_AREA)]
results += [cv2.dilate(gray, numpy.ones((3, 3), numpy.uint8))]
results += [cv2.copyMakeBorder(gray, 2, 2, 2, 2, cv2.BORDER_CONSTANT)]
results += [cv2.imdecode(cv2.imencode(kind, picture)[1], cv2.IMREAD_COLOR) for kind in (".png", ".jpg", ".webp")]
print(cv2.__file__, hashlib.sha256(b"".join(result.tobytes() for result in results)).hexdigest())
"""
VIDEO = """
import sys
import cv2
print(cv2.VideoCapture(sys.argv[1]).isOpened())
print(cv2.VideoWriter(sys.argv[1] + ".avi", cv2.CAP_FFMPEG, 0, 25, (64, 64)).isOpened())
"""


def _run(code: str, site_packages: Path, *arguments: str, **environment: str) -> subprocess.CompletedProcess:
    paths = {"PYTHONPATH": str(site_packages), "OPENCV_VIDEOIO_PRIORITY_FFMPEG": "0"}
    return subprocess.run(  # noqa: S603 (the test's own code)
        [sys.executable, "-c", code, *arguments],
        env={**os.environ, **paths, **environment},
        capture_output=True,
        text=True,
    )


@pytest.fixture(scope="module")
def without(tmp_path_factory) -> tuple[Path, list[str]]:
    """A copy of the installed OpenCV with FFmpeg removed, and the names of the files that changed."""
    copy = tmp_path_factory.mktemp("site-packages")
    for name in ("cv2", "opencv_python_headless.libs"):
        shutil.copytree(SITE_PACKAGES / name, copy / name)
    return copy, remove_ffmpeg.remove_ffmpeg(copy)


def test_no_ffmpeg_is_left(without):
    copy, changed = without
    libraries = {path.name: path.read_bytes() for path in (copy / "opencv_python_headless.libs").iterdir()}
    ffmpeg = {name: data for name, data in libraries.items() if remove_ffmpeg.FFMPEG.match(name)}
    assert ffmpeg, "cv2 links to them, so the names stay"
    assert all(len(data) < 10_000 and b"FFmpeg" not in data for data in ffmpeg.values())
    assert not [name for name in libraries if name.startswith(("libvpx", "libdav1d", "libswresample"))]
    # The image was built with it: nothing is left to change. The published wheel has it all.
    assert changed == [] if IN_IMAGE else set(ffmpeg) < set(changed)


def test_pictures_give_the_same_results(without):
    copy, _ = without
    before, after = _run(PICTURES, SITE_PACKAGES), _run(PICTURES, copy)
    assert (before.returncode, after.returncode) == (0, 0), after.stderr
    (_, expected), (module, result) = before.stdout.split(), after.stdout.split()
    assert module.startswith(str(copy))
    assert result == expected


def test_a_video_is_refused(without, tmp_path):
    copy, _ = without
    video = tmp_path / "film.asf"
    video.write_bytes(bytes.fromhex("3026b2758e66cf11a6d900aa0062ce6c") + bytes(512))
    result = _run(VIDEO, copy, str(video))
    assert (result.returncode, result.stdout.split()) == (0, ["False", "False"]), result.stderr


@pytest.mark.skipif(not IN_IMAGE, reason="needs the built image (run in the image)")
def test_the_image_tells_opencv_to_leave_ffmpeg_alone():
    assert os.environ["OPENCV_VIDEOIO_PRIORITY_FFMPEG"] == "0"
