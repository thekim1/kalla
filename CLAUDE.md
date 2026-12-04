@AGENTS.md

## Claude Code

- When agents share one clone, give each its own worktree:
  `git worktree add ../rag-<id> -b work/<id>-<slug>`.
- A subagent's report is a claim. Check its diff and its evidence before merging or recording a result.
