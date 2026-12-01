- **The admin assistant links only the admin routes it was given** (admin §18.2, §18.9): each `tool_read` event lists
  in `routes[]` every admin route its tool result gave the model, and the panel keeps them in memory with the
  conversation, beside the page context sent. A link in an answer is a link only when its path, without the query, is
  one of those or one of the list pages (`/`, `/assistants`, `/collections`, `/costs`, `/feedback`, `/organisation`);
  any other admin path shows as its label in plain text, so a route the model built or mistyped never leads anywhere.
