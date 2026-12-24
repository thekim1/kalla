import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { api } from '@/api'
import { ApiError } from '@/api/client'
import { collectionUser } from '@/test/fixtures'
import type { Collection, Source } from '@/api/types'
import SourceEditDrawer from './SourceEditDrawer.vue'

const collection = { id: 'c1', classification: 'public' } as Collection
const source: Source = {
  id: 's1', collectionId: 'c1', type: 'crawl', name: 'umea.se/bygga', classification: 'public', state: 'active', schedule: '0 1 * * 6', pipelineId: 'p1',
  scheduleInForce: '0 1 * * 6', nextRunAt: null, containsThirdPartyText: true, updatedAt: '', updatedBy: null, version: '7',
  settings: {
    startUrls: ['https://www.umea.se/bygga'], include: ['www.umea.se/bygga/**'], exclude: ['**/sok?*'], maxPages: 10000, maxDepth: 10, piiMode: 'hold',
    demote: [{ pattern: 'www.umea.se/bygga/**/arkiv/**', factor: 0.5 }], conditionalGet: true,
  },
}

function input(selector: string, value: string): void {
  const el = document.body.querySelector<HTMLInputElement | HTMLTextAreaElement>(selector)!
  el.value = value
  el.dispatchEvent(new Event('input'))
}
const click = (test: string) => document.body.querySelector<HTMLButtonElement>(`[data-test=${test}]`)!.click()

async function open() {
  const wrapper = mount(SourceEditDrawer, { props: { open: false, source, collection }, attachTo: document.body })
  await wrapper.setProps({ open: true })
  await flushPromises()
  return wrapper
}

describe('Edit source (admin design §5.5.3, V25)', () => {
  it('sets the source’s own schedule: a preset, a cron of its own with its spaces tidied, or back to the default', async () => {
    vi.spyOn(api.sources, 'impact').mockResolvedValue({ effects: [], liveDocuments: 0, usedBy: [], impactToken: null })
    const update = vi.spyOn(api.sources, 'update').mockResolvedValue({ ...source, version: '8' })
    const wrapper = await open()
    const select = document.body.querySelector<HTMLSelectElement>('#edit-schedule')!
    expect(select.value).toBe('weekly')

    select.value = 'custom'
    select.dispatchEvent(new Event('change'))
    await flushPromises()
    input('#edit-schedule-custom', '30 3 * *')
    click('save-source')
    await flushPromises()
    expect(document.body.textContent).toContain('Enter five fields separated by spaces')
    expect(update).not.toHaveBeenCalled()

    input('#edit-schedule-custom', ' 30  3 * * * ')
    click('save-source')
    await flushPromises()
    expect(update).toHaveBeenLastCalledWith('s1', expect.objectContaining({ schedule: '30 3 * * *' }))
    wrapper.unmount()

    const again = await open()
    const reopened = document.body.querySelector<HTMLSelectElement>('#edit-schedule')!
    reopened.value = 'default'
    reopened.dispatchEvent(new Event('change'))
    click('save-source')
    await flushPromises()
    expect(update).toHaveBeenLastCalledWith('s1', expect.objectContaining({ schedule: null }))
    again.unmount()
  })

  it('shows the impact of a scope change and saves only with Save anyway, sending the token and keeping other settings', async () => {
    const impact = vi.spyOn(api.sources, 'impact').mockResolvedValue({
      effects: ['scope'], liveDocuments: 840, impactToken: 'tok',
      usedBy: [
        collectionUser({ id: 'a1', name: 'Bygglovsassistenten', classification: 'public' }),
        collectionUser({ id: 'a2', name: 'Kundtjänst bygg', classification: 'public', published: false, draft: true }),
        collectionUser({ id: 'a3', name: 'GK check', classification: 'public', state: 'archived', published: true }),
      ],
    })
    const update = vi.spyOn(api.sources, 'update').mockResolvedValue({ ...source, version: '8' })
    const wrapper = await open()

    expect(document.body.querySelector<HTMLTextAreaElement>('#edit-demote')!.value).toBe('www.umea.se/bygga/**/arkiv/** 0,5')
    input('#edit-exclude', '**/sok?*\n**/gammalt/**')
    input('#edit-sitemaps', 'https://www.umea.se/sitemap.xml')
    input('#edit-demote', 'www.umea.se/bygga/**/arkiv/** 0,3\nwww.umea.se/bygga/**/nyheter/**')
    click('save-source')
    await flushPromises()

    const settings = {
      ...source.settings, sitemaps: ['https://www.umea.se/sitemap.xml'], exclude: ['**/sok?*', '**/gammalt/**'],
      demote: [{ pattern: 'www.umea.se/bygga/**/arkiv/**', factor: 0.3 }, { pattern: 'www.umea.se/bygga/**/nyheter/**', factor: 0.5 }],
    }
    expect(impact).toHaveBeenCalledWith('s1', { settings, classification: 'public' })
    expect(update).not.toHaveBeenCalled()
    const text = document.body.querySelector('[data-test=impact]')!.textContent!.replace(/\u00a0/g, ' ')
    expect(text).toContain('Of the source’s 840 documents')
    expect(text).toContain('Bygglovsassistenten, Kundtjänst bygg (draft), GK check (archived)')
    expect(document.body.querySelector('[data-test=save-source]')!.textContent).toContain('Save anyway')

    click('save-source')
    await flushPromises()
    expect(update).toHaveBeenCalledWith('s1', {
      name: 'umea.se/bygga', classification: 'public', settings, schedule: '0 1 * * 6', version: '7', impactToken: 'tok',
    })
    expect(wrapper.emitted('saved')?.[0]).toEqual([{ ...source, version: '8' }])
    wrapper.unmount()
  })

  it('shows that a fetch change fetches every page again and saves it with Save anyway, without a token (connectors design §12.3)', async () => {
    const browserSource: Source = {
      ...source, type: 'url-list', settings: { urls: ['https://app.example.se/'], fetchMode: 'browser', readySelector: '#app h1', scrollToLoad: true, piiMode: 'hold' },
    }
    const impact = vi.spyOn(api.sources, 'impact').mockResolvedValue({ effects: ['behaviour', 'refetch'], liveDocuments: 12, impactToken: null, usedBy: [] })
    const update = vi.spyOn(api.sources, 'update').mockResolvedValue(browserSource)
    const wrapper = mount(SourceEditDrawer, { props: { open: false, source: browserSource, collection }, attachTo: document.body })
    await wrapper.setProps({ open: true })
    await flushPromises()

    expect(document.body.querySelector<HTMLSelectElement>('#edit-fetch-mode')!.value).toBe('browser')
    expect(document.body.querySelector<HTMLInputElement>('#edit-ready-selector')!.value).toBe('#app h1')
    expect(document.body.querySelector<HTMLInputElement>('[data-test=scroll-to-load] input')!.checked).toBe(true)

    const mode = document.body.querySelector<HTMLSelectElement>('#edit-fetch-mode')!
    mode.value = 'http'
    mode.dispatchEvent(new Event('change'))
    await flushPromises()
    expect(document.body.querySelector('#edit-ready-selector')).toBeNull()
    click('save-source')
    await flushPromises()

    const settings = { urls: ['https://app.example.se/'], piiMode: 'hold' }
    expect(impact).toHaveBeenCalledWith('s1', { settings, classification: 'public' })
    expect(update).not.toHaveBeenCalled()
    expect(document.body.querySelector('[data-test=impact-refetch]')!.textContent).toContain('every page of the source is fetched again now')
    expect(document.body.querySelector('[data-test=save-source]')!.textContent).toContain('Save anyway')

    click('save-source')
    await flushPromises()
    expect(update).toHaveBeenCalledWith('s1', { name: 'umea.se/bygga', classification: 'public', settings, schedule: '0 1 * * 6', version: '7' })
    wrapper.unmount()
  })

  it('says what another information class does before it is saved, and saves it with the token', async () => {
    const impact = vi.spyOn(api.sources, 'impact').mockResolvedValue({ effects: ['level'], liveDocuments: 840, impactToken: 'tok', usedBy: [] })
    const update = vi.spyOn(api.sources, 'update').mockResolvedValue({ ...source, classification: 'internal', version: '8' })
    const wrapper = mount(SourceEditDrawer, { props: { open: false, source, collection: { ...collection, classification: 'internal' } }, attachTo: document.body })
    await wrapper.setProps({ open: true })
    await flushPromises()

    const level = document.body.querySelector<HTMLSelectElement>('#edit-level')!
    level.value = 'internal'
    level.dispatchEvent(new Event('change'))
    click('save-source')
    await flushPromises()
    expect(impact).toHaveBeenCalledWith('s1', expect.objectContaining({ classification: 'internal' }))
    expect(update).not.toHaveBeenCalled()
    const text = document.body.querySelector('[data-test=impact-level]')!.textContent!.replace(/\u00a0/g, ' ')
    expect(text).toContain('changes to Internal. Every document of the source (840 now) is fetched again')
    expect(text).toContain('Answers use a document’s old copy until the new one is ready')

    click('save-source')
    await flushPromises()
    expect(update).toHaveBeenCalledWith('s1', expect.objectContaining({ classification: 'internal', impactToken: 'tok' }))
    wrapper.unmount()
  })

  it('saves a change without scope effect at once, and refuses a bad Demote line', async () => {
    vi.spyOn(api.sources, 'impact').mockResolvedValue({ effects: ['cosmetic'], liveDocuments: 840, impactToken: null, usedBy: [] })
    const update = vi.spyOn(api.sources, 'update').mockResolvedValue(source)
    const wrapper = await open()

    input('#edit-demote', 'www.umea.se/arkiv/** 2')
    click('save-source')
    await flushPromises()
    expect(document.body.textContent).toContain('optionally followed by a factor between 0 and 1')
    expect(update).not.toHaveBeenCalled()

    input('#edit-demote', '')
    input('#edit-name', 'Bygga och bo')
    click('save-source')
    await flushPromises()
    expect(update).toHaveBeenCalledWith('s1', expect.objectContaining({ name: 'Bygga och bo', version: '7' }))
    expect(update.mock.calls[0]![1]).not.toHaveProperty('impactToken')
    wrapper.unmount()
  })

  describe('of a source with uploaded files', () => {
    const files: Source = { ...source, type: 'upload', name: 'Files', schedule: null, scheduleInForce: null, settings: { maxFileSizeMb: 20 } }
    const openFiles = async (classification: Collection['classification']) => {
      const wrapper = mount(SourceEditDrawer, { props: { open: false, source: files, collection: { ...collection, classification } }, attachTo: document.body })
      await wrapper.setProps({ open: true })
      await flushPromises()
      return wrapper
    }
    const fields = () => [...document.body.querySelectorAll('dialog input, dialog select, dialog textarea')].map((f) => f.id)
    const choose = (selector: string, value: string) => {
      const select = document.body.querySelector<HTMLSelectElement>(selector)!
      select.value = value
      select.dispatchEvent(new Event('change'))
    }

    it('has its name and information class and nothing to fetch, and saves a new name at once with its other settings kept', async () => {
      const impact = vi.spyOn(api.sources, 'impact').mockResolvedValue({ effects: [], liveDocuments: 12, usedBy: [], impactToken: null })
      const update = vi.spyOn(api.sources, 'update').mockResolvedValue({ ...files, version: '8' })
      const wrapper = await openFiles('internal')
      expect(fields()).toEqual(['edit-name', 'edit-level'])

      input('#edit-name', ' ')
      click('save-source')
      await flushPromises()
      expect(document.body.textContent).toContain('Enter a name for the source.')
      expect(impact).not.toHaveBeenCalled()

      input('#edit-name', 'Riktlinjer')
      click('save-source')
      await flushPromises()
      expect(update).toHaveBeenCalledWith('s1', { name: 'Riktlinjer', classification: 'public', settings: { maxFileSizeMb: 20 }, schedule: null, version: '7' })
      wrapper.unmount()
    })

    it('says that another class processes the files again, in words about files, and saves it with the token', async () => {
      vi.spyOn(api.sources, 'impact').mockResolvedValue({
        effects: ['level'], liveDocuments: 1200, impactToken: 'tok', usedBy: [collectionUser({ id: 'a1', name: 'Personalassistenten', classification: 'internal' })],
      })
      const update = vi.spyOn(api.sources, 'update').mockResolvedValue({ ...files, classification: 'internal', version: '8' })
      const wrapper = await openFiles('internal')
      choose('#edit-level', 'internal')
      click('save-source')
      await flushPromises()
      expect(update).not.toHaveBeenCalled()
      const text = document.body.querySelector('[data-test=impact]')!.textContent!.replace(/\u00a0/g, ' ')
      expect(text).toContain('Every file of the source (1 200 documents now) is processed again and stored as Internal.')
      expect(text).toContain('Answers use a file’s old copy until the new one is ready.')
      expect(text).toContain('Personalassistenten')
      expect(document.body.querySelector('dialog')!.textContent).not.toMatch(/fetch|page|website|address/i)

      click('save-source')
      await flushPromises()
      expect(update).toHaveBeenCalledWith('s1', expect.objectContaining({ classification: 'internal', settings: { maxFileSizeMb: 20 }, impactToken: 'tok' }))
      wrapper.unmount()
    })

    it('has the personal-data choice in a public knowledge base, as when it was added', async () => {
      vi.spyOn(api.sources, 'impact').mockResolvedValue({ effects: ['cosmetic'], liveDocuments: 12, usedBy: [], impactToken: null })
      const update = vi.spyOn(api.sources, 'update').mockResolvedValue(files)
      const wrapper = await openFiles('public')
      expect(fields()).toEqual(['edit-name', 'edit-level', 'edit-pii'])
      choose('#edit-pii', 'report')
      click('save-source')
      await flushPromises()
      expect(update).toHaveBeenCalledWith('s1', expect.objectContaining({ settings: { maxFileSizeMb: 20, piiMode: 'report' } }))
      wrapper.unmount()
    })

    it('shows a refusal of the class at its field, and another one under the form', async () => {
      const refusal = (status: number, problem: object) => new ApiError(status, 'POST', { title: 'Refused', status, ...problem } as never)
      const impact = vi.spyOn(api.sources, 'impact').mockRejectedValueOnce(refusal(400, {
        errors: { classification: ['x'] },
        errorCodes: { classification: [{ code: 'source_above_collection', params: { collection: 'Personal', level: 'public' } }] },
      }))
      const wrapper = await openFiles('internal')
      choose('#edit-level', 'internal')
      click('save-source')
      await flushPromises()
      expect(document.body.querySelector('#edit-level')!.getAttribute('aria-invalid')).toBe('true')
      expect(document.body.textContent).toContain('A source cannot have a higher information class than its knowledge base Personal')

      impact.mockResolvedValue({ effects: [], liveDocuments: 0, usedBy: [], impactToken: null })
      vi.spyOn(api.sources, 'update').mockRejectedValue(refusal(409, { code: 'concurrent_change' }))
      click('save-source')
      await flushPromises()
      expect(document.body.querySelector('dialog')!.textContent).toContain('Someone else changed this while you were working.')
      expect(wrapper.emitted('saved')).toBeUndefined()
      wrapper.unmount()
    })
  })
})
