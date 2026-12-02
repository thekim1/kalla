- **The admin assistant's key picker asks once** (admin design §18.9): `GET /api/gateway/keys/all` (platform
  admin) lists every department's assigned gateway keys, each department with its keys exactly as
  `GET /api/gateway/keys?departmentId=` lists them, so the *Admin assistant* section of Settings makes one request
  instead of one per department. A key of an inactive department is now listed, not selectable, with its reason; a
  key the gateway names no department for is not listed. The per-department route is unchanged.
