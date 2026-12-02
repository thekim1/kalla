import { describe, expect, it } from 'vitest'
import { ApiError } from '@/api/client'
import { compareLabels, countQuestions, estimateTokens, fieldName, isVersionLabel, numbered, problemText, refusalLines } from './skills'

describe('the skill editor\'s rules (tools design §3.1, §3.4, §3.5)', () => {
  it('estimates tokens as ⌈characters ÷ 3⌉, as the API does', () => {
    expect([estimateTokens(''), estimateTokens('abc'), estimateTokens('abcd'), estimateTokens(null)]).toEqual([0, 1, 2, 0])
  })

  it('takes MAJOR.MINOR.PATCH labels only and compares them by number', () => {
    expect(['1.0.0', '10.2.33', ' 0.1.0 '].map(isVersionLabel)).toEqual([true, true, true])
    expect(['1.0', '1.0.0-rc1', '01.0.0', 'v1.0.0'].map(isVersionLabel)).toEqual([false, false, false, false])
    expect(compareLabels('1.10.0', '1.9.0')).toBeGreaterThan(0)
    expect(compareLabels('1.2.0', '1.2.0')).toBe(0)
    expect(compareLabels('0.9.9', '1.0.0')).toBeLessThan(0)
  })

  it('counts negative test questions and numbers the questions in order, other members kept', () => {
    const evals = [{ id: 7, prompt: 'a', kalla: { expect_skill: false } }, { id: 3, prompt: 'b' }]
    expect(countQuestions(evals)).toEqual({ total: 2, negative: 1 })
    expect(numbered({ skill_name: 'x', evals })).toEqual({ skill_name: 'x', evals: [{ id: 1, prompt: 'a', kalla: { expect_skill: false } }, { id: 2, prompt: 'b' }] })
  })

  it('says a problem in plain words with the objects it names, and an unknown code by its code', () => {
    expect(problemText({ code: 'skill_version_not_servable', params: { version: '1.0.0' }, affected: [] })).toBe('Version 1.0.0 cannot be served.')
    expect(problemText({ code: 'something_new', params: null, affected: ['a'] })).toBe('something_new (a)')
  })

  it('reads a refusal: format rules per field, else the problem with what it names', () => {
    const format = new ApiError(400, 'PUT', { errorCodes: { slug: [{ code: 'skill_format', params: { rule: 'r' } }], name: [{ code: 'skill_format', params: { rule: 'r' } }] } })
    // Each line keeps the field it names, so two refusals with the same rule stay two lines.
    expect(refusalLines(format)).toEqual(['Skill name for models: The skill breaks a format rule: r.', 'Name: The skill breaks a format rule: r.'])
    expect([fieldName('files[2].content'), fieldName('testQuestions.evals[0].kalla.expect_skill'), fieldName('description'), fieldName('other')])
      .toEqual(['File 3', 'Question 1', 'Description', 'other'])
    expect(refusalLines(new ApiError(409, 'POST', { code: 'skill_shared_in_use', affected: ['A (B)'] }))).toEqual([
      'Assistants of the departments you remove use the skill. Remove the skill from them first. (A (B))',
    ])
  })
})
