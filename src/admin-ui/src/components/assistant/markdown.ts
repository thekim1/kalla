import type { Router } from 'vue-router'

/**
 * The strict Markdown subset of the assistant's answers (admin design §18.9): bold, italic, inline code, lists, tables and
 * links, parsed into a small tree that the panel renders as VNodes, never as HTML. Everything else stays text: raw HTML,
 * images, headings (their text, bold) and fenced code (as preformatted text). A link becomes a link only when
 * `adminRoute` accepts its target and `linkGiven` finds its path among those the conversation was given; the renderer
 * decides that, so the parser only parses.
 */

export type Inline =
  | { t: 'text'; v: string }
  | { t: 'code'; v: string }
  | { t: 'strong'; c: Inline[] }
  | { t: 'em'; c: Inline[] }
  /** A link or an image as written; an image is never shown as one. */
  | { t: 'link'; label: string; href: string; image: boolean }

export type Align = 'left' | 'center' | 'right' | null

export interface ListItem {
  content: Inline[]
  children: ListBlock[]
}

export interface ListBlock {
  t: 'list'
  ordered: boolean
  start: number
  items: ListItem[]
}

export type Block =
  | { t: 'paragraph'; lines: Inline[][] }
  | { t: 'pre'; v: string }
  | ListBlock
  | { t: 'table'; align: Align[]; head: Inline[][]; rows: Inline[][][] }

// ---------- Inline ----------

const PUNCTUATION = /[!-/:-@[-`{-~]/
const WORD = /[\p{L}\p{N}]/u

function closing(text: string, from: number, marker: string): number {
  let i = from
  while ((i = text.indexOf(marker, i)) >= 0) {
    if (text[i - 1] === '\\') {
      i += marker.length
      continue
    }
    // `**` inside a `*` span is not its closing marker.
    if (marker.length === 1 && text[i + 1] === marker) {
      i += 2
      continue
    }
    return i
  }
  return -1
}

/** `[label](target)` at `at` (the `[`): the label, the target and where it ends; null when it is not one. */
function linkAt(text: string, at: number): { label: string; href: string; end: number } | null {
  const close = text.indexOf(']', at + 1)
  if (close < 0 || text[close + 1] !== '(') return null
  const label = text.slice(at + 1, close)
  if (label.includes('[')) return null
  const end = text.indexOf(')', close + 2)
  if (end < 0) return null
  const href = text.slice(close + 2, end).trim()
  if (!href || /\s/.test(href)) return null
  return { label, href, end: end + 1 }
}

export function parseInline(text: string): Inline[] {
  const out: Inline[] = []
  let buffer = ''
  const flush = () => {
    if (buffer) out.push({ t: 'text', v: buffer })
    buffer = ''
  }
  let i = 0
  while (i < text.length) {
    const c = text[i]!
    if (c === '\\' && i + 1 < text.length && PUNCTUATION.test(text[i + 1]!)) {
      buffer += text[i + 1]
      i += 2
      continue
    }
    if (c === '`') {
      const end = text.indexOf('`', i + 1)
      if (end > i + 1) {
        flush()
        out.push({ t: 'code', v: text.slice(i + 1, end) })
        i = end + 1
        continue
      }
    }
    if (c === '[' || (c === '!' && text[i + 1] === '[')) {
      const image = c === '!'
      const link = linkAt(text, image ? i + 1 : i)
      if (link) {
        flush()
        out.push({ t: 'link', label: link.label, href: link.href, image })
        i = link.end
        continue
      }
    }
    if ((c === '*' || c === '_') && text[i + 1] === c) {
      const marker = c + c
      const end = closing(text, i + 2, marker)
      if (end > i + 2 && text[i + 2] !== ' ' && text[end - 1] !== ' ') {
        flush()
        out.push({ t: 'strong', c: parseInline(text.slice(i + 2, end)) })
        i = end + 2
        continue
      }
    } else if (c === '*' || c === '_') {
      // `_` only at word edges, so snake_case names stay as written.
      const opens = c === '*' || !WORD.test(text[i - 1] ?? '')
      const end = opens ? closing(text, i + 1, c) : -1
      if (end > i + 1 && text[i + 1] !== ' ' && text[end - 1] !== ' ' && (c === '*' || !WORD.test(text[end + 1] ?? ''))) {
        flush()
        out.push({ t: 'em', c: parseInline(text.slice(i + 1, end)) })
        i = end + 1
        continue
      }
    }
    buffer += c
    i++
  }
  flush()
  return out
}

// ---------- Blocks ----------

const LIST_ITEM = /^( *)([-*+]|\d{1,9}[.)])\s+(.*)$/
const TABLE_RULE = /^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$/
const FENCE = /^\s*(```|~~~)/
const HEADING = /^\s{0,3}#{1,6}\s+(.*?)\s*#*\s*$/

function cells(line: string): string[] {
  let row = line.trim()
  if (row.startsWith('|')) row = row.slice(1)
  if (row.endsWith('|') && !row.endsWith('\\|')) row = row.slice(0, -1)
  return row.split(/(?<!\\)\|/).map((cell) => cell.trim().replace(/\\\|/g, '|'))
}

function alignOf(cell: string): Align {
  const left = cell.startsWith(':')
  const right = cell.endsWith(':')
  return left && right ? 'center' : right ? 'right' : left ? 'left' : null
}

const isTableRow = (line: string) => line.trim().startsWith('|') || (line.includes('|') && line.trim().length > 1)

interface ListLine {
  indent: number
  ordered: boolean
  number: number
  text: string
}

function listLine(line: string): ListLine | null {
  const m = LIST_ITEM.exec(line)
  if (!m) return null
  const marker = m[2]!
  const ordered = /\d/.test(marker)
  return { indent: m[1]!.length, ordered, number: ordered ? Number.parseInt(marker, 10) : 1, text: m[3]! }
}

/** List lines into nested lists: a deeper indent starts a list inside the item above it. */
function buildList(lines: ListLine[]): ListBlock {
  const root: ListBlock = { t: 'list', ordered: lines[0]!.ordered, start: lines[0]!.number, items: [] }
  const stack: { indent: number; list: ListBlock }[] = [{ indent: lines[0]!.indent, list: root }]
  for (const line of lines) {
    while (stack.length > 1 && line.indent < stack[stack.length - 1]!.indent) stack.pop()
    let top = stack[stack.length - 1]!
    const parent = top.list.items[top.list.items.length - 1]
    if (line.indent > top.indent && parent) {
      const list: ListBlock = { t: 'list', ordered: line.ordered, start: line.number, items: [] }
      parent.children.push(list)
      stack.push({ indent: line.indent, list })
      top = stack[stack.length - 1]!
    }
    top.list.items.push({ content: parseInline(line.text), children: [] })
  }
  return root
}

/**
 * The answer's blocks. While it is `streaming`, a table row that has not ended yet, and a header row whose rule line has
 * not arrived, are left out until they are complete, so they do not show as a paragraph for a moment.
 */
export function parseMarkdown(source: string, streaming = false): Block[] {
  const lines = source.replace(/\r\n?/g, '\n').split('\n')
  if (streaming) {
    const row = (n: number) => (lines[n] ?? '').trim().startsWith('|')
    if (row(lines.length - 1)) lines.pop()
    // A header row still waiting for its rule line (the line after it may have begun, empty so far).
    const last = lines[lines.length - 1] === '' ? lines.length - 2 : lines.length - 1
    if (row(last) && !row(last - 1)) lines.splice(last)
  }
  const blocks: Block[] = []
  let paragraph: Inline[][] = []
  const endParagraph = () => {
    if (paragraph.length) blocks.push({ t: 'paragraph', lines: paragraph })
    paragraph = []
  }

  let i = 0
  while (i < lines.length) {
    const line = lines[i]!
    if (!line.trim()) {
      endParagraph()
      i++
      continue
    }
    if (FENCE.test(line)) {
      endParagraph()
      const fence = FENCE.exec(line)![1]!
      const body: string[] = []
      i++
      while (i < lines.length && !lines[i]!.trim().startsWith(fence)) body.push(lines[i++]!)
      i++
      blocks.push({ t: 'pre', v: body.join('\n') })
      continue
    }
    if (isTableRow(line) && i + 1 < lines.length && TABLE_RULE.test(lines[i + 1]!) && lines[i + 1]!.includes('-')) {
      endParagraph()
      const head = cells(line)
      const align = cells(lines[i + 1]!).map(alignOf)
      const rows: Inline[][][] = []
      i += 2
      while (i < lines.length && lines[i]!.trim() && isTableRow(lines[i]!)) {
        const row = cells(lines[i]!)
        rows.push(head.map((_, c) => parseInline(row[c] ?? '')))
        i++
      }
      blocks.push({ t: 'table', align: head.map((_, c) => align[c] ?? null), head: head.map((h) => parseInline(h)), rows })
      continue
    }
    if (listLine(line)) {
      endParagraph()
      const items: ListLine[] = []
      while (i < lines.length && lines[i]!.trim()) {
        const item = listLine(lines[i]!)
        if (item) items.push(item)
        else {
          // A line under an item, not an item itself, goes on with that item's text.
          const last = items[items.length - 1]!
          last.text = `${last.text} ${lines[i]!.trim()}`
        }
        i++
      }
      blocks.push(buildList(items))
      continue
    }
    const heading = HEADING.exec(line)
    if (heading) {
      endParagraph()
      blocks.push({ t: 'paragraph', lines: [[{ t: 'strong', c: parseInline(heading[1]!) }]] })
      i++
      continue
    }
    paragraph.push(parseInline(line))
    i++
  }
  endParagraph()
  return blocks
}

// ---------- Links ----------

/**
 * The admin route a link's target names, or null: only a same-origin path (`/…`, not `//…`, no scheme, no backslash,
 * no control character or space) that the router resolves to one of its pages, not the not-found page. Every other
 * target (http(s), mailto:, javascript:, data:, protocol-relative) is shown as text.
 */
export function adminRoute(router: Router, target: string): string | null {
  if (!target.startsWith('/') || target.startsWith('//')) return null
  // eslint-disable-next-line no-control-regex
  if (/[\\\s\u0000-\u001f\u007f]/.test(target)) return null
  try {
    const resolved = router.resolve(target)
    const page = resolved.matched[resolved.matched.length - 1]
    if (!page || resolved.name === 'not-found' || page.meta.public) return null
    return resolved.fullPath
  } catch {
    return null
  }
}

/** The admin's list pages, which an answer may link to without a tool having given them (admin design §18.9). */
export const LIST_PAGES: readonly string[] = ['/', '/assistants', '/collections', '/costs', '/feedback', '/organisation']

/** A route's path: without its query and its hash, as written otherwise. */
export function linkPath(route: string): string {
  return route.replace(/[?#].*$/s, '')
}

/**
 * The link guard (admin design §18.9): whether an admin route in an answer may be a link, because its path (without the
 * query and the hash, compared exactly) is one the conversation was given (`given`: the tool results' routes and the page
 * contexts sent) or one of the list pages. A path the model built or mistyped is not.
 */
export function linkGiven(target: string, given: ReadonlySet<string>): boolean {
  const path = linkPath(target)
  return given.has(path) || LIST_PAGES.includes(path)
}
