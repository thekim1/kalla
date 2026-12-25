- **The parser image no longer contains FFmpeg** (#818, CVE-2026-154752). OpenCV's Python package bundles it for video,
  which the parser never reads, and no package with the fix has been released. The image build now puts empty libraries
  in FFmpeg's place. That takes away the fourteen known vulnerabilities in the image that are rated high or critical and
  have a fix, and all others in FFmpeg. Documents are read as before.
