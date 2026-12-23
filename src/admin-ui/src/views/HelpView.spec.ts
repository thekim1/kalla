import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createMemoryHistory } from 'vue-router'
import { api } from '@/api'
import { ApiError } from '@/api/client'
import type { HandbookIndex } from '@/api/types'
import { createAppRouter } from '@/router'
import { signedInAs } from '@/test/helpers'
import { eventually } from '@/test/eventually'
import { HELP, PAGE } from '@/utils/labels'
import { HELP_MESSAGES } from '@/utils/messages'
import HelpView from './HelpView.vue'

const index: HandbookIndex = {
  available: true,
  search: false,
  version: '0.14.0',
  files: [
    { path: 'images/map.png', source: 'handbook/images/map.png', title: null },
    { path: 'operations/runbook.md', source: 'docs/runbook.md', title: 'Runbook' },
    { path: 'pages/assistants.md', source: 'handbook/pages/assistants.md', title: 'Assistants' },
    { path: 'pages/audit.md', source: 'handbook/pages/audit.md', title: 'Audit log' },
    { path: 'reference/error-codes.md', source: 'handbook/reference/error-codes.md', title: 'Error codes' },
  ],
}
const page = [
  '---', 'title: Assistants', 'kind: page', 'route: assistants', '---', '', '# Assistants', '',
  '## What it is for', '', 'The list of assistants. See [error codes](../reference/error-codes.md#not_found).', '',
  '### Search', '', 'A field.', '', '## Related', '', '- [Runbook](../../docs/runbook.md)',
].join('\n')

async function open(path: string) {
  signedInAs('rag-viewer')
  const router = createAppRouter(createMemoryHistory())
  await router.push(path)
  const wrapper = mount(HelpView, { global: { plugins: [router] }, attachTo: document.body })
  return { wrapper, router }
}

describe('Help (admin design §19.4)', () => {
  it('says it is loading until the handbook\'s index arrives', async () => {
    vi.spyOn(api.handbook, 'index').mockReturnValue(new Promise(() => undefined))
    const { wrapper } = await open('/help')
    expect(wrapper.get('[role=status]').text()).toContain('Loading')
    expect(wrapper.find('h1').exists()).toBe(false)
  })

  it('says Help is not available in a deployment without the handbook, on the contents and on a page', async () => {
    vi.spyOn(api.handbook, 'index').mockResolvedValue({ available: false, version: null, files: [], search: false })
    const pageCall = vi.spyOn(api.handbook, 'page')
    for (const path of ['/help', '/help/pages/assistants']) {
      const { wrapper } = await open(path)
      await flushPromises()
      expect(wrapper.get('h1').text()).toBe(PAGE.help.title)
      expect(wrapper.get('[data-test=help-unavailable]').text()).toBe(HELP_MESSAGES.unavailable)
      expect(wrapper.find('[role=alert]').exists()).toBe(false)
      expect(wrapper.find('[data-test=help-version]').exists()).toBe(false)
      wrapper.unmount()
    }
    expect(pageCall).not.toHaveBeenCalled()
  })

  it('lists the pages by group, by title, with the version at the foot', async () => {
    vi.spyOn(api.handbook, 'index').mockResolvedValue(index)
    const { wrapper } = await open('/help')
    await flushPromises()
    expect(wrapper.get('h1').text()).toBe(PAGE.help.title)
    const groups = wrapper.findAll('[data-test=help-contents] section')
    expect(groups.map((g) => [g.get('h2').text(), g.findAll('a').map((a) => [a.text(), a.attributes('href')])])).toEqual([
      [HELP.groups.pages, [['Assistants', '/help/pages/assistants'], ['Audit log', '/help/pages/audit']]],
      [HELP.groups.reference, [['Error codes', '/help/reference/error-codes']]],
      [HELP.groups.operations, [['Runbook', '/help/operations/runbook']]],
    ])
    expect(wrapper.get('[data-test=help-version]').text()).toBe(HELP.version('0.14.0'))
  })

  it('shows a page without its front matter, its title as the heading, its sections in a labelled table of contents', async () => {
    vi.spyOn(api.handbook, 'index').mockResolvedValue(index)
    const read = vi.spyOn(api.handbook, 'page').mockResolvedValue(page)
    const { wrapper, router } = await open('/help/pages/assistants#what-it-is-for')
    await flushPromises()
    expect(read).toHaveBeenCalledWith('pages/assistants.md')
    expect(wrapper.findAll('h1').map((h) => h.text())).toEqual(['Assistants'])
    expect(wrapper.text()).not.toContain('kind: page')
    expect(wrapper.get('[data-test=breadcrumb] a').attributes('href')).toBe('/help')
    const toc = wrapper.get('nav[data-test=help-toc]')
    expect(wrapper.get(`#${toc.attributes('aria-labelledby')}`).text()).toBe(HELP.onThisPage)
    expect(toc.findAll('a').map((a) => [a.text(), a.attributes('href')])).toEqual([
      ['What it is for', '/help/pages/assistants#what-it-is-for'],
      ['Related', '/help/pages/assistants#related'],
    ])
    // Folded below 1,024 px behind a disclosure button; the list is in the page either way.
    const toggle = toc.get('[data-test=help-toc-toggle]')
    expect(toggle.attributes('aria-expanded')).toBe('false')
    expect(toggle.text()).toBe(HELP.showSections(2))
    expect(toc.get('#help-toc-list').classes()).toContain('max-lg:hidden')
    await toggle.trigger('click')
    expect(toggle.attributes('aria-expanded')).toBe('true')
    expect(toc.get('#help-toc-list').classes()).not.toContain('max-lg:hidden')
    expect(wrapper.get('#what-it-is-for').element.tagName).toBe('H2')
    expect(wrapper.get('#search').element.tagName).toBe('H3')
    const article = wrapper.get('article')
    expect(article.findAll('a').map((a) => a.attributes('href'))).toEqual(['/help/reference/error-codes#not_found', '/help/operations/runbook'])
    expect(wrapper.get('[data-test=help-version]').text()).toBe(HELP.version('0.14.0'))
    expect(document.title).toContain('Assistants')
    // A section of the same page: the router names Help, the view names the page again.
    await router.push('/help/pages/assistants#related')
    await flushPromises()
    expect(document.title).toContain('Assistants')
  })

  it('follows a link to another page of the handbook without leaving Help', async () => {
    vi.spyOn(api.handbook, 'index').mockResolvedValue(index)
    const read = vi.spyOn(api.handbook, 'page').mockImplementation(async (path) => (path === 'pages/assistants.md' ? page : '# Error codes\n\n## not_found\n\nGone.'))
    const { wrapper, router } = await open('/help/pages/assistants')
    await flushPromises()
    await router.push('/help/reference/error-codes#not_found')
    await flushPromises()
    expect(read).toHaveBeenLastCalledWith('reference/error-codes.md')
    expect(wrapper.get('h1').text()).toBe('Error codes')
    expect(wrapper.get('#not_found').text()).toBe('not_found')
    expect(api.handbook.index).toHaveBeenCalledTimes(1)
  })

  it('moves the focus from main or nowhere to the page heading once the page it moved to has rendered', async () => {
    vi.spyOn(api.handbook, 'index').mockResolvedValue(index)
    vi.spyOn(api.handbook, 'page').mockResolvedValue(page)
    const main = document.createElement('main')
    main.id = 'main'
    main.tabIndex = -1
    document.body.append(main)
    signedInAs('rag-viewer')
    const router = createAppRouter(createMemoryHistory())
    await router.push('/help')
    mount(HelpView, { global: { plugins: [router] }, attachTo: main })
    await flushPromises()
    // The router has moved focus to main while the page still loads (focusPageHeading's fallback).
    await router.push('/help/pages/assistants')
    main.focus()
    await flushPromises()
    await eventually(() => expect(document.activeElement?.id).toBe('page-title'))
    // Back to the contents: the heading the router focused was the page's, gone now; focus is on nothing.
    await router.push('/help')
    ;(document.activeElement as HTMLElement | null)?.blur()
    await flushPromises()
    await eventually(() => expect(document.activeElement?.textContent).toBe(PAGE.help.title))
  })

  it('says so for an address that names no page, with the way to the contents', async () => {
    vi.spyOn(api.handbook, 'index').mockResolvedValue(index)
    const read = vi.spyOn(api.handbook, 'page')
    for (const path of ['/help/pages/no-such-page', '/help/images/map']) {
      const { wrapper } = await open(path)
      await flushPromises()
      expect(wrapper.get('[data-test=help-unknown]').text()).toContain(HELP_MESSAGES.unknownPage)
      expect(wrapper.get('[data-test=help-unknown] a').attributes('href')).toBe('/help')
      wrapper.unmount()
    }
    expect(read).not.toHaveBeenCalled()
  })

  it('offers to try again when the index or the page cannot be read', async () => {
    const indexCall = vi.spyOn(api.handbook, 'index').mockRejectedValueOnce(new ApiError(0, 'GET', null, 'network')).mockResolvedValue(index)
    const read = vi.spyOn(api.handbook, 'page').mockRejectedValueOnce(new ApiError(500, 'GET', null)).mockResolvedValue(page)
    const { wrapper } = await open('/help/pages/assistants')
    await flushPromises()
    await wrapper.get('[role=alert] button').trigger('click')
    await flushPromises()
    expect(indexCall).toHaveBeenCalledTimes(2)
    expect(wrapper.find('[role=alert]').exists()).toBe(true)
    await wrapper.get('[role=alert] button').trigger('click')
    await flushPromises()
    expect(read).toHaveBeenCalledTimes(2)
    expect(wrapper.get('h1').text()).toBe('Assistants')
  })
})
