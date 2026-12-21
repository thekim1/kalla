- **Images:** the five .NET images (api, admin, worker, migrations, mcp-kommun) and the MCP server template are built on
  Microsoft's rebuild of `aspnet:10.0.16-noble-chiseled-extra` (`sha256:d423e62c…`), whose libc6 2.39-0ubuntu8.13 fixes
  CVE-2026-136270. The image scan's five exceptions for it stay until this release replaces the images it scans.
