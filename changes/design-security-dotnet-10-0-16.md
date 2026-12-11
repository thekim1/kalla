- **Security updates: .NET 10.0.16 and the image scan's Debian fixes** (from the nightly audit): the services build on
  `aspnet:10.0.16` with the Microsoft packages at 10.0.16, the gateway's pins, and `Microsoft.Bcl.Cryptography` is
  pinned at 10.0.16 above the 10.0.2 that `Microsoft.IdentityModel.Tokens` brings in (GHSA-jhxf-6qff-p2jg, a .NET
  denial of service); the MCP server template follows. The aspnet base's libc6 (CVE-2026-136270) waits for
  Microsoft's rebuild of the image, excepted in the scan until 2026-12-28. The parser takes filelock 4.3.2 and uv
  0.13.13; its image's glibc and openssl fixes come with a newer LibreOffice (#1454). `kalla/clamav` builds on ClamAV
  1.4.7 (CVE-2026-76411, -76414, -76415, -76422) and `kalla/postgres` installs the fixed glibc and openssl over its
  base. **Rolling update: yes**; Postgres and ClamAV restart once.
