- **The handbook's layout, generator and checks** (A-60): `handbook/` holds the documentation for the people who use
  the admin UI (admin design §19.2), with `handbook/README.md` stating the writing rules, the front matter and the
  folders. `scripts/handbook/generate.py` writes the reference from the code (error codes and messages, the V-rules,
  Needs attention kinds, settings, roles and policies, run states, failure reasons, deny codes, security events,
  metrics, the glossary) and `handbook/manifest.json` (per file its path, source and SHA-256; the `docs/` pages are
  listed as `operations/`). `scripts/handbook/check.py` checks routes, marked labels, links, section length, headings
  and front matter; both run in `verify.yml`'s guard job. The website publishes the handbook under `/docs/handbook/`.
  Nothing is searched yet.
