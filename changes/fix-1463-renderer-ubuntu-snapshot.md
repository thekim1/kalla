- **Renderer: Ubuntu's security fixes from a dated snapshot, Node pinned** (#1463): the renderer image upgrades its
  Ubuntu packages from a dated snapshot of Ubuntu's archive instead of the live one, which a cached release build never
  reached, and takes Node from NodeSource at an exact version. This release's renderer has Ubuntu's fixes up to
  2026-12-08, among them glibc 2.39-0ubuntu8.13 and dbus 1.14.10-4ubuntu4.2, and Node 26.15.0 (its security release of
  2026-12-07); `kalla-renderer` restarts with the new image when the stack is updated.
