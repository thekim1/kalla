import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import raw from '../../../../../contracts/jobs/v1/preview.publish-plan.result.schema.json?raw'
import type { PublishPlan, PublishPlanGroup } from '@/api/types'
import { validateJson } from '@/test/jsonSchema'
import { formatUsdCost } from '@/utils/format'
import PublishPlanTable from './PublishPlanTable.vue'

const schema = JSON.parse(raw) as Record<string, unknown>

const group = (fromStage: string, documents: number, parserPages: number, embeddingTokens: number, estimatedMinutes: number, llmTokens = 0): PublishPlanGroup =>
  ({ fromStage, documents, parserPages, embeddingTokens, llmTokens, estimatedMinutes })

/** A result as the worker writes it (engine §12.2): the top-level forecasts are the groups' sums, documents adds rekeyedOnly. */
function plan(groups: PublishPlanGroup[], rekeyedOnly: number, estimatedCostUsd = 0): PublishPlan {
  const sum = (m: Exclude<keyof PublishPlanGroup, 'fromStage'>) => groups.reduce((s, g) => s + g[m], 0)
  const result: PublishPlan = {
    pipelineVersionId: '3f2c1d4e-5a6b-4c7d-8e9f-0a1b2c3d4e5f',
    documents: sum('documents') + rekeyedOnly,
    rekeyedOnly,
    groups,
    parserPages: sum('parserPages'),
    embeddingTokens: sum('embeddingTokens'),
    llmTokens: sum('llmTokens'),
    estimatedMinutes: sum('estimatedMinutes'),
    estimatedCostUsd,
    sources: [{ sourceId: '9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d', documents: sum('documents') + rekeyedOnly }],
  }
  expect(validateJson(schema, result), 'the fixture validates against preview.publish-plan.result.schema.json').toEqual([])
  return result
}

const text = (s: string) => s.replace(/\u00a0/g, ' ').replace(/\s+/g, ' ').trim()
const headers = (w: ReturnType<typeof mount>) => w.findAll('thead th').map((th) => text(th.text()))
const bodyRows = (w: ReturnType<typeof mount>) => w.findAll('tbody tr').map((tr) => tr.findAll('th, td').map((c) => text(c.find('.min-w-0').exists() ? c.get('.min-w-0').text() : c.text())))
const footRow = (w: ReturnType<typeof mount>) => w.get('tfoot tr').findAll('th, td').map((c) => text(c.find('.min-w-0').exists() ? c.get('.min-w-0').text() : c.text()))

describe('the publish plan as a table (admin design §6.6 step 2, B-102)', () => {
  it('the schema check rejects a result that breaks the contract', () => {
    expect(validateJson(schema, { pipelineVersionId: 'x', documents: -1, groups: [{ fromStage: 'publish' }], sources: [] })).toEqual(expect.arrayContaining([
      '$.rekeyedOnly: required', '$.pipelineVersionId: not a uuid', '$.documents: below 0', '$.groups[0].fromStage: publish is not one of fetch, scan, detect, parse, clean, chunk, personal-data, embed, index',
      '$.groups[0].documents: required',
    ]))
  })

  it('shows one row per group in the result\'s order under the step names, a dash for a zero, the total line, the cost and the re-keyed sentence', () => {
    const w = mount(PublishPlanTable, { props: { plan: plan([group('parse', 60, 900, 310_000, 60), group('chunk', 1180, 0, 2_100_000, 25)], 12, 1.5) } })
    expect(w.get('caption').text()).toBe('Documents processed again, by the step they start from')
    expect(headers(w)).toEqual(['Starts from', 'Documents', 'Pages to read', 'Embedding tokens', 'Time'])
    expect(bodyRows(w)).toEqual([
      ['Read', '60', '900', '310 000', '~1 h'],
      ['Passages', '1 180', '—', '2 100 000', '~25 min'],
    ])
    expect(footRow(w)).toEqual(['Total', '1 240', '900', '2 410 000', '~1 h 25 min'])
    // The dash is grey text (§5.12 rule 8), and nothing in the table is a link.
    expect(w.findAll('tbody tr')[1]!.findAll('td')[1]!.get('.min-w-0 .text-fg-3').text()).toBe('—')
    expect(w.findAll('table a, table button')).toHaveLength(0)
    expect(text(w.text())).toContain('Estimated cost')
    expect(text(w.get('[data-test=rekeyed]').text())).toBe('12 documents need no new work.')
    w.unmount()
  })

  it('says that the price is unknown instead of a cost when a model in the plan has none, and shows a free one as 0', () => {
    const cost = (p: PublishPlan) => {
      const w = mount(PublishPlanTable, { props: { plan: p } })
      const shown = text(w.get('dl dd').text())
      w.unmount()
      return shown
    }
    const priced = plan([group('chunk', 10, 0, 2_000_000, 1)], 0)
    const unpriced = { ...priced, estimatedCostUnknown: true }
    expect(validateJson(schema, unpriced)).toEqual([])
    expect(cost(unpriced)).toBe('The model’s price is unknown.')
    expect(cost(priced)).toBe(text(formatUsdCost(0)))
  })

  it('keeps the result\'s order, leaves out a column whose every value is zero, and shows LLM tokens only when a group has any', () => {
    const w = mount(PublishPlanTable, { props: { plan: plan([group('detect', 3, 0, 900, 2), group('clean', 40, 0, 12_000, 4), group('embed', 200, 0, 50_000, 7)], 0) } })
    expect(bodyRows(w).map((r) => r[0])).toEqual(['File type', 'Clean', 'Vectors'])
    expect(headers(w)).toEqual(['Starts from', 'Documents', 'Embedding tokens', 'Time'])
    expect(w.find('[data-test=rekeyed]').exists()).toBe(false)
    w.unmount()

    const withLlm = mount(PublishPlanTable, { props: { plan: plan([group('parse', 5, 20, 1000, 1, 0), group('chunk', 10, 0, 2000, 1, 4500)], 1) } })
    expect(headers(withLlm)).toEqual(['Starts from', 'Documents', 'Pages to read', 'Embedding tokens', 'LLM tokens', 'Time'])
    expect(bodyRows(withLlm)).toEqual([
      ['Read', '5', '20', '1 000', '—', '~1 min'],
      ['Passages', '10', '—', '2 000', '4 500', '~1 min'],
    ])
    expect(footRow(withLlm)).toEqual(['Total', '15', '20', '3 000', '4 500', '~2 min'])
    expect(text(withLlm.get('[data-test=rekeyed]').text())).toBe('1 document needs no new work.')
    withLlm.unmount()
  })

  it('shows a plan without groups as the re-keyed sentence alone', () => {
    const w = mount(PublishPlanTable, { props: { plan: plan([], 1240) } })
    expect(w.find('table').exists()).toBe(false)
    expect(text(w.text())).toBe('1 240 documents need no new work.')
    w.unmount()

    const empty = mount(PublishPlanTable, { props: { plan: plan([], 0) } })
    expect(text(empty.text())).toBe('No document needs new work.')
    empty.unmount()
  })
})
