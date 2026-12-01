- **Skills in the admin API** (B-87, #1135): `/api/skills` creates a skill (a platform skill, with no department, by a
  platform admin only) with one draft: description, body, license, level, up to 20 text files under `references/` or
  `assets/`, up to 15 tool links, test questions as `evals/evals.json` and `kalla.json`, checked against the new
  `contracts/skill/v1/manifest.schema.json` (a `collections` member is refused). Saving refuses the format and limits
  of tools §3.1 and §3.4 (ASCII name, description ≤ 1,024, body ≤ 20,000 characters, reserved tags, paths, `scripts/`)
  with `skill_format` and returns the links' grants and levels as warnings; **validate** lists what publish would
  refuse; **publish** makes an immutable version whose label is greater than every existing one; **serve** and
  **rollback** re-check every assistant whose published version links the skill (V4, V5, V6, V12, V13, V14) and refuse
  with the list (`serve_breaks_assistants`); **retire**; and the share list, whose removal of a department is refused
  while one of its assistants links the skill. Audited as `create`, `update`, `draft.save`, `publish`, `serve`,
  `rollback`, `retire` and `share` on `skill`. *Settings → Role groups* gains **Skill editors** (`rag-skill-editor`).
