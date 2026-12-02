- **Admin UI: filter chips' focus ring goes round the whole chip** (user, 2026-12-02): a chip's focus ring was drawn
  round the select inside it and cut through the filter's name ("Kind:"). It now goes round the whole chip, and the ×'s
  ring stays inside the chip. A chip is at most 20rem wide, so a long value (an assistant's name) ends in "…" instead
  of widening the chip to its longest option.
