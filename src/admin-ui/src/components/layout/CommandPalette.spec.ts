import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createMemoryHistory } from 'vue-router'
import { api } from '@/api'
import type { HandbookIndex } from '@/api/types'
import { createAppRouter } from '@/router'
import { signedInAs } from '@/test/helpers'
import { eventually } from '@/test/eventually'
import { HELP, PAGE } from '@/utils/labels'
import CommandPalette from './CommandPalette.vue'

// Help in the Ctrl K search (admin design §19.4; user, 2026-12-02): Help's contents as an entry, and each handbook page by its title.

const index: HandbookIndex = {
  available: true, version: '1', search: false,
  files: [
    { path: 'pages/costs.md', source: 'handbook/pages/costs.md', title: 'Costs' },
    { path: 'reference/error-codes.md', source: 'handbook/reference/error-codes.md', title: 'Error codes and messages' },
    { path: 'images/map.png', source: 'handbook/images/map.png', title: null },
  ],
}

beforeEach(() => {
  HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) { this.open = true }
  HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) { this.open = false }
  vi.spyOn(window, 'scrollTo').mockImplementation(() => undefined)
})

async function open(handbook: HandbookIndex | Error = index) {
  signedInAs('rag-platform-admin')
  const read = handbook instanceof Error ? vi.spyOn(api.handbook, 'index').mockRejectedValue(handbook) : vi.spyOn(api.handbook, 'index').mockResolvedValue(handbook)
  const router = createAppRouter(createMemoryHistory())
  await router.push('/')
  const palette = mount(CommandPalette, { props: { open: true }, global: { plugins: [router] }, attachTo: document.body })
  await flushPromises()
  const input = palette.get('#palette-q')
  const options = () => palette.findAll('[role=option]').map((o) => o.text())
  return { palette, router, read, input, options }
}

describe('Help in the Ctrl K search', () => {
  it('lists Help with the menu, and opens its contents with Enter', async () => {
    const { input, options, router, read } = await open()
    expect(read).toHaveBeenCalledOnce()
    expect(options().some((o) => o.includes(PAGE.help.title) && o.includes(PAGE.help.description))).toBe(true)
    // The handbook's pages show for a query, as a page's sections do.
    expect(options().some((o) => o.includes('Error codes and messages'))).toBe(false)
    // "help" finds the contents' entry, not every handbook page.
    await input.setValue('help')
    expect(options()).toEqual([expect.stringContaining(PAGE.help.description)])
    await input.trigger('keydown', { key: 'Enter' })
    await eventually(() => expect(router.currentRoute.value.fullPath).toBe('/help'))
  })

  it('finds a handbook page by its title and opens it in Help; an image is not a page', async () => {
    const { input, options, router, palette } = await open()
    await input.setValue('error codes')
    expect(options()).toEqual([expect.stringContaining('Error codes and messages')])
    expect(options()[0]).toContain(`${PAGE.help.title} ›`)
    // By its group's name too; an image is not a page.
    await input.setValue('reference')
    expect(options()).toEqual([expect.stringContaining('Error codes and messages')])
    expect(options().filter((o) => o.includes('map'))).toEqual([])
    await input.setValue('error codes')
    await input.trigger('keydown', { key: 'Enter' })
    await eventually(() => expect(router.currentRoute.value.fullPath).toBe('/help/reference/error-codes'))
    expect(palette.emitted('update:open')).toEqual([[false]])
  })

  it('keeps the contents\' entry when the handbook is missing or cannot be read', async () => {
    for (const handbook of [{ available: false, version: null, files: [], search: false } as HandbookIndex, new Error('down')]) {
      const { input, options, palette } = await open(handbook)
      await input.setValue('help')
      expect(options()).toHaveLength(1)
      expect(options()[0]).toContain(PAGE.help.title)
      await input.setValue(HELP.paletteKeywords[0]!)
      expect(options()[0]).toContain(PAGE.help.title)
      palette.unmount()
    }
  })
})
