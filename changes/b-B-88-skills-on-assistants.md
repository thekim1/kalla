- **Skills on assistants** (B-88): an assistant draft links skills (`skills: [{ skillId, excludedToolIds }]` on
  `PUT /api/assistants/{id}/draft`; absent keeps the links), checked on save as warnings and on publish and restore as
  refusals (V4, V12, and V34: a linked skill exists and is served). On the RAG path every linked skill's served body is
  appended to the system prompt as `<skill_content name="…">` in link order and counts in the mandatory part; more than
  6,000 estimated tokens of bodies is refused (`skill_bodies_too_long`). kalla-api's snapshot carries the served
  versions, so serving or rolling back a skill reaches the next turn without republishing an assistant. The tag
  neutraliser now also breaks the skill and tool tags in sources. The detail carries `usesTools`, versions and the
  diff carry the skills, a copy keeps the skills the target department may use, and the test panel lists the skills
  it included.
