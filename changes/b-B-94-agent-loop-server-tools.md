- **Assistants call server tools and use skills in a chat turn** (B-94, part 1): the agent loop offers a directly linked
  tool, or a linked skill's tools, through the tool hub, which checks, limits, calls, normalises and audits every call.
  Skills within 4,000 estimated tokens are included in the prompt with their tools offered from the first step; above
  that the model sees a catalogue and loads a skill with `load_skill`, whose tools are offered from the next step.
  `read_skill_file` reads a loaded skill's reference files (tools design §3.8, §3.9, §5.2, §6.1, §6.6).
