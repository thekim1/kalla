import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { routeLocationKey, routerKey } from 'vue-router'
import { useUiStore } from '@/stores/ui'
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
      url === '/openapi/v1.json' ? doc : url === '/api/site-profiles' ? profiles : url.endsWith('/versions') ? [] : { profile: {} },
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
      init?.method === 'POST' ? { jobId: 'j1', siteProfileId: 'sp1' } : url === '/openapi/v1.json' ? doc : url === '/api/site-profiles' ? profiles : url.endsWith('/versions') ? [] : { profile: {} },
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
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(url === '/openapi/v1.json' ? doc : url === '/api/site-profiles' ? profiles : url.endsWith('/versions') ? [] : { profile: {} }))))
    const wrapper = mount(PlatformResourceView, { props: { resource: 'site-profiles' }, attachTo: document.body })
    await flushPromises()
    await wrapper.get('tbody tr').trigger('click')
    await flushPromises()
    expect(document.body.querySelector('[data-test="action-rollback"]')).not.toBeNull()
    expect(document.body.querySelector('[data-test="action-approve"]')).toBeNull()
    expect(document.body.querySelector('[data-test="action-reject"]')).toBeNull()
    wrapper.unmount()
  })

  describe('a site profile\'s previous version, its history and the change\'s outcome (admin design §4.5, §5.8)', () => {
    const profile = { id: 'sp1', host: 'www.umea.se', presetId: 'sitevision', appliedVersion: 3, previousVersion: 2, origin: 'manual', appliedAt: '2026-11-01T12:00:00Z', proposal: null as unknown }
    const version = {
      number: 1, origin: 'learned', state: 'superseded', createdBy: 'system:worker', createdByName: null, createdAt: '2026-10-01T10:00:00Z', appliedAt: '2026-10-01T10:00:00Z',
      appliedBy: 'system:worker', appliedByName: null, check: null, reasons: [] as string[], learnedFromRunId: null as string | null, learnedFromRunStartedAt: null as string | null,
    }
    const field = { toVersion: { type: ['null', 'integer'] }, version: { type: ['null', 'integer'] } }
    const doc = { paths: {
      '/api/site-profiles/{id}': { put: { requestBody: { content: { 'application/json': { schema: { properties: { presetId: { type: 'string' } } } } } } } },
      '/api/site-profiles/{id}/rollback': { post: { requestBody: { content: { 'application/json': { schema: { properties: field } } } } } },
    } }

    /** The page over a fetch that answers the reads, and the change with `change`; the route is `?<query>`. */
    async function open(options: { rows?: unknown[] | (() => unknown[]); versions?: unknown[]; change?: () => Response; job?: (id: string) => unknown; query?: Record<string, string> } = {}) {
      document.cookie = 'RAG-XSRF-TOKEN=t; path=/'
      const fetch = vi.fn(async (url: string, init?: RequestInit) => (
        init?.method === 'POST' ? (options.change?.() ?? json({ jobId: 'j1', siteProfileId: 'sp1' }))
        : json(url === '/openapi/v1.json' ? doc : url === '/api/site-profiles' ? (typeof options.rows === 'function' ? options.rows() : (options.rows ?? [profile])) : url.startsWith('/api/jobs/') ? options.job?.(url.split('/').pop()!)
          : url.endsWith('/versions') ? (options.versions ?? [version]) : { profile: {} })
      ))
      vi.stubGlobal('fetch', fetch)
      const replace = vi.fn()
      const wrapper = mount(PlatformResourceView, {
        props: { resource: 'site-profiles' }, attachTo: document.body,
        global: { stubs: { RouterLink: RouterLinkStub }, provide: { [routerKey as symbol]: { replace }, [routeLocationKey as symbol]: { query: options.query ?? {} } } },
      })
      await flushPromises()
      return { wrapper, fetch, replace }
    }
    const posts = (fetch: { mock: { calls: [string, RequestInit?][] } }) => fetch.mock.calls.filter(([, init]) => init?.method === 'POST').map(([url, init]) => [url, JSON.parse(String(init!.body ?? 'null'))])
    const drawer = (selector: string) => document.body.querySelector<HTMLElement>(selector)

    it('restores the previous version in one click after naming both versions, and reads the list again when the worker has done it', async () => {
      let state = 'running'
      vi.useFakeTimers()
      const { wrapper, fetch } = await open({ job: () => ({ id: 'j1', state, result: null, lastError: null }) })
      const confirm = vi.spyOn(window, 'confirm').mockReset().mockReturnValueOnce(false).mockReturnValueOnce(true)
      await wrapper.get('tbody tr').trigger('click')
      await flushPromises()
      const button = drawer('[data-test="action-restore-previous"]')!
      expect(button.textContent).toContain('Restore the previous version')
      button.click()
      await flushPromises()
      expect(confirm).toHaveBeenLastCalledWith('Restore version 2 for www.umea.se? It takes the place of version 3, and the host’s pages are processed again with it.')
      expect(posts(fetch)).toEqual([])
      button.click()
      await flushPromises()
      expect(posts(fetch)).toEqual([['/api/site-profiles/sp1/rollback', { toVersion: 2, version: 3 }]])

      const reads = () => fetch.mock.calls.filter(([url]) => url === '/api/site-profiles').length
      expect(reads()).toBe(1)
      state = 'succeeded'
      await vi.advanceTimersByTimeAsync(10_000)
      await flushPromises()
      expect(reads()).toBe(2)
      expect(wrapper.find('[data-test="change-failed"]').exists()).toBe(false)
      vi.useRealTimers()
      wrapper.unmount()
    })

    it('says that the proposal is withdrawn, and offers no one-click restore without a previous version', async () => {
      const proposal = { number: 4, createdAt: '2026-12-10T08:00:00Z', check: null, reasons: ['manual'], changes: [] }
      const { wrapper } = await open({ rows: [{ ...profile, proposal }, { ...profile, id: 'sp2', previousVersion: null }] })
      const confirm = vi.spyOn(window, 'confirm').mockReset().mockReturnValueOnce(false)
      await wrapper.findAll('tbody tr')[0]!.trigger('click')
      await flushPromises()
      drawer('[data-test="action-restore-previous"]')!.click()
      await flushPromises()
      expect(confirm.mock.lastCall![0]).toContain('The proposal, version 4, is withdrawn.')
      await wrapper.findAll('tbody tr')[1]!.trigger('click')
      await flushPromises()
      expect(drawer('[data-test="action-restore-previous"]')).toBeNull()
      expect(drawer('[data-test="action-rollback"]')).not.toBeNull()
      wrapper.unmount()
    })

    it('says in plain words that another admin changed the profile, at once in the panel and afterwards above the list', async () => {
      const conflict = () => new Response(JSON.stringify({ code: 'concurrent_change', status: 409 }), { status: 409, headers: { 'Content-Type': 'application/problem+json' } })
      let change: (() => Response) | undefined = conflict
      const { wrapper } = await open({ change: () => (change ?? (() => json({ jobId: 'j1' })))(), job: () => ({ id: 'j1', state: 'failed', result: null, lastError: 'site_profile.version_conflict' }) })
      vi.spyOn(window, 'confirm').mockReset().mockReturnValue(true)
      await wrapper.get('tbody tr').trigger('click')
      await flushPromises()
      drawer('[data-test="action-restore-previous"]')!.click()
      await flushPromises()
      expect(drawer('[role="alert"]')!.textContent).toContain('Someone else changed this while you were working.')

      // The worker finds another version applied when it runs the change.
      change = undefined
      vi.useFakeTimers()
      drawer('[data-test="action-restore-previous"]')!.click()
      await vi.advanceTimersByTimeAsync(10_000)
      await flushPromises()
      expect(wrapper.get('[data-test="change-failed"]').text()).toContain('The change to the site profile of www.umea.se was not made. The profile has changed since you opened it.')
      vi.useRealTimers()
      wrapper.unmount()
    })

    it('follows the changes of two profiles beside each other, and names the one that was not made', async () => {
      const other = { ...profile, id: 'sp2', host: 'visit.umea.se' }
      let next = 0
      const states: Record<string, string> = { j1: 'running', j2: 'running' }
      const { wrapper } = await open({
        rows: [profile, other], change: () => json({ jobId: `j${++next}` }),
        job: (id) => ({ id, state: states[id], result: null, lastError: id === 'j1' && states.j1 === 'failed' ? 'site_profile.version_conflict' : null }),
      })
      vi.spyOn(window, 'confirm').mockReset().mockReturnValue(true)
      const notify = vi.spyOn(useUiStore(), 'notify')
      vi.useFakeTimers()
      for (const i of [0, 1]) {
        await wrapper.findAll('tbody tr')[i]!.trigger('click')
        await flushPromises()
        drawer('[data-test="action-restore-previous"]')!.click()
        await flushPromises()
      }
      states.j2 = 'succeeded'
      await vi.advanceTimersByTimeAsync(5_000)
      expect(notify).toHaveBeenLastCalledWith('The change to the site profile of visit.umea.se has taken effect.')
      expect(wrapper.find('[data-test="change-failed"]').exists()).toBe(false)
      states.j1 = 'failed'
      await vi.advanceTimersByTimeAsync(5_000)
      expect(wrapper.findAll('[data-test="change-failed"]').map((e) => e.text())).toEqual([
        expect.stringContaining('The change to the site profile of www.umea.se was not made.'),
      ])
      vi.useRealTimers()
      wrapper.unmount()
    })

    it('goes on after a lost poll request, and says that the result is not known after several, with the list read again', async () => {
      let lost = 1
      const { wrapper, fetch } = await open({
        job: () => {
          if (lost-- > 0) throw new Error('network')
          return { id: 'j1', state: 'running', result: null, lastError: null }
        },
      })
      vi.spyOn(window, 'confirm').mockReset().mockReturnValue(true)
      await wrapper.get('tbody tr').trigger('click')
      await flushPromises()
      vi.useFakeTimers()
      drawer('[data-test="action-restore-previous"]')!.click()
      await vi.advanceTimersByTimeAsync(6_000)
      const polls = () => fetch.mock.calls.filter(([url]) => url === '/api/jobs/j1').length
      expect(polls()).toBeGreaterThan(1)
      expect(wrapper.find('[data-test="change-failed"]').exists()).toBe(false)
      const reads = () => fetch.mock.calls.filter(([url]) => url === '/api/site-profiles').length
      const before = reads()
      lost = 100
      await vi.advanceTimersByTimeAsync(60_000)
      expect(wrapper.get('[data-test="change-failed"]').text()).toContain('It is not known whether the change to the site profile of www.umea.se was made')
      expect(reads()).toBe(before + 1)
      const ended = polls()
      await vi.advanceTimersByTimeAsync(60_000)
      expect(polls()).toBe(ended)
      vi.useRealTimers()
      wrapper.unmount()
    })

    /** Restores, opens the panel again before the worker is done, optionally types, and lets the change take effect. */
    async function reopened(type: boolean) {
      let current = profile
      let state = 'running'
      const page = await open({ rows: () => [current], job: () => ({ id: 'j1', state, result: null, lastError: null }) })
      vi.spyOn(window, 'confirm').mockReset().mockReturnValue(true)
      vi.useFakeTimers()
      for (const act of [() => drawer('[data-test="action-restore-previous"]')!.click(), () => undefined]) {
        await page.wrapper.get('tbody tr').trigger('click')
        await flushPromises()
        act()
        await flushPromises()
      }
      const input = () => document.body.querySelector<HTMLInputElement>('form input')!
      if (type) {
        input().value = 'typed'
        input().dispatchEvent(new Event('input'))
        await flushPromises()
      }
      const histories = () => page.fetch.mock.calls.filter(([url]) => url === '/api/site-profiles/sp1/versions').length
      const before = histories()
      current = { ...profile, appliedVersion: 2, previousVersion: 3, presetId: 'episerver' }
      state = 'succeeded'
      await vi.advanceTimersByTimeAsync(5_000)
      await flushPromises()
      vi.useRealTimers()
      return { ...page, input, histories: histories() - before }
    }

    it('shows an open panel’s form and history again when the change has taken effect', async () => {
      const { wrapper, input, histories } = await reopened(false)
      expect(histories).toBe(1)
      expect(input().value).toBe('episerver')
      expect(drawer('[data-test="changed-meanwhile"]')).toBeNull()
      wrapper.unmount()
    })

    it('keeps what is entered in an open panel and says that the profile has changed', async () => {
      const { wrapper, input, histories } = await reopened(true)
      expect(input().value).toBe('typed')
      expect(histories).toBe(1)
      expect(drawer('[data-test="changed-meanwhile"]')!.textContent).toContain('The profile has changed since you opened this panel. What you have entered is kept.')
      wrapper.unmount()
    })

    it('opens the profile the address names after Retry when the list could not be read at first', async () => {
      let broken = true
      const { wrapper, replace } = await open({
        query: { open: 'sp1' },
        rows: () => {
          if (broken) throw new Error('network')
          return [profile]
        },
      })
      expect(drawer('[data-test="row-id"]')).toBeNull()
      expect(replace).not.toHaveBeenCalled()
      broken = false
      await wrapper.get('[role="alert"] button').trigger('click')
      await flushPromises()
      expect(drawer('[data-test="row-id"]')!.textContent).toContain('sp1')
      expect(replace).toHaveBeenCalledWith({ query: { open: undefined } })
      wrapper.unmount()
    })

    it('asks for the number in Restore to version, so an empty form restores nothing', async () => {
      const { wrapper, fetch } = await open()
      await wrapper.get('tbody tr').trigger('click')
      await flushPromises()
      drawer('[data-test="action-rollback"]')!.click()
      await flushPromises()
      drawer('form')!.dispatchEvent(new Event('submit', { cancelable: true }))
      await flushPromises()
      expect(posts(fetch)).toEqual([])
      expect(drawer('form')!.textContent).toContain(PLATFORM.form.required)
      wrapper.unmount()
    })

    it('lists the versions newest first with who, the check, why one waits and the run it was learned after', async () => {
      const check = { passed: false, againstVersion: 3, largestLoss: 0.125, emptyPages: 1, boilerplateBefore: 0.2, boilerplateAfter: 0.25 }
      const { wrapper } = await open({ versions: [
        { ...version, number: 7, state: 'proposed', appliedAt: null, appliedBy: null, check, reasons: ['check', 'manual'], learnedFromRunId: 'r1', learnedFromRunStartedAt: '2026-12-10T01:30:00Z' },
        { ...version, number: 6, state: 'rejected', appliedAt: null, appliedBy: null, learnedFromRunId: 'r0' },
        { ...version, number: 3, origin: 'manual', state: 'applied', createdBy: 'o-anna', createdByName: 'Anna Andersson', appliedBy: 'o-anna', appliedByName: 'Anna Andersson' },
        { ...version, number: 2 }, version, { ...version, number: 0, origin: 'preset' },
      ] })
      await wrapper.get('tbody tr').trigger('click')
      await flushPromises()
      const items = () => [...document.body.querySelectorAll('[data-test="site-profile-version"]')].map((e) => e.textContent!.replace(/\s+/g, ' '))
      expect(items()).toHaveLength(5)
      expect(items()[0]).toContain('Version 7')
      expect(items()[0]).toContain('Proposal')
      expect(items()[0]).toContain('Learned after the run of 10 Dec 2026, 02:30')
      expect(items()[0]).toContain('Not used at once because: it failed its check; the profile in use was edited by hand')
      expect(items()[0]).toContain('Check against version 3: failed')
      expect(items()[0]).toContain('Most text a page loses: 12,5%. Pages that end empty: 1. Boilerplate share: 20% → 25%.')
      expect(wrapper.findAllComponents(RouterLinkStub).map((l) => l.props('to'))).toEqual([{ name: 'run', params: { id: 'r1' } }])
      expect(items()[1]).toContain('Learned after a run that can no longer be opened')
      expect(items()[2]).toContain('Edited by hand 1 Oct 2026, 12:00 by Anna Andersson')
      expect(items()[2]).toContain('In use')
      expect(items()[3]).toContain('Put to use 1 Oct 2026, 12:00, without asking')
      drawer('[data-test="all-versions"]')!.click()
      await flushPromises()
      expect(items()).toHaveLength(6)
      wrapper.unmount()
    })

    it('opens the profile the address names, once, and only the list for one that is gone', async () => {
      const { wrapper, replace } = await open({ query: { open: 'sp1' } })
      await flushPromises()
      expect(drawer('[data-test="row-id"]')!.textContent).toContain('sp1')
      expect(replace).toHaveBeenCalledWith({ query: { open: undefined } })
      wrapper.unmount()
      const gone = await open({ query: { open: 'sp9' } })
      expect(gone.wrapper.findAll('tbody tr')).toHaveLength(1)
      expect(drawer('[data-test="row-id"]')).toBeNull()
      gone.wrapper.unmount()
    })
  })

  it('drops a shown-once secret when the drawer closes', async () => {
    document.cookie = 'RAG-XSRF-TOKEN=t; path=/'
    const profiles = [{ id: 'sp1', host: 'www.umea.se', presetId: 'sitevision', appliedVersion: 2, appliedAt: '2026-11-01T12:00:00Z' }]
    const doc = { paths: { '/api/site-profiles/{id}': { put: { requestBody: { content: { 'application/json': { schema: { properties: { presetId: { type: 'string' } } } } } } } } } }
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(
      url === '/openapi/v1.json' ? doc : url === '/api/site-profiles' ? profiles : url.endsWith('/rollback') ? { secret: 'shown-once' } : url.endsWith('/versions') ? [] : { profile: {} },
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
