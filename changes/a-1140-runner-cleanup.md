- **CI runner host: old Docker leftovers are removed** (#1140): `scripts/ci/runner-docker-cleanup.sh` and its timer,
  installed on the runner host by hand (`docs/ci-runner.md`), remove old unused networks, stopped containers and test
  stacks, so cancelled jobs no longer use up Docker's address pools ("fully subnetted"). `release.yml`'s `build` and
  `verify.yml`'s `backend` prune old networks when they start, and `release.yml` removes its boot tests' stacks in an
  `if: always()` step.
