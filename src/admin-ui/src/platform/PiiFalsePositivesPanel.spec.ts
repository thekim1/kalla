import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { PII_FALSE_POSITIVES as L, PII_RULES } from '@/utils/labels'
import { PII_FALSE_POSITIVE_MESSAGES as M } from '@/utils/messages'
import PiiFalsePositivesPanel from './PiiFalsePositivesPanel.vue'

function json(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

afterEach(() => vi.unstubAllGlobals())

const doc = (id: string, title: string | null, extra: Record<string, unknown> = {}) => ({
  documentId: id, title, displayName: null, url: `https://www.umea.se/${id}`, sourceId: `s-${id}`, sourceName: 'Sidor',
  collectionId: 'c1', collectionName: 'Webb', decidedAt: '2026-12-01T10:00:00Z', ...extra,
})

function mountPanel() {
  return mount(PiiFalsePositivesPanel, { global: { stubs: { RouterLink: RouterLinkStub } } })
}

describe('Settings, Personal data: the false positives per type (admin design §5.10; processing design §9.5)', () => {
  it('lists each type with its count and its documents, linked to their page and source', async () => {
    const fetch = vi.fn().mockResolvedValue(json({
      days: 90, since: '2026-09-22T00:00:00Z',
      types: [
        { type: 'emailExternal', count: 2, documents: [doc('d1', 'Kontakt'), doc('d2', null, { displayName: 'personal.pdf' })] },
        { type: 'phone', count: 1, documents: [doc('d1', 'Kontakt')] },
      ],
    }))
    vi.stubGlobal('fetch', fetch)
    const wrapper = mountPanel()
    await flushPromises()

    expect(String(fetch.mock.calls[0]![0])).toContain('/api/pii/false-positives')
    expect(wrapper.get('h2').text()).toBe(L.title)
    expect(wrapper.text()).toContain(M.explanation)
    const sections = wrapper.findAll('section [data-test^=pii-fp-]').filter((s) => s.element.tagName === 'SECTION')
    expect(sections.map((s) => s.attributes('data-test'))).toEqual(['pii-fp-emailExternal', 'pii-fp-phone'])
    const external = wrapper.get('[data-test=pii-fp-emailExternal]')
    expect(external.get('h3').text()).toContain(PII_RULES.types.emailExternal)
    expect(external.get('[data-test=pii-fp-count]').text()).toBe(L.count(2))
    const links = external.findAllComponents(RouterLinkStub)
    // The document's name (else its file name), to its page over the knowledge base's Documents tab; then its source.
    expect(links.map((l: { text: () => string }) => l.text())).toEqual(['Kontakt', 'Webb · Sidor', 'personal.pdf', 'Webb · Sidor'])
    expect(links[0]!.props('to')).toEqual({ name: 'collection', params: { id: 'c1' }, query: { tab: 'documents', document: 'd1' } })
    expect(links[1]!.props('to')).toEqual({ name: 'source', params: { id: 's-d1' } })
    expect(wrapper.get('[data-test=pii-fp-phone] [data-test=pii-fp-count]').text()).toBe(L.count(1))
    expect(wrapper.find('[data-test=pii-fp-more]').exists()).toBe(false)
    expect(wrapper.find('[data-test=pii-false-positives-empty]').exists()).toBe(false)
  })

  it('says when only the newest documents of a type are listed', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(json({
      days: 90, since: '2026-09-22T00:00:00Z', types: [{ type: 'name', count: 51, documents: [doc('d1', 'Lista')] }],
    })))
    const wrapper = mountPanel()
    await flushPromises()
    expect(wrapper.get('[data-test=pii-fp-more]').text()).toBe(L.more(1, 51))
  })

  it('says so when nothing was marked false positive', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(json({ days: 90, since: '2026-09-22T00:00:00Z', types: [] })))
    const wrapper = mountPanel()
    await flushPromises()
    expect(wrapper.get('[data-test=pii-false-positives-empty]').text()).toBe(M.empty)
    expect(wrapper.findAll('[data-test=pii-fp-document]')).toHaveLength(0)
  })

  it('shows an error with a retry when the read fails', async () => {
    const fetch = vi.fn()
      .mockResolvedValueOnce(json({ title: 'Boom', status: 500 }, 500))
      .mockResolvedValueOnce(json({ days: 90, since: '2026-09-22T00:00:00Z', types: [] }))
    vi.stubGlobal('fetch', fetch)
    const wrapper = mountPanel()
    await flushPromises()
    expect(wrapper.find('[role=alert]').exists()).toBe(true)
    await wrapper.get('[role=alert] button').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-test=pii-false-positives-empty]').exists()).toBe(true)
  })
})
