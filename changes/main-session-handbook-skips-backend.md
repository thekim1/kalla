- **CI:** a pull request that changes only `handbook/` no longer starts the `backend` job; the guard job checks the
  handbook, and no backend test reads it.
