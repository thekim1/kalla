- **CI for big items** (K-3): `verify.yml`'s heavy jobs run only on a pull request to `main` that is not a draft; a
  draft, and a pull request to another branch (a big item's part), run only the guard job (`changes, ownership,
  doc-refs`), which now runs on drafts too. `pages.yml`, `entra.yml` and `parser.yml` take only pull requests to
  `main`. A dispatch of `verify.yml` takes an optional input `base`: `main` runs only the jobs the branch's changes
  since `main` need. A big item no longer falls back to one draft with one commit per part.
