# Accessibility statement: draft for the pilot

Källa, admin UI. The automated scope below is that of the accessibility tests as last changed on 2026-12-03. This is
a **draft for the pilot**, not a published or approved municipal statement (tillgänglighetsredogörelse). The
responsible unit, contact route, publication date and reporting routine are filled in before publication, and the
published statement is in Swedish (the repository's documents are in English).

**For:** the accessibility coordinator and whoever publishes the statement.

## Target and verified scope

The design target is WCAG 2.2 AA (including the 24 px target size of criterion 2.5.8), which contains the legal baseline
of DOS-lagen (2018:1937) and EN 301 549 (WCAG 2.1 AA). AAA rules are not checked. We **do not claim WCAG certification
or full conformance**: automated checks cannot decide every criterion.

Verified automatically by the browser tests (Playwright against a running stack, `tests/e2e`; the scope of
`tests/e2e/specs/accessibility.spec.ts` as of 2026-12-03):

- **Pilot journey:** a department administrator creates a knowledge base, adds a website, checks and previews it,
  fetches it, adds a test question, runs the evaluation, publishes the knowledge base, creates, tests and publishes an
  assistant and makes it available in Open WebUI; then the knowledge base is shared with the whole municipality and
  another department's assistant links it with a topic. Run twice: with the mouse, and with the **keyboard
  only** (Tab, Enter, Space and the arrow keys; tabs by the arrow keys as the ARIA tabs pattern says).
- **axe** rules for WCAG 2.2 A/AA and **target size** (2.5.8) on every routed page, in the three themes light, dark
  and Lumen: Home, the map (and its drawing view), *Knowledge bases*, *Assistants*, *Skills*, *Tool servers*,
  *Feedback*, the *Audit log*, *Organisation*, *Apps and keys* (and its keys tab), *Settings* (with its website
  fetching, data protection, site profiles and admin assistant sections), *Models*, *Help*, the no-access and
  not-found pages; and one knowledge base (with its *Quality* tab), source, run, assistant, skill (with its versions
  and sharing tabs) and tool server.
- **axe at several widths and themes** on the parts that change shape:
  - the user menu and its *Your access* dialog, in the three themes at 1,440, 390 and 320 px;
  - the admin assistant's panel and its proposal card in each state, in the three themes, docked at 1,600 px and as a
    drawer at 1,440, 390 and 320 px;
  - the publish plan, as a table and as one sentence, and *Help* (its contents, a page and its search results), in the
    three themes at 1,440, 390 and 320 px;
  - the skill pages and the tool server pages, with their dialogs, in the three themes at 1,280, 768 and 390 px;
  - the admin assistant's *Changes* switch and the audit log's origin filter, in the three themes at 1,280 and 390 px;
  - the ⋯ menu (a menu on a desktop, a sheet on a phone), the save bar, and the filter rows with the period picker
    open, at 1,280 and 390 px;
  - an assistant's five tabs and a knowledge base's six tabs at 1,280 px, and the assistant's test panel as a sheet at
    390 px;
  - the create-knowledge-base, create-assistant and add-source drawers.
- **Reflow** at 320 px and at 200 % text size on every routed page.
- **Keyboard and focus**: one main landmark and the main menu, focus to the page heading after navigation, the user
  menu (a menu button: the arrow keys, Enter to choose a theme, Esc back to the button), the skip link on small
  screens; *Help*, the skill pages and the tool server pages reached and used with the keyboard.
- **Forced colours and reduced motion** keep a visible focus indicator.
- **No Content-Security-Policy violations** during the pilot journey, the page scans and the admin assistant's panel.

Language: English, with Swedish names marked `lang="sv"`. **No screen reader (NVDA, VoiceOver) has been run against the
admin UI yet**; nothing in this document should be read as saying such a check was made. The screen-reader pass of
the pilot journey with NVDA is still to run, soon after the pilot starts: the statement was approved for the pilot on
2026-11-06 with this check still open. The sign-in provider (Keycloak, later Entra ID) needs its own review.

## Remaining manual checklist

| Check | Status |
|---|---|
| NVDA with Firefox or Chrome | Pilot journey: headings, landmarks, tables, live regions (job progress, "the answer is ready"), dialogs and focus return: **not done yet**; approved for the pilot without it (2026-11-06), to be run soon |
| Keyboard only | The pilot journey is automated; the other role journeys (pipeline editor, platform administrator) remain a manual check |
| Focus appearance, focus not obscured | All focus targets in drawers, dialogs and scrolled states (2.4.11, 2.4.13): manual check remains |
| Zoom and text spacing | 200 % text and 320 px are automated; real browser zoom to 400 % and 1.4.12 spacing remain |
| Authentication | MFA without cognitive tests, the identity provider's help and errors: reviewed with the identity provider |
| Session time | Warning and explicit extension, also with assistive technology and unsaved forms: manual check remains |
| Language and understanding | Plain language, instructions, errors, consequence texts before destructive actions: user test needed |
| Colour and contrast | Real states, hover, disabled, Windows high contrast: manual check remains |
| Pointer and touch | 24 x 24 px checked automatically; nothing needs drag (rows move with buttons, files by a file input) |

Criteria about pre-recorded or live audio and video do not apply: the admin UI has no such content. Record a changed
applicability if media is added.

## Reporting barriers and supervision

Before the pilot: the responsible unit, an accessible e-mail, phone or form, the response routine, alternative formats
and a link to DIGG's reporting route are filled in. **No invented contact details are given in this draft.** During the
pilot test, use the municipality's existing helpdesk.

See [WCAG 2.2](https://www.w3.org/TR/WCAG22/) and [DIGG](https://www.digg.se/digital-tillganglighet).
