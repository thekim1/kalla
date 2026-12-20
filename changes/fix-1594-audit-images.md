- **The images take the fixes for the image scan's High findings** (#1594): Playwright 1.66.1 in the worker and the
  renderer (its driver's Node 26.15.1 fixes CVE-2026-143941, -143942, -143943 and -143948), and shadow's fix for
  CVE-2026-150246 (`login.defs` and `passwd`, and on the renderer `login`) in the Postgres, ClamAV, parser and renderer
  images.
