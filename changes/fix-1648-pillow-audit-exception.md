- **A dated audit exception for Pillow's CVE-2026-137940** (#1648): a crash in `ImageMath`, with no fixed version yet.
  Nothing in the parser image uses it, which a test now holds. The exception ends on 2027-01-31, or as soon as
  the advisory names a fixed version.
