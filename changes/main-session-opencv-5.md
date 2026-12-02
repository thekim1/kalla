- **The parser takes opencv-python-headless 5.1.0.95** (#818): the wheel bundles FFmpeg 9.0.2 instead of 8.1.2, which
  clears the image scan's excepted FFmpeg findings of the 4.14 wheel and one more that the scanner added on 2026-11-28.
  Thirteen newer FFmpeg findings are fixed only in FFmpeg 9.1, which no opencv wheel ships yet: they are excepted
  until 2027-01-31, for the same reason as before (FFmpeg is reached only through video capture, which the parser
  never calls). The wheel no longer bundles OpenSSL 1.1.1k. Docling's calls into cv2 are unchanged. Nothing to do on
  upgrade.
