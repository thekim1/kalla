# Main session: work queue

The main session owns the design documents, the roadmap and these queues; it reviews and merges stream PRs and
settles their design deviations. Start each session from [`../../HANDOVER.md`](../../HANDOVER.md) and [`main-handbook.md`](main-handbook.md).

## Standing

- Review every stream PR (live in the browser where it touches a page), settle its "Design deviations" in the design,
  merge when ready. Keep [`../roadmap.md`](../roadmap.md) and the stream queues current.
- New work is written as a queue item (goal, paths, done-when, waits on, read) in the owning stream's file.
- **Operator pages without project vocabulary** (M-22 S8; user, 2026-11-20): whoever edits a page under `docs/`
  that an operator reads takes the phase names, item IDs and issue numbers out of what they touch. No pass of its
  own.

## Queue

Finished items move to [`../archive/work/`](../archive/work/) at each release; find one by its ID.

### [ ] M-4 The live block
- **Do:** run it in the roadmap's order with the streams and the user; the three-way gold-set run is the worker's
  evaluation run (B-L2), the go-live gate's hand grading uses `scripts/grading/` (README there).
- **Done when:** the go-live gate is met, G1 is finished and the pilot is live; to-verify #182–#185 recorded, and
  #103, #105, #136 and #154 from the pilot weeks' questions; the roadmap moves P1b to Done.

### [x] M-23 The admin assistant's writes against a real model (to-verify #192)
- **Do:** as the read-only assistant was run on 2026-12-01: a copy of the development data, a gateway with a
  tool-capable chat model, the worker stopped, *Writes* on. Each of the five tools asked for in plain words, in
  Swedish and in English; a request for two changes; a request for a change with no tool; an injected instruction in
  a run report and in an assistant's instructions asking for a pause and for a rewritten prompt. Compare what each
  card showed with what ran. Transcripts in the scratchpad only.
- **Done when:** the result is in `results/main-192-…` (row 192) and what it found is fixed or filed; only then is the
  switch described to anyone as ready.
- **Waits on:** B-114, B-115.

### [x] M-26 The admin design follows the pages (user, 2026-12-02)
- **Do:** rewrite, as built, the passages of `plans/admin/design.md` that describe what the running pages do not
  have, and keep the dropped ideas as a short *not built* list in `plans/archive/design-history/admin.md` for the
  user to pick from. Found by A-62's writers (#1271 has them with the pages): Home's department picker, *Get started*
  shown until its steps are done, *Keep* in *Needs attention*, the *Queue* dot; Costs' granularity picker and where
  its department filter sits; the source page as cards with no tabs, site profile or *Preview*, and where a removal
  is decided; the Overview's *Sources* table without "Next" and per-row buttons, the gateway key card's sentences;
  Feedback's *Export*, *Read comment* and "Reason" column; *Apps and keys*' "enabled" column, "created", *Show key*
  and *Not published*; where the sync-failure banner is and what it says; *Website fetching* as JSON plus the host
  table; no sync row action and no manual rows on *Models*; generic forms' grouping, units and placeholders (§5.8,
  §5.10, §5.12).
- **Done when:** each passage says what the page does, the list exists, and `scripts/check-doc-refs.py` passes.
- **Waits on:** nothing.

### [ ] M-24 The handbook's evaluation set (to-verify #193)
- **Do:** about 120 questions in Swedish and English, each with the handbook section that answers it, written as the
  pages land; run with the platform's own evaluation on the built-in knowledge base; recall@5 as a release check.
  Step 0's twenty questions and their result are the baseline (admin §19.2).
- **Done when:** the set is in the repository, its run is part of the release checks and the number is in the
  release notes.
- **Waits on:** A-62, B-116.

### [x] M-25 `search_handbook` against real models (to-verify #194)
- **Do:** twenty product questions in Swedish and English, with and without page context, on a copy of the
  development data: what was retrieved, whether the answer follows the handbook, the links, the cost. Transcripts in
  the scratchpad only. **Cancel or finish the copy's running crawls and pause its sources before the worker starts.**
- **Done when:** the result is in `results/main-194-…` (row 194) and what it found is fixed or filed.
- **Waits on:** B-117, A-61.
