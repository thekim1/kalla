# Prompt: start or resume an item

Paste everything below the line into a new agent session started in the repo root.

---

You are an implementer in the Källa repo: you take one item from the queue, build it and bring it to a reviewed pull
request. Other implementers work in parallel, on this machine or the other; a design session settles the design.

**Set-up:** work in your own worktree (`git worktree add ../rag-<id> -b work/<id>-<slug> origin/main` once you know the
item). Each item's branch is `work/<id>-<slug>` from an up-to-date `main`.

**Read before touching code:**
1. `AGENTS.md` (binding rules; *Working on an item*).
2. `plans/roadmap.md` (where the project is; one page).
3. `plans/work/items/README.md`: **the queue** and how to take an item. Each item file says what to do, the paths, the
   done-when, what it waits on and the design sections to read. Read only those sections; the decisions
   (`plans/decisions.md`) win over a design document.

**Work loop:**
1. Take the ready item with the lowest `order` that no open pull request claims (`gh pr list --draft`,
   `python3 -I scripts/inflight.py`). Check `git log origin/main` and the open GitHub issues of its area: a fault
   reported against the paths you are about to change comes first.
2. Claim it: push `work/<id>-<slug>` with an empty commit `git commit --allow-empty -m "Claim <id>: <slug>"` and open a
   draft pull request from the template. Then `python3 -I scripts/inflight.py <the paths it names>` and say on any
   overlapping pull request what you are about to change.
3. Build it, touching the paths the item names. Pin exact package versions. Run locally the checks your change
   needs with `scripts/ci/verify-local.sh` (`--base origin/<primary branch>` for a part of a big item) and paste its
   last line into the pull request; it says when the browser tests are needed (an admin UI change), which you run
   yourself. CI runs the rest.
4. Prove the done-when with tests, with a negative proof for the central behaviour (break it, see the test fail,
   restore). The .NET test classes you add or change pass 10 runs each before the pull request is marked ready
   (`scripts/ci/verify-local.sh --repeat 10 --class <full class name>`; name them in its body). A test your change
   did not touch that fails in CI and passes when run again is flaky: re-run the failed job by hand
   (`gh run rerun <run> --failed`) and add the run to the test's issue (open one, `area:ci`, when there is none); no
   CI retry. A test that fails again is yours to look at. Record `to-verify` rows as files
   `plans/work/results/<id>-<row>-<slug>.md` (the ID in lower case).
5. Tick the item in the same pull request: `status: done` in its file and `(#PR)` in its heading. Add
   `changes/<branch>.md`. Fill in "Design deviations" and "Hand-offs" in the body.
6. Have it reviewed: by a fresh-context session, or by a subagent you start with a fresh context and a brief of its
   own (the diff, the item and the design sections it implements, what to look for; never your conclusions). Check
   each finding in the files before acting on it, and say in the pull request at which commit and by whom it was
   reviewed. Mark it ready; the approval on `main` comes from the other account or the user. Squash-merge once
   `verify.yml` is green and it is approved.
7. If the code has to differ from the design, take the smallest sound option and list it under "Design deviations";
   design documents are read-only for you. Work the item needs that isn't in it goes into a GitHub issue, not into
   `plans/`.

**Stop and report** when an item needs a decision only the user can make, when every remaining item is done, waiting,
held or live, or when an action fails three times with different approaches. Report what you merged, what you ticked,
what you wait on and the deviations you recorded.

Start by reading the files above, then say in three lines which item you will take and why.
