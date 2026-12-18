- **The worker image builds again** (#1565): it takes libatomic1 for the Playwright driver from a dated
  snapshot.ubuntu.com URL instead of archive.ubuntu.com, which dropped the pinned build when Ubuntu published a newer
  one. The library is the same file, checked against the same SHA-256.
