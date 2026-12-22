import type { PiiDecision } from '@/api/types'

// Which personal-data actions a document offers (admin design §5.5.2, §5.5.3; processing §9.5), one rule for the knowledge
// base's Documents tab and the source page's report. Who may use them (Manage) is the page's own check.

export type PiiAction = 'highlights' | 'approve' | 'false-positive' | 'reject'

/** Not reviewed (processing §9.5): a flagged set, held or live, with no current decision; Home counts the same rule. */
export const needsPiiDecision = (flagged: boolean, decision: PiiDecision | null): boolean => flagged && !decision

/**
 * The actions by state: all when a decision is needed (a re-flag clears the earlier decision, so it is needed again); the
 * undo decisions on a rejected document; Reject on an approved or false-positive one, to correct it; else none.
 */
export function piiActionsFor(flagged: boolean, decision: PiiDecision | null): PiiAction[] {
  if (needsPiiDecision(flagged, decision)) return ['highlights', 'approve', 'false-positive', 'reject']
  if (decision === 'rejected') return ['highlights', 'approve', 'false-positive']
  return decision ? ['highlights', 'reject'] : []
}
