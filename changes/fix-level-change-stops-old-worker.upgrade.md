- **The old worker stops when the migration runs**: the migration `SourceLevelChange` changes a key that the worker of
  0.15.1 writes with, so `kalla-migrate` keeps that worker out of the database until the new one starts. Nothing has to
  be stopped by hand. Crawling and document processing pause for that time and then go on by themselves; chat, search
  and the admin UI answer meanwhile.
- **Going back to 0.15.1 takes the backup from before the update** (*Rolling back*): its worker does not start on the
  new schema.
