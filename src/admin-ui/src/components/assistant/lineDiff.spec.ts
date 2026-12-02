import { describe, expect, it } from 'vitest'
import { MAX_WORDS, isLongText, lineDiff, withContext, withWords, wordDiff, type Segment } from './lineDiff'

describe('the proposal card\'s line diff (admin design §18.13)', () => {
  it('keeps the common lines and puts a changed line\'s removal before its addition', () => {
    expect(lineDiff('a\nb\nc', 'a\nB\nc\nd')).toEqual([
      { kind: 'same', text: 'a' },
      { kind: 'removed', text: 'b' },
      { kind: 'added', text: 'B' },
      { kind: 'same', text: 'c' },
      { kind: 'added', text: 'd' },
    ])
  })

  it('treats null and empty as no lines, and CRLF as LF', () => {
    expect(lineDiff(null, 'x\r\ny')).toEqual([{ kind: 'added', text: 'x' }, { kind: 'added', text: 'y' }])
    expect(lineDiff('x', '')).toEqual([{ kind: 'removed', text: 'x' }])
  })

  it('matches lines that moved apart by the longest common subsequence', () => {
    const kinds = lineDiff('1\n2\n3\n4\n5', '1\nx\n3\ny\n5').map((l) => `${l.kind[0]}${l.text}`)
    expect(kinds).toEqual(['s1', 'r2', 'ax', 's3', 'r4', 'ay', 's5'])
  })

  it('folds unchanged runs to two lines beside each change', () => {
    const before = Array.from({ length: 20 }, (_, i) => `line ${i + 1}`)
    const after = [...before]
    after[9] = 'changed'
    const rows = withContext(lineDiff(before.join('\n'), after.join('\n')))
    expect(rows[0]).toEqual({ kind: 'skipped', count: 7 })
    expect(rows.slice(1, 7).map((r) => r.kind)).toEqual(['same', 'same', 'removed', 'added', 'same', 'same'])
    expect(rows[7]).toEqual({ kind: 'skipped', count: 8 })
  })

  it('calls a value long when it has a line break or more than 120 characters', () => {
    expect(isLongText(null)).toBe(false)
    expect(isLongText('Paused')).toBe(false)
    expect(isLongText('a\nb')).toBe(true)
    expect(isLongText('x'.repeat(121))).toBe(true)
  })
})

/** The pieces as `plain[marked]plain`. */
const marked = (segments: Segment[] | undefined) => segments?.map((s) => (s.changed ? `[${s.text}]` : s.text)).join('')
const paragraph = 'Answer questions about building permits in plain Swedish, name the page of umea.se you used, and never guess a fee or a deadline that the page does not state.'

describe('the proposal card\'s word diff of a replaced line (admin design §18.13)', () => {
  it('marks only a sentence appended to a one-line paragraph', () => {
    const lines = withWords(lineDiff(paragraph, `${paragraph} Offer the Kontaktcenter number when unsure.`))
    expect(lines.map((l) => l.kind)).toEqual(['removed', 'added'])
    expect(marked(lines[0]!.segments)).toBe(paragraph)
    expect(marked(lines[1]!.segments)).toBe(`${paragraph} [Offer the Kontaktcenter number when unsure.]`)
  })

  it('marks a changed word mid-line in both lines, leaving the spaces unmarked', () => {
    const words = wordDiff('Answer in plain Swedish and name the page.', 'Answer in simple Swedish and name the page.')!
    expect(marked(words.removed)).toBe('Answer in [plain] Swedish and name the page.')
    expect(marked(words.added)).toBe('Answer in [simple] Swedish and name the page.')
  })

  it('pairs removed and added lines in order within a run, and leaves a pure removal or addition as it was', () => {
    const lines = withWords(lineDiff('keep\none two\nthree four\nlast', 'keep\none 2\nlast\nnew line'))
    expect(lines.map((l) => [l.kind, marked(l.segments) ?? null])).toEqual([
      ['same', null],
      ['removed', 'one [two]'],
      ['removed', null],
      ['added', 'one [2]'],
      ['same', null],
      ['added', null],
    ])
  })

  it('shows a pair with no word in common, or one past the word limit, as the plain pair', () => {
    expect(wordDiff('alpha beta', 'gamma delta')).toBeNull()
    const long = Array.from({ length: MAX_WORDS / 2 + 1 }, (_, i) => `w${i}`).join(' ')
    expect(wordDiff(long, `${long} more`)).toBeNull()
    expect(withWords(lineDiff(long, `${long} more`)).every((l) => l.segments === undefined)).toBe(true)
  })

  it('keeps markup as the text it is', () => {
    const words = wordDiff('Use **bold** and <b>tags</b>.', 'Use **bold** and <i>tags</i>.')!
    expect(marked(words.added)).toBe('Use **bold** and [<i>tags</i>.]')
  })
})
