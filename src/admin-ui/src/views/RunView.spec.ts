import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { api } from '@/api'
import type { Run, SiteProfileReportEntry } from '@/api/types'
import { signedInAs } from '@/test/helpers'
import { formatNumber } from '@/utils/format'
import { RUN_PAGE } from '@/utils/labels'
import RunView from './RunView.vue'

const push = vi.fn()
vi.mock('vue-router', async (original) => ({ ...(await original<typeof import('vue-router')>()), useRouter: () => ({ push }) }))

const run: Run = {
  run: {
    id: 'r1', kind: 'sync', trigger: 'manual', state: 'degraded', phase: null, added: 9800, updated: 0, unchanged: 0, deleted: 0, failed: 2, proposedDeletions: 0,
    costUsd: 0, startedAt: '2026-11-01T01:12:00Z', finishedAt: '2026-11-01T03:00:00Z',
  },
  sourceId: 's1', pipelineVersionId: null, scheduledFor: null, continuesRunId: null, canContinue: false,
  report: {
    completeness: { complete: false, reasons: ['crawl.limit_pages'], seeds: 2, seedsResolved: 1, seedsFailed: 1, incremental: false },
    verdict: { runFailure: null, runDegradation: 'crawl.limit_pages' },
  },
}

describe('Run (admin design §5.5.3; #278 slice 2)', () => {
  it('leads back through the breadcrumb to the knowledge bases and the run\'s source, named once it has loaded (admin design §5.12)', async () => {
    signedInAs('rag-viewer')
    vi.spyOn(api.runs, 'get').mockResolvedValue(run)
    vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })
    let named: (value: never) => void = () => undefined
    vi.spyOn(api.sources, 'get').mockReturnValue(new Promise((resolve) => (named = resolve)))
    const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    const crumbs = () => wrapper.findAllComponents(RouterLinkStub)
      .filter((l) => wrapper.get('[data-test=breadcrumb]').element.contains(l.element)).map((l) => [l.text(), l.props('to')])
    // Until the source has loaded its crumb says Source; then its name.
    expect(crumbs()).toEqual([['Knowledge bases', { name: 'collections' }], ['Source', { name: 'source', params: { id: 's1' } }]])
    named({ name: 'umea.se/bygga' } as never)
    await flushPromises()
    expect(crumbs()).toEqual([['Knowledge bases', { name: 'collections' }], ['umea.se/bygga', { name: 'source', params: { id: 's1' } }]])
    wrapper.unmount()
  })

  it('offers Continue on a run that can be continued and opens the source when it started (#804)', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.runs, 'get').mockResolvedValue({ ...run, canContinue: true })
    vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })
    const started = vi.spyOn(api.runs, 'continue').mockResolvedValue({ jobId: 'j', runId: null, alreadyRunning: false, kind: 'continue' })

    const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
    await flushPromises()
    await wrapper.get('[data-test=continue-run]').trigger('click')
    await flushPromises()

    expect(started).toHaveBeenCalledWith('r1')
    expect(push).toHaveBeenCalledWith({ name: 'source', params: { id: 's1' } })
  })

  it('says what a continue run took over, what the scope dropped and the page limit, and offers no Continue when it cannot (#804)', async () => {
    signedInAs('rag-editor')
    vi.spyOn(api.runs, 'get').mockResolvedValue({
      ...run, continuesRunId: 'r0',
      report: { ...run.report, continued: { from: 'r0', open: 120, failed: 3, dropped: 2, admitted: 100 } },
    })
    vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })

    const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
    await flushPromises()

    const card = wrapper.get('[data-test=continued]').text()
    expect(card).toContain('Continued from')
    expect(card).toContain('Took over 120 pages left open and 3 failed pages.')
    expect(card).toContain('2 pages were left out because they are no longer within the scope or the depth limit.')
    expect(card).toContain('Only 100 of them were fetched before the page limit.')
    expect(wrapper.find('[data-test=continue-run]').exists()).toBe(false)
  })

  it('shows the counters, the crawl report in Swedish and the failed documents with their reason', async () => {
    vi.spyOn(api.runs, 'get').mockResolvedValue(run)
    const items = vi.spyOn(api.runs, 'items').mockResolvedValue({
      items: [{ id: 1, createdAt: '', documentId: null, identity: 'https://www.umea.se/saknas', name: null, outcome: 'failed', reason: 'http.404', strategy: null, durationMs: 12, costUsd: null }],
      next: null,
    })

    const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
    await flushPromises()

    expect(wrapper.get('[data-test=state]').text()).toBe('Done with remarks')
    expect(wrapper.get('[data-test=counts]').text()).toMatch(/9\s800/)
    const report = wrapper.get('[data-test=report]').text()
    expect(report).toContain('The website was not gone through completely:')
    expect(report).toContain('The website has more pages than the limit; only the first ones are fetched.')
    expect(report).toContain('1 of 2 start addresses answered')
    expect(wrapper.text()).toContain('The page does not exist (404). Check the address.')

    await wrapper.get('input[type=checkbox]').setValue(true)
    await flushPromises()
    expect(items).toHaveBeenLastCalledWith('r1', expect.objectContaining({ outcome: 'failed' }))
  })

  it('names an upload run\'s file by its name, not its upload:<id> identity (#1271 point 1)', async () => {
    signedInAs('rag-viewer')
    vi.spyOn(api.runs, 'get').mockResolvedValue({ ...run, report: null })
    vi.spyOn(api.runs, 'items').mockResolvedValue({
      items: [
        { id: 1, createdAt: '', documentId: 'd1', identity: 'upload:0193a0e0-0000-7000-8000-000000000001', name: 'HR/Semesterregler.pdf', outcome: 'added', reason: null, strategy: null, durationMs: 12, costUsd: null },
        { id: 3, createdAt: '', documentId: 'd2', identity: 'upload:0193a0e0-0000-7000-8000-000000000001#att/2', name: 'HR/Semesterregler.pdf', outcome: 'added', reason: null, strategy: null, durationMs: 12, costUsd: null },
        { id: 2, createdAt: '', documentId: null, identity: 'https://www.umea.se/a', name: null, outcome: 'added', reason: null, strategy: null, durationMs: 12, costUsd: null },
      ],
      next: null,
    })

    const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
    await flushPromises()

    expect(wrapper.findAll('[data-test=item-name]').map((n) => n.text())).toEqual(['HR/Semesterregler.pdf', 'HR/Semesterregler.pdf, attachment 2'])
    expect(wrapper.text()).not.toContain('upload:0193a0e0')
    expect(wrapper.text()).toContain('https://www.umea.se/a')
  })

  it('shows a running crawl’s progress, refreshes it and the documents with each poll, and stops when the run ends (#803)', async () => {
    vi.useFakeTimers()
    try {
      const running: Run = {
        ...run,
        report: null,
        run: {
          ...run.run, state: 'running', phase: 'fetch', added: 3, failed: 1, finishedAt: null,
          progress: { processed: 4, admitted: 1200, maxPages: 5000, waiting: 96, seeds: 2, seedsFailed: 1, limitHit: false },
        },
      }
      const done: Run = { ...run, run: { ...run.run, progress: null } }
      const get = vi.spyOn(api.runs, 'get').mockResolvedValueOnce(running).mockResolvedValueOnce(done)
      const items = vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })

      const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
      await flushPromises()

      const progress = wrapper.get('[data-test=progress]').text()
      expect(progress).toMatch(/Fetching and processing pages · 4 handled · 96 waiting · 1\s200 found \(limit 5\s000\)/)
      expect(progress).toContain('1 of 2 start addresses did not answer')
      expect(items).toHaveBeenCalledTimes(1)

      await vi.advanceTimersByTimeAsync(2_000)
      await flushPromises()
      expect(get).toHaveBeenCalledTimes(2)
      expect(wrapper.find('[data-test=progress]').exists()).toBe(false)
      expect(items).toHaveBeenCalledTimes(2)
      await vi.advanceTimersByTimeAsync(20_000)
      expect(get).toHaveBeenCalledTimes(2)
    } finally {
      vi.useRealTimers()
    }
  })

  it('says a scheduled crawl is waiting for its night window, and when it opens, in place of the phase (connectors §6.5)', async () => {
    const waiting: Run = {
      ...run,
      report: null,
      run: {
        ...run.run, state: 'running', phase: 'fetch', finishedAt: null,
        progress: { processed: 0, admitted: 40, maxPages: 5000, waiting: 40, seeds: 1, seedsFailed: 0, limitHit: false, windowOpensAt: '2026-12-12T21:00:00Z' },
      },
    }
    vi.spyOn(api.runs, 'get').mockResolvedValue(waiting)
    vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })

    const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
    await flushPromises()

    const progress = wrapper.get('[data-test=progress]').text()
    expect(progress).toMatch(/Waiting for crawl window \(opens .*22:00\) · 0 handled · 40 waiting/)
    expect(progress).not.toContain('Fetching and processing pages')
    wrapper.unmount()
  })

  it('says a run’s files were not scanned for malware when its report says malwareScan off, and nothing otherwise (#535)', async () => {
    vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })
    vi.spyOn(api.runs, 'get').mockResolvedValueOnce({ ...run, report: { ...run.report, malwareScan: 'off' } }).mockResolvedValueOnce(run)
    const off = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
    await flushPromises()
    expect(off.get('[data-test=not-scanned]').text()).toBe(RUN_PAGE.notScanned)
    const on = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
    await flushPromises()
    expect(on.find('[data-test=not-scanned]').exists()).toBe(false)
  })

  it('names the websites fetched with their own politeness and why robots.txt was ignored (connectors design §6.6)', async () => {
    const none = {
      requestsPerSecond: null, maxConnections: null, crawlDelay: null, adaptToLatency: null, crawlWindow: null, maxRetryAfterSeconds: null,
      maxBackoffFactor: null, breakerOff: null, breakerThreshold: null, breakerPauseMinutes: null, robotsIgnoredReason: null, userAgent: null, renderPerHost: null,
    }
    vi.spyOn(api.runs, 'get').mockResolvedValue({
      ...run,
      report: {
        ...run.report,
        politeness: [{ ...none, host: 'www.umea.se', preset: 'fast', requestsPerSecond: 20, crawlWindow: 'any', breakerOff: true, robotsIgnoredReason: 'own site, web team consent' }],
      },
    })
    vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })

    const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
    await flushPromises()

    expect(wrapper.get('[data-test=politeness]').text()).toContain(
      'www.umea.se: Fast (10 a second, any time) · 20 requests a second · any time · circuit breaker off · robots.txt ignored: own site, web team consent',
    )
  })

  it('counts the rendered pages, those with no main text, render failures and pages kept from their last good content of a browser crawl (connectors design §8.6)', async () => {
    vi.spyOn(api.runs, 'get').mockResolvedValue({ ...run, report: { ...run.report, render: { rendered: 1240, empty: 4, failures: 3, keptFromLastGood: 2 } } })
    vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })

    const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
    await flushPromises()

    const card = wrapper.get('[data-test=render]').text().replace(/\s+/g, ' ')
    expect(card).toContain('Pages fetched with a browser')
    expect(card).toContain('Rendered1 240')
    expect(card).toContain('Rendered with no main text4')
    expect(card).toContain('Render failures3')
    expect(card).toContain('Kept from their last good content2')
  })

  describe('the Site profile card (admin design §5.5.3)', () => {
    const entry: SiteProfileReportEntry = {
      host: 'www.umea.se', pages: 1234, baselinePages: 900, emptyRootRate: { baseline: 0.012, run: 0.4 }, boilerplateShare: { baseline: 0.2, run: 0.38 },
      textYield: { baseline: 2410.5, run: 830 }, drop: ['emptyRoot', 'boilerplateShare', 'textYield'], relearn: 'enqueued',
    }
    const steady: Partial<SiteProfileReportEntry> = { drop: [], relearn: 'none' }

    async function rows(siteProfiles: SiteProfileReportEntry[] | undefined, siteProfileIds: Record<string, string> = {}) {
      signedInAs('rag-viewer')
      vi.spyOn(api.runs, 'get').mockResolvedValue({ ...run, siteProfileIds, report: { ...run.report, siteProfiles } })
      vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })
      const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: RouterLinkStub } } })
      await flushPromises()
      return { wrapper, card: wrapper.find('[data-test=site-profiles]'), text: wrapper.findAll('[data-test=site-profile-host]').map((r) => r.text().replace(/\s+/g, ' ')) }
    }

    it('shows each website’s three measures before and in the run and what changed, in words', async () => {
      const { text } = await rows([entry, { ...entry, host: 'visit.umea.se', textYield: { baseline: 800, run: 2400 }, drop: ['textYield'] }])
      expect(text[0]).toContain('www.umea.se')
      expect(text[0]).toContain('1,2% → 40%')
      expect(text[0]).toContain('20% → 38%')
      expect(text[0]).toContain('2 411 → 830 characters')
      expect(text[0]).toContain('The main content was not found on more of the pages.')
      expect(text[0]).toContain('More of the text is boilerplate')
      expect(text[0]).toContain('The pages give much less text.')
      expect(text[1]).toContain('The pages give much more text.')
    })

    it('is not there without the section, or with an empty one', async () => {
      expect((await rows(undefined)).card.exists()).toBe(false)
      expect((await rows([])).card.exists()).toBe(false)
    })

    it('says what is recorded of the learning in every state, and promises nothing where no result is', async () => {
      const { text } = await rows([
        { ...entry, host: 'a', outcome: 'applied', version: 4 },
        { ...entry, host: 'b', outcome: 'proposed', version: 5 },
        { ...entry, host: 'c', outcome: 'unchanged', version: 3 },
        { ...entry, host: 'd', outcome: 'failed', version: 3 },
        { ...entry, host: 'e', outcome: 'failed', version: null },
        { ...entry, host: 'f' },
        { ...entry, host: 'g', relearn: 'scheduled', relearnAfter: '2026-12-29T13:32:00Z' },
        { ...entry, host: 'h', relearn: 'scheduled' },
        { ...entry, ...steady, host: 'i' },
        { ...entry, host: 'j', outcome: 'rejectedBefore', version: 2 },
        { ...entry, host: 'k', outcome: 'rejectedBefore', version: null },
      ])
      const learned = text.map((t) => t.slice(t.indexOf('Learned again') + 'Learned again'.length).trim())
      expect(learned).toEqual([
        'Yes. Version 4 was put to use.',
        'Yes. Version 5 was saved as a proposal, for a platform administrator to decide on.',
        'Yes, with the same result as before. Version 3 stayed in use.',
        'It was tried and did not succeed. Version 3 is in use.',
        'It was tried and did not succeed.',
        'Asked for when the run ended. No result is recorded for this run. When another run has already asked for the same website, the result is shown on that run.',
        'Put off until 29 Dec 2026, 14:32 at the earliest: a website is learned at most once a week. No result is recorded for this run. When another run has already asked for the same website, the result is shown on that run.',
        'Put off: a website is learned at most once a week. No result is recorded for this run. When another run has already asked for the same website, the result is shown on that run.',
        'No',
        'Yes, with a result that was already rejected as version 2. Nothing was proposed.',
        'Yes, with a result that was already rejected. Nothing was proposed.',
      ])
      expect(text[8]).toContain('No change large enough to learn the profile again.')
    })

    it('says that too few pages were compared, and shows no measure from before a run that had none', async () => {
      const { text } = await rows([
        { ...entry, ...steady, pages: 40, baselinePages: 0, emptyRootRate: { baseline: 0, run: 0.1 }, boilerplateShare: { baseline: 0, run: 0.3 }, textYield: { baseline: 0, run: 900 } },
      ])
      expect(text[0]).toContain('Too few pages to compare: at least 5 are needed both before the run and in it.')
      expect(text[0]).toContain('— → 10%')
      expect(text[0]).toContain('— → 900 characters')
    })

    it('links to the profile only where the API gave its id, as it does to a platform admin', async () => {
      const links = (w: ReturnType<typeof mount>) => w.findAllComponents(RouterLinkStub).filter((l) => l.attributes('data-test') === 'open-site-profile')
      expect(links((await rows([entry])).wrapper)).toHaveLength(0)
      const link = links((await rows([entry, { ...entry, host: 'gone.example.se' }], { 'www.umea.se': 'sp1' })).wrapper)
      expect(link.map((l) => [l.text(), l.props('to')])).toEqual([
        ['Open the site profile of www.umea.se', { name: 'platform-settings', params: { section: 'site-profiles' }, query: { open: 'sp1' } }],
      ])
    })
  })

  it('has no renderer card for an HTTP crawl', async () => {
    vi.spyOn(api.runs, 'get').mockResolvedValue(run)
    vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })
    const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
    await flushPromises()
    expect(wrapper.find('[data-test=render]').exists()).toBe(false)
  })

  it('shows the deletion decision when the guard held deletions back', async () => {
    vi.spyOn(api.runs, 'get').mockResolvedValue({ ...run, run: { ...run.run, state: 'awaiting-deletion-confirmation', proposedDeletions: 212 } })
    vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })
    const deletions = vi.spyOn(api.runs, 'deletions').mockResolvedValue({ items: [], next: null, guard: { percent: 20, minCount: 5, maxCount: 500 } })

    const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
    await flushPromises()
    expect(wrapper.get('[data-test=deletions]').text()).toContain('212 documents were not found')
    expect(deletions).toHaveBeenCalledWith('r1', undefined)
  })

  describe('the stored report sections (admin design §5.5.3, connectors design §5.5; K-40)', () => {
    const sections: Run = {
      ...run,
      report: {
        ...run.report,
        failures: {
          byReason: [
            { outcome: 'failed', reason: 'http.5xx', count: 14, examples: ['https://www.umea.se/a', 'https://www.umea.se/b'] },
            { outcome: 'blocked', reason: 'robots.disallow', count: 3, examples: ['https://www.umea.se/intern'] },
            { outcome: 'unsupported', reason: null, count: 1, examples: ['https://www.umea.se/fil.xyz'] },
          ],
          brokenLinks: { count: 7, examples: ['https://www.umea.se/gammal'] },
        },
        traps: { 'trap.calendar': { count: 420, example: 'https://www.umea.se/kalender?d=2031-01-01' } },
        summary: { lastmodSkipped: 1250 },
        deletions: {
          'http.404': { pending: 0, applied: 2, confirmed: 3, rejected: 0, dropped: 1, superseded: 0 },
          'not-seen': { pending: 12, applied: 0, confirmed: 0, rejected: 4, dropped: 0, superseded: 2 },
        },
      },
    }

    function mountWith(value: Run) {
      vi.spyOn(api.runs, 'get').mockResolvedValue(value)
      const items = vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })
      const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } }, attachTo: document.body })
      return { wrapper, items }
    }

    it('lists the failures by reason with the outcome when it is not failed, the count and the examples behind a disclosure', async () => {
      const { wrapper } = mountWith(sections)
      await flushPromises()

      const rows = wrapper.findAll('[data-test=failure-reason]')
      expect(rows.map((r) => r.get('p').text().replace(/\s+/g, ' '))).toEqual([
        'The website answered with a server error. Try again later. 14',
        'Blocked: The website’s robots.txt does not allow fetching the address. Change the address or ask the website’s owner for permission. 3',
        'Not supported 1',
      ])
      const examples = rows[0]!.get('details')
      expect(examples.get('summary').text()).toBe(RUN_PAGE.examples)
      expect(examples.findAll('li').map((l) => l.text())).toEqual(['https://www.umea.se/a', 'https://www.umea.se/b'])
      expect(examples.get('ul').classes()).toEqual(expect.arrayContaining(['font-mono', 'break-all']))
      // A row with no reason has nothing to filter by.
      expect(rows[2]!.find('[data-test=reason-items]').exists()).toBe(false)
      wrapper.unmount()
    })

    it('gives the broken links a line of their own, with their count and examples', async () => {
      const { wrapper } = mountWith(sections)
      await flushPromises()

      const broken = wrapper.get('[data-test=broken-links]')
      expect(broken.get('p').text().replace(/\s+/g, ' ')).toBe(`${RUN_PAGE.brokenLinks} 7`)
      expect(broken.findAll('details li').map((l) => l.text())).toEqual(['https://www.umea.se/gammal'])
      wrapper.unmount()
    })

    it('shows the failures card for broken links alone', async () => {
      const { wrapper } = mountWith({ ...run, report: { ...run.report, failures: { byReason: [], brokenLinks: { count: 2, examples: [] } } } })
      await flushPromises()

      expect(wrapper.find('[data-test=failures]').exists()).toBe(true)
      expect(wrapper.findAll('[data-test=failure-reason]')).toHaveLength(0)
      expect(wrapper.get('[data-test=broken-links]').find('details').exists()).toBe(false)
      wrapper.unmount()
    })

    it('names each trap with its count and an example', async () => {
      const { wrapper } = mountWith(sections)
      await flushPromises()

      const traps = wrapper.get('[data-test=traps]').text().replace(/\s+/g, ' ')
      expect(traps).toContain(RUN_PAGE.traps)
      expect(traps).toContain('The address looks like an endless calendar and is skipped. 420')
      expect(traps).toContain('Example: https://www.umea.se/kalender?d=2031-01-01')
      wrapper.unmount()
    })

    it('counts the deletions per reason: waiting, removed (applied and confirmed), kept by decision, dropped and superseded, zeros quiet', async () => {
      const { wrapper } = mountWith(sections)
      await flushPromises()

      const card = wrapper.get('[data-test=deletion-report]')
      const rows = card.findAll('tbody tr').map((r) => r.findAll('th, td').map((c) => c.find('span.min-w-0').exists() ? c.get('span.min-w-0').text() : c.text()))
      expect(rows).toEqual([
        ['The page does not exist (404). Check the address.', '0', '5', '0', '1', '0'],
        ['A complete run of the website no longer reached the page.', '12', '0', '4', '0', '2'],
      ])
      expect(card.findAll('thead th').map((h) => h.text())).toEqual(['Reason', 'Waiting', 'Removed', 'Kept by decision', 'Dropped', 'Replaced by a later run'])
      expect(card.get('tbody tr td span.min-w-0 span').classes()).toContain('text-fg-3')
      wrapper.unmount()
    })

    it('says on the report card how many pages were not requested because their lastmod had not moved, and nothing at 0', async () => {
      const { wrapper } = mountWith(sections)
      await flushPromises()
      expect(wrapper.get('[data-test=lastmod-skipped]').text()).toBe(RUN_PAGE.lastmodSkipped(formatNumber(1250)))
      wrapper.unmount()

      const none = mountWith({ ...run, report: { ...run.report, summary: { lastmodSkipped: 0 } } })
      await flushPromises()
      expect(none.wrapper.find('[data-test=lastmod-skipped]').exists()).toBe(false)
      none.wrapper.unmount()
    })

    it('has none of the cards without their sections, or with empty ones', async () => {
      const { wrapper } = mountWith({
        ...run,
        report: { ...run.report, failures: { byReason: [], brokenLinks: { count: 0, examples: [] } }, traps: {}, deletions: {} },
      })
      await flushPromises()

      expect(wrapper.find('[data-test=report]').exists()).toBe(true)
      for (const card of ['failures', 'traps', 'deletion-report', 'lastmod-skipped']) expect(wrapper.find(`[data-test=${card}]`).exists()).toBe(false)
      wrapper.unmount()
    })

    it('filters the run’s items to a reason from its row, says the list holds every item with it, and clears the filter', async () => {
      const { wrapper, items } = mountWith(sections)
      await flushPromises()
      await wrapper.get('input[type=checkbox]').setValue(true)
      await flushPromises()

      // A blocked reason unticks Only failed, which would hide it.
      const rows = wrapper.findAll('[data-test=failure-reason]')
      expect(rows[1]!.get('[data-test=reason-items]').text()).toBe(RUN_PAGE.showReasonItems)
      await rows[1]!.get('[data-test=reason-items]').trigger('click')
      await flushPromises()
      expect(items).toHaveBeenLastCalledWith('r1', expect.objectContaining({ outcome: undefined, reason: 'robots.disallow' }))
      expect((wrapper.get('input[type=checkbox]').element as HTMLInputElement).checked).toBe(false)
      const chip = wrapper.get('[data-test=reason-filter]')
      expect(chip.text()).toContain('Reason: The website’s robots.txt does not allow fetching the address.')
      expect(document.activeElement).toBe(chip.element)
      expect(wrapper.get('[data-test=items]').text()).toContain(RUN_PAGE.reasonFilterNote)
      const calls = items.mock.calls.length

      // A failed reason keeps Only failed as it is.
      await wrapper.get('input[type=checkbox]').setValue(true)
      await flushPromises()
      await rows[0]!.get('[data-test=reason-items]').trigger('click')
      await flushPromises()
      expect(items).toHaveBeenLastCalledWith('r1', expect.objectContaining({ outcome: 'failed', reason: 'http.5xx' }))
      expect(items.mock.calls.length).toBe(calls + 2)

      const remove = wrapper.get('[data-test=reason-filter-remove]')
      expect(remove.attributes('aria-label')).toBe('Remove the reason filter')
      await remove.trigger('click')
      await flushPromises()
      expect(items).toHaveBeenLastCalledWith('r1', expect.objectContaining({ outcome: 'failed', reason: undefined }))
      expect(wrapper.find('[data-test=reason-filter]').exists()).toBe(false)
      expect(wrapper.get('[data-test=items]').text()).not.toContain(RUN_PAGE.reasonFilterNote)
      expect(document.activeElement).toBe(wrapper.get('input[type=checkbox]').element)
      wrapper.unmount()
    })
  })

  it('stops polling a running crawl when a refresh fails, and shows the error with Retry', async () => {
    vi.useFakeTimers()
    try {
      const running: Run = { ...run, report: null, run: { ...run.run, state: 'running', finishedAt: null } }
      const get = vi.spyOn(api.runs, 'get').mockResolvedValueOnce(running).mockRejectedValueOnce(new Error('offline'))
      vi.spyOn(api.runs, 'items').mockResolvedValue({ items: [], next: null })

      const wrapper = mount(RunView, { props: { id: 'r1' }, global: { stubs: { RouterLink: true } } })
      await flushPromises()
      await vi.advanceTimersByTimeAsync(2_000)
      await flushPromises()
      expect(get).toHaveBeenCalledTimes(2)
      expect(wrapper.find('[role=alert]').exists()).toBe(true)
      await vi.advanceTimersByTimeAsync(60_000)
      expect(get).toHaveBeenCalledTimes(2)
    } finally {
      vi.useRealTimers()
    }
  })
})
