- **Assistant, Language model, and the admin assistant's *Model*:** a greyed-out model names the assistant's own AI
  gateway key only when the AI gateway checked that key, and the platform's key when it did not;
  `GET /api/gateway/models` says which in `availableTo` (#1605).
- **Admin assistant:** the card of a proposed draft change warns as the *Build* tab does for the same draft, checked
  as the assistant's AI gateway key (#1605).
- **Assistant audiences:** `admin-console`, the test panel's own client, can no longer be added to an assistant's
  audience, from the assistant or from the client; a change of apps on the *Access* tab drops one held
  from before (#1605).
- **Publication:** the plan says that the model's price is unknown, instead of a cost of 0, when an embedding model in
  it has no price in the model list (#1605).
- **Settings, Data protection:** the refusal of another history mode says that chat content is not stored yet, without a
  phase name (#1602).
- **Source page:** the start times in *Runs* and *Edit on the Topics tab* are at least 24 px high on narrow screens
  (WCAG 2.2, target size) (#1597).
