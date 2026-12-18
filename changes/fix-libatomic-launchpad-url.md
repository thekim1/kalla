- **The worker build downloads libatomic1 from Launchpad**: Ubuntu's archive pool dropped `14.2.0-4ubuntu2~24.04.1`
  once `~24.04.2` superseded it, so every worker publish failed with a 404. The worker image now ships
  `14.2.0-4ubuntu2~24.04.2` (SHA-256-pinned, as before) from Launchpad's file URL, which keeps every published version.
