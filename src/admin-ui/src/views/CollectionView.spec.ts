import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { reactive } from 'vue'
import { routeLocationKey, routerKey } from 'vue-router'
import { api } from '@/api'
import { useAssistantContext } from '@/composables/useAssistantContext'
import { ApiError } from '@/api/client'
import type { Collection, DocumentSummary, Source, SourceListItem } from '@/api/types'
import { collection, collectionSummary, collectionUser } from '@/test/fixtures'
import { helpLocation } from '@/utils/help'
import { button, openMenu, signedInAs } from '@/test/helpers'
import { eventually } from '@/test/eventually'
import { formatNumber } from '@/utils/format'
import { COLLECTION, PII_DECISION, RETRIEVAL, UNSAVED } from '@/utils/labels'
import CollectionEditDrawer from '@/components/collections/CollectionEditDrawer.vue'
import CollectionView from './CollectionView.vue'

// `?tab=` (old values too, such as `?tab=files`, §5.5.7) through a route the tests set.
const route = vi.hoisted(() => ({ path: '/collections/c9', name: 'collection', params: { id: 'c9' }, query: {} as Record<string, string> }))
const push = vi.hoisted(() => vi.fn())
vi.mock('vue-router', async (original) => ({ ...(await original<typeof import('vue-router')>()), useRoute: () => route, useRouter: () => ({ push }) }))
beforeEach(() => {
  route.query = {}
})

const base: Collection = collection({ usedBy: [collectionUser({ published: false, draft: true })], version: '7' })

function document(overrides: Partial<DocumentSummary>): DocumentSummary {
  return {
    id: 'doc', sourceId: 's1', title: 'Altan', url: 'https://www.umea.se/altan', displayName: null, mediaType: 'text/html', parseOutcome: 'ok',
    piiFlagged: false, piiCleared: false, piiHeld: false, held: false,
    // A held set is not searchable: flagged and held, or a rejected document's (processing §9.5).
    live: !overrides.piiHeld && overrides.piiDecision !== 'rejected', sourceModifiedAt: null, fetchedAt: '2026-11-01T02:14:00Z', lastSeenAt: '2026-11-01T02:14:00Z',
    parentDocumentId: null, parentTitle: null, piiDecision: null, canonicalUrl: null, ...overrides,
  }
}

describe('Knowledge base (admin design §5.5.2)', () => {
  it('has one primary action by state and role, and the rest in the ⋯ menu with Delete last (§5.5.2, §5.12 rule 1)', async () => {
    const header = async (roles: string[], publishedAt: string | null) => {
      signedInAs(...roles)
      vi.spyOn(api.collections, 'get').mockResolvedValue({ ...base, publishedAt })
      vi.spyOn(api.collections, 'sources').mockResolvedValue([])
      vi.spyOn(api.documents, 'list').mockResolvedValue({ items: [], next: null })
      const wrapper = mount(CollectionView, { props: { id: 'c1' }, attachTo: globalThis.document.body })
      await flushPromises()
      const primary = wrapper.findAll('header .bg-accent').map((b) => b.text())
      const menu = wrapper.find('header [data-test=menu-button]')
      let items: string[] = []
      if (menu.exists()) {
        expect(menu.attributes('aria-label')).toBe(`More actions for ${base.name}`)
        await menu.trigger('click')
        items = openMenu().findAll('[role=menuitem]').map((i) => i.text())
      }
      wrapper.unmount()
      return { primary, items }
    }
    expect(await header(['rag-department-admin'], null)).toEqual({ primary: ['Publish'], items: ['editEdit name and contact', 'deleteDelete…'] })
    expect(await header(['rag-department-admin'], '2026-11-01T10:00:00Z')).toEqual({ primary: ['addAdd content'], items: ['editEdit name and contact', 'deleteDelete…'] })
    expect(await header(['rag-platform-admin'], '2026-11-01T10:00:00Z')).toEqual({
      primary: ['addAdd content'], items: ['editEdit name and contact', 'swap_horizChange department', 'deleteDelete…'],
    })
    expect(await header(['rag-editor'], null)).toEqual({ primary: ['addAdd content'], items: ['editEdit name and contact'] })
    expect(await header(['rag-viewer'], null)).toEqual({ primary: [], items: [] })
  })

  it('shows the state, who uses it, its sources, and documents filtered to personal data', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([
      { id: 's1', collectionId: 'c1', type: 'crawl', name: 'umea.se/bygga', classification: 'internal', state: 'active', documents: 0, lastRun: null },
    ])
    const list = vi.spyOn(api.documents, 'list').mockImplementation(async (q) => ({
      items: q.pii === 'flagged' ? [document({ id: 'p', title: 'Protokoll', piiFlagged: true })] : [document({}), document({ id: 'p', title: 'Protokoll', piiFlagged: true })],
      next: null,
    }))

    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()

    expect(wrapper.get('[data-test=state]').text()).toBe('Not published')
    expect(wrapper.text()).toContain('Not published: only visible in Test.')
    expect(wrapper.get('[data-test=used-by]').text()).toBe('Bygglovsassistenten (draft)')
    expect(wrapper.find('[data-test=publish]').exists()).toBe(false) // publishing is Manage

    await button(wrapper, 'Content (1)').trigger('click')
    expect(wrapper.text()).toContain('umea.se/bygga')
    expect(wrapper.text()).toContain('Website')

    await button(wrapper, 'Documents').trigger('click')
    await flushPromises()
    expect(wrapper.findAll('[data-test=pii]')).toHaveLength(1)
    expect(wrapper.text()).toContain('Altan')
    await wrapper.get('input[type=checkbox]').setValue(true)
    await flushPromises()
    expect(list).toHaveBeenLastCalledWith(expect.objectContaining({ collectionId: 'c1', pii: 'flagged' }))
    expect(wrapper.text()).not.toContain('Altan')
  })

  it('offers a department admin the decisions on a document not reviewed and shows the decision on a decided one (K-33)', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    vi.spyOn(api.documents, 'list').mockResolvedValue({
      items: [
        document({ id: 'open', title: 'Protokoll', piiFlagged: true, piiHeld: true }),
        document({ id: 'fp', title: 'Kontakt', piiFlagged: true, piiCleared: true, piiDecision: 'false_positive' }),
        // Cleared once, re-flagged above the decided counts: not reviewed again (processing §9.5).
        document({ id: 'again', title: 'Nyhet', piiFlagged: true, piiHeld: true, piiCleared: true }),
      ],
      next: null,
    })
    route.query = { tab: 'documents' }
    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()

    expect(wrapper.findAll('[data-test=pii]')).toHaveLength(2)
    expect(wrapper.findAll('[data-test=pii-clear]')).toHaveLength(2)
    expect(wrapper.findAll('[data-test=pii-false-positive]')).toHaveLength(2)
    expect(wrapper.findAll('[data-test=pii-decision]').map((b) => b.text())).toEqual([PII_DECISION.false_positive])
    wrapper.unmount()
  })

  it('offers Reject beside the decisions, a rejected document only the undo, and a crawled page exclude patterns for its canonical identity and URL', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    const crawl: SourceListItem = { id: 's1', collectionId: 'c1', type: 'crawl', name: 'umea.se', classification: 'public', state: 'active', documents: 2, lastRun: null }
    vi.spyOn(api.collections, 'sources').mockResolvedValue([crawl])
    vi.spyOn(api.documents, 'list').mockResolvedValue({
      items: [
        // The stored URL differs from the canonical identity the crawler matches by (a tracking parameter it drops).
        document({ id: 'open', title: 'Protokoll', piiFlagged: true, piiHeld: true, url: 'https://www.umea.se/altan?utm_source=nyhetsbrev', canonicalUrl: 'https://www.umea.se/altan' }),
        // Rejected in an internal sense too: held, no flagged set, and the undo offered (processing §9.5).
        document({ id: 'rejected', title: 'Kontakt', piiDecision: 'rejected' }),
      ],
      next: null,
    })
    route.query = { tab: 'documents' }
    const wrapper = mount(CollectionView, { props: { id: 'c1' }, attachTo: globalThis.document.body })
    await flushPromises()

    expect(wrapper.findAll('[data-test=pii-clear]')).toHaveLength(2)
    expect(wrapper.findAll('[data-test=pii-reject]')).toHaveLength(1)
    expect(wrapper.findAll('[data-test=pii-decision]').map((b) => b.text())).toEqual([PII_DECISION.rejected])
    await wrapper.get('[data-test=pii-reject]').trigger('click')
    await flushPromises()
    expect([...globalThis.document.body.querySelectorAll('[data-test=pii-reject-pattern]')].map((c) => c.textContent))
      .toEqual(['www.umea.se/altan', 'www.umea.se/altan?utm_source=nyhetsbrev'])
    wrapper.unmount()
    globalThis.document.body.innerHTML = ''
  })

  // The states of the review (admin design §5.5.2, processing §9.5): a wrong decision is corrected with Reject (#1639).
  it.each<[string, Partial<DocumentSummary>, string[]]>([
    ['needing a decision', { piiFlagged: true, piiHeld: true }, ['Show highlights', 'Approve', 'False positive', 'Reject']],
    ['approved', { piiFlagged: true, piiCleared: true, piiDecision: 'approved' }, ['Show highlights', 'Reject']],
    ['a false positive', { piiFlagged: true, piiCleared: true, piiDecision: 'false_positive' }, ['Show highlights', 'Reject']],
    ['rejected', { piiFlagged: true, piiHeld: true, piiDecision: 'rejected' }, ['Show highlights', 'Approve', 'False positive']],
    // A later version without personal data keeps the decision.
    ['approved, its current version not flagged', { piiCleared: true, piiDecision: 'approved' }, ['Show highlights', 'Reject']],
    ['a false positive, its current version not flagged', { piiCleared: true, piiDecision: 'false_positive' }, ['Show highlights', 'Reject']],
    // A re-flag clears the decision and keeps the clearance: approved once, not reviewed again.
    ['approved but flagged anew', { piiFlagged: true, piiHeld: true, piiCleared: true }, ['Show highlights', 'Approve', 'False positive', 'Reject']],
    ['without a decision or a flag', {}, []],
  ])('offers on a document %s the actions of its state, and an editor none', async (_, state, offered) => {
    route.query = { tab: 'documents' }
    const buttons = async (role: string) => {
      signedInAs(role)
      vi.spyOn(api.collections, 'get').mockResolvedValue(base)
      vi.spyOn(api.collections, 'sources').mockResolvedValue([])
      vi.spyOn(api.documents, 'list').mockResolvedValue({ items: [document({ title: 'Protokoll', ...state })], next: null })
      const wrapper = mount(CollectionView, { props: { id: 'c1' } })
      await flushPromises()
      expect(wrapper.text()).toContain('Protokoll')
      const texts = wrapper.findAll('tbody button[data-test^=pii-]').map((b) => b.text())
      wrapper.unmount()
      return texts
    }
    expect(await buttons('rag-department-admin')).toEqual(offered)
    expect(await buttons('rag-editor')).toEqual([])
  })

  it('rejects an approved document from its row, which then says Rejected and offers the undo', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    const approved = document({ title: 'Protokoll', piiFlagged: true, piiCleared: true, piiDecision: 'approved' })
    vi.spyOn(api.documents, 'list').mockResolvedValueOnce({ items: [approved], next: null })
      .mockResolvedValue({ items: [{ ...approved, live: false, piiCleared: false, piiHeld: true, piiDecision: 'rejected' }], next: null })
    const reject = vi.spyOn(api.documents, 'piiReject').mockResolvedValue({ jobId: 'r1' })
    vi.spyOn(api.jobs, 'get').mockResolvedValue({ id: 'r1', state: 'succeeded' } as never)
    route.query = { tab: 'documents' }
    const wrapper = mount(CollectionView, { props: { id: 'c1' }, attachTo: globalThis.document.body })
    await flushPromises()
    expect(wrapper.get('[data-test=pii-decision]').text()).toBe(PII_DECISION.approved)
    expect(wrapper.get('tbody').text()).toContain(COLLECTION.live)

    await wrapper.get('[data-test=pii-reject]').trigger('click')
    await flushPromises()
    const reason = globalThis.document.body.querySelector<HTMLTextAreaElement>('#pii-reject-reason')!
    reason.value = 'Godkänt av misstag: en privatpersons nummer.'
    reason.dispatchEvent(new Event('input'))
    globalThis.document.body.querySelector('#pii-reject-form')!.dispatchEvent(new Event('submit'))
    await flushPromises()
    await flushPromises()
    expect(reject).toHaveBeenCalledWith('doc', 'Godkänt av misstag: en privatpersons nummer.')
    expect(wrapper.get('[data-test=pii-decision]').text()).toBe(PII_DECISION.rejected)
    expect(wrapper.get('tbody').text()).toContain(COLLECTION.notLive)
    expect(wrapper.get('tbody').text()).not.toContain(COLLECTION.live)
    expect(wrapper.findAll('tbody button[data-test^=pii-]').map((b) => b.text())).toEqual(['Show highlights', 'Approve', 'False positive'])
    wrapper.unmount()
    globalThis.document.body.innerHTML = ''
  })

  it('says no document has personal data when the filter finds none, not that no document has arrived (#1271 point 2)', async () => {
    signedInAs('rag-viewer')
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    vi.spyOn(api.documents, 'list').mockImplementation(async (q) => ({ items: q.pii === 'flagged' ? [] : [document({})], next: null }))
    route.query = { tab: 'documents' }

    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()
    expect(wrapper.text()).toContain('Altan')
    await wrapper.get('#collection-panel-documents input[type=checkbox]').setValue(true)
    await flushPromises()
    expect(wrapper.text()).toContain(COLLECTION.noPiiDocuments)
    expect(wrapper.text()).not.toContain(COLLECTION.noDocuments)
  })

  it('loads the documents when opened on the Documents tab (a link or a reload)', async () => {
    signedInAs('rag-editor')
    route.query = { tab: 'documents' }
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    vi.spyOn(api.collections, 'evaluation').mockResolvedValue({ hasSet: false, questions: [], latestRuns: [] })
    vi.spyOn(api.collections, 'setup').mockResolvedValue(null as never)
    const list = vi.spyOn(api.documents, 'list').mockResolvedValue({ items: [document({})], next: null })

    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()

    expect(list).toHaveBeenCalledWith(expect.objectContaining({ collectionId: 'c1' }))
    expect(wrapper.text()).toContain('Altan')
    expect(wrapper.text()).not.toContain('No documents yet')
  })

  it('shows an attachment as "Attachment of" its e-mail, linking the e-mail\'s page, and opens a document\'s page from ?document= (B-104)', async () => {
    signedInAs('rag-department-admin')
    route.query = { tab: 'documents', document: 'mail' }
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    vi.spyOn(api.collections, 'evaluation').mockResolvedValue({ hasSet: false, questions: [], latestRuns: [] })
    vi.spyOn(api.collections, 'setup').mockResolvedValue(null as never)
    vi.spyOn(api.documents, 'list').mockResolvedValue({
      items: [
        document({ id: 'mail', title: 'Kallelse till sammanträde', url: null, displayName: 'Kallelse.eml' }),
        document({ id: 'pdf', title: 'Protokoll', url: null, displayName: 'Protokoll.pdf', parentDocumentId: 'mail', parentTitle: 'Kallelse till sammanträde' }),
      ],
      next: null,
    })
    const get = vi.spyOn(api.documents, 'get').mockResolvedValue({
      id: 'mail', sourceId: 's1', identityKind: 'upload', title: 'Kallelse till sammanträde', url: null, displayName: 'Kallelse.eml', mediaType: 'message/rfc822',
      parseOutcome: 'ok', fetchedAt: null, liveChunkSetId: null, chunkSets: [], runItems: [], parentDocumentId: null, parentTitle: null, attachmentOrdinal: null,
      depth: 0, attachments: [{ id: 'pdf', ordinal: 1, displayName: 'Protokoll.pdf', mediaType: 'application/pdf', live: true, outcome: 'added', reason: null, outcomeAt: null }],
      piiDecision: null, piiDecidedAt: null, piiDecidedBy: null, piiFalsePositiveTypes: null, parseObservations: [],
    })

    const wrapper = mount(CollectionView, { props: { id: 'c1' }, global: { stubs: { RouterLink: RouterLinkStub } }, attachTo: globalThis.document.body })
    await flushPromises()

    // The list: the attachment's row names its e-mail by subject under its own name, and links the e-mail's page.
    const of = wrapper.get('[data-test=attachment-of-pdf]')
    expect(of.text().replace(/\s+/g, ' ')).toBe('Attachment of Kallelse till sammanträde')
    expect(of.getComponent(RouterLinkStub).props('to')).toEqual({ name: 'collection', params: { id: 'c1' }, query: { tab: 'documents', document: 'mail' } })
    expect(wrapper.find('[data-test=attachment-of-mail]').exists()).toBe(false)
    const rows = wrapper.findAll('tbody tr')
    expect(rows[1]!.getComponent(RouterLinkStub).props('to')).toEqual({ name: 'collection', params: { id: 'c1' }, query: { tab: 'documents', document: 'pdf' } })

    // ?document= opens the e-mail's page over the tab: its attachments, and no remove, replace or keep anywhere.
    expect(get).toHaveBeenCalledWith('mail')
    const page = globalThis.document.body.querySelector('dialog')!
    expect(page.querySelector('h2')!.textContent).toBe('Kallelse till sammanträde')
    expect(page.querySelector('[data-test=attachment-pdf]')!.textContent).toContain('Protokoll.pdf')
    const buttons = [...page.querySelectorAll('button')].map((b) => b.textContent!.trim())
    expect(buttons).toEqual(['close']) // the close button's icon only
    for (const action of ['Remove', 'Replace', 'Keep']) expect(page.textContent).not.toContain(action)
  })

  it('shows the document count, the last fetch with its result and the latest quality on the overview', async () => {
    signedInAs('rag-viewer')
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([
      {
        id: 's1', collectionId: 'c1', type: 'crawl', name: 'umea.se/bygga', classification: 'internal', state: 'active', documents: 2300,
        lastRun: { id: 'r1', state: 'succeeded', startedAt: '2026-10-30T01:00:00Z', finishedAt: '2026-10-30T01:12:00Z' },
      },
      {
        id: 's2', collectionId: 'c1', type: 'upload', name: 'Blanketter', classification: 'internal', state: 'active', documents: 24,
        lastRun: { id: 'r2', state: 'failed', startedAt: '2026-10-31T09:00:00Z', finishedAt: '2026-10-31T09:01:00Z' },
      },
    ])
    const run = (id: string, variant: string, recallAtK: number, candidate = false) => ({
      id, kind: 'nightly', variant, questionCount: 40, k: 10, found: 36, recallAtK, mrr: 0.8, wins: null, losses: null, comparedRunId: null, candidate,
      thresholdProposal: null, startedAt: '2026-11-01T02:00:00Z', finishedAt: '2026-11-01T02:05:00Z', documentGone: null,
    })
    vi.spyOn(api.collections, 'evaluation').mockResolvedValue({
      hasSet: true, questions: [], latestRuns: [run('e3', 'hybrid', 0.95, true), run('e2', 'vector', 0.8), run('e1', 'hybrid', 0.91)],
    })

    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()

    // The four tiles (§5.5.2): the detail's live count (not the sources' sum), the last fetch, the quality and the users.
    const tile = (t: string) => wrapper.get(`[data-test=tile-${t}]`)
    expect(tile('documents').get('[data-test=summary-tile-value]').text().replace(/\s/g, '')).toBe('0')
    expect(tile('last-fetch').text()).toContain('Failed')
    // Only a tile that needs action is marked, and it says so in text.
    expect(tile('last-fetch').get('[data-test=summary-tile-attention]').text()).toBe(COLLECTION.tiles.fetchFailed)
    expect(tile('documents').find('[data-test=summary-tile-attention]').exists()).toBe(false)
    expect(tile('quality').text()).toContain('Quality (recall@10)')
    expect(tile('quality').get('[data-test=summary-tile-value]').text()).toBe('0,91')
  })

  it('lists each source with its last run and document count on the Sources tab (§5.5.2)', async () => {
    signedInAs('rag-viewer')
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([
      {
        id: 's1', collectionId: 'c1', type: 'crawl', name: 'umea.se/bygga', classification: 'internal', state: 'active', documents: 2300,
        lastRun: { id: 'r1', state: 'failed', startedAt: '2026-10-30T01:00:00Z', finishedAt: '2026-10-30T01:12:00Z' },
      },
      { id: 's2', collectionId: 'c1', type: 'upload', name: 'Blanketter', classification: 'internal', state: 'active', documents: 0, lastRun: null },
    ])
    vi.spyOn(api.collections, 'evaluation').mockResolvedValue({ hasSet: false, questions: [], latestRuns: [] })

    const wrapper = mount(CollectionView, { props: { id: 'c1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    await button(wrapper, 'Content (2)').trigger('click')

    const headers = wrapper.findAll('th').map((h) => h.text())
    expect(headers).toEqual(expect.arrayContaining(['Last run', 'Documents']))
    const [crawl, upload] = wrapper.findAll('tbody tr').map((r) => r.text())
    expect(crawl).toContain('Failed')
    expect(crawl?.replace(/\s/g, '')).toContain('2300')
    expect(upload).toContain('Not run yet')
    // A source row is a link to the source (§5.5.2 "Lists open as links").
    expect(wrapper.findAll('tbody tr').map((r) => r.getComponent(RouterLinkStub).props('to'))).toEqual([
      { name: 'source', params: { id: 's1' } }, { name: 'source', params: { id: 's2' } },
    ])
  })

  it('shows the live document count of the list, not every document that is not deleted (#374)', async () => {
    signedInAs('rag-viewer')
    // The review's case: 1 166 live documents of 1 270; the sources still say 1 270 if they count differently.
    vi.spyOn(api.collections, 'get').mockResolvedValue({ ...base, documentCount: 1166 })
    vi.spyOn(api.collections, 'sources').mockResolvedValue([
      { id: 's1', collectionId: 'c1', type: 'crawl', name: 'umea.se', classification: 'internal', state: 'active', documents: 1270, lastRun: null },
    ])

    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()

    expect(wrapper.get('[data-test=tile-documents] [data-test=summary-tile-value]').text()).toMatch(/^1\s166$/)
  })

  it('marks an archived assistant in Used by on the overview and the Sharing tab (#374)', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.collections, 'get').mockResolvedValue(collection({
      usedBy: [
        collectionUser({ id: 'a1', name: 'Permits assistant' }),
        collectionUser({ id: 'a2', name: 'GK check', state: 'archived', published: false, draft: true }),
      ],
    }))
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    vi.spyOn(api.organisation, 'departmentNames').mockResolvedValue([{ id: 'd1', name: 'Kommunikation' }])

    const wrapper = mount(CollectionView, { props: { id: 'c1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    // One assistant per line, no commas to strand at a line's start or edge when a name wraps.
    expect(wrapper.findAll('[data-test=used-by] li').map((li) => li.text())).toEqual(['Permits assistant', 'GK check (archived)'])
    // Each name links to its assistant (§5.5.2), the archived one too.
    const usedBy = wrapper.get('[data-test=used-by]').element
    expect(wrapper.findAllComponents(RouterLinkStub).filter((l) => usedBy.contains(l.element)).map((l) => l.props('to'))).toEqual([
      { name: 'assistant', params: { id: 'a1' } },
      { name: 'assistant', params: { id: 'a2' } },
    ])

    await button(wrapper, 'Sharing').trigger('click')
    await flushPromises()
    const rows = wrapper.get('[data-test=sharing-used-by]').findAll('tbody tr').map((r) => r.text())
    expect(rows).toHaveLength(2)
    expect(rows[0]).toContain('Published')
    expect(rows[1]).toContain('GK check')
    expect(rows[1]).toContain('Archived')
    expect(rows[1]).not.toContain('Draft')
  })

  it('deletes an unused knowledge base after its name is typed (Decisions "Deleting knowledge bases, sources and assistants")', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.collections, 'get').mockResolvedValue(collection({ usedBy: [], documentCount: 0, version: '7' }))
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    const remove = vi.spyOn(api.collections, 'remove').mockResolvedValue(undefined)
    push.mockClear()

    const wrapper = mount(CollectionView, { props: { id: 'c1' }, attachTo: window.document.body, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    await wrapper.get('[data-test=menu-button]').trigger('click')
    await openMenu().get('[data-test=menu-delete]').trigger('click')
    await flushPromises()
    expect(window.document.body.textContent).toContain('This cannot be undone. Its name is free for a new knowledge base.')
    const confirm = window.document.body.querySelector<HTMLButtonElement>('[data-test=confirm]')!
    expect(confirm.getAttribute('aria-disabled')).toBe('true')
    const name = window.document.body.querySelector<HTMLInputElement>('[data-test=confirm-name] input, input[data-test=confirm-name]')!
    name.value = base.name
    name.dispatchEvent(new Event('input'))
    await flushPromises()
    confirm.click()
    await flushPromises()
    expect(remove).toHaveBeenCalledWith('c1', '7')
    expect(push).toHaveBeenCalledWith({ name: 'collections' })
    wrapper.unmount()
  })

  it('names the assistants and sources that keep a knowledge base in use, with no Delete button; an editor has no Delete', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.collections, 'get').mockResolvedValue(collection({
      usedBy: [collectionUser({ id: 'a2', name: 'GK check', state: 'archived', published: false, draft: true })],
    }))
    vi.spyOn(api.collections, 'sources').mockResolvedValue([
      { id: 's1', collectionId: 'c1', type: 'crawl', name: 'umea.se/bygga', classification: 'internal', state: 'active', documents: 3, lastRun: null },
    ])
    const remove = vi.spyOn(api.collections, 'remove').mockResolvedValue(undefined)

    const wrapper = mount(CollectionView, { props: { id: 'c1' }, attachTo: window.document.body, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    await wrapper.get('[data-test=menu-button]').trigger('click')
    await openMenu().get('[data-test=menu-delete]').trigger('click')
    await flushPromises()
    expect(window.document.body.querySelector('[data-test=in-use-assistants]')!.textContent).toBe('Used by: GK check (archived). Delete or unlink them first.')
    expect(window.document.body.querySelector('[data-test=in-use-sources]')!.textContent).toBe('It has 1 source. Delete its sources first.')
    expect(window.document.body.querySelector('[data-test=confirm]')).toBeNull()
    expect(remove).not.toHaveBeenCalled()
    wrapper.unmount()

    signedInAs('rag-editor')
    const editor = mount(CollectionView, { props: { id: 'c1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    await editor.get('[data-test=menu-button]').trigger('click')
    expect(openMenu().find('[data-test=menu-delete]').exists()).toBe(false)
  })

  it('offers Add contact on an empty contact, which opens the Edit drawer; a reader sees no button (§5.5.2)', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.collections, 'get').mockResolvedValue(collection())
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])

    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()
    expect(wrapper.text()).toContain('No contact yet')
    expect(wrapper.getComponent(CollectionEditDrawer).props('open')).toBe(false)
    await wrapper.get('[data-test=add-contact]').trigger('click')
    expect(wrapper.getComponent(CollectionEditDrawer).props('open')).toBe(true)
    wrapper.unmount()

    signedInAs('rag-viewer')
    const reader = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()
    expect(reader.text()).toContain('No contact yet')
    expect(reader.find('[data-test=add-contact]').exists()).toBe(false)
  })

  it('shows a set contact without Add contact', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.collections, 'get').mockResolvedValue(collection({ contactName: 'Anna', contactEmail: 'anna@umea.se' }))
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])

    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()
    expect(wrapper.get('[data-test=contact]').text()).toBe('Anna, anna@umea.se')
    expect(wrapper.find('[data-test=add-contact]').exists()).toBe(false)
  })

  it('lets a department admin publish with the version it read', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    const publish = vi.spyOn(api.collections, 'publish').mockResolvedValue({ ...base, publishedAt: '2026-11-01T11:00:00Z', version: '8' })

    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()
    await wrapper.get('[data-test=publish]').trigger('click')
    await flushPromises()

    expect(publish).toHaveBeenCalledWith('c1', '7')
    expect(wrapper.get('[data-test=state]').text()).toBe('Published')
  })

  it('takes the evaluation report threshold proposal to Tune the search on the same Quality tab, filled in', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    vi.spyOn(api.collections, 'evaluation').mockResolvedValue({
      hasSet: true,
      questions: [{ layer: 'human', state: 'active', count: 2 }],
      latestRuns: [{
        id: 'r1', kind: 'nightly', variant: 'hybrid', questionCount: 2, k: 10, found: 1, recallAtK: 0.5, mrr: 0.5, wins: null, losses: null, comparedRunId: null,
        candidate: false, thresholdProposal: { answerable: 1, unanswerable: 1, coverageMaxDistance: { value: 0.4, misclassified: 0 } },
        startedAt: '2026-11-01T02:00:00Z', finishedAt: '2026-11-01T02:01:00Z', documentGone: null,
      }],
    })
    vi.spyOn(api.evaluation, 'results').mockResolvedValue([])
    vi.spyOn(api.evaluation, 'questions').mockResolvedValue({ items: [], next: null })

    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()
    await button(wrapper, 'Quality').trigger('click')
    await flushPromises()
    // The evaluation and the search settings are on one tab; Tune the search is the card's own title (§5.12; #1049).
    expect(wrapper.get('[data-test=tune-search] [data-test=retrieval]').text()).toContain(RETRIEVAL.title)
    await wrapper.get('[data-test=use-proposal]').trigger('click')
    await flushPromises()

    expect(wrapper.find('#collection-panel-quality [data-test=retrieval]').exists()).toBe(true)
    expect((wrapper.get('#rs-coverageMaxDistance').element as HTMLInputElement).value).toBe('0,4')
  })

  it('shows Get started on Overview until the checklist is done', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    const setup = vi.spyOn(api.collections, 'setup').mockResolvedValue({
      collectionId: 'c1', name: 'Bygglov', sources: 0, firstSyncDone: false, syncRunning: false, testQuestions: 0, evaluated: false, evaluating: false,
      published: false, assistantId: null, assistantPublished: false, available: false, done: false,
    })
    const stubs = { global: { stubs: { RouterLink: { template: '<a><slot /></a>' } } } }
    const wrapper = mount(CollectionView, { props: { id: 'c1' }, ...stubs })
    await flushPromises()
    expect(wrapper.get('[data-test=setup]').text()).toContain('Add source')
    expect(wrapper.get('[data-test=step-source]').attributes('data-state')).toBe('todo')

    setup.mockResolvedValue({ ...(await setup.mock.results[0]!.value), done: true, available: true })
    const done = mount(CollectionView, { props: { id: 'c1' }, ...stubs })
    await flushPromises()
    expect(done.find('[data-test=setup]').exists()).toBe(false)
  })

  it('shows a shared knowledge base\'s Overview for a tab it does not have, and names Overview to Help and the admin assistant (#1542)', async () => {
    signedInAs('rag-department-admin')
    route.query = { tab: 'content' }
    vi.spyOn(api.collections, 'get').mockResolvedValue({
      ...collectionSummary({ id: 'c9', name: 'umea.se', departmentId: 'd9', departmentName: 'Kommunikation', sharedWith: 'municipality' }),
      shared: true,
    })
    const { context } = useAssistantContext()
    const wrapper = mount(CollectionView, {
      props: { id: 'c9' }, attachTo: globalThis.document.body,
      global: { provide: { [routeLocationKey as symbol]: reactive(route), [routerKey as symbol]: { push } } },
    })
    await flushPromises()

    expect(wrapper.get('[role=tab][aria-selected=true]').text()).toBe('Overview')
    expect(wrapper.find('#collection-panel-overview').exists()).toBe(true)
    expect(context.value).toEqual({ route: '/collections/c9', tab: 'overview', entityType: 'collection', entityId: 'c9' })
    await wrapper.get('header [data-test=menu-button]').trigger('click')
    await openMenu().get('[data-test=menu-help]').trigger('click')
    expect(push).toHaveBeenLastCalledWith(helpLocation('pages/collection-overview.md'))
    wrapper.unmount()
    expect(context.value).toEqual({ route: '/collections/c9', entityType: 'collection', entityId: 'c9' })
  })

  it('opens a knowledge base shared with the department read-only: Overview and Topics, nothing else', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.collections, 'get').mockResolvedValue({
      ...collectionSummary({
        id: 'c9', name: 'umea.se', departmentId: 'd9', departmentName: 'Kommunikation', classification: 'public', publishedAt: '2026-11-01T10:00:00Z',
        sharedWith: 'municipality', contactName: 'K. Lund', contactEmail: 'kommunikation@umea.se', documentCount: 2323, topics: ['bygglov'],
      }),
      shared: true,
    })
    const sources = vi.spyOn(api.collections, 'sources')
    const topics = vi.spyOn(api.collections, 'topics').mockResolvedValue({ collectionId: 'c9', topics: [{ tag: 'bygglov', documents: 412, rules: null, pending: false }] })

    const wrapper = mount(CollectionView, { props: { id: 'c9' } })
    await flushPromises()

    expect(wrapper.findAll('[role=tab]').map((t) => t.text())).toEqual(['Overview', 'Topics'])
    expect(wrapper.get('[data-test=shared-with-you]').text()).toContain('Kommunikation shares this knowledge base with your department.')
    expect(wrapper.get('[data-test=contact]').text()).toBe('K. Lund, kommunikation@umea.se')
    expect(wrapper.get('[data-test=document-count]').text()).toMatch(/^2\s323$/)
    expect(wrapper.find('[data-test=publish]').exists()).toBe(false)
    expect(sources).not.toHaveBeenCalled() // its sources are not ours to see

    await button(wrapper, 'Topics').trigger('click')
    await flushPromises()
    expect(topics).toHaveBeenCalledWith('c9')
    const table = wrapper.get('[data-test=topics]')
    expect(table.text()).toContain('bygglov')
    expect(table.text()).toContain('412')
    expect(table.text()).not.toContain('Rule') // the rules are the owner's settings
  })

  it('shows the owner the topics with the rule that sets each one', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    vi.spyOn(api.collections, 'topics').mockResolvedValue({ collectionId: 'c1', topics: [
      { tag: 'bygglov', documents: 412, rules: [{ sourceId: 's1', sourceName: 'umea.se/bygga', on: 'path', match: 'www.umea.se/bygga/**' }], pending: false },
      { tag: 'altan', documents: 3, rules: [], pending: false },
      { tag: 'politik', documents: null, rules: [{ sourceId: 's1', sourceName: 'umea.se/bygga', on: 'path', match: '/kommun-och-politik/' }], pending: true },
    ] })

    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()
    await button(wrapper, 'Topics').trigger('click')
    await flushPromises()

    const table = wrapper.get('[data-test=topics]')
    expect(table.text()).toContain('Rule')
    expect(table.text()).toContain('under www.umea.se/bygga/') // the rule in words (§5.5.2)
    expect(table.text()).toContain('umea.se/bygga') // its source
    expect(table.text()).toContain('No rule any more')
    // A published rule's tag before the re-chunk reads pending, not a count (§5.5.2).
    expect(table.get('[data-test=topic-pending]').text()).toBe('pending')
  })

  it('saves the sharing with selected departments, lists who uses it, and names the assistants when a narrowing is refused (V35)', async () => {
    signedInAs('rag-department-admin')
    const shared = collection({
      sharedWith: 'municipality', version: '7',
      usedBy: [
        collectionUser({ id: 'a1', name: 'Permits assistant', departmentId: 'd2', departmentName: 'Bygg och miljö', topics: ['bygglov'] }),
        collectionUser({ id: 'a2', name: 'Kundtjänst', departmentId: 'd3', departmentName: 'Kontaktcenter', published: false, draft: true }),
      ],
    })
    vi.spyOn(api.collections, 'get').mockResolvedValue(shared)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    vi.spyOn(api.organisation, 'departmentNames').mockResolvedValue([
      { id: 'd1', name: 'Kommunikation' }, { id: 'd2', name: 'Bygg och miljö' }, { id: 'd3', name: 'Kontaktcenter' },
    ])
    const save = vi.spyOn(api.collections, 'sharing')
      .mockRejectedValueOnce(new ApiError(409, 'PUT', {
        status: 409, title: 'Conflict', code: 'collection_shared_in_use', affected: ['Permits assistant (Bygg och miljö)'],
      } as never))
      .mockResolvedValueOnce({ ...shared, sharedWith: 'selected', sharedWithDepartmentIds: ['d2'], version: '8' })

    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()
    await button(wrapper, 'Sharing').trigger('click')
    await flushPromises()

    expect(wrapper.text()).toContain('Only Kommunikation')
    expect((wrapper.get('#sharing-municipality').element as HTMLInputElement).checked).toBe(true)
    expect(wrapper.text()).toContain('Used by 2 assistants in 2 departments')
    const users = wrapper.get('[data-test=sharing-used-by]').text()
    expect(users).toContain('Permits assistant')
    expect(users).toContain('Bygg och miljö')
    expect(users).toContain('bygglov')
    expect(users).toContain('all') // a link without topics uses the whole knowledge base

    // Selected without a department says so and sends nothing; with one, the narrowing is refused and names the assistant.
    await wrapper.get('#sharing-selected').setValue(true)
    expect(wrapper.get('[data-test=sharing-departments]').text()).not.toContain('Kommunikation') // never the owner
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    expect(wrapper.text()).toContain('Choose at least one department.')
    expect(save).not.toHaveBeenCalled()
    await wrapper.get('[data-test=sharing-departments] input[type=checkbox]').setValue(true)
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(save).toHaveBeenCalledWith('c1', { sharedWith: 'selected', departmentIds: ['d2'], version: '7' })
    expect(wrapper.get('[data-test=sharing-error]').text()).toContain('Assistants of other departments use this knowledge base')
    expect(wrapper.get('[data-test=sharing-error]').text()).toContain('Permits assistant (Bygg och miljö)')

    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(save).toHaveBeenCalledTimes(2)
    expect(wrapper.find('[data-test=sharing-error]').exists()).toBe(false)
    expect(wrapper.find('[data-test=save-bar]').exists()).toBe(false) // the saved sharing is the form's again
  })

  it('shows the sharing to an editor without letting them change it', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.collections, 'get').mockResolvedValue(base)
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    vi.spyOn(api.organisation, 'departmentNames').mockResolvedValue([{ id: 'd1', name: 'Kommunikation' }])

    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()
    await button(wrapper, 'Sharing').trigger('click')
    await flushPromises()

    expect((wrapper.get('#sharing-department').element as HTMLInputElement).disabled).toBe(true)
    expect(wrapper.find('[data-test=save-bar-save]').exists()).toBe(false)
    expect(wrapper.text()).toContain('Only a department administrator can change the sharing.')
  })

  describe('the file list on Content (§5.5.2, §5.5.7)', () => {
    const upload = (id: string, name: string): SourceListItem =>
      ({ id, collectionId: 'c1', type: 'upload', name, classification: 'internal', state: 'active', documents: 0, lastRun: null })
    const crawl: SourceListItem = { id: 's1', collectionId: 'c1', type: 'crawl', name: 'umea.se', classification: 'internal', state: 'active', documents: 0, lastRun: null }
    const full = (id: string, name: string) => ({ ...upload(id, name), settings: {}, version: '1' }) as unknown as Source

    function mockFiles() {
      vi.spyOn(api.sources, 'filesSummary').mockResolvedValue({ total: 0, processing: 0, indexed: 0, failed: 0, bytes: 0, lastUploadAt: null, notScanned: 0 })
      return vi.spyOn(api.sources, 'files').mockResolvedValue({ items: [], next: null })
    }

    it('is under the sources on Content, opens from the old ?tab=files, and shows a reader the list without the drop zone', async () => {
      signedInAs('rag-viewer')
      route.query = { tab: 'files' }
      vi.spyOn(api.collections, 'get').mockResolvedValue(base)
      vi.spyOn(api.collections, 'sources').mockResolvedValue([crawl, upload('s2', 'Files')])
      const get = vi.spyOn(api.sources, 'get').mockResolvedValue(full('s2', 'Files'))
      const files = mockFiles()

      const wrapper = mount(CollectionView, { props: { id: 'c1' } })
      await flushPromises()

      expect(wrapper.findAll('[role=tab]').map((t) => t.text())).not.toContain('Files')
      expect(wrapper.get('[role=tab][aria-selected=true]').text()).toBe('Content (2)')
      // Two sources: the table, then the upload source's file list.
      expect(wrapper.find('#collection-panel-content table').exists()).toBe(true)
      expect(wrapper.find('[data-test=upload-only]').exists()).toBe(false)
      expect(get).toHaveBeenCalledWith('s2')
      expect(files).toHaveBeenCalledWith('s2', expect.anything())
      expect(wrapper.find('[data-test=files]').exists()).toBe(true)
      expect(wrapper.find('[data-test=drop-zone]').exists()).toBe(false) // Read only
      expect(wrapper.find('#files-source').exists()).toBe(false) // one upload source: no picker
    })

    it('picks the upload source with a select when there are several, and links the folder hint to Topics for whoever sets topics', async () => {
      signedInAs('rag-department-admin')
      route.query = { tab: 'files' }
      vi.spyOn(api.collections, 'get').mockResolvedValue(base)
      vi.spyOn(api.collections, 'sources').mockResolvedValue([upload('s2', 'Files'), upload('s3', 'Blanketter')])
      const get = vi.spyOn(api.sources, 'get').mockImplementation(async (id) => full(id, id === 's2' ? 'Files' : 'Blanketter'))
      const files = mockFiles()
      vi.spyOn(api.collections, 'topics').mockResolvedValue({ collectionId: 'c1', topics: [] })

      const wrapper = mount(CollectionView, { props: { id: 'c1' } })
      await flushPromises()
      expect(wrapper.find('[data-test=drop-zone]').exists()).toBe(true)
      await wrapper.get('#files-source').setValue('s3')
      await flushPromises()
      expect(get).toHaveBeenLastCalledWith('s3')
      expect(files).toHaveBeenLastCalledWith('s3', expect.anything())

      await wrapper.get('[data-test=topics-link]').trigger('click')
      await flushPromises()
      expect(wrapper.get('[role=tab][aria-selected=true]').text()).toBe('Topics')
    })

    it('gives an editor the upload area without the link to topic rules, which only processing editors set (#1271 point 13)', async () => {
      signedInAs('rag-editor')
      route.query = { tab: 'content' }
      vi.spyOn(api.collections, 'get').mockResolvedValue(base)
      vi.spyOn(api.collections, 'sources').mockResolvedValue([upload('s2', 'Files')])
      vi.spyOn(api.sources, 'get').mockResolvedValue(full('s2', 'Files'))
      mockFiles()

      const wrapper = mount(CollectionView, { props: { id: 'c1' } })
      await flushPromises()
      expect(wrapper.find('[data-test=drop-zone]').exists()).toBe(true)
      expect(wrapper.get('[data-test=folder-hint]').text()).toContain('HR/**')
      expect(wrapper.find('[data-test=topics-link]').exists()).toBe(false)
    })

    it('says so without an upload source; Add files on Content creates one and shows its file list', async () => {
      signedInAs('rag-editor')
      route.query = { tab: 'files' } // e.g. after the source failed in the create drawer
      vi.spyOn(api.collections, 'get').mockResolvedValue({ ...base, classification: 'public' })
      const list = vi.spyOn(api.collections, 'sources').mockResolvedValueOnce([crawl]).mockResolvedValue([crawl, upload('s2', 'Files')])
      const addSource = vi.spyOn(api.collections, 'addSource').mockResolvedValue(full('s2', 'Files'))
      vi.spyOn(api.sources, 'get').mockResolvedValue(full('s2', 'Files'))
      mockFiles()

      const wrapper = mount(CollectionView, { props: { id: 'c1' } })
      await flushPromises()
      expect(wrapper.get('[role=tab][aria-selected=true]').text()).toContain('Content')
      expect(wrapper.get('[data-test=no-files-source]').text()).toContain('Add files creates it.')

      await wrapper.get('[data-test=add-files]').trigger('click')
      await flushPromises()
      expect(addSource).toHaveBeenCalledWith('c1', { type: 'upload', name: 'Files', classification: 'public', settings: { piiMode: 'hold' } })
      expect(list).toHaveBeenCalledTimes(2)
      expect(wrapper.get('[role=tab][aria-selected=true]').text()).toContain('Content')
      expect(wrapper.find('[data-test=files]').exists()).toBe(true)
    })

    it('opens the built-in handbook read-only for a platform admin: no action, no Sharing, the file list without changes (§19.1)', async () => {
      signedInAs('rag-platform-admin')
      route.query = { tab: 'content' }
      vi.spyOn(api.collections, 'get').mockResolvedValue({ ...base, id: 'hb', name: 'Källa handbook', departmentId: null, kind: 'handbook', usedBy: [] })
      vi.spyOn(api.collections, 'sources').mockResolvedValue([{ ...upload('s2', 'Handbook'), documents: 53 }])
      vi.spyOn(api.sources, 'get').mockResolvedValue({ ...full('s2', 'Handbook'), builtIn: true })
      const setup = vi.spyOn(api.collections, 'setup')
      mockFiles()
      const wrapper = mount(CollectionView, { props: { id: 'hb' }, global: { stubs: { RouterLink: RouterLinkStub } } })
      await flushPromises()

      expect(wrapper.get('header [data-test=built-in]').text()).toBe('Built in')
      expect(wrapper.find('header [data-test=publish]').exists()).toBe(false)
      expect(wrapper.find('header [data-test=add-content]').exists()).toBe(false)
      expect(wrapper.find('header [data-test=menu-button]').exists()).toBe(false)
      expect(wrapper.findAll('[role=tab]').map((t) => t.text())).not.toContain('Sharing')
      expect(setup).not.toHaveBeenCalled()
      expect(wrapper.find('[data-test=add-source]').exists()).toBe(false)
      expect(wrapper.find('[data-test=files]').exists()).toBe(true)
      expect(wrapper.find('[data-test=drop-zone]').exists()).toBe(false)

      await button(wrapper, 'Overview').trigger('click')
      await flushPromises()
      expect(wrapper.get('[data-test=built-in-note]').text()).toBe(COLLECTION.builtInNote)
      expect(wrapper.find('[data-test=contact-line]').exists()).toBe(false)
    })

    it('opens straight onto the file list when an upload is the only source, the source folded to one line above it', async () => {
      signedInAs('rag-editor')
      route.query = { tab: 'content' }
      vi.spyOn(api.collections, 'get').mockResolvedValue(base)
      vi.spyOn(api.collections, 'sources').mockResolvedValue([{ ...upload('s2', 'Blanketter'), documents: 41 }])
      vi.spyOn(api.sources, 'get').mockResolvedValue(full('s2', 'Blanketter'))
      mockFiles()
      const wrapper = mount(CollectionView, { props: { id: 'c1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
      await flushPromises()
      const line = wrapper.get('[data-test=upload-only]')
      expect(line.text()).toContain(COLLECTION.uploadOnly('Blanketter', 41, '41'))
      expect(line.getComponent(RouterLinkStub).props('to')).toEqual({ name: 'source', params: { id: 's2' } })
      expect(wrapper.find('#collection-panel-content table[aria-describedby], #collection-panel-content caption').exists()).toBe(false) // no sources table
      expect(wrapper.find('[data-test=files]').exists()).toBe(true)
    })

    it('offers no Add files to a reader, nor once there is an upload source', async () => {
      signedInAs('rag-viewer')
      vi.spyOn(api.collections, 'get').mockResolvedValue(base)
      vi.spyOn(api.collections, 'sources').mockResolvedValue([crawl])
      const reader = mount(CollectionView, { props: { id: 'c1' } })
      await flushPromises()
      await button(reader, 'Content (1)').trigger('click')
      expect(reader.find('[data-test=add-files]').exists()).toBe(false)

      signedInAs('rag-editor')
      vi.spyOn(api.collections, 'get').mockResolvedValue(base)
      vi.spyOn(api.collections, 'sources').mockResolvedValue([crawl, upload('s2', 'Files')])
      const editor = mount(CollectionView, { props: { id: 'c1' } })
      await flushPromises()
      await button(editor, 'Content (2)').trigger('click')
      expect(editor.find('[data-test=add-files]').exists()).toBe(false)
      expect(editor.find('[data-test=add-source]').exists()).toBe(true)
    })
  })

  it('asks before a tab change while the sharing has unsaved changes, and drops them on Yes (B-77)', async () => {
    signedInAs('rag-department-admin')
    vi.spyOn(api.collections, 'get').mockResolvedValue(collection({ sharedWith: 'department', version: '7' }))
    vi.spyOn(api.collections, 'sources').mockResolvedValue([])
    vi.spyOn(api.organisation, 'departmentNames').mockResolvedValue([{ id: 'd1', name: 'Kommunikation' }, { id: 'd2', name: 'Bygg och miljö' }])
    const wrapper = mount(CollectionView, { props: { id: 'c1' } })
    await flushPromises()
    await button(wrapper, 'Sharing').trigger('click')
    await flushPromises()
    await wrapper.get('#sharing-municipality').setValue(true)
    expect(wrapper.get('[data-test=save-bar-count]').text()).toBe('1 unsaved change')

    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    await button(wrapper, 'Overview').trigger('click')
    expect(confirm).toHaveBeenCalledWith(UNSAVED.leave)
    expect(wrapper.find('#collection-panel-sharing').exists()).toBe(true)

    confirm.mockReturnValue(true)
    await button(wrapper, 'Overview').trigger('click')
    await flushPromises()
    expect(wrapper.find('#collection-panel-sharing').exists()).toBe(false)
    confirm.mockClear()
    await button(wrapper, 'Sharing').trigger('click') // nothing unsaved is left behind
    await flushPromises()
    await button(wrapper, 'Overview').trigger('click')
    expect(confirm).not.toHaveBeenCalled()
  })

  describe('six tabs, the tab dots and the Overview tiles (admin design §5.5.2, B-79)', () => {
    const failedCrawl: SourceListItem = {
      id: 's1', collectionId: 'c1', type: 'crawl', name: 'umea.se/bygga', classification: 'internal', state: 'active', documents: 840,
      lastRun: { id: 'r1', state: 'failed', startedAt: '2026-10-30T01:00:00Z', finishedAt: '2026-10-30T01:12:00Z' },
    }

    it('has Overview, Content, Documents, Topics, Quality and Sharing, with the counts, each in ?tab=', async () => {
      signedInAs('rag-editor')
      vi.spyOn(api.collections, 'get').mockResolvedValue({ ...base, documentCount: 1204 })
      vi.spyOn(api.collections, 'sources').mockResolvedValue([{ ...failedCrawl, lastRun: null }])
      vi.spyOn(api.collections, 'evaluation').mockResolvedValue({ hasSet: false, questions: [], latestRuns: [] })
      const wrapper = mount(CollectionView, { props: { id: 'c1' } })
      await flushPromises()
      // (Quality carries its dot: no evaluation yet; the icon's name is its text in jsdom.)
      expect(wrapper.findAll('[role=tab]').map((t) => t.text().replace('fiber_manual_record', '').replace(/\s/g, ' '))).toEqual([
        'Overview', 'Content (1)', `Documents (${formatNumber(1204)})`, 'Topics', 'Quality', 'Sharing',
      ].map((t) => t.replace(/\s/g, ' ')))
      await button(wrapper, 'Quality').trigger('click')
      expect(push).not.toHaveBeenCalled() // the tab is kept by replace, not a navigation
      expect(wrapper.find('#collection-panel-quality').attributes('aria-labelledby')).toBe('collection-tab-quality')
    })

    it('opens the tab an old ?tab= value moved to, so bookmarks keep working', async () => {
      signedInAs('rag-editor')
      vi.spyOn(api.collections, 'get').mockResolvedValue(base)
      vi.spyOn(api.collections, 'sources').mockResolvedValue([])
      vi.spyOn(api.collections, 'evaluation').mockResolvedValue({ hasSet: false, questions: [], latestRuns: [] })
      vi.spyOn(api.evaluation, 'questions').mockResolvedValue({ items: [], next: null })
      for (const [old, now] of [['sources', 'content'], ['files', 'content'], ['evaluation', 'quality'], ['retrieval', 'quality'], ['nonsense', 'overview']]) {
        route.query = { tab: old! }
        const wrapper = mount(CollectionView, { props: { id: 'c1' } })
        await flushPromises()
        expect(wrapper.find(`#collection-panel-${now}`).exists(), old).toBe(true)
        wrapper.unmount()
      }
    })

    it('puts a dot on Content after a failed fetch and on Quality without an evaluation, named for assistive technology', async () => {
      signedInAs('rag-editor')
      vi.spyOn(api.collections, 'get').mockResolvedValue({ ...base, documentCount: 840 })
      vi.spyOn(api.collections, 'sources').mockResolvedValue([failedCrawl])
      vi.spyOn(api.collections, 'evaluation').mockResolvedValue({ hasSet: false, questions: [], latestRuns: [] })
      const wrapper = mount(CollectionView, { props: { id: 'c1' }, attachTo: globalThis.document.body })
      await flushPromises()
      const content = wrapper.get('#collection-tab-content')
      expect(content.find('.icon').text()).toBe('fiber_manual_record')
      expect(content.find('.icon').attributes('aria-hidden')).toBe('true')
      expect(content.attributes('aria-label')).toBe(COLLECTION.needsAttention('Content (1)'))
      expect(wrapper.get('#collection-tab-quality').attributes('aria-label')).toBe('Quality, needs attention')
      expect(wrapper.get('#collection-tab-topics').attributes('aria-label')).toBeUndefined()
      wrapper.unmount()
    })

    const run = (over: Record<string, unknown> = {}) => ({
      id: 'e1', kind: 'nightly', variant: 'hybrid', questionCount: 40, k: 10, found: 30, recallAtK: 0.75, mrr: 0.7, wins: 1, losses: 6, comparedRunId: 'e0',
      comparedRecallAtK: 0.78, candidate: false, thresholdProposal: null, startedAt: '2026-11-01T02:00:00Z', finishedAt: '2026-11-01T02:05:00Z',
      documentGone: null, ...over,
    })

    it('has no dot on a healthy knowledge base: a run less than 5 points below the one before is not worse (Home\'s rule)', async () => {
      signedInAs('rag-editor')
      vi.spyOn(api.collections, 'get').mockResolvedValue({ ...base, documentCount: 840 })
      vi.spyOn(api.collections, 'sources').mockResolvedValue([{ ...failedCrawl, lastRun: { ...failedCrawl.lastRun!, state: 'succeeded' } }])
      // More losses than wins, but recall 3 points down: Home lists nothing, so neither does the page (#1049).
      vi.spyOn(api.collections, 'evaluation').mockResolvedValue({ hasSet: true, questions: [], latestRuns: [run()] })
      const wrapper = mount(CollectionView, { props: { id: 'c1' }, attachTo: globalThis.document.body })
      await flushPromises()
      expect(wrapper.get('#collection-tab-content').find('.icon').exists()).toBe(false)
      expect(wrapper.get('#collection-tab-quality').find('.icon').exists()).toBe(false)
      expect(wrapper.get('#collection-tab-quality').attributes('aria-label')).toBeUndefined()
      expect(wrapper.findAll('[data-test=summary-tile-attention]')).toHaveLength(0)
      // Used by: the count and the departments, the names linking to the assistants.
      expect(wrapper.get('[data-test=tile-used-by] [data-test=summary-tile-value]').text()).toBe('1 assistant')
      expect(wrapper.get('[data-test=tile-used-by] [data-test=summary-tile-detail]').text()).toBe('1 department')
      wrapper.unmount()
    })

    it('marks Quality worse, the tab and only its tile, at 5 points or more below the run before, as Home does', async () => {
      signedInAs('rag-editor')
      vi.spyOn(api.collections, 'get').mockResolvedValue({ ...base, documentCount: 840 })
      vi.spyOn(api.collections, 'sources').mockResolvedValue([{ ...failedCrawl, lastRun: { ...failedCrawl.lastRun!, state: 'succeeded' } }])
      // Even wins and losses, but recall 5 points down: worse (AttentionList.Points).
      vi.spyOn(api.collections, 'evaluation').mockResolvedValue({ hasSet: true, questions: [], latestRuns: [run({ wins: 3, losses: 3, comparedRecallAtK: 0.8 })] })
      const wrapper = mount(CollectionView, { props: { id: 'c1' }, attachTo: globalThis.document.body })
      await flushPromises()
      expect(wrapper.get('#collection-tab-quality').attributes('aria-label')).toBe('Quality, needs attention')
      expect(wrapper.get('[data-test=tile-quality] [data-test=summary-tile-attention]').text()).toBe(COLLECTION.tiles.qualityWorse)
      expect(wrapper.findAll('[data-test=summary-tile-attention]')).toHaveLength(1)
      wrapper.unmount()
    })

    it('waits for the sources before saying Never, says so when they cannot be read, and asks for a run once questions exist', async () => {
      signedInAs('rag-editor')
      vi.spyOn(api.collections, 'get').mockResolvedValue(base)
      let answer: (v: SourceListItem[]) => void = () => undefined
      vi.spyOn(api.collections, 'sources').mockReturnValue(new Promise((resolve) => (answer = resolve)))
      vi.spyOn(api.collections, 'evaluation').mockResolvedValue({ hasSet: true, questions: [{ layer: 'generated', state: 'active', count: 12 }], latestRuns: [] })
      const wrapper = mount(CollectionView, { props: { id: 'c1' } })
      await flushPromises()
      expect(wrapper.get('[data-test=tile-last-fetch] [data-test=summary-tile-value]').text()).toBe('–')
      // The evaluation is read after the sources: until then Quality is a dash with no action, not "Not measured".
      expect(wrapper.get('[data-test=tile-quality] [data-test=summary-tile-value]').text()).toBe('–')
      expect(wrapper.find('[data-test=tile-quality] button').exists()).toBe(false)
      answer([])
      await flushPromises()
      expect(wrapper.get('[data-test=tile-last-fetch] [data-test=summary-tile-value]').text()).toBe(COLLECTION.tiles.never)
      // Questions exist, no run yet: the tile asks for a run, not for questions.
      expect(wrapper.get('[data-test=tile-quality] [data-test=run-evaluation]').text()).toBe(COLLECTION.tiles.runEvaluation)
      expect(wrapper.find('[data-test=create-questions]').exists()).toBe(false)
      // Tiles are groups named by their title, not landmarks (#1049).
      const tile = wrapper.get('[data-test=tile-documents]')
      expect(tile.attributes('role')).toBe('group')
      expect(tile.element.tagName).toBe('DIV')
      expect(tile.find('h2, h3').exists()).toBe(false)
    })

    it('shows the run Try without saving starts once it ends, without a reload (#1049)', async () => {
      signedInAs('rag-editor')
      vi.spyOn(api.collections, 'get').mockResolvedValue(base)
      vi.spyOn(api.collections, 'sources').mockResolvedValue([])
      const overview = vi.spyOn(api.collections, 'evaluation').mockResolvedValue({ hasSet: true, questions: [], latestRuns: [] })
      vi.spyOn(api.evaluation, 'questions').mockResolvedValue({ items: [], next: null })
      vi.spyOn(api.evaluation, 'run').mockResolvedValue({ jobId: 'j7', alreadyQueued: false })
      const job = vi.spyOn(api.jobs, 'get').mockResolvedValue({ id: 'j7', state: 'succeeded' } as never)
      route.query = { tab: 'quality' }
      const wrapper = mount(CollectionView, { props: { id: 'c1' } })
      await flushPromises()
      const before = overview.mock.calls.length
      await wrapper.get('#rs-candidates').setValue('120')
      await wrapper.get('[data-test=try-retrieval]').trigger('click')
      await flushPromises()
      await new Promise((r) => setTimeout(r, 0))
      await flushPromises()
      expect(job).toHaveBeenCalledWith('j7')
      await eventually(() => expect(overview.mock.calls.length).toBeGreaterThan(before))
    })
  })
})
