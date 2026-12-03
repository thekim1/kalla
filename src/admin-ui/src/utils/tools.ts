import { isApiError } from '@/api/client'
import type { AgentLimits, BrokenAssistant, PinnedDefinition, ToolApproverKind, ToolDefinition } from '@/api/types'
import { ERROR_MESSAGES, formatMessage } from './messages'
import { mapFieldErrors, problemLines } from './problem'

// Tool servers in the admin UI (tools design §4.4, §4.5, §6.5; B-98): the definition diff an approver reads, which approvals a
// person can still give, and the agent loop's limits on the assistant page.

/** JSON with its object members sorted by name and two-space indents, so two definitions compare line by line. */
export function canonicalJson(value: unknown): string {
  const sort = (v: unknown): unknown => {
    if (Array.isArray(v)) return v.map(sort)
    if (v && typeof v === 'object') {
      return Object.fromEntries(Object.keys(v as Record<string, unknown>).sort().map((k) => [k, sort((v as Record<string, unknown>)[k])]))
    }
    return v
  }
  return value === undefined || value === null ? '' : JSON.stringify(sort(value), null, 2)
}

export interface DiffLine {
  kind: 'same' | 'removed' | 'added'
  text: string
}

/** A line diff of two texts (longest common subsequence): the lines only in `before` removed, those only in `after` added. */
export function lineDiff(before: string, after: string): DiffLine[] {
  const a = before ? before.split('\n') : []
  const b = after ? after.split('\n') : []
  const n = a.length
  const m = b.length
  const lcs: number[][] = Array.from({ length: n + 1 }, () => new Array<number>(m + 1).fill(0))
  for (let i = n - 1; i >= 0; i--) {
    for (let j = m - 1; j >= 0; j--) lcs[i]![j] = a[i] === b[j] ? lcs[i + 1]![j + 1]! + 1 : Math.max(lcs[i + 1]![j]!, lcs[i]![j + 1]!)
  }
  const out: DiffLine[] = []
  let i = 0
  let j = 0
  while (i < n && j < m) {
    if (a[i] === b[j]) {
      out.push({ kind: 'same', text: a[i]! })
      i++
      j++
    } else if (lcs[i + 1]![j]! >= lcs[i]![j + 1]!) out.push({ kind: 'removed', text: a[i++]! })
    else out.push({ kind: 'added', text: b[j++]! })
  }
  while (i < n) out.push({ kind: 'removed', text: a[i++]! })
  while (j < m) out.push({ kind: 'added', text: b[j++]! })
  return out
}

export type DefinitionField = 'title' | 'description' | 'inputSchema' | 'annotations'

export interface FieldDiff {
  field: DefinitionField
  lines: DiffLine[]
}

/**
 * What changed from the pinned definition to `definition` (tools design §4.4, re-approval after drift: description, schema,
 * annotations; the title too): one entry per member that differs, with its line diff. Empty when nothing a model reads changed.
 */
export function definitionDiff(definition: Pick<ToolDefinition, 'title' | 'description' | 'inputSchema' | 'annotations'>, pinned: PinnedDefinition): FieldDiff[] {
  const fields: [DefinitionField, string, string][] = [
    ['title', pinned.title ?? '', definition.title ?? ''],
    ['description', pinned.description ?? '', definition.description ?? ''],
    ['inputSchema', canonicalJson(pinned.inputSchema), canonicalJson(definition.inputSchema)],
    ['annotations', canonicalJson(pinned.annotations), canonicalJson(definition.annotations)],
  ]
  return fields.filter(([, before, after]) => before !== after).map(([field, before, after]) => ({ field, lines: lineDiff(before, after) }))
}

/** Who may give which approval (tools design §4.5); the API decides, this only hides what it would refuse outright. */
export interface ApprovalView {
  /** The kinds the definition still lacks. */
  missing: ToolApproverKind[]
  /** The kinds this person may give now. */
  canGive: ToolApproverKind[]
}

/**
 * The approvals of `definition` as `person` sees them: a new or drifted definition needs both kinds, a pre-registered one only
 * the platform admin's (the owner's upload stands for the other). A platform admin gives `platform-admin` to a read-only tool,
 * a listed system owner `system-owner`. The two-person rule (one person never gives both, nor approves their own upload) is
 * the API's: it answers `same_approver`, and the drawer shows that sentence.
 */
export function approvalView(definition: Pick<ToolDefinition, 'approvals' | 'preRegistered' | 'riskLevel'>, person: { platformAdmin: boolean; systemOwner: boolean }): ApprovalView {
  const given = new Set(definition.approvals.map((a) => a.approverKind))
  const needed: ToolApproverKind[] = definition.preRegistered ? ['platform-admin'] : ['platform-admin', 'system-owner']
  const missing = needed.filter((k) => !given.has(k))
  const canGive = missing.filter((k) => (k === 'platform-admin' ? person.platformAdmin && definition.riskLevel === 'read' : person.systemOwner))
  return { missing, canGive }
}

/** `Settings.Tools.AgentDefaults` and `AgentHardCaps`' code defaults (tools design §6.5; `AgentLimits` in Kalla.Domain). */
export const AGENT_LIMITS: { defaults: AgentLimits; caps: AgentLimits } = {
  defaults: { maxToolCalls: 8, maxSeconds: 60, maxCostUsd: 0.05, maxParallelCalls: 4 },
  caps: { maxToolCalls: 20, maxSeconds: 120, maxCostUsd: 0.25, maxParallelCalls: 4 },
}

export const LIMIT_FIELDS = ['maxToolCalls', 'maxSeconds', 'maxCostUsd', 'maxParallelCalls'] as const
export type LimitField = (typeof LIMIT_FIELDS)[number]

/** The limits stored in a version's `querySteps.agent`, null when it has none (the defaults apply). */
export function limitsOf(querySteps: Record<string, unknown> | undefined): AgentLimits | null {
  const agent = querySteps?.agent
  if (!agent || typeof agent !== 'object' || Array.isArray(agent)) return null
  const a = agent as Record<string, unknown>
  const num = (key: LimitField) => (typeof a[key] === 'number' ? (a[key] as number) : AGENT_LIMITS.defaults[key])
  return { maxToolCalls: num('maxToolCalls'), maxSeconds: num('maxSeconds'), maxCostUsd: num('maxCostUsd'), maxParallelCalls: num('maxParallelCalls') }
}

/** The smallest value of each limit (one call, one second, $0, one call at a time), as the API's floor. */
const FLOOR: AgentLimits = { maxToolCalls: 1, maxSeconds: 1, maxCostUsd: 0, maxParallelCalls: 1 }

/** The range a person may set (V14): up to the defaults, a platform admin up to the hard caps. */
export function limitRange(field: LimitField, platformAdmin: boolean): [number, number] {
  return [FLOOR[field], platformAdmin ? AGENT_LIMITS.caps[field] : AGENT_LIMITS.defaults[field]]
}

/**
 * The form's text values read as limits: each a number in its range (whole for all but the cost); `errors` names each field
 * that is not, so the form shows it before the API's `limit_above_default` or `limit_above_cap`.
 */
export function readLimits(values: Record<LimitField, string>, platformAdmin: boolean): { limits: AgentLimits | null; errors: Partial<Record<LimitField, [number, number]>> } {
  const errors: Partial<Record<LimitField, [number, number]>> = {}
  const out: Partial<AgentLimits> = {}
  for (const field of LIMIT_FIELDS) {
    const raw = values[field].trim().replace(',', '.')
    const value = Number(raw)
    const [min, max] = limitRange(field, platformAdmin)
    if (!raw || Number.isNaN(value) || value < min || value > max || (field !== 'maxCostUsd' && !Number.isInteger(value))) errors[field] = [min, max]
    else out[field] = value
  }
  return Object.keys(errors).length ? { limits: null, errors } : { limits: out as AgentLimits, errors }
}

/**
 * A refused tool change in lines: the refusal (with what it names), then, for `tool_change_breaks_assistants`, each assistant
 * the change would break with its problems (V5, V6, V12, V13).
 */
export function toolRefusal(error: unknown): string[] {
  // A refusal of the request's fields (a planned tools/list upload's `tools`, #1325) says what was wrong with them, in place
  // of the generic "check what you have filled in".
  const fields = isApiError(error) ? Object.keys(error.fieldErrors) : []
  const named = Object.values(mapFieldErrors(error, fields))
  const lines = named.length ? named : problemLines(error)
  const assistants = isApiError(error) ? (error.problem?.assistants as BrokenAssistant[] | undefined) : undefined
  for (const a of Array.isArray(assistants) ? assistants : []) {
    const problems = a.problems.map((p) => {
      const text = ERROR_MESSAGES[p.code] ? formatMessage(ERROR_MESSAGES[p.code]!, p.params ?? undefined) : p.code
      return p.affected.length ? `${text} (${p.affected.join(', ')})` : text
    })
    lines.push(`${a.name}: ${problems.join(' ')}`)
  }
  return lines
}
