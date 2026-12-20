import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { api } from '@/api'
import type { EvaluationRun, Pipeline, Publication, RunSummary, Source } from '@/api/types'
import { signedInAs } from '@/test/helpers'
import PublicationView from './PublicationView.vue'

const definition = { schema: 1, template: 'website', templateVersion: 1, params: {} }
const publication: Publication = {
  id: 'pub1', state: 'succeeded', lastError: null, pipelineId: 'p1', pipelineVersionId: 'v3', draftNumber: 3, draftState: 'draft', version: '17',
  published: false, superseded: false,
  plan: {
    pipelineVersionId: 'v3', documents: 1252, rekeyedOnly: 12, sources: [{ sourceId: 's1', documents: 1252 }],
    groups: [
      { fromStage: 'parse', documents: 60, parserPages: 900, embeddingTokens: 310_000, llmTokens: 0, estimatedMinutes: 60 },
      { fromStage: 'chunk', documents: 1180, parserPages: 0, embeddingTokens: 2_100_000, llmTokens: 0, estimatedMinutes: 25 },
    ],
    parserPages: 900, embeddingTokens: 2_410_000, llmTokens: 0, estimatedMinutes: 85, estimatedCostUsd: 0,
  },
}
const pipeline = (state: string, publishedAt: string | null): Pipeline => ({
  id: 'p1', name: 'website-bygglov', templateId: 'website', departmentId: 'd1', publishedVersionId: state === 'published' ? 'v3' : 'v2', version: '18',
  versions: [
    { id: 'v3', number: 3, state, definition, publishedAt },
    { id: 'v2', number: 2, state: state === 'draft' ? 'published' : 'superseded', definition, publishedAt: '2026-10-30T10:00:00Z' },
    { id: 'v1', number: 1, state: 'superseded', definition, publishedAt: '2026-10-01T10:00:00Z' },
  ],
})
const source = { id: 's1', name: 'umea.se/bygga', collectionId: 'c1' } as Source
const run = (state: string): RunSummary => ({
  id: 'r1', kind: 'sync', trigger: 'publish', state, phase: null, added: 0, updated: 0, unchanged: 0, deleted: 0, failed: 0, proposedDeletions: 0, costUsd: 0,
  startedAt: '2026-11-02T08:01:00Z', finishedAt: state === 'running' ? null : '2026-11-02T08:30:00Z',
})
const evalRun = (id: string, recall: number, compared: string | null, startedAt: string): EvaluationRun => ({
  id, kind: 'publish-report', variant: 'hybrid', questionCount: 86, k: 5, found: 67, recallAtK: recall, mrr: 0.6, wins: 4, losses: 1, comparedRunId: compared,
  candidate: false, thresholdProposal: null, startedAt, finishedAt: startedAt, documentGone: null,
})

const confirmButton = (label: string) => [...document.body.querySelectorAll('button')].filter((b) => b.textContent?.trim() === label).at(-1)!

afterEach(() => vi.restoreAllMocks())

describe('Publication (admin design §6.6, §6.7)', () => {
  it('shows the plan and confirms it with the pipeline version; then follows the re-processing', async () => {
    signedInAs('rag-department-admin')
    const get = vi.spyOn(api.publications, 'get').mockResolvedValue(publication)
    vi.spyOn(api.pipelines, 'get').mockResolvedValue(pipeline('draft', null))
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    const runs = vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [run('running')], next: null })
    const confirm = vi.spyOn(api.publications, 'confirm').mockImplementation(async () => {
      get.mockResolvedValue({ ...publication, published: true })
      vi.spyOn(api.pipelines, 'get').mockResolvedValue(pipeline('published', '2026-11-02T08:00:00Z'))
      return { ...publication, published: true }
    })
    const wrapper = mount(PublicationView, { props: { id: 'pub1' }, attachTo: document.body })
    await flushPromises()

    const plan = wrapper.get('[data-test=plan]').text().replace(/\u00a0/g, ' ')
    expect(plan).toContain('Starts from')
    expect(wrapper.get('[data-test=plan] tfoot').text().replace(/\u00a0/g, ' ')).toContain('~1 h 25 min')
    expect(plan).toContain('12 documents need no new work.')
    expect(wrapper.get('[data-test=affected]').text()).toContain('umea.se/bygga')
    expect(runs).not.toHaveBeenCalled()

    await wrapper.get('[data-test=confirm]').trigger('click')
    await flushPromises()
    confirmButton('Confirm').click()
    await flushPromises()
    expect(confirm).toHaveBeenCalledWith('pub1', '17')
    expect(wrapper.get('[data-test=state]').text()).toBe('Published')
    expect(wrapper.get('[data-test=affected]').text()).toContain('Running')
    expect(wrapper.get('[data-test=report]').text()).toContain('The sources have been processing again since')
    wrapper.unmount()
  })

  it('shows the evaluation report after the re-processing and rolls back to the version published before', async () => {
    signedInAs('rag-pipeline-editor')
    vi.spyOn(api.publications, 'get').mockResolvedValue({ ...publication, published: true, draftState: 'published' })
    vi.spyOn(api.pipelines, 'get').mockResolvedValue(pipeline('published', '2026-11-02T08:00:00Z'))
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [run('succeeded')], next: null })
    vi.spyOn(api.collections, 'evaluation').mockResolvedValue({
      hasSet: true, questions: [],
      latestRuns: [evalRun('e2', 0.78, 'e1', '2026-11-02T08:31:00Z'), evalRun('e1', 0.72, null, '2026-10-30T10:30:00Z')],
    })
    const rollback = vi.spyOn(api.pipelines, 'rollback').mockResolvedValue(pipeline('superseded', '2026-11-02T08:00:00Z'))
    const wrapper = mount(PublicationView, { props: { id: 'pub1' }, attachTo: document.body })
    await flushPromises()

    const report = wrapper.get('[data-test=report]').text()
    expect(report).toContain('Accuracy 0,78 · 86 questions')
    expect(report).toContain('Before: 0,72 · 4 better, 1 worse')
    expect(wrapper.find('[data-test=confirm]').exists()).toBe(false)
    // No Keep: it stored nothing, and doing nothing keeps the publication (admin design §6.6 step 5; #1271 point 11).
    expect(wrapper.find('[data-test=keep]').exists()).toBe(false)
    expect(wrapper.findAll('[data-test=report] button').map((b) => b.text())).toEqual(['Restore'])
    expect(wrapper.get('[data-test=stays]').text()).toBe('The change stays published unless you restore the version before it.')

    await wrapper.get('[data-test=rollback]').trigger('click')
    await flushPromises()
    expect(document.body.textContent).toContain('Version 2 is published again and the sources are processed again.')
    confirmButton('Restore').click()
    await flushPromises()
    expect(rollback).toHaveBeenCalledWith('p1', { versionId: 'v2', version: '18' })
    wrapper.unmount()
  })

  it('shows a plan without groups as one sentence and keeps Confirm available (the version is still published)', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.publications, 'get').mockResolvedValue({ ...publication, plan: { ...publication.plan!, documents: 1240, rekeyedOnly: 1240, groups: [], parserPages: 0, embeddingTokens: 0, estimatedMinutes: 0 } })
    vi.spyOn(api.pipelines, 'get').mockResolvedValue(pipeline('draft', null))
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    const confirm = vi.spyOn(api.publications, 'confirm').mockResolvedValue({ ...publication, published: true })
    const wrapper = mount(PublicationView, { props: { id: 'pub1' }, attachTo: document.body })
    await flushPromises()
    expect(wrapper.get('[data-test=plan-table]').text().replace(/\u00a0/g, ' ')).toBe('1 240 documents need no new work.')
    expect(wrapper.find('[data-test=plan] table').exists()).toBe(false)
    const button = wrapper.get('[data-test=confirm]')
    expect(button.attributes('disabled')).toBeUndefined()
    await button.trigger('click')
    await flushPromises()
    confirmButton('Confirm').click()
    await flushPromises()
    expect(confirm).toHaveBeenCalledWith('pub1', '17')
    wrapper.unmount()
  })

  it('says when a newer plan has replaced this one, and keeps a reader from confirming', async () => {
    signedInAs('rag-viewer')
    vi.spyOn(api.publications, 'get').mockResolvedValue({ ...publication, superseded: true })
    vi.spyOn(api.pipelines, 'get').mockResolvedValue(pipeline('draft', null))
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    const wrapper = mount(PublicationView, { props: { id: 'pub1' } })
    await flushPromises()
    expect(wrapper.text()).toContain('There is a newer plan for the same processing.')
    expect(wrapper.find('[data-test=confirm]').exists()).toBe(false)
    wrapper.unmount()
  })
})
