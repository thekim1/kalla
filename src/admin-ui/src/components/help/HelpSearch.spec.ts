import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createMemoryHistory } from 'vue-router'
import { api } from '@/api'
import { ApiError } from '@/api/client'
import type { HandbookIndex, HelpSearchResult } from '@/api/types'
import { createAppRouter } from '@/router'
import { signedInAs } from '@/test/helpers'
import { HELP } from '@/utils/labels'
import { HELP_MESSAGES, STATUS_MESSAGES } from '@/utils/messages'
import HelpView from '@/views/HelpView.vue'
import HelpSearch from './HelpSearch.vue'

const result: HelpSearchResult = {
  found: true,
  hits: [
    { title: 'Assistant: Build', section: 'Why is Publish greyed out?', route: '/help/pages/assistant-build#why-is-publish-greyed-out', text: `*Publish draft* stays grey until [the draft](x.md) has a model. ${'word '.repeat(80)}` },
    { title: 'Glossary', section: 'Glossary', route: '/help/reference/glossary', text: 'A `knowledge base` holds documents.' },
  ],
}

async function mountSearch(path = '/help') {
  signedInAs('rag-viewer')
  const router = createAppRouter(createMemoryHistory())
  await router.push(path)
  const wrapper = mount(HelpSearch, { global: { plugins: [router] }, attachTo: document.body })
  return { wrapper, router }
}

async function search(wrapper: Awaited<ReturnType<typeof mountSearch>>['wrapper'], words: string) {
  await wrapper.get('[data-test=help-search-input]').setValue(words)
  await wrapper.get('form').trigger('submit')
  await flushPromises()
}

describe('Help\'s search box (admin design §19.4)', () => {
  it('is a labelled search form that searches on submit only, never per keystroke', async () => {
    const call = vi.spyOn(api.handbook, 'search').mockResolvedValue(result)
    const { wrapper } = await mountSearch()
    const form = wrapper.get('form')
    expect(form.attributes('role')).toBe('search')
    expect(form.attributes('aria-label')).toBe(HELP.searchLabel)
    expect(wrapper.get('label[for=help-search-q]').text()).toBe(HELP.searchLabel)
    await wrapper.get('[data-test=help-search-input]').setValue('publish grey')
    await wrapper.get('[data-test=help-search-input]').trigger('input')
    await flushPromises()
    expect(call).not.toHaveBeenCalled()
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(call).toHaveBeenCalledExactlyOnceWith('publish grey')
    // A blank query sends nothing.
    await search(wrapper, '   ')
    expect(call).toHaveBeenCalledOnce()
  })

  it('lists each section as a link to its route with a short plain excerpt, and announces the count', async () => {
    vi.spyOn(api.handbook, 'search').mockResolvedValue(result)
    const { wrapper } = await mountSearch()
    await search(wrapper, 'publish')
    const results = wrapper.get('[data-test=help-search-results]')
    expect(results.get('h2').text()).toBe(HELP.results)
    expect(results.findAll('a').map((a) => [a.text(), a.attributes('href')])).toEqual([
      ['Assistant: Build: Why is Publish greyed out?', '/help/pages/assistant-build#why-is-publish-greyed-out'],
      ['Glossary', '/help/reference/glossary'],
    ])
    const excerpts = results.findAll('li p').map((p) => p.text())
    expect(excerpts[0]).toMatch(/^Publish draft stays grey until the draft has a model\. word/)
    expect(excerpts[0]!.length).toBeLessThanOrEqual(181)
    expect(excerpts[0]).toMatch(/…$/)
    expect(excerpts[1]).toBe('A knowledge base holds documents.')
    expect(wrapper.get('[data-test=help-search-status]').text()).toBe(HELP.found(2))
    expect(wrapper.find('[data-test=help-search-weak]').exists()).toBe(false)
  })

  it('says so when nothing is found, and when the closest sections do not answer it well', async () => {
    vi.spyOn(api.handbook, 'search').mockResolvedValueOnce({ found: false, hits: [] }).mockResolvedValueOnce({ found: false, hits: [result.hits[1]!] })
    const { wrapper } = await mountSearch()
    await search(wrapper, 'xylophone')
    expect(wrapper.get('[data-test=help-search-empty]').text()).toBe(HELP_MESSAGES.noResults)
    expect(wrapper.get('[data-test=help-search-status]').text()).toBe(HELP_MESSAGES.noResults)
    await search(wrapper, 'knowledge')
    expect(wrapper.get('[data-test=help-search-weak]').text()).toBe(HELP_MESSAGES.weakResults)
    expect(wrapper.findAll('[data-test=help-search-results] a')).toHaveLength(1)
  })

  it('shows a failed search as an error, and the next search clears it', async () => {
    vi.spyOn(api.handbook, 'search').mockRejectedValueOnce(new ApiError(0, 'POST', null, 'network')).mockResolvedValue(result)
    const { wrapper } = await mountSearch()
    await search(wrapper, 'publish')
    expect(wrapper.get('[data-test=help-search-error]').text()).toContain(STATUS_MESSAGES.offline)
    expect(wrapper.find('[data-test=help-search-results]').exists()).toBe(false)
    await search(wrapper, 'publish')
    expect(wrapper.find('[data-test=help-search-error]').exists()).toBe(false)
    expect(wrapper.findAll('[data-test=help-search-results] a')).toHaveLength(2)
  })

  it('keeps the words out of the address and of browser storage, and clears the results on another page', async () => {
    vi.spyOn(api.handbook, 'search').mockResolvedValue(result)
    const { wrapper, router } = await mountSearch('/help/pages/assistants')
    await search(wrapper, 'secret words zq')
    expect(router.currentRoute.value.fullPath).toBe('/help/pages/assistants')
    for (const store of [localStorage, sessionStorage]) {
      for (let i = 0; i < store.length; i++) expect(store.getItem(store.key(i)!) ?? '').not.toContain('secret words zq')
    }
    await router.push('/help/pages/assistant-build')
    await flushPromises()
    expect(wrapper.find('[data-test=help-search-results]').exists()).toBe(false)
  })

  it('is on Help\'s contents and pages only while the handbook\'s search is available', async () => {
    const index: HandbookIndex = { available: true, version: '1', search: false, files: [{ path: 'pages/assistants.md', source: 'handbook/pages/assistants.md', title: 'Assistants' }] }
    vi.spyOn(api.handbook, 'page').mockResolvedValue('# Assistants\n\n## What it is for\n\nText.')
    for (const [path, search] of [['/help', false], ['/help', true], ['/help/pages/assistants', false], ['/help/pages/assistants', true]] as const) {
      vi.spyOn(api.handbook, 'index').mockResolvedValue({ ...index, search })
      signedInAs('rag-viewer')
      const router = createAppRouter(createMemoryHistory())
      await router.push(path)
      const view = mount(HelpView, { global: { plugins: [router] }, attachTo: document.body })
      await flushPromises()
      expect(view.find('[data-test=help-search]').exists(), `${path} ${search}`).toBe(search)
      view.unmount()
    }
  })
})
