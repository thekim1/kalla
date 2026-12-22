import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { formatNumber } from '@/utils/format'
import { COMMON, PLATFORM } from '@/utils/labels'
import PlatformResourceView from './PlatformResourceView.vue'
import { resetOpenApiCache } from './schema'

function json(body: unknown) {
  return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
}

afterEach(() => {
  vi.unstubAllGlobals()
  resetOpenApiCache()
  document.cookie = 'RAG-XSRF-TOKEN=; Max-Age=0; path=/'
})

describe('Platform objects: the generic list and form (admin design §5.8)', () => {
  it('shows a row\'s actions above its edit form', async () => {
    const profiles = [{ id: 'sp1', host: 'www.umea.se', presetId: 'sitevision', appliedVersion: 2, appliedAt: '2026-11-01T12:00:00Z' }]
    const doc = { paths: { '/api/site-profiles/{id}': { put: { requestBody: { content: { 'application/json': { schema: { properties: { presetId: { type: 'string' } } } } } } } } } }
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(
      url === '/openapi/v1.json' ? doc : url === '/api/site-profiles' ? profiles : { profile: {} },
    ))))
    const wrapper = mount(PlatformResourceView, { props: { resource: 'site-profiles' }, attachTo: document.body })
    await flushPromises()
    await wrapper.get('tbody tr').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('[data-test="action-rollback"]')).not.toBeNull()
    expect(document.body.querySelector('[data-test="row-id"]')!.textContent).toContain('sp1')
    expect(wrapper.find('[data-test="details"]').exists()).toBe(false)
    wrapper.unmount()
  })

  it('shows a site profile\'s proposal with its check, and approves it after asking (B-101)', async () => {
    document.cookie = 'RAG-XSRF-TOKEN=t; path=/'
    const proposal = {
      number: 3,
      createdAt: '2026-12-10T08:00:00Z',
      check: {
        passed: false, largestLoss: 1, emptyPages: 1, boilerplateBefore: 0.2, boilerplateAfter: 0.25,
        pages: [
          { url: 'https://www.umea.se/a', wordsBefore: 100, wordsAfter: 80, lost: 0.2 },
          { url: 'https://www.umea.se/b', wordsBefore: 50, wordsAfter: 0, lost: 1 },
        ],
      },
      reasons: ['check', 'manual'],
      changes: [{ field: 'mainRoot', before: '"main, .pagecontent"', after: '"main"' }],
    }
    const profiles = [
      { id: 'sp1', host: 'www.umea.se', presetId: 'sitevision', appliedVersion: 2, origin: 'learned', appliedAt: '2026-11-01T12:00:00Z', proposal },
      { id: 'sp2', host: 'www.example.se', presetId: null, appliedVersion: 1, origin: 'manual', appliedAt: '2026-11-01T12:00:00Z', proposal: null },
    ]
    const doc = { paths: { '/api/site-profiles/{id}': { put: { requestBody: { content: { 'application/json': { schema: { properties: { presetId: { type: 'string' } } } } } } } } } }
    const fetch = vi.fn((url: string, init?: RequestInit) => Promise.resolve(json(
      init?.method === 'POST' ? { jobId: 'j1', siteProfileId: 'sp1' } : url === '/openapi/v1.json' ? doc : url === '/api/site-profiles' ? profiles : { profile: {} },
    )))
    vi.stubGlobal('fetch', fetch)
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true)
    const wrapper = mount(PlatformResourceView, { props: { resource: 'site-profiles' }, attachTo: document.body })
    await flushPromises()
    const rows = wrapper.findAll('tbody tr')
    expect(rows[0]!.text()).toContain('Learned')
    expect(rows[0]!.text()).toContain('Version 3 waits')
    expect(rows[1]!.text()).toContain('Edited by hand')

    await rows[0]!.trigger('click')
    await flushPromises()
    const details = [...document.body.querySelectorAll('[data-test="details"]')].map((d) => d.textContent ?? '')
    expect(details[0]).toContain('Proposal: version 3')
    expect(details[0]).toContain('Failed')
    expect(details[0]).toContain('it failed its check; the profile in use was edited by hand')
    expect(details[1]).toContain('mainRoot: "main, .pagecontent" → "main"')
    // The page that loses the most text comes first.
    expect(details[2]!.indexOf('/b')).toBeLessThan(details[2]!.indexOf('/a'))
    expect(document.body.querySelector('[data-test="action-reject"]')).not.toBeNull()

    const approve = () => document.body.querySelector<HTMLButtonElement>('[data-test="action-approve"]')!
    approve().click()
    await flushPromises()
    expect(confirm).toHaveBeenLastCalledWith('Use version 3 for www.umea.se? The host’s pages are processed again with it.')
    expect(fetch.mock.calls.some(([, init]) => init?.method === 'POST')).toBe(false)
    approve().click()
    await flushPromises()
    expect(fetch.mock.calls.find(([, init]) => init?.method === 'POST')![0]).toBe('/api/site-profiles/sp1/versions/3/approve')
    wrapper.unmount()
  })

  it('lists a host whose first learning failed, and its form sets the first version without asking for one', async () => {
    document.cookie = 'RAG-XSRF-TOKEN=t; path=/'
    const profiles = [{ id: 'sp3', host: 'liten.example.se', presetId: null, appliedVersion: null, origin: null, appliedAt: null, proposal: null }]
    const doc = { paths: { '/api/site-profiles/{id}': { put: { requestBody: { content: { 'application/json': { schema: { properties: { presetId: { type: 'string' }, version: { type: 'integer', nullable: true } } } } } } } } } }
    const fetch = vi.fn((url: string, init?: RequestInit) => Promise.resolve(json(
      init?.method === 'PUT' ? { jobId: 'j1', siteProfileId: 'sp3' } : url === '/openapi/v1.json' ? doc : profiles,
    )))
    vi.stubGlobal('fetch', fetch)
    const wrapper = mount(PlatformResourceView, { props: { resource: 'site-profiles' }, attachTo: document.body })
    await flushPromises()
    expect(wrapper.get('tbody tr').text()).toContain('None yet: learning did not succeed')
    await wrapper.get('tbody tr').trigger('click')
    await flushPromises()
    expect(fetch.mock.calls.some(([url]) => url.includes('/versions/'))).toBe(false)
    expect(document.body.querySelector('[data-test="action-rollback"]')).toBeNull()
    document.body.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }))
    await flushPromises()
    const put = fetch.mock.calls.find(([, init]) => init?.method === 'PUT')!
    expect(put[0]).toBe('/api/site-profiles/sp3')
    expect(JSON.parse(String(put[1]!.body)).version ?? null).toBeNull()
    wrapper.unmount()
  })

  it('offers no approve or reject on a site profile without a proposal', async () => {
    const profiles = [{ id: 'sp2', host: 'www.example.se', appliedVersion: 1, origin: 'manual', proposal: null }]
    const doc = { paths: { '/api/site-profiles/{id}': { put: { requestBody: { content: { 'application/json': { schema: { properties: { presetId: { type: 'string' } } } } } } } } } }
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(url === '/openapi/v1.json' ? doc : url === '/api/site-profiles' ? profiles : { profile: {} }))))
    const wrapper = mount(PlatformResourceView, { props: { resource: 'site-profiles' }, attachTo: document.body })
    await flushPromises()
    await wrapper.get('tbody tr').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('[data-test="action-rollback"]')).not.toBeNull()
    expect(document.body.querySelector('[data-test="action-approve"]')).toBeNull()
    expect(document.body.querySelector('[data-test="action-reject"]')).toBeNull()
    wrapper.unmount()
  })

  it('drops a shown-once secret when the drawer closes', async () => {
    document.cookie = 'RAG-XSRF-TOKEN=t; path=/'
    const profiles = [{ id: 'sp1', host: 'www.umea.se', presetId: 'sitevision', appliedVersion: 2, appliedAt: '2026-11-01T12:00:00Z' }]
    const doc = { paths: { '/api/site-profiles/{id}': { put: { requestBody: { content: { 'application/json': { schema: { properties: { presetId: { type: 'string' } } } } } } } } } }
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(
      url === '/openapi/v1.json' ? doc : url === '/api/site-profiles' ? profiles : url.endsWith('/rollback') ? { secret: 'shown-once' } : { profile: {} },
    ))))
    const wrapper = mount(PlatformResourceView, { props: { resource: 'site-profiles' }, attachTo: document.body })
    await flushPromises()
    await wrapper.get('tbody tr').trigger('click')
    await flushPromises()
    ;(document.body.querySelector('[data-test="action-rollback"]') as HTMLButtonElement).click()
    await flushPromises()
    expect(document.body.querySelector('[data-test="secret"]')!.textContent).toContain('shown-once')

    const close = [...document.body.querySelectorAll('button')].find((b) => b.textContent?.trim() === COMMON.close && !b.getAttribute('aria-label'))!
    close.click()
    await flushPromises()
    expect((wrapper.vm as unknown as { secret: string | null }).secret).toBeNull()
    wrapper.unmount()
  })

  it('deletes an assistant template after asking, with its version, and keeps it when the question is declined (B-54)', async () => {
    document.cookie = 'RAG-XSRF-TOKEN=t; path=/'
    const templates = [{ id: 't1', name: 'Intern policy', description: 'Medarbetare.', isActive: true, notFound: {}, querySteps: {}, systemPrompt: 'x', version: '42' }]
    const doc = { paths: { '/api/assistant-templates/{id}': { put: { requestBody: { content: { 'application/json': { schema: { properties: { name: { type: 'string' } } } } } } } } } }
    const fetch = vi.fn((url: string, init?: RequestInit) => Promise.resolve(
      init?.method === 'DELETE' ? new Response(null, { status: 204 }) : json(url === '/openapi/v1.json' ? doc : templates),
    ))
    vi.stubGlobal('fetch', fetch)
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true)
    const wrapper = mount(PlatformResourceView, { props: { resource: 'assistant-templates' }, attachTo: document.body })
    await flushPromises()
    await wrapper.get('tbody tr').trigger('click')
    await flushPromises()

    const button = () => document.body.querySelector<HTMLButtonElement>('[data-test="delete"]')!
    button().click()
    await flushPromises()
    expect(confirm).toHaveBeenLastCalledWith('Delete Intern policy? Assistants created from it keep their copy.')
    expect(fetch.mock.calls.some(([, init]) => init?.method === 'DELETE')).toBe(false)

    button().click()
    await flushPromises()
    const deleted = fetch.mock.calls.find(([, init]) => init?.method === 'DELETE')!
    expect(deleted[0]).toBe('/api/assistant-templates/t1?version=42')
    expect(document.body.querySelector('[data-test="delete"]')).toBeNull()
    wrapper.unmount()
  })

  it('shows a model\'s type, where it runs and its source in words, not their codes (#1271 point 20)', async () => {
    const models = [
      { name: 'fors/chat', kind: 'route', residencies: ['OnPrem', 'Eu'], source: 'catalog', contextWindow: 32768, maxOutputTokens: 4096, limitsSource: 'catalog' },
      { name: 'local/old', kind: 'model', residencies: ['External'], source: 'manual', contextWindow: null, maxOutputTokens: null, limitsSource: 'manual' },
    ]
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(url === '/api/gateway/models' ? models : null))))
    const wrapper = mount(PlatformResourceView, { props: { resource: 'gateway-models' } })
    await flushPromises()
    const [route, manual] = wrapper.findAll('tbody tr').map((r) => r.findAll('td > span.min-w-0').map((c) => c.text()))
    expect(route!.slice(0, 3)).toEqual(['Route', 'Own servers, EU', 'AI gateway'])
    expect(manual!.slice(0, 3)).toEqual(['Model', 'Outside the EU', 'Manual'])
    expect(route![3]).toBe(formatNumber(32768))
    expect(wrapper.get('tbody').text()).not.toMatch(/OnPrem|\bEu\b|External|catalog|manual|route/)
    wrapper.unmount()
  })

  it('names the information classes and history modes of Data protection, in the list and the drawer\'s title (#1271 point 24)', async () => {
    const policies = [{ classification: 'internal', defaultHistoryMode: 'none', retentionDefaultDays: 30, encryptionRequired: true, version: '1' }]
    const doc = { paths: { '/api/data-protection/{level}': { put: { requestBody: { content: { 'application/json': { schema: { properties: { defaultHistoryMode: { type: 'string' } } } } } } } } } }
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(url === '/openapi/v1.json' ? doc : policies))))
    const wrapper = mount(PlatformResourceView, { props: { resource: 'data-protection' }, attachTo: document.body })
    await flushPromises()
    const cells = wrapper.get('tbody tr').text()
    expect(cells).toContain('Internal')
    expect(cells).toContain(PLATFORM.dataProtection.historyModes.none)
    expect(cells).not.toMatch(/internal|none/)
    await wrapper.get('tbody tr').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('dialog h2')!.textContent).toBe('Internal')
    expect(document.body.querySelector('label[for="platform-data-protection-defaultHistoryMode"]')!.textContent).toContain('Default history mode')
    wrapper.unmount()
  })

  it.each([
    ['site-profiles', 'New site profile'],
    ['assistant-templates', 'New assistant template'],
  ])('titles the create drawer of %s as one new row: "%s" (#1271 point 21)', async (resource, title) => {
    const doc = { paths: {} }
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(url === '/openapi/v1.json' ? doc : []))))
    const wrapper = mount(PlatformResourceView, { props: { resource }, attachTo: document.body })
    await flushPromises()
    await wrapper.get('[data-test="create"]').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('dialog h2')!.textContent).toBe(title)
    wrapper.unmount()
  })
})
