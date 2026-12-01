- **The admin assistant's panel** (B-111, admin design §18.9): while `GET /api/admin-assistant/capabilities` says the
  assistant is on, the top bar has an *Assistant* button beside search and search lists it. From 1,280 px the panel is
  docked on the right beside the page (440 px, resizable 360–600 px with the pointer or the arrow keys, but never so
  wide that the page gets less room than at 1,280 px with 440 px); below that it is a drawer. It answers in a strict
  Markdown subset with links to admin pages only, shows what it checked and each answer's model, residency, tokens and
  cost, offers starter prompts for the page, sends the page's object as context (removable), says when a chat has gone
  on-prem only, and has *Scope*, *New chat* and *Stop*. Messages stay in memory: only the panel's open state and width
  are kept in the browser (`ume-assistant-panel`). Off, or when the capabilities can't be read, nothing of it shows.
  The answers come with B-109.
