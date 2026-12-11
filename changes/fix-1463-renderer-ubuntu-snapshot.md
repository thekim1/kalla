- **Renderer: Ubuntu's security fixes from a dated snapshot** (#1463): the renderer image upgrades its Ubuntu packages
  from a dated snapshot of Ubuntu's archive instead of the live one, which a cached release build never reached. This
  release's renderer has Ubuntu's fixes up to 2026-12-08, among them glibc 2.39-0ubuntu8.13 and dbus
  1.14.10-4ubuntu4.2; `kalla-renderer` restarts with the new image when the stack is updated.
