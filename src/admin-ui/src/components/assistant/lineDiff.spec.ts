import { describe, expect, it } from 'vitest'
import { isLongText, lineDiff, withContext } from './lineDiff'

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
