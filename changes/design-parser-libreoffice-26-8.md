- **Parser: Debian's glibc, OpenSSL and D-Bus fixes, and LibreOffice 26.8.3** (#1454): the parser image installs its
  Debian packages from the snapshot of 2026-12-09, which brings glibc 2.41-12+deb13u6, OpenSSL 3.5.10 and D-Bus
  1.16.6, the fixes the image scan asked for. From that snapshot on Debian's security archive carries LibreOffice
  26.8.3 in place of 25.2.3, so legacy `.doc`, `.xls` and `.ppt` files and RTF are now converted by LibreOffice 26.8.3,
  under the same memory and file-size limits as before. `kalla-parser` restarts with the new image when the stack is
  updated.
