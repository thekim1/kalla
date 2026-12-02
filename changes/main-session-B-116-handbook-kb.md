- **The handbook's built-in knowledge base** (B-116; admin design §19.1): on start kalla-admin creates the *Källa
  handbook* knowledge base and its *Handbook* upload source (fixed ids, no department, `public`, the default embedding
  profile) and keeps it in step with the bundle the image carries (`Handbook:Path`, default `handbook/` beside the
  binaries): new and changed Markdown files go in as an ordinary upload batch, files no longer listed are removed, and
  a start with the same manifest enqueues nothing. Without a bundle or an embedding profile it waits. Platform admins
  see it on *Knowledge bases*, marked *Built in*, read-only; nobody else sees it, and every change to it or its source
  (edit, share, publish, move, delete, pause, upload, link to an assistant) is refused with the new error code
  `collection_built_in`. `Collections.Kind` (`standard`, `handbook`) and `Collections.DepartmentId` nullable, with a
  check that only the one handbook has no department; the handbook's jobs and usage rows have no department and count
  in the platform-wide cost report only. The worker takes a Markdown file's front matter off its text and, for the
  handbook's files, maps `topics` to the chunks' topics and `kind`, `policy`, the admin route and the chunk's Help
  address (`/help/<page>#<section>`) to the new `Chunks.Metadata`. A development stack gets the bundle from a Debug
  build of the AppHost (`docs/local-development.md`).
- **Settings → Admin assistant → *Search the handbook*** (B-116): `Settings.AdminAssistant.Handbook`, `on` by
  default; off hides the handbook search and Help's search box (B-117, B-118), not the knowledge base.
