import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createMemoryHistory } from 'vue-router'
import { createAppRouter } from '@/router'
import { openMenu, signedInAs } from '@/test/helpers'
import { MENU } from '@/utils/labels'
import type { MenuItem } from './MenuButton.vue'
import PageHeader from './PageHeader.vue'

const items: MenuItem[] = [
  { key: 'edit', label: 'Edit name and contact', icon: 'edit' },
  { key: 'delete', label: 'Delete…', icon: 'delete', danger: true },
]

async function at(path: string, props: Record<string, unknown> = {}) {
  signedInAs('rag-platform-admin')
  const router = createAppRouter(createMemoryHistory())
  await router.push(path)
  const wrapper = mount(PageHeader, { props: { title: 'Demo', ...props }, global: { plugins: [router] }, attachTo: document.body })
  return { wrapper, router }
}

async function menuKeys(wrapper: Awaited<ReturnType<typeof at>>['wrapper']): Promise<string[]> {
  await wrapper.get('[data-test=menu-button]').trigger('click')
  await flushPromises()
  return openMenu().findAll('[role=menuitem]').map((i) => i.attributes('data-test')!.replace(/^menu-/, ''))
}

describe('the page header\'s ⋯ menu with Help (admin design §19.4, §5.12 rule 1)', () => {
  it('offers Help on a page without actions of its own, and opens the route\'s handbook page', async () => {
    const { wrapper, router } = await at('/costs')
    expect(wrapper.get('[data-test=menu-button]').attributes('aria-label')).toBe(MENU.more('Demo'))
    expect(await menuKeys(wrapper)).toEqual(['help'])
    expect(openMenu().get('[data-test=menu-help]').text()).toContain(MENU.help)
    await openMenu().get('[data-test=menu-help]').trigger('click')
    // The router loads Help's view before it moves there.
    await vi.waitFor(() => expect(router.currentRoute.value.fullPath).toBe('/help/pages/costs'))
  })

  it('puts Help after the page\'s own items and before Delete, and passes the others on', async () => {
    const { wrapper, router } = await at('/collections/c1', { menu: items })
    expect(await menuKeys(wrapper)).toEqual(['edit', 'help', 'delete'])
    await openMenu().get('[data-test=menu-edit]').trigger('click')
    expect(wrapper.emitted('select')).toEqual([['edit']])
    expect(router.currentRoute.value.path).toBe('/collections/c1')
  })

  it('opens the page of the tab the page shows', async () => {
    const { wrapper, router } = await at('/assistants/a1?tab=quality', { helpTab: 'quality' })
    await menuKeys(wrapper)
    await openMenu().get('[data-test=menu-help]').trigger('click')
    await vi.waitFor(() => expect(router.currentRoute.value.fullPath).toBe('/help/pages/assistant-quality'))
    expect(wrapper.emitted('select')).toBeUndefined()
  })

  it('has no Help on a route without a handbook page, nor without a router', async () => {
    for (const path of ['/help', '/forbidden', '/no-such-page']) {
      const { wrapper } = await at(path)
      expect(wrapper.find('[data-test=menu-button]').exists(), path).toBe(false)
      wrapper.unmount()
    }
    const { wrapper } = await at('/help', { menu: items })
    expect(await menuKeys(wrapper)).toEqual(['edit', 'delete'])
    wrapper.unmount()
    expect(mount(PageHeader, { props: { title: 'Demo' } }).find('[data-test=menu-button]').exists()).toBe(false)
  })
})
