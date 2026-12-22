import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { api } from '@/api'
import type { DocumentAttachment, DocumentDetail, ParseObservation } from '@/api/types'
import { COLLECTION, DOCUMENT } from '@/utils/labels'
import { JOB_MESSAGES } from '@/utils/messages'
import { formatDateTime } from '@/utils/format'
import DocumentDrawer from './DocumentDrawer.vue'
import { methodText, ruleText } from './documents'

const detail = (overrides: Partial<DocumentDetail>): DocumentDetail => ({
  id: 'mail', sourceId: 's1', identityKind: 'upload', title: 'Kallelse till sammanträde', url: null, displayName: 'Kallelse.eml', mediaType: 'message/rfc822',
  parseOutcome: 'ok', fetchedAt: '2026-12-03T09:00:00Z', liveChunkSetId: 'cs', chunkSets: [{ id: 'cs', state: 'live', chunkCount: 2, pii: { flagged: false, typesFired: [] } }],
  runItems: [{ runId: 'r1', itemId: 1, at: '2026-12-03T09:00:00Z', outcome: 'added', reason: null }], parentDocumentId: null, parentTitle: null,
  attachmentOrdinal: null, depth: 0, attachments: [], piiDecision: null, piiDecidedAt: null, piiDecidedBy: null, piiFalsePositiveTypes: null, parseObservations: [], ...overrides,
})
const attachment = (id: string, displayName: string, outcome: string | null, reason: string | null = null): DocumentAttachment => ({
  id, ordinal: Number(id.slice(1)), displayName, mediaType: null, live: outcome === 'added', outcome, reason, outcomeAt: null,
})

async function open(document_: DocumentDetail) {
  const get = vi.spyOn(api.documents, 'get').mockResolvedValue(document_)
  const wrapper = mount(DocumentDrawer, {
    props: { collectionId: 'c1', documentId: document_.id }, global: { stubs: { RouterLink: RouterLinkStub } }, attachTo: document.body,
  })
  await flushPromises()
  return { wrapper, get }
}

const page = () => document.body.querySelector('dialog')!
const to = (id: string) => ({ name: 'collection', params: { id: 'c1' }, query: { tab: 'documents', document: id } })

describe('A document\'s page and an e-mail\'s attachments (B-104; connectors design §10)', () => {
  it('lists an e-mail\'s attachments with their name, outcome and reason, each linking its own page', async () => {
    const { wrapper, get } = await open(detail({
      attachments: [attachment('a1', 'Protokoll 2026-10-15.pdf', 'added'), attachment('a2', 'arkiv.zip', 'unsupported', 'upload.archive'),
        attachment('a3', 'underlag.docx', null)],
    }))
    expect(get).toHaveBeenCalledWith('mail')
    expect(page().querySelector('h2')!.textContent).toBe('Kallelse till sammanträde')
    const rows = [...page().querySelectorAll('[data-test^=attachment-a]')]
    expect(rows.map((r) => r.querySelector('[data-test=attachment-outcome]')!.textContent!.trim())).toEqual(['New', 'Not supported', DOCUMENT.processing])
    expect(rows[1]!.querySelector('[data-test=attachment-reason]')!.textContent).toBe(JOB_MESSAGES['upload.archive'])
    const links = wrapper.findAllComponents(RouterLinkStub)
    expect(links.map((l) => [l.text(), l.props('to')])).toEqual([
      ['Protokoll 2026-10-15.pdf', to('a1')], ['arkiv.zip', to('a2')], ['underlag.docx', to('a3')],
    ])
    expect(page().querySelector('[aria-label=Attachments]')).not.toBeNull()
    expect(page().querySelector('[data-test=attachment-of]')).toBeNull()
  })

  it('names an attachment\'s e-mail with a link and says it follows the e-mail; it offers no remove, replace or keep', async () => {
    const { wrapper } = await open(detail({
      id: 'a1', identityKind: 'attachment', title: 'Protokoll', displayName: 'Protokoll 2026-10-15.pdf', mediaType: 'application/pdf',
      parentDocumentId: 'mail', parentTitle: 'Kallelse till sammanträde', attachmentOrdinal: 1, depth: 1,
    }))
    expect(page().querySelector('[data-test=attachment-of]')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Attachment of Kallelse till sammanträde')
    const parent = wrapper.getComponent(RouterLinkStub)
    expect(parent.props('to')).toEqual(to('mail'))
    expect(parent.attributes('aria-label')).toBe('Show the e-mail Kallelse till sammanträde')
    expect(page().querySelector('[data-test=follows-email]')!.textContent).toBe(DOCUMENT.followsEmail)
    expect(page().querySelector('[data-test=document-details]')!.textContent).toContain('2 passages')
    expect([...page().querySelectorAll('button')].map((b) => b.getAttribute('aria-label'))).toEqual(['Close'])
    expect(page().querySelector('footer')).toBeNull()
  })

  it('says a document is searchable only while its current set is live, not while it is held or rejected', async () => {
    const state = async (overrides: Partial<DocumentDetail>) => {
      const { wrapper } = await open(detail(overrides))
      const text = page().querySelector('[data-test=document-state]')!.textContent!.trim()
      wrapper.unmount()
      document.body.innerHTML = ''
      return text
    }
    const held = [{ id: 'cs', state: 'held', chunkCount: 2, pii: { flagged: true, typesFired: ['phone'] } }]
    expect(await state({})).toBe(COLLECTION.live)
    expect(await state({ chunkSets: held, piiDecision: 'rejected' })).toBe(COLLECTION.notLive)
    expect(await state({ chunkSets: held })).toBe(COLLECTION.notLive)
    expect(await state({ chunkSets: [], liveChunkSetId: null })).toBe(COLLECTION.notLive)
  })

  it('closes by its close button, and says so when the document cannot be read', async () => {
    vi.spyOn(api.documents, 'get').mockRejectedValue(new Error('boom'))
    const wrapper = mount(DocumentDrawer, { props: { collectionId: 'c1', documentId: 'gone' }, global: { stubs: { RouterLink: RouterLinkStub } }, attachTo: document.body })
    await flushPromises()
    expect(page().querySelector('[role=alert], .text-danger')).not.toBeNull()
    ;(page().querySelector('button[aria-label=Close]') as HTMLButtonElement).click()
    expect(wrapper.emitted('close')).toHaveLength(1)
  })
})

describe('How a document was read (processing §3.5)', () => {
  const read = (hour: number, overrides: Partial<ParseObservation> = {}): ParseObservation => ({
    observedAt: `2026-12-20T0${hour}:00:00Z`, strategy: 'text-layer', parseRule: 'protokoll@1', parserBuild: 'sha256:b', score: 0.8125,
    metrics: { 'strategy.docling-ocr': 0.25, 'strategy.text-layer': 0.75, tables: 1200, ocrConfidence: 0.914, emptyPageRatio: 0 }, ...overrides,
  })
  const text = (test: string) => page().querySelector(`[data-test=${test}]`)?.textContent?.trim()

  it('shows the latest parse with its methods and page shares, rule, score, OCR confidence, tables and empty pages', async () => {
    await open(detail({ parseObservations: [read(9)] }))
    expect(page().querySelector('[data-test=parse-quality] h3')!.textContent).toBe('Parse quality')
    expect(text('parse-latest')).toContain(formatDateTime('2026-12-20T09:00:00Z'))
    expect([...page().querySelectorAll('[data-test=parse-method] > span')].map((s) => s.textContent)).toEqual([
      'Text stored in the file: 75% of the pages', 'Layout, with text recognition (OCR) of images: 25% of the pages',
    ])
    expect(text('parse-rule')).toBe('Minutes (protokoll@1)')
    // The page's own number formats: Swedish decimals and thousands.
    expect([text('parse-score'), text('parse-ocr'), text('parse-tables'), text('parse-empty')]).toEqual(['81,3%', '91,4%', '1\u00A0200', '0%'])
    expect(page().querySelector('[data-test=parse-older]')).toBeNull()
  })

  it('leaves out what a web page does not have: a rule, tables, OCR and pages', async () => {
    await open(detail({ parseObservations: [read(9, {
      strategy: 'parse=html(profile=www.umea.se@3)', parseRule: null, parserBuild: null, score: 1,
      metrics: { 'strategy.parse=html(profile=www.umea.se@3)': 1, chars: 1634, boilerplateShare: 0.4 },
    })] }))
    expect([...page().querySelectorAll('[data-test=parse-latest] dt')].map((d) => d.textContent)).toEqual(['Read', 'Method', 'Score'])
    expect(text('parse-method')).toBe("Web page, with the site's profile, version 3")
    expect(text('parse-score')).toBe('100%')
  })

  it('puts the older parses behind a closed disclosure, in their order', async () => {
    await open(detail({ parseObservations: [read(9), read(8, { score: 0.5 }), read(7, { parseRule: null, strategy: 'docling-ocr-force' })] }))
    const older = page().querySelector<HTMLDetailsElement>('[data-test=parse-older]')!
    // The score's hint is under the latest one only.
    expect([...page().querySelectorAll('[data-test=parse-score-hint]')].map((h) => h.textContent)).toEqual([DOCUMENT.parseQuality.scoreHint])
    expect(older.textContent).not.toContain(DOCUMENT.parseQuality.scoreHint)
    expect(older.open).toBe(false)
    expect(older.querySelector('summary')!.textContent!.trim()).toContain('2 earlier readings')
    expect([...older.querySelectorAll('li')].map((l) => [...l.children].map((c) => c.textContent))).toEqual([
      [`${formatDateTime('2026-12-20T08:00:00Z')} · Score 50%`, 'Text stored in the file · Minutes (protokoll@1)'],
      [`${formatDateTime('2026-12-20T07:00:00Z')} · Score 81,3%`, 'Text recognition (OCR) of the whole page'],
    ])
  })

  it('says so when nothing is recorded', async () => {
    await open(detail({}))
    expect(text('parse-none')).toBe(DOCUMENT.parseQuality.none)
    expect(page().querySelector('[data-test=parse-latest]')).toBeNull()
  })

  it('names every kind of strategy and rule, also one cut short', () => {
    expect(['parse=auto[docling-docx]', 'parse=auto(rule=protokoll@1)[docling-docx]', 'parse=text[markdown]', 'parse=csv[csv-table]', 'parse=html(preset=generic@1)',
      'parse=html(profile=www.umea.se', 'new-strategy', 'unknown', null].map(methodText)).toEqual([
      'The whole file at once', 'The whole file at once', 'Text file', 'Table file (CSV)', 'Web page, with the standard rules',
      "Web page, with the site's profile", 'new-strategy', 'Unknown', 'Unknown',
    ])
    expect(['default@1', 'regulations@1', '0198c2f4-5d5e-7c3a-9d3b-5f7d3a1b2c3d@9f8e7d'].map(ruleText)).toEqual([
      'Standard (default@1)', 'Regulations (regulations@1)', 'Made by an administrator',
    ])
  })
})
