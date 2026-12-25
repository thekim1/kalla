import { describe, expect, it, vi } from 'vitest'
import { defineComponent, h } from 'vue'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { api } from '@/api'
import type { PiiReport, RunSummary, Source } from '@/api/types'
import { ApiError } from '@/api/client'
import { useUiStore } from '@/stores/ui'
import { PII_DECISION, SOURCE_EDIT, SOURCE_PAGE } from '@/utils/labels'
import { bffUser, closedFixture } from '@/test/fixtures'
import SourceView from './SourceView.vue'
import { openMenu, signedInAs } from '@/test/helpers'

const push = vi.fn()
vi.mock('vue-router', async (original) => ({ ...(await original<typeof import('vue-router')>()), useRouter: () => ({ push }) }))

const source: Source = {
  id: 's1', collectionId: 'c1', type: 'crawl', name: 'umea.se/bygga', classification: 'public', state: 'active',
  settings: { startUrls: ['https://www.umea.se/bygga'], maxPages: 2500 }, schedule: null, scheduleInForce: '0 1 * * 6',
  nextRunAt: '2099-11-28T00:44:00Z', pipelineId: 'p', containsThirdPartyText: true,
  updatedAt: '2026-11-01T10:00:00Z', updatedBy: null, version: '3',
}

function run(overrides: Partial<RunSummary>): RunSummary {
  return {
    id: 'r1', kind: 'sync', trigger: 'manual', state: 'succeeded', phase: null, added: 40, updated: 2, unchanged: 0, deleted: 1, failed: 3, proposedDeletions: 0,
    costUsd: 0, startedAt: '2026-11-01T01:12:00Z', finishedAt: '2026-11-01T01:20:00Z', ...overrides,
  }
}

type PiiRow = PiiReport['documents'][number]
const piiRow = (overrides: Partial<PiiRow> & Pick<PiiRow, 'documentId' | 'title' | 'state'>): PiiRow => ({
  url: null, displayName: null, previousVersionLive: false, counts: {}, rulesFired: 0, typesFired: [],
  piiClearedAt: null, flagged: true, nerPending: false, piiDecision: null, piiDecidedAt: null, piiDecidedBy: null, piiDecidedByName: null,
  piiFalsePositiveTypes: null, canonicalUrl: null, ...overrides,
})

describe('Source (admin design §5.5.3; #278 slice 2)', () => {
  it('has the primary action of its type and state, Pause beside Fetch now, and Delete in the ⋯ menu (§5.5.3, §5.12 rule 1)', async () => {
    const upload = vi.fn()
    const FilesPanel = defineComponent({ setup: (_, { expose }) => { expose({ upload }); return () => h('div') } })
    const header = async (roles: string[], overrides: Partial<Source>) => {
      signedInAs(...roles)
      vi.spyOn(api.sources, 'get').mockResolvedValue({ ...source, ...overrides })
      vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
      vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
      const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub, FilesPanel } } })
      await flushPromises()
      const h1 = wrapper.get('header')
      const result = {
        primary: h1.findAll('.bg-accent').map((b) => b.text().replace(/^[a-z_]+/, '')),
        pause: h1.find('[data-test=pause]').exists(),
        edit: h1.find('[data-test=edit-source]').exists(),
        menu: h1.find('[data-test=menu-button]').exists(),
      }
      if (h1.find('[data-test=upload-files]').exists()) await h1.get('[data-test=upload-files]').trigger('click')
      wrapper.unmount()
      return result
    }
    expect(await header(['rag-editor'], {})).toEqual({ primary: ['Fetch now'], pause: true, edit: false, menu: false })
    expect(await header(['rag-editor'], { type: 'url-list' })).toEqual({ primary: ['Fetch now'], pause: true, edit: false, menu: false })
    expect(await header(['rag-editor'], { type: 'upload', settings: {} })).toEqual({ primary: ['Upload files'], pause: false, edit: true, menu: false })
    // Only an upload source has Edit there: the others have it in their Settings card. Never without the right to edit.
    expect(await header(['rag-viewer'], { type: 'upload', settings: {} })).toEqual({ primary: [], pause: false, edit: false, menu: false })
    expect(upload).toHaveBeenCalledOnce() // Upload files opens the Files card's own picker
    expect(await header(['rag-editor'], { state: 'paused', nextRunAt: null })).toEqual({ primary: ['Resume'], pause: false, edit: false, menu: false })
    expect(await header(['rag-department-admin'], {})).toEqual({ primary: ['Fetch now'], pause: true, edit: false, menu: true })
    expect(await header(['rag-viewer'], {})).toEqual({ primary: [], pause: false, edit: false, menu: false })
  })

  it('shows the settings, runs with their counts, the personal-data report, and starts a sync', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    const runs = vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [run({})], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue({
      applies: true, piiMode: 'hold', collectionClassification: 'public', truncated: false,
      documents: [
        piiRow({
          documentId: 'e', title: 'Kontakt', state: 'live', counts: { phone: 4 }, rulesFired: 0, typesFired: [], piiDecision: 'approved',
          piiDecidedAt: '2026-11-23T09:00:00Z', piiDecidedBy: 'oid-anna', piiDecidedByName: 'Anna Berg',
        }),
        piiRow({ documentId: 'd', title: 'Protokoll', state: 'held', counts: { personnummer: 1, email: 3, emailExternal: 2 }, rulesFired: 2, typesFired: ['emailExternal', 'personnummer'] }),
      ],
    })
    const sync = vi.spyOn(api.sources, 'sync').mockResolvedValue({ jobId: 'j', runId: null, alreadyRunning: false, kind: 'sync' })

    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()

    expect(wrapper.get('[data-test=addresses]').text()).toBe('https://www.umea.se/bygga')
    // Engine design §9.6: the schedule in force, said to be the default, and when the next scheduled fetch starts.
    expect(wrapper.get('[data-test=schedule]').text()).toBe('Every Saturday night at 01:00 (the platform default)')
    expect(wrapper.get('[data-test=next-run]').text()).toMatch(/2099/)
    expect(wrapper.text()).toMatch(/2\s500/)
    expect(wrapper.text()).toContain('Done')
    expect(wrapper.text()).toContain('40 added, 2 changed, 1 removed')
    // "3 failed" links to the run's page (admin design §5.5.3).
    expect(wrapper.get('[data-test=run-failed]').text()).toBe('3 failed')
    expect(wrapper.getComponent<typeof RouterLinkStub>('[data-test=run-failed]').props('to')).toEqual({ name: 'run', params: { id: 'r1' } })
    // The personal-data report is a table folded by default, its summary counting the documents and those not reviewed,
    // not reviewed documents first (K-33).
    const report = wrapper.get('[data-test=pii]')
    expect(report.element.tagName).toBe('DETAILS')
    expect((report.element as HTMLDetailsElement).open).toBe(false)
    expect(wrapper.get('[data-test=pii-summary]').text()).toBe('Personal data (2 documents, 1 not reviewed)')
    expect(report.findAll('[data-test=pii-document]').map((d) => d.text())).toEqual(['Protokoll', 'Kontakt'])
    expect(report.text()).toContain('Kept out of the search')
    // #217: the stored fired types and the counts, as type names and numbers (never values).
    const fired = wrapper.findAll('[data-test=pii-fired]')
    expect(fired.map((f) => f.text())).toEqual(['External email addresses, Personal identity numbers'])
    expect(wrapper.findAll('[data-test=pii-counts]').map((c) => c.text())).toEqual([
      'Personal identity numbers: 1, Email addresses: 3, External email addresses: 2',
      'Phone numbers: 4',
    ])
    // K-33: the Decision column, with who decided by name and when; a flagged document without one is Not reviewed.
    expect(wrapper.get('[data-test=pii-not-reviewed-badge]').text()).toBe(SOURCE_PAGE.piiNotReviewed)
    expect(wrapper.get('[data-test=pii-decision]').text()).toContain(PII_DECISION.approved)
    expect(wrapper.get('[data-test=pii-decision]').text()).toContain('Anna Berg')
    // B-63: an editor (not Manage) gets no Show highlights or decisions.
    expect(wrapper.find('[data-test=pii-clear]').exists()).toBe(false)

    await wrapper.get('[data-test=sync]').trigger('click')
    await flushPromises()
    expect(sync).toHaveBeenCalledWith('s1')
    expect(runs).toHaveBeenCalledTimes(2) // the list reloads with the new run

    // A run row is a link to the run (§5.5.2 "Lists open as links"); a click elsewhere on the row opens it too.
    const row = wrapper.findAll('tbody tr')[0]!
    expect(row.getComponent(RouterLinkStub).props('to')).toEqual({ name: 'run', params: { id: 'r1' } })
    await row.findAll('td')[0]!.trigger('click')
    expect(push).toHaveBeenCalledWith({ name: 'run', params: { id: 'r1' } })
  })

  it('leads back through the breadcrumb and keeps each section title inside its card (admin design §5.12, Every page)', async () => {
    signedInAs('rag-viewer')
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    vi.spyOn(api.collections, 'get').mockResolvedValue({ id: 'c1', name: 'Bygga och bo' } as never)
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [run({})], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue({ applies: false } as never)
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()

    const crumbs = wrapper.get('[data-test=breadcrumb]')
    expect(crumbs.attributes('aria-label')).toBe('Breadcrumb')
    expect(wrapper.findAllComponents(RouterLinkStub).filter((l) => crumbs.element.contains(l.element)).map((l) => [l.text(), l.props('to')])).toEqual([
      ['Knowledge bases', { name: 'collections' }],
      ['Bygga och bo', { name: 'collection', params: { id: 'c1' } }],
    ])
    expect(wrapper.get('[data-test=runs]').get('h2').text()).toBe(SOURCE_PAGE.runs)
    wrapper.unmount()
  })

  it('says the personal-data report applies only to a public knowledge base, whatever the source keeps out (K-33)', async () => {
    signedInAs('rag-viewer')
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    vi.spyOn(api.collections, 'get').mockResolvedValue({ id: 'c1', name: 'Bygga och bo' } as never)
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport')
      .mockResolvedValueOnce({ applies: false, piiMode: 'report', collectionClassification: 'internal', documents: [], truncated: false })
    const onInternal = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    expect(onInternal.get('[data-test=pii-not-applies]').text()).toBe(SOURCE_PAGE.piiNotApplies)
    onInternal.unmount()
  })

  it('puts the kept documents and the quarantine in one card, Held and quarantined (admin design §5.7)', async () => {
    signedInAs('rag-viewer')
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub, HeldDocuments: true, SourceQuarantine: true } } })
    await flushPromises()
    const card = wrapper.get('[data-test=held-and-quarantined]')
    expect(card.get('h2').text()).toBe(SOURCE_PAGE.heldAndQuarantined)
    expect(card.find('held-documents-stub').exists()).toBe(true)
    expect(card.find('source-quarantine-stub').exists()).toBe(true)
    wrapper.unmount()
  })

  it('offers Manage the highlights and the decisions on a document not reviewed, shows each decision, and filters Not reviewed (B-63, K-33)', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    const all = {
      applies: true, piiMode: 'hold', collectionClassification: 'public' as const, truncated: false,
      documents: [
        piiRow({ documentId: 'd', title: 'Protokoll', state: 'held', counts: { personnummer: 1 }, rulesFired: 1, typesFired: ['personnummer'] }),
        piiRow({
          documentId: 'c', title: 'Kontakt', state: 'live', counts: { emailExternal: 1 }, rulesFired: 1, typesFired: ['emailExternal'], piiClearedAt: '2026-11-23T09:00:00Z',
          piiDecision: 'false_positive', piiDecidedAt: '2026-11-23T09:00:00Z', piiDecidedBy: 'oid-anna', piiFalsePositiveTypes: ['emailExternal'],
        }),
        // Cleared once, then a later version flagged above the decided counts: the review reopened (processing §9.5).
        piiRow({ documentId: 'r', title: 'Nyhet', state: 'held', previousVersionLive: true, counts: { personnummer: 2 }, rulesFired: 1, typesFired: ['personnummer'],
          piiClearedAt: '2026-11-20T09:00:00Z' }),
        // Held while its names are checked: it waits for the worker, not for a person.
        piiRow({ documentId: 'n', title: 'Lista', state: 'held', counts: {}, rulesFired: 0, typesFired: [], flagged: false, nerPending: true }),
      ],
    }
    const report = vi.spyOn(api.sources, 'piiReport').mockResolvedValueOnce(all)
      .mockResolvedValueOnce({ ...all, documents: all.documents.filter((d) => d.flagged && !d.piiDecision) })
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    expect(wrapper.findAll('[data-test=pii-clear]')).toHaveLength(2) // the two not reviewed; not the decided one, not the one waiting for NER
    expect(wrapper.findAll('[data-test=pii-false-positive]')).toHaveLength(2)
    const decided = wrapper.get('[data-test=pii-decision]')
    expect(decided.text()).toContain(PII_DECISION.false_positive)
    expect(decided.text()).toContain('oid-anna') // no name in the audit log: the subject
    expect(decided.text()).toContain(SOURCE_PAGE.piiFalsePositiveTypes(SOURCE_PAGE.piiTypes.emailExternal!))
    expect(wrapper.findAll('[data-test=pii-not-reviewed-badge]')).toHaveLength(2)
    expect(wrapper.get('[data-test=pii-ner-pending]').text()).toBe(SOURCE_PAGE.piiNerPending)
    expect(wrapper.get('[data-test=pii-summary]').text()).toBe('Personal data (4 documents, 2 not reviewed)')

    await wrapper.get('[data-test=pii-not-reviewed]').trigger('click')
    await flushPromises()
    expect(report).toHaveBeenLastCalledWith('s1', true)
    expect(wrapper.findAll('[data-test=pii-document]').map((d) => d.text())).toEqual(['Protokoll', 'Nyhet'])
    wrapper.unmount()
  })

  // The states of the review (admin design §5.5.3, processing §9.5): a wrong decision is corrected with Reject (#1639).
  it.each<[string, Partial<PiiRow>, string[]]>([
    ['needing a decision', { state: 'held' }, ['Show highlights', 'Approve', 'False positive', 'Reject']],
    ['approved', { piiDecision: 'approved' }, ['Show highlights', 'Reject']],
    ['a false positive', { piiDecision: 'false_positive', piiFalsePositiveTypes: ['phone'] }, ['Show highlights', 'Reject']],
    ['rejected', { state: 'held', piiDecision: 'rejected' }, ['Show highlights', 'Approve', 'False positive']],
    // Decided, and its later version held while its names are checked: not flagged.
    ['approved, its current version not flagged', { state: 'held', flagged: false, nerPending: true, typesFired: [], piiDecision: 'approved' }, ['Show highlights', 'Reject']],
    ['a false positive, its current version not flagged', { state: 'held', flagged: false, nerPending: true, typesFired: [], piiDecision: 'false_positive' }, ['Show highlights', 'Reject']],
    // A re-flag clears the decision and keeps the clearance: approved once, not reviewed again.
    ['approved but flagged anew', { state: 'held', piiClearedAt: '2026-11-20T09:00:00Z' }, ['Show highlights', 'Approve', 'False positive', 'Reject']],
    // In the report without either: held while its names are checked.
    ['without a decision or a flag', { state: 'held', flagged: false, nerPending: true, typesFired: [] }, []],
  ])('offers on a document %s the actions of its state, and an editor none', async (_, state, offered) => {
    const buttons = async (role: string) => {
      signedInAs(role)
      vi.spyOn(api.sources, 'get').mockResolvedValue(source)
      vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
      vi.spyOn(api.sources, 'piiReport').mockResolvedValue({
        applies: true, piiMode: 'hold', collectionClassification: 'public', truncated: false,
        documents: [piiRow({ documentId: 'd', title: 'Protokoll', state: 'live', typesFired: ['phone'], ...state })],
      })
      const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
      await flushPromises()
      expect(wrapper.get('[data-test=pii-document]').text()).toBe('Protokoll')
      const texts = wrapper.findAll('[data-test=pii] tbody button[data-test^=pii-]').map((b) => b.text())
      wrapper.unmount()
      return texts
    }
    expect(await buttons('rag-department-admin')).toEqual(offered)
    expect(await buttons('rag-editor')).toEqual([])
  })

  it('rejects an approved document from its row, which then says Rejected and offers the undo', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    const report = (overrides: Partial<PiiRow>): PiiReport => ({
      applies: true, piiMode: 'hold', collectionClassification: 'public', truncated: false,
      documents: [piiRow({ documentId: 'd', title: 'Protokoll', state: 'live', typesFired: ['phone'], piiDecision: 'approved', ...overrides })],
    })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValueOnce(report({})).mockResolvedValue(report({ state: 'held', piiDecision: 'rejected' }))
    const reject = vi.spyOn(api.documents, 'piiReject').mockResolvedValue({ jobId: 'r1' })
    vi.spyOn(api.jobs, 'get').mockResolvedValue({ id: 'r1', state: 'succeeded' } as never)
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } }, attachTo: document.body })
    await flushPromises()
    expect(wrapper.get('[data-test=pii-decision]').text()).toContain(PII_DECISION.approved)

    await wrapper.get('[data-test=pii-reject]').trigger('click')
    await flushPromises()
    const reason = document.body.querySelector<HTMLTextAreaElement>('#pii-reject-reason')!
    reason.value = 'Godkänt av misstag: en privatpersons nummer.'
    reason.dispatchEvent(new Event('input'))
    document.body.querySelector('#pii-reject-form')!.dispatchEvent(new Event('submit'))
    await flushPromises()
    await flushPromises()
    expect(reject).toHaveBeenCalledWith('d', 'Godkänt av misstag: en privatpersons nummer.')
    expect(wrapper.get('[data-test=pii-decision]').text()).toContain(PII_DECISION.rejected)
    expect(wrapper.findAll('[data-test=pii] tbody button[data-test^=pii-]').map((b) => b.text())).toEqual(['Show highlights', 'Approve', 'False positive'])
    wrapper.unmount()
    document.body.innerHTML = ''
  })

  it('lists a rejected document with its decision and offers only the undo, not Reject again', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue({
      applies: true, piiMode: 'hold', collectionClassification: 'public' as const, truncated: false,
      documents: [
        piiRow({ documentId: 'd', title: 'Protokoll', state: 'held', counts: { personnummer: 1 }, rulesFired: 1, typesFired: ['personnummer'] }),
        // Rejected: held, not flagged, never read as cleared (processing §9.5).
        piiRow({ documentId: 'x', title: 'Kontakt', state: 'held', counts: {}, rulesFired: 0, typesFired: [], flagged: false,
          piiDecision: 'rejected', piiDecidedAt: '2026-12-20T09:00:00Z', piiDecidedBy: 'oid-anna' }),
      ],
    })
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    expect(wrapper.findAll('[data-test=pii-clear]')).toHaveLength(2)
    expect(wrapper.findAll('[data-test=pii-reject]')).toHaveLength(1) // the one not reviewed; the rejected one has its undo only
    expect(wrapper.get('[data-test=pii-decision]').text()).toContain(PII_DECISION.rejected)
    expect(wrapper.get('[data-test=pii-summary]').text()).toBe('Personal data (2 documents, 1 not reviewed)')
    wrapper.unmount()
  })

  it('says a source’s own schedule as it is, and that a paused source has no next scheduled fetch (engine design §9.6)', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.sources, 'get').mockResolvedValue({ ...source, schedule: '0 6 * * 1-5', scheduleInForce: '0 6 * * 1-5', state: 'paused', nextRunAt: null })
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)

    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    expect(wrapper.get('[data-test=schedule]').text()).toBe('0 6 * * 1-5')
    expect(wrapper.get('[data-test=next-run]').text()).toBe('None: the source is paused')
  })

  it('says how many documents are stored with the class the source had before, until a run has brought the last one over', async () => {
    vi.useFakeTimers()
    try {
      signedInAs('rag-editor')
      const get = vi.spyOn(api.sources, 'get').mockResolvedValueOnce({ ...source, classification: 'internal', documentsAtOldLevel: 1200 })
        .mockResolvedValue({ ...source, classification: 'internal', documentsAtOldLevel: 0 })
      vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [run({ id: 'r1', state: 'running' })], next: null })
      vi.spyOn(api.runs, 'get').mockResolvedValue({ run: run({ id: 'r1', state: 'succeeded' }) } as never)
      vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
      const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
      await flushPromises()
      expect(wrapper.get('[data-test=old-level]').text().replace(/\u00a0/g, ' '))
        .toContain('1 200 documents are still stored with the information class the source had before. They are fetched again and stored as Internal.')

      await vi.advanceTimersByTimeAsync(3000)
      await flushPromises()
      expect(get).toHaveBeenCalledTimes(2)
      expect(wrapper.find('[data-test=old-level]').exists()).toBe(false)
      wrapper.unmount()
    } finally {
      vi.useRealTimers()
    }
  })

  it('follows the fetch that a new information class starts by itself', async () => {
    vi.useFakeTimers()
    try {
      signedInAs('rag-editor')
      vi.spyOn(api.sources, 'get').mockResolvedValue({ ...source, documentsAtOldLevel: 0 })
      const runs = vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [run({ id: 'r1', state: 'succeeded' })], next: null })
      vi.spyOn(api.runs, 'get').mockResolvedValue({ run: run({ id: 'r2', state: 'running' }) } as never)
      vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
      const notify = vi.spyOn(useUiStore(), 'notify')
      const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
      await flushPromises()
      expect(wrapper.find('[data-test=old-level]').exists()).toBe(false)

      wrapper.findComponent({ name: 'SourceEditDrawer' }).vm.$emit('saved', { ...source, classification: 'internal', documentsAtOldLevel: 1, version: '4' })
      await flushPromises()
      expect(notify).toHaveBeenCalledWith(SOURCE_EDIT.savedLevel)
      expect(wrapper.get('[data-test=old-level]').text()).toContain('1 document is still stored')
      await vi.advanceTimersByTimeAsync(4000) // nothing yet: the scheduler starts it within a minute
      runs.mockResolvedValue({ items: [run({ id: 'r2', state: 'running' }), run({ id: 'r1', state: 'succeeded' })], next: null })
      await vi.advanceTimersByTimeAsync(2000)
      await flushPromises()
      expect(wrapper.find('[data-test=run-progress]').exists() || wrapper.text().includes('Running')).toBe(true)
      const read = runs.mock.calls.length
      await vi.advanceTimersByTimeAsync(20000)
      expect(runs.mock.calls.length).toBe(read)
      wrapper.unmount()
    } finally {
      vi.useRealTimers()
    }
  })

  it('reads the source again when that run ended before the page saw it going, also when files were being processed at the save', async () => {
    vi.useFakeTimers()
    try {
      signedInAs('rag-editor')
      const files: Source = { ...source, type: 'upload', settings: {}, scheduleInForce: null, nextRunAt: null }
      const get = vi.spyOn(api.sources, 'get').mockResolvedValue({ ...files, documentsAtOldLevel: 0 })
      const runs = vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
      vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
      const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub, FilesPanel: true } } })
      await flushPromises()

      // The upload's own run began after the page read the list, and ends with the save.
      const upload = run({ id: 'r1', trigger: 'upload', state: 'succeeded' })
      runs.mockResolvedValue({ items: [upload], next: null })
      const raised: Source = { ...files, classification: 'internal', documentsAtOldLevel: 3, version: '4' }
      get.mockResolvedValue(raised)
      wrapper.findComponent({ name: 'SourceEditDrawer' }).vm.$emit('saved', raised)
      await flushPromises()
      await vi.advanceTimersByTimeAsync(4000)
      expect(wrapper.get('[data-test=old-level]').text()).toContain('3 documents are still stored')

      get.mockResolvedValue({ ...raised, documentsAtOldLevel: 0 })
      runs.mockResolvedValue({ items: [run({ id: 'r2', state: 'succeeded' }), upload], next: null })
      await vi.advanceTimersByTimeAsync(2000)
      await flushPromises()
      expect(wrapper.find('[data-test=old-level]').exists()).toBe(false)
      const read = runs.mock.calls.length
      await vi.advanceTimersByTimeAsync(20000)
      expect(runs.mock.calls.length).toBe(read)
      wrapper.unmount()
    } finally {
      vi.useRealTimers()
    }
  })

  it('pauses and resumes with the source’s version, shows the paused state, and hides both without Edit (B-70)', async () => {
    const auth = signedInAs('rag-editor')
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
    const paused: Source = { ...source, state: 'paused', nextRunAt: null, version: '4' }
    const pause = vi.spyOn(api.sources, 'pause').mockResolvedValue(paused)
    const resume = vi.spyOn(api.sources, 'resume').mockResolvedValue({ ...source, version: '5' })
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    expect(wrapper.find('[data-test=paused]').exists()).toBe(false)
    expect(wrapper.find('[data-test=resume]').exists()).toBe(false)

    await wrapper.get('[data-test=pause]').trigger('click')
    await flushPromises()
    expect(pause).toHaveBeenCalledWith('s1', '3')
    expect(wrapper.get('[data-test=paused]').text()).toContain(SOURCE_PAGE.pausedBadge)
    expect(wrapper.get('[data-test=next-run]').text()).toBe(SOURCE_PAGE.nextRunPaused)

    await wrapper.get('[data-test=resume]').trigger('click')
    await flushPromises()
    expect(resume).toHaveBeenCalledWith('s1', '4')
    expect(wrapper.find('[data-test=paused]').exists()).toBe(false)
    expect(wrapper.find('[data-test=pause]').exists()).toBe(true)
    wrapper.unmount()

    // A viewer has neither.
    auth.user = bffUser({ roles: ['rag-viewer'] })
    const viewer = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    expect(viewer.find('[data-test=pause]').exists()).toBe(false)
    expect(viewer.find('[data-test=resume]').exists()).toBe(false)
  })

  it('reloads the source and says so when someone else changed it first (409)', async () => {
    signedInAs('rag-editor')
    const get = vi.spyOn(api.sources, 'get').mockResolvedValueOnce(source).mockResolvedValue({ ...source, state: 'paused', nextRunAt: null, version: '9' })
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
    vi.spyOn(api.sources, 'pause').mockRejectedValue(new ApiError(409, 'POST', { status: 409, title: 'Conflict', code: 'concurrent_change' } as never))
    const ui = useUiStore()
    const notify = vi.spyOn(ui, 'notify')
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    await wrapper.get('[data-test=pause]').trigger('click')
    await flushPromises()
    expect(get).toHaveBeenCalledTimes(2)
    expect(notify).toHaveBeenCalledWith(SOURCE_PAGE.pauseConflict)
    expect(wrapper.find('[data-test=paused]').exists()).toBe(true) // what is saved now: someone else paused it
    wrapper.unmount()
  })

  it('makes Resume the primary action of a paused source, hides Fetch now and Continue, and says what pausing means (#1007)', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.sources, 'get').mockResolvedValue({ ...source, state: 'paused', nextRunAt: null })
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [run({ state: 'failed' })], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
    vi.spyOn(api.runs, 'get').mockResolvedValue({ canContinue: true } as never)
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()

    expect(wrapper.get('[data-test=resume]').classes()).toContain('bg-accent')
    expect(wrapper.find('[data-test=sync]').exists()).toBe(false)
    expect(wrapper.find('[data-test=pause]').exists()).toBe(false)
    expect(wrapper.findComponent({ name: 'ContinueRunButton' }).exists()).toBe(false)
    const banner = wrapper.get('[data-test=paused-banner]')
    expect(banner.attributes('role')).toBe('status')
    expect(banner.text()).toBe(SOURCE_PAGE.paused)
    expect(banner.text()).toContain('not fetched on schedule')
    expect(banner.text()).toContain('already running finishes')
    expect(banner.text()).not.toContain('Fetch now')
    wrapper.unmount()
  })

  it('asks again whether the latest run can be continued after Resume: the API offers Continue only once the source is active (#1271 point 10)', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.sources, 'get').mockResolvedValue({ ...source, state: 'paused', nextRunAt: null })
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [run({ state: 'failed' })], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
    const read = vi.spyOn(api.runs, 'get').mockResolvedValue({ canContinue: false } as never)
    vi.spyOn(api.sources, 'resume').mockResolvedValue({ ...source, state: 'active' })
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    expect(wrapper.findComponent({ name: 'ContinueRunButton' }).exists()).toBe(false)

    read.mockResolvedValue({ canContinue: true } as never)
    await wrapper.get('[data-test=resume]').trigger('click')
    await flushPromises()
    expect(wrapper.findComponent({ name: 'ContinueRunButton' }).exists()).toBe(true)
    wrapper.unmount()
  })

  it('shows the built-in handbook’s source read-only even to a platform admin: no upload, no delete, the note why (§19.1)', async () => {
    signedInAs('rag-platform-admin')
    vi.spyOn(api.sources, 'get').mockResolvedValue({ ...source, type: 'upload', name: 'Handbook', settings: {}, scheduleInForce: null, nextRunAt: null, builtIn: true })
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub, FilesPanel: true } } })
    await flushPromises()
    const header = wrapper.get('header')
    expect(header.find('[data-test=upload-files]').exists()).toBe(false)
    expect(header.find('[data-test=sync]').exists()).toBe(false)
    expect(wrapper.find('[data-test=edit-source]').exists()).toBe(false)
    expect(header.find('[data-test=menu-button]').exists()).toBe(false)
    expect(wrapper.get('[data-test=built-in-note]').text()).toBe('The handbook’s files come with each release. Nobody uploads, replaces or deletes them here.')
    expect(wrapper.findComponent({ name: 'FilesPanel' }).props('canEdit')).toBe(false)
  })

  it('offers no Pause on an upload source, which has no schedule (#1007)', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.sources, 'get').mockResolvedValue({ ...source, type: 'upload', settings: {}, scheduleInForce: null, nextRunAt: null })
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub, FilesPanel: true } } })
    await flushPromises()
    expect(wrapper.find('[data-test=pause]').exists()).toBe(false)
    expect(wrapper.find('[data-test=resume]').exists()).toBe(false)
    wrapper.unmount()
  })

  it('shows a refusal other than a version conflict as an error, without reloading (#1007)', async () => {
    signedInAs('rag-editor')
    const get = vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
    vi.spyOn(api.sources, 'pause').mockRejectedValue(new ApiError(409, 'POST', { status: 409, title: 'Conflict', code: 'source_not_pausable' } as never))
    const ui = useUiStore()
    const notify = vi.spyOn(ui, 'notify')
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    await wrapper.get('[data-test=pause]').trigger('click')
    await flushPromises()
    expect(get).toHaveBeenCalledTimes(1)
    expect(notify).not.toHaveBeenCalledWith(SOURCE_PAGE.pauseConflict)
    expect(wrapper.text()).toContain('An upload source has no schedule to pause.')
    wrapper.unmount()
  })

  it('offers Continue beside Sync now when the latest crawl run can be continued, and reloads the runs (#804)', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    const runs = vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [run({ state: 'failed' })], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue({ applies: false, piiMode: 'off', collectionClassification: 'public', truncated: false, documents: [] })
    vi.spyOn(api.runs, 'get').mockResolvedValue({
      run: run({ state: 'failed' }), sourceId: 's1', pipelineVersionId: null, scheduledFor: null, report: null, continuesRunId: null, canContinue: true,
    })
    const started = vi.spyOn(api.runs, 'continue').mockResolvedValue({ jobId: 'j', runId: null, alreadyRunning: false, kind: 'continue' })

    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    runs.mockClear()
    await wrapper.get('[data-test=continue-run]').trigger('click')
    await flushPromises()

    expect(started).toHaveBeenCalledWith('r1')
    expect(runs).toHaveBeenCalled()
  })

  it('offers no Continue for a source that is not a crawl', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.sources, 'get').mockResolvedValue({ ...source, type: 'url-list', settings: { urls: ['https://www.umea.se/a'] } })
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [run({ state: 'failed' })], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue({ applies: false, piiMode: 'off', collectionClassification: 'public', truncated: false, documents: [] })
    const get = vi.spyOn(api.runs, 'get')

    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()

    expect(get).not.toHaveBeenCalled()
    expect(wrapper.find('[data-test=continue-run]').exists()).toBe(false)
  })

  it('shows the Demote rules and opens Edit source with the collection for its level ceiling', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.sources, 'get').mockResolvedValue({
      ...source, settings: { ...source.settings, sitemaps: ['https://www.umea.se/sitemap1.xml.gz'], demote: [{ pattern: 'www.umea.se/bygga/**/arkiv/**', factor: 0.5 }] },
    })
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockRejectedValue(new Error('x'))
    const collection = vi.spyOn(api.collections, 'get').mockResolvedValue({ id: 'c1', classification: 'internal' } as never)

    const wrapper = mount(SourceView, { props: { id: 's1' }, attachTo: document.body, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    expect(wrapper.get('[data-test=demoted]').text()).toBe('www.umea.se/bygga/**/arkiv/** ×0,5')
    expect(wrapper.get('[data-test=sitemaps]').text()).toBe('https://www.umea.se/sitemap1.xml.gz')
    await wrapper.get('[data-test=edit-source]').trigger('click')
    await flushPromises()
    expect(collection).toHaveBeenCalledWith('c1')
    expect(document.body.querySelector('#edit-name')).not.toBeNull()
    expect([...document.body.querySelectorAll<HTMLOptionElement>('#edit-level option')].map((o) => o.value)).toEqual(['public', 'internal'])
    wrapper.unmount()
  })

  it('edits an upload source from its header, up to its knowledge base’s class, and says what is saved in words about files', async () => {
    signedInAs('rag-editor')
    const files: Source = { ...source, type: 'upload', name: 'Files', settings: {}, scheduleInForce: null, nextRunAt: null }
    vi.spyOn(api.sources, 'get').mockResolvedValue(files)
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
    vi.spyOn(api.collections, 'get').mockResolvedValue({ id: 'c1', classification: 'internal' } as never)
    const notify = vi.spyOn(useUiStore(), 'notify')
    const wrapper = mount(SourceView, { props: { id: 's1' }, attachTo: document.body, global: { stubs: { RouterLink: RouterLinkStub, FilesPanel: true } } })
    await flushPromises()
    await wrapper.get('header [data-test=edit-source]').trigger('click')
    await flushPromises()
    expect([...document.body.querySelectorAll<HTMLOptionElement>('#edit-level option')].map((o) => o.value)).toEqual(['public', 'internal'])

    const drawer = wrapper.findComponent({ name: 'SourceEditDrawer' }).vm
    drawer.$emit('saved', { ...files, name: 'Riktlinjer', version: '4' })
    await flushPromises()
    expect(notify).toHaveBeenLastCalledWith('The source has been saved.')
    expect(wrapper.get('h1').text()).toBe('Riktlinjer')

    drawer.$emit('saved', { ...files, classification: 'internal', documentsAtOldLevel: 12, version: '5' })
    await flushPromises()
    expect(notify).toHaveBeenLastCalledWith(SOURCE_EDIT.savedLevel)
    expect(wrapper.get('[data-test=old-level]').text()).toContain('12 documents are still stored with the information class the source had before. They are processed again and stored as Internal.')
    wrapper.unmount()
  })

  it('deletes the source for Manage after its name is typed; an editor has no Delete (Decisions "Deleting knowledge bases, sources and assistants")', async () => {
    const auth = signedInAs('rag-department-admin')
    vi.spyOn(api.sources, 'get').mockResolvedValue(source)
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockRejectedValue(new Error('x'))
    vi.spyOn(api.collections, 'sources').mockResolvedValue([{ id: 's1', documents: 1234 } as never])
    const remove = vi.spyOn(api.sources, 'remove').mockResolvedValue(undefined)
    push.mockClear()

    const wrapper = mount(SourceView, { props: { id: 's1' }, attachTo: document.body, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    await wrapper.get('[data-test=menu-button]').trigger('click')
    await openMenu().get('[data-test=menu-delete]').trigger('click')
    await flushPromises()
    expect(document.body.textContent).toMatch(/Its 1\s234 documents leave the search at once/)
    const confirm = document.body.querySelector<HTMLButtonElement>('[data-test=confirm]')!
    // The button waits for the name.
    expect(confirm.getAttribute('aria-disabled')).toBe('true')
    confirm.click()
    await flushPromises()
    expect(remove).not.toHaveBeenCalled()
    const name = document.body.querySelector<HTMLInputElement>('[data-test=confirm-name] input, input[data-test=confirm-name]')!
    name.value = 'umea.se/bygga'
    name.dispatchEvent(new Event('input'))
    await flushPromises()
    expect(confirm.getAttribute('aria-disabled')).not.toBe('true')
    confirm.click()
    await flushPromises()
    expect(remove).toHaveBeenCalledWith('s1', '3')
    expect(push).toHaveBeenCalledWith({ name: 'collection', params: { id: 'c1' } })
    wrapper.unmount()

    auth.user = bffUser({ roles: ['rag-editor'] })
    const editor = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    expect(editor.find('[data-test=menu-button]').exists()).toBe(false) // Delete is the menu's only item
  })

  it('polls a running run, shows its progress in place and reloads the runs when it ends (#803)', async () => {
    vi.useFakeTimers()
    try {
      signedInAs('rag-editor')
      vi.spyOn(api.sources, 'get').mockResolvedValue(source)
      vi.spyOn(api.sources, 'piiReport').mockRejectedValue(new Error('x'))
      const progress = { processed: 10, admitted: 40, maxPages: 2500, waiting: 30, seeds: 1, seedsFailed: 0, limitHit: false }
      const running = run({ id: 'r2', state: 'running', phase: 'fetch', finishedAt: null, progress })
      const runs = vi.spyOn(api.sources, 'runs')
        .mockResolvedValueOnce({ items: [running, run({})], next: null })
        .mockResolvedValue({ items: [run({ id: 'r2' }), run({})], next: null })
      const get = vi.spyOn(api.runs, 'get')
        .mockResolvedValueOnce({ run: { ...running, progress: { ...progress, processed: 25, waiting: 15 } } } as never)
        .mockResolvedValueOnce({ run: run({ id: 'r2' }) } as never)

      const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
      await flushPromises()
      expect(wrapper.get('[data-test=run-progress]').text()).toBe('Fetching and processing pages · 10 handled · 30 waiting · 40 found (limit 2\u00a0500)')

      await vi.advanceTimersByTimeAsync(2_000)
      await flushPromises()
      expect(get).toHaveBeenCalledWith('r2')
      expect(wrapper.get('[data-test=run-progress]').text()).toContain('25 handled · 15 waiting')
      expect(runs).toHaveBeenCalledTimes(1)

      await vi.advanceTimersByTimeAsync(2_000)
      await flushPromises()
      expect(runs).toHaveBeenCalledTimes(2)
      expect(wrapper.find('[data-test=run-progress]').exists()).toBe(false)
      await vi.advanceTimersByTimeAsync(20_000)
      // Two polls, then one read of the ended run for Continue (#804); no further polls.
      expect(get).toHaveBeenCalledTimes(3)
      wrapper.unmount()
    } finally {
      vi.useRealTimers()
    }
  })

  it('backs a long running run’s poll off to every 5 s after 30 s, though each read replaces its row (admin design §4.7; #803)', async () => {
    vi.useFakeTimers()
    try {
      signedInAs('rag-editor')
      vi.spyOn(api.sources, 'get').mockResolvedValue(source)
      vi.spyOn(api.sources, 'piiReport').mockRejectedValue(new Error('x'))
      const progress = { processed: 10, admitted: 40, maxPages: 2500, waiting: 30, seeds: 1, seedsFailed: 0, limitHit: false }
      const running = run({ id: 'r2', state: 'running', phase: 'fetch', finishedAt: null, progress })
      vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [running, run({})], next: null })
      // Every read answers a new row that is still running, so the watch sees a new running run each time.
      const get = vi.spyOn(api.runs, 'get').mockImplementation(async () => ({ run: { ...running } }) as never)

      const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
      await flushPromises()
      await vi.advanceTimersByTimeAsync(40_000)
      get.mockClear()
      // From 40 s to 60 s: a read every 5 s, not every 2 s (a poll restarted by its own patch would not back off).
      await vi.advanceTimersByTimeAsync(20_000)
      expect(get).toHaveBeenCalledTimes(4)
      wrapper.unmount()
    } finally {
      vi.useRealTimers()
    }
  })

  it('stops polling a running run when a read fails, and when the page is left (#803)', async () => {
    vi.useFakeTimers()
    try {
      signedInAs('rag-editor')
      vi.spyOn(api.sources, 'get').mockResolvedValue(source)
      vi.spyOn(api.sources, 'piiReport').mockRejectedValue(new Error('x'))
      const progress = { processed: 10, admitted: 40, maxPages: 2500, waiting: 30, seeds: 1, seedsFailed: 0, limitHit: false }
      const running = run({ id: 'r2', state: 'running', phase: 'fetch', finishedAt: null, progress })
      vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [running, run({})], next: null })
      const get = vi.spyOn(api.runs, 'get').mockRejectedValue(new Error('network'))

      const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
      await flushPromises()
      await vi.advanceTimersByTimeAsync(60_000)
      // One failed read ends the poll; the row keeps its last state.
      expect(get).toHaveBeenCalledTimes(1)
      expect(wrapper.find('[data-test=run-progress]').exists()).toBe(true)
      wrapper.unmount()

      get.mockClear()
      const left = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
      await flushPromises()
      left.unmount()
      await vi.advanceTimersByTimeAsync(60_000)
      expect(get).not.toHaveBeenCalled()
    } finally {
      vi.useRealTimers()
    }
  })
})

describe('A source whose website isn’t open to everyone', () => {
  const answers = closedFixture()

  async function view(role: string, overrides: Partial<Source> = {}) {
    signedInAs(role)
    vi.spyOn(api.sources, 'get').mockResolvedValue({ ...source, classification: 'internal', ...overrides })
    vi.spyOn(api.sources, 'runs').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.sources, 'piiReport').mockResolvedValue(null as never)
    vi.spyOn(api.collections, 'get').mockResolvedValue({ id: 'c1', name: 'KB', shared: false, classification: 'internal' } as never)
    const wrapper = mount(SourceView, { props: { id: 's1' }, global: { stubs: { RouterLink: RouterLinkStub } }, attachTo: document.body })
    await flushPromises()
    return wrapper
  }

  it('shows who can read it, who agreed and who confirmed, and asks nothing again', async () => {
    const wrapper = await view('rag-department-admin', { closed: answers })
    expect(wrapper.get('[data-test=closed]').text()).toBe('Not open to everyone')
    expect(wrapper.get('[data-test=readers]').text()).toBe('Everyone who works here')
    expect(wrapper.get('[data-test=owner-agreed]').text()).toContain('Web team, ')
    expect(wrapper.get('[data-test=closed-by]').text()).toContain('Kim Admin, ')
    await wrapper.get('[data-test=menu-button]').trigger('click')
    expect(openMenu().text()).not.toContain('Not open to everyone')
    wrapper.unmount()
  })

  it.each([
    ['waiting', false], ['changed', false], ['approved', true], ['ended', false], ['withheld', false],
  ] as const)('offers Fetch now only while it is approved: %s', async (state, offered) => {
    const wrapper = await view('rag-editor', { closed: closedFixture({ state }) })
    expect(wrapper.find('[data-test=sync]').exists()).toBe(offered)
    expect(wrapper.find('[data-test=pause]').exists()).toBe(true)
    expect(wrapper.text()).toContain(offered ? SOURCE_PAGE.noRuns : SOURCE_PAGE.noRunsApproval)
    // Whatever the API says of the schedule.
    expect(wrapper.get('[data-test=next-run]').text()).toBe(offered ? '28 Nov 2099, 01:44' : 'None: the website isn’t approved')
    expect(wrapper.find('[data-test=approval]').exists()).toBe(true)
    wrapper.unmount()
  })

  it('says to an open source which of its websites it no longer fetches', async () => {
    const wrapper = await view('rag-editor', { skippedHosts: ['staff.example'] })
    expect(wrapper.get('[data-test=skipped-hosts]').text()).toContain('staff.example belongs to a website that isn’t open to everyone, so this source no longer fetches it. The pages it already has stay')
    expect(wrapper.find('[data-test=approval]').exists()).toBe(false)
    wrapper.unmount()
  })

  it('is marked from the ⋯ menu by a department administrator; an open source says nothing by itself', async () => {
    const wrapper = await view('rag-department-admin')
    expect(wrapper.find('[data-test=closed]').exists()).toBe(false)
    expect(wrapper.text()).not.toContain('open to everyone')
    await wrapper.get('[data-test=menu-button]').trigger('click')
    const item = openMenu().findAll('[role=menuitem]').find((i) => i.text().includes('Not open to everyone…'))!
    await item.trigger('click')
    await flushPromises()
    expect(document.body.querySelector('#source-close')).not.toBeNull()
    wrapper.unmount()
  })
})
