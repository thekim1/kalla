import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { api } from '@/api'
import type { DocumentAttachment, DocumentDetail } from '@/api/types'
import { COLLECTION, DOCUMENT } from '@/utils/labels'
import { JOB_MESSAGES } from '@/utils/messages'
import DocumentDrawer from './DocumentDrawer.vue'

const detail = (overrides: Partial<DocumentDetail>): DocumentDetail => ({
  id: 'mail', sourceId: 's1', identityKind: 'upload', title: 'Kallelse till sammanträde', url: null, displayName: 'Kallelse.eml', mediaType: 'message/rfc822',
  parseOutcome: 'ok', fetchedAt: '2026-12-03T09:00:00Z', liveChunkSetId: 'cs', chunkSets: [{ id: 'cs', state: 'live', chunkCount: 2, pii: { flagged: false, typesFired: [] } }],
  runItems: [{ runId: 'r1', itemId: 1, at: '2026-12-03T09:00:00Z', outcome: 'added', reason: null }], parentDocumentId: null, parentTitle: null,
  attachmentOrdinal: null, depth: 0, attachments: [], piiDecision: null, piiDecidedAt: null, piiDecidedBy: null, piiFalsePositiveTypes: null, ...overrides,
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
