- **`scripts/ci/verify-local.sh`** (K-4): one command for the checks a change needs before a push. It runs
  `verify.yml`'s own path filter on the change, the guard job's checks, the build and only the backend test projects
  the change reaches in the project graph (every project for a package, build-file, contract or fixture change), the
  admin UI's lint, typecheck and Vitest, and prints one line for the pull request, saying when the browser tests are
  needed. `scripts/ci/backend-tests.sh` takes an optional list of test projects.
