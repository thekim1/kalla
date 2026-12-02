/** A piece of a replaced line: text in both lines of the pair, or text only in this one (`changed`). */
export interface Segment {
  text: string
  changed: boolean
}

/**
 * A line of a text diff: in both texts, only in the one before, or only in the one after. A removed line paired with
 * the added line that replaces it carries its `segments`, so the words that differ can be marked inside it.
 */
export interface DiffLine {
  kind: 'same' | 'removed' | 'added'
  text: string
  segments?: Segment[]
}

/** A row as shown: a line, or a run of unchanged lines folded into their count. */
export type DiffRow = DiffLine | { kind: 'skipped'; count: number }

/** Past this many cells the middle of the diff is shown as removed, then added, rather than matched line by line. */
const MAX_CELLS = 1_000_000
/** A replaced line pair with more words than this, together, is shown as the plain pair, without its words marked. */
export const MAX_WORDS = 2_000

/** A value shown as a diff rather than side by side (admin design §18.13): more than one line, or a long one. */
export function isLongText(value: string | null): boolean {
  return value !== null && (value.includes('\n') || value.length > 120)
}

const linesOf = (text: string | null) => (text === null || text === '' ? [] : text.replace(/\r\n?/g, '\n').split('\n'))

/**
 * The line diff of `before` and `after` (null and empty are no lines): the common start and end, and between them the
 * longest common subsequence of lines, removals before additions where lines differ.
 */
export function lineDiff(before: string | null, after: string | null): DiffLine[] {
  const a = linesOf(before)
  const b = linesOf(after)
  let start = 0
  while (start < a.length && start < b.length && a[start] === b[start]) start++
  let endA = a.length
  let endB = b.length
  while (endA > start && endB > start && a[endA - 1] === b[endB - 1]) {
    endA--
    endB--
  }
  const same = (lines: string[]): DiffLine[] => lines.map((text) => ({ kind: 'same', text }))
  return [...same(a.slice(0, start)), ...middle(a.slice(start, endA), b.slice(start, endB)), ...same(a.slice(endA))]
}

type Step = 'same' | 'removed' | 'added'

/**
 * The longest-common-subsequence script of `a` and `b` (their common start and end already cut off by the caller), or
 * null past MAX_CELLS; removals before additions where they differ.
 */
function script(a: string[], b: string[]): Step[] | null {
  const n = a.length
  const m = b.length
  if (n * m > MAX_CELLS) return null
  // lcs[i * (m + 1) + j]: the longest common subsequence of a[i..] and b[j..].
  const width = m + 1
  const lcs = new Uint32Array((n + 1) * width)
  for (let i = n - 1; i >= 0; i--) {
    for (let j = m - 1; j >= 0; j--) {
      lcs[i * width + j] = a[i] === b[j] ? lcs[(i + 1) * width + j + 1]! + 1 : Math.max(lcs[(i + 1) * width + j]!, lcs[i * width + j + 1]!)
    }
  }
  const out: Step[] = []
  let i = 0
  let j = 0
  while (i < n && j < m) {
    if (a[i] === b[j]) {
      out.push('same')
      i++
      j++
    } else if (lcs[(i + 1) * width + j]! >= lcs[i * width + j + 1]!) {
      out.push('removed')
      i++
    } else {
      out.push('added')
      j++
    }
  }
  while (i++ < n) out.push('removed')
  while (j++ < m) out.push('added')
  return out
}

function middle(a: string[], b: string[]): DiffLine[] {
  const steps = script(a, b)
  if (!steps) return [...a.map((text): DiffLine => ({ kind: 'removed', text })), ...b.map((text): DiffLine => ({ kind: 'added', text }))]
  const out: DiffLine[] = []
  let i = 0
  let j = 0
  for (const step of steps) {
    if (step === 'same') {
      out.push({ kind: 'same', text: a[i++]! })
      j++
    } else if (step === 'removed') {
      out.push({ kind: 'removed', text: a[i++]! })
    } else {
      out.push({ kind: 'added', text: b[j++]! })
    }
  }
  return out
}

/** Words and the whitespace between them, in order, nothing dropped. */
const tokens = (line: string) => line.split(/(\s+)/).filter((t) => t !== '')
const isSpace = (token: string) => /^\s+$/.test(token)

/**
 * The pieces of `parts` by whether each is `changed`: adjacent pieces of one kind joined, and the whitespace at the
 * edges of a changed run left unmarked, so only words and the spaces between them are marked.
 */
function segmentsOf(parts: string[], changed: boolean[]): Segment[] {
  const out: Segment[] = []
  const push = (text: string, mark: boolean) => {
    if (!text) return
    const last = out[out.length - 1]
    if (last && last.changed === mark) last.text += text
    else out.push({ text, changed: mark })
  }
  // Runs of one kind first, so the whitespace between two marked words stays inside one mark.
  const runs: Segment[] = []
  parts.forEach((part, k) => {
    const last = runs[runs.length - 1]
    if (last && last.changed === changed[k]) last.text += part
    else runs.push({ text: part, changed: !!changed[k] })
  })
  for (const run of runs) {
    if (!run.changed) {
      push(run.text, false)
      continue
    }
    const [, lead = '', word = '', trail = ''] = /^(\s*)([\s\S]*?)(\s*)$/.exec(run.text) ?? []
    push(lead, false)
    push(word, true)
    push(trail, false)
  }
  return out
}

/**
 * The word diff of a replaced line pair: each line's pieces, the words only in it marked. Null when the pair has more
 * than MAX_WORDS words together or its middle is past MAX_CELLS (the plain pair is shown then), and when no word is
 * common to both (marking every word says nothing the plain pair does not).
 */
export function wordDiff(before: string, after: string): { removed: Segment[]; added: Segment[] } | null {
  const a = tokens(before)
  const b = tokens(after)
  if (a.filter((t) => !isSpace(t)).length + b.filter((t) => !isSpace(t)).length > MAX_WORDS) return null
  let start = 0
  while (start < a.length && start < b.length && a[start] === b[start]) start++
  let endA = a.length
  let endB = b.length
  while (endA > start && endB > start && a[endA - 1] === b[endB - 1]) {
    endA--
    endB--
  }
  const steps = script(a.slice(start, endA), b.slice(start, endB))
  if (!steps) return null
  const changedA = a.map(() => false)
  const changedB = b.map(() => false)
  let i = start
  let j = start
  for (const step of steps) {
    if (step === 'same') {
      i++
      j++
    } else if (step === 'removed') {
      changedA[i++] = true
    } else {
      changedB[j++] = true
    }
  }
  const common = a.some((t, k) => !changedA[k] && !isSpace(t))
  return common ? { removed: segmentsOf(a, changedA), added: segmentsOf(b, changedB) } : null
}

/**
 * The diff with each replaced line's words: in a run of removed lines followed by a run of added lines, the first
 * removed line pairs with the first added one, the second with the second, and so on; a line left without a partner,
 * and a pair wordDiff declines, stays as it is.
 */
export function withWords(lines: DiffLine[]): DiffLine[] {
  const out = lines.map((line) => ({ ...line }))
  for (let k = 0; k < out.length;) {
    if (out[k]!.kind !== 'removed') {
      k++
      continue
    }
    const removedStart = k
    while (k < out.length && out[k]!.kind === 'removed') k++
    const addedStart = k
    while (k < out.length && out[k]!.kind === 'added') k++
    const pairs = Math.min(addedStart - removedStart, k - addedStart)
    for (let p = 0; p < pairs; p++) {
      const removed = out[removedStart + p]!
      const added = out[addedStart + p]!
      const words = wordDiff(removed.text, added.text)
      if (!words) continue
      removed.segments = words.removed
      added.segments = words.added
    }
  }
  return out
}

/** The diff with each run of unchanged lines cut to `context` lines beside a change; the rest folded into a count. */
export function withContext(lines: DiffLine[], context = 2): DiffRow[] {
  const near = lines.map(() => false)
  lines.forEach((line, i) => {
    if (line.kind === 'same') return
    for (let k = Math.max(0, i - context); k <= Math.min(lines.length - 1, i + context); k++) near[k] = true
  })
  const rows: DiffRow[] = []
  let skipped = 0
  lines.forEach((line, i) => {
    if (near[i]) {
      if (skipped) rows.push({ kind: 'skipped', count: skipped })
      skipped = 0
      rows.push(line)
    } else {
      skipped++
    }
  })
  if (skipped) rows.push({ kind: 'skipped', count: skipped })
  return rows
}
