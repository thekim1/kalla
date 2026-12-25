- **Portainer: five old volumes are no longer used:** `<stack>_rag-certs`, `<stack>_rag-secrets`, `<stack>_rag-blobs`,
  `<stack>_rag-openwebui-data` and `<stack>_rag-postgres-data`. In a stack first installed with 0.9.0 or later they are
  empty. In one that began before, they still hold its data from the day it was updated to Källa: uploads, chats and
  the database, so personal data. Nothing has read them since. When the stack runs on this release, remove them under
  *Volumes*.
