/** A line of a text diff: in both texts, only in the one before, or only in the one after. */
export interface DiffLine {
  kind: 'same' | 'removed' | 'added'
  text: string
}

/** A row as shown: a line, or a run of unchanged lines folded into their count. */
export type DiffRow = DiffLine | { kind: 'skipped'; count: number }

/** Past this many cells the middle of the diff is shown as removed, then added, rather than matched line by line. */
const MAX_CELLS = 1_000_000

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

function middle(a: string[], b: string[]): DiffLine[] {
  const removed = (text: string): DiffLine => ({ kind: 'removed', text })
  const added = (text: string): DiffLine => ({ kind: 'added', text })
  const n = a.length
  const m = b.length
  if (n * m > MAX_CELLS) return [...a.map(removed), ...b.map(added)]
  // lcs[i * (m + 1) + j]: the longest common subsequence of a[i..] and b[j..].
  const width = m + 1
  const lcs = new Uint32Array((n + 1) * width)
  for (let i = n - 1; i >= 0; i--) {
    for (let j = m - 1; j >= 0; j--) {
      lcs[i * width + j] = a[i] === b[j] ? lcs[(i + 1) * width + j + 1]! + 1 : Math.max(lcs[(i + 1) * width + j]!, lcs[i * width + j + 1]!)
    }
  }
  const out: DiffLine[] = []
  let i = 0
  let j = 0
  while (i < n && j < m) {
    if (a[i] === b[j]) {
      out.push({ kind: 'same', text: a[i]! })
      i++
      j++
    } else if (lcs[(i + 1) * width + j]! >= lcs[i * width + j + 1]!) {
      out.push(removed(a[i++]!))
    } else {
      out.push(added(b[j++]!))
    }
  }
  while (i < n) out.push(removed(a[i++]!))
  while (j < m) out.push(added(b[j++]!))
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
