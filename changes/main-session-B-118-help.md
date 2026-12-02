- **Help in the admin UI** (B-118, admin design §19.4): `/help` lists the handbook's pages by group and `/help/<page>`
  shows one (the bundle path without `.md`, such as `/help/pages/assistants#what-it-is-for`), with a table of contents,
  links between handbook pages that stay in Help, the bundle's images and the handbook's version at the foot. Every page
  header's ⋯ menu has *Help*, which opens that page's handbook page, the shown tab's on a page with tabs. kalla-admin
  serves the bundle under `Handbook:Path` (default `handbook/` beside its binaries, where the image has it) at
  `GET /api/handbook` and `GET /api/handbook/files/{path}` to every signed-in role, only the files the manifest lists; a
  deployment without the bundle shows "Help is not available in this deployment". A search box on the contents and on
  each page searches the handbook's knowledge base (`POST /api/handbook/search`, the words in the body, not counted),
  shown while the handbook search is available. *Help* is also in the user menu and in the Ctrl K search, with every
  handbook page by its title.
