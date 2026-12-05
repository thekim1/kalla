# The handbook: how it is laid out and written

The handbook is Källa's documentation for the people who use the admin UI, as Markdown in this folder (admin design
§19; Decisions "Handbook"). This README is for writers: it states the rules of admin design §19.2 and how the
generator and the checks keep them.

## Who reads the handbook?

The handbook is read in three places from the same files. The admin image carries it, and each deployment ingests it
into a built-in knowledge base that the admin assistant searches (`search_handbook`) and Help in the admin UI shows
(`/help`). The website publishes it beside the documentation. A section is read alone in all three: by a person who
skims, and as one search hit by the assistant. That is why every rule here makes a section stand on its own.

## Which folder does a file go in?

Each file is about one topic, and its folder says what kind of topic it is:

| Folder | One file per | Written by | `kind` |
|---|---|---|---|
| `pages/` | admin route and tab | a person, from a generated skeleton | `page` |
| `reference/` | code table | `scripts/handbook/generate.py`, never by hand | `reference` |
| `tasks/` | thing to do | a person, after the first release of the handbook | `task` |
| `concepts/` | idea | a person, after the first release of the handbook | `concept` |
| `troubleshooting/` | symptom | a person, after the first release of the handbook | `troubleshooting` |
| `operations/` | `docs/` page | the `docs/` pages as they are | `operations` |

The search is not switched on in a release before every page file and the generated reference exist.

## How do the operations pages get into the handbook?

The operations pages are the `docs/` pages, kept where they are and not copied here. The generator lists every
`docs/*.md` file in the manifest as `operations/<name>.md` with `source: docs/<name>.md`, except the accessibility
statement and the team's own notes (`OPERATIONS_EXCLUDED` in `generate.py`). `generate.py --bundle` copies them to
`operations/` in the bundle the admin image carries; a change to a `docs/` page reaches the bundle with no step of its
own. Operations pages keep their own style and have no front matter; the checks of this folder do not apply to them,
but for a link's text on one line (rule 9), and `scripts/check-doc-refs.py` checks their links.

## How is a section written?

1. One topic per file, one question per `##` section of 100 to 350 words. A longer section is two questions.
2. Every section stands alone: it names its subject in its first sentence and never says "as above" or "this page".
3. Headings are questions or tasks in the user's words, such as `Why is Publish greyed out?` or
   `Share with another department`.

A section is the text from one heading to the next, at any level: a `###` field of a page file is a section of its
own, because the knowledge base cuts the file into chunks on its headings.

## How are the UI's words, steps and tables written?

4. The UI's own words, exactly, in italics; the check looks each marked label up in `labels.ts`.
5. Steps are numbered, one action each, with the result the user should see; a condition comes before the step it
   guards.
6. Tables are for reference only, and a row is readable alone.

Error messages are quoted, not marked: they live in `messages.ts`, and the check does not look them up.

## How is a UI label marked?

A label is marked with single asterisks, `*Publish draft*`, and nothing else uses single asterisks. Ordinary emphasis
and the Swedish words of a synonym use underscores, `_kunskapsbas_`, and strong emphasis uses double asterisks. The
check reads every single-asterisk span of a line (outside code spans) as a label and fails when no string of
`src/admin-ui/src/utils/labels.ts` matches it exactly. A text with a figure in it, such as `Needs attention (3)`,
matches by its fixed part: `*Needs attention*`. Copy a label from `labels.ts`, typographic apostrophes (’) included.

## How are synonyms, pictures and links written?

7. Synonyms once, in the `also` line of the front matter, with the Swedish words staff use, so that a Swedish question
   finds an English section through them. Name the symptoms too, the way a person asks about them (`inga dokument`,
   `inga betyg`, `byta förvaltning`): each _Why …?_ section's symptom in Swedish. The pipeline adds the `also` words to
   the keyword text of every chunk of the file; they are never shown.
8. No fact only in a picture.
9. A page file ends with Related. Links are relative Markdown links, written as they resolve in this repository: to
   another handbook file (`../reference/error-codes.md#not_found`) or to an operations page by its `docs/` path
   (`../../docs/runbook.md`). Help turns a link into `/help/…` and the website into its own address; both look the
   target up by its `source` in the manifest. A link must land in the bundle, so Help can open it: a link to code or
   to a design document fails the check. A link's text stays on one line: Help shows a link whose text spans a line
   break as raw text, so the check refuses it here and in the `docs/` pages the bundle holds.

## What goes in the front matter?

Every file but this README starts with front matter between two `---` lines:

| Field | Value |
|---|---|
| `title` | the file's title, as its `#` heading says it |
| `kind` | `page`, `task`, `concept`, `reference` or `troubleshooting`, as its folder says |
| `route` | a page file's admin route by name, with its tab as `?tab=`: `assistant?tab=quality` |
| `policy` | the least policy that sees or can do what the file describes, a policy of `contracts/admin/v1/permissions.json` |
| `topics` | the knowledge base's topics: lower case letters, digits and hyphens |
| `also` | synonyms, the Swedish ones included |
| `since` | the release the file first ships in |
| `generated` | `true` for the files of `reference/`, `false` for every other |
| `sources` | a generated file's sources (written by the generator) |

The front matter is plain YAML of one kind: one `key: value` per line, a list as `[a, b]` on one line, and a value
with `: ` or ` #` in it in double quotes. The pipeline maps `topics` to the knowledge base's topics and `kind`,
`policy` and `route` to chunk metadata.

## What sections does a page file have?

A page file has these `##` sections, in this order, and ends with the last: What it is for · Who sees it · What is on
it · What you can do here · When something looks wrong · Related. What is on it has one `###` per field, button or
state: what it means, its default, its limits and the validation code it can raise. A skeleton's open points are
marked `TODO`; a `TODO` fails the release check, not the pull request. The assistants' page files
(`pages/assistants.md` and `pages/assistant-*.md`) are the pattern for the others.

## Where does a page file come from?

A page file starts as a skeleton that `generate.py --pages` writes, one per admin route, or one per tab of a route
whose page has tabs: `pages/<route>.md` with the route `<route>`, or `pages/<route>-<tab>.md` with the route
`<route>?tab=<tab>`. A part of a tab that people ask about by name gets a file of its own, `pages/<route>-<part>.md`,
listed in `PAGE_PARTS` (the assistant's test panel). The skeleton holds the front matter, the fixed sections and one
`###` per field, button, column and state the page's view and its own components show, each a `TODO`.

The generator writes a skeleton only where no page file exists, so it never overwrites a person's text; from then on the
file is the writer's, front matter included, and `generate.py --check` does not compare it with anything. A new route or
tab fails `check.py` until its page file exists: run `generate.py --pages`. The routes that need no page file, each with
its reason, are `ROUTES_WITHOUT_PAGE` in `generate.py`.

## How is the reference generated?

`scripts/handbook/generate.py` writes every file of `reference/` from the code table it describes. Run it after
changing one of its sources (each file's `sources` names them) and commit what it writes; `generate.py --check` fails,
naming the file, when a generated file is stale. A source whose shape the generator does not know stops it with a
message naming the source. To change a generated text, change the code table or the generator, never the file.

## What does the manifest hold?

`manifest.json` holds the handbook's version and, per file of the bundle, its `path` in the bundle, its `source` in
this repository and the SHA-256 of its content with LF line ends. It is not committed: `generate.py --bundle <dir>
--version X.Y.Z` writes it into a bundle only, which the release does for the image and a Debug build of the AppHost for
the development stack (`0.0.0-local`). The other modes build it in memory, so a file the bundle cannot take fails them
too. On start, `kalla-admin` compares the manifest with what it stored and ingests the files whose hash changed.

## What do the checks enforce?

`scripts/handbook/check.py` and `generate.py --check` run in the guard job of `.github/workflows/verify.yml`. Run them
before you push:

```bash
python3 -I scripts/handbook/generate.py --check
python3 -I scripts/handbook/check.py
```

The check fails on a page file's route that the router does not have, a marked label that is not in `labels.ts`, a
link that does not resolve or leaves the bundle, a link whose text spans a line break (here and in the bundled `docs/`
pages), a section above 600 words (above 350 is a warning), a second `#` heading or a skipped heading level, a section that starts with "above", "below" or "this page", front matter that is
missing or wrong, a page file without its sections, and a stale generated file. `--release` adds a
`TODO` in a page file. Every router route and tab must have a page file, and a page file's route must name a route
and, where the page has tabs, one of its tabs (`EVERY_ROUTE_HAS_A_PAGE`; `--every-route` forces it when it is off).

## Why is this README not in the bundle?

This README is for writers, not for the people the handbook serves, so it is left out of the manifest and needs no
front matter. The other checks apply to it: its headings, links, section lengths and marked labels.
