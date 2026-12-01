import { describe, expect, it, vi } from 'vitest'
import { defineComponent, h, nextTick, type Ref } from 'vue'
import { mount } from '@vue/test-utils'
import { api } from '@/api'
import { useAdminAssistantStore } from '@/stores/assistant'
import { usePageWide } from './usePageWide'

/** A window `width` px wide, as media queries and `innerWidth` see it; `resize` changes it and tells the listeners. */
function windowOf(width: number) {
  const setWidth = (w: number) => Object.defineProperty(window, 'innerWidth', { value: w, configurable: true, writable: true })
  setWidth(width)
  const listeners: { query: string; fn: (e: { matches: boolean }) => void }[] = []
  const matches = (query: string) => width >= Number(/min-width: (\d+)px/.exec(query)?.[1] ?? Infinity)
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches: matches(query), media: query,
    addEventListener: (_: string, fn: (e: { matches: boolean }) => void) => listeners.push({ query, fn }),
    removeEventListener: (_: string, fn: (e: { matches: boolean }) => void) => listeners.splice(listeners.findIndex((l) => l.fn === fn), 1),
  }))
  return (to: number) => {
    width = to
    setWidth(to)
    window.dispatchEvent(new Event('resize'))
    for (const l of [...listeners]) l.fn({ matches: matches(l.query) })
  }
}

function pageWide(min: number): Ref<boolean> {
  let wide!: Ref<boolean>
  mount(defineComponent({ setup: () => { wide = usePageWide(min); return () => h('div') } }))
  return wide
}

describe('usePageWide (admin design §18.9)', () => {
  it('is the viewport breakpoint while the assistant is not docked', async () => {
    const resize = windowOf(1440)
    const wide = pageWide(1280)
    expect(wide.value).toBe(true)
    resize(1200)
    expect(wide.value).toBe(false)
  })

  it('takes the docked panel\'s width off the viewport, following its opening, its width and resizing', async () => {
    const resize = windowOf(1440)
    vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: true, model: 'm', ceiling: 'Eu', tools: [] })
    const store = useAdminAssistantStore()
    await store.loadCapabilities()
    const wide = pageWide(1024)
    expect(wide.value).toBe(true)
    store.setOpen(true)
    await nextTick()
    expect(wide.value).toBe(false) // 1,440 − 440 = 1,000
    store.setWidth(400)
    await nextTick()
    expect(wide.value).toBe(true) // 1,440 − 400 = 1,040
    resize(1400)
    expect(wide.value).toBe(false) // 1,400 − 400 = 1,000
    store.setOpen(false)
    await nextTick()
    expect(wide.value).toBe(true)
  })

  it('takes the docked width the window allows, not more than the stored one', async () => {
    const resize = windowOf(1280)
    vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: true, model: 'm', ceiling: 'Eu', tools: [] })
    const store = useAdminAssistantStore()
    await store.loadCapabilities()
    store.setOpen(true)
    store.setWidth(600)
    const wide = pageWide(840)
    expect(store.dockedWidth).toBe(440)
    expect(wide.value).toBe(true) // 1,280 − 440 = 840, not 1,280 − 600
    resize(1440)
    await nextTick()
    expect(store.dockedWidth).toBe(600)
    expect(wide.value).toBe(true) // 1,440 − 600 = 840
  })

  it('ignores the open panel below 1,280 px, where it is a drawer over the page', async () => {
    windowOf(1100)
    vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: true, model: 'm', ceiling: 'Eu', tools: [] })
    const store = useAdminAssistantStore()
    await store.loadCapabilities()
    store.setOpen(true)
    expect(pageWide(1024).value).toBe(true)
  })
})
