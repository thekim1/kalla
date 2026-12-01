import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { api } from '@/api'
import { ApiError } from '@/api/client'
import type { StreamEvent } from '@/api/stream'
import AppShell from '@/components/layout/AppShell.vue'
import CommandPalette from '@/components/layout/CommandPalette.vue'
import { createAppRouter } from '@/router'
import { PANEL_WIDTH, useAdminAssistantStore } from '@/stores/assistant'
import { signedInAs } from '@/test/helpers'
import { ADMIN_ASSISTANT } from '@/utils/labels'
import { ADMIN_ASSISTANT_MESSAGES } from '@/utils/messages'
import AssistantPanel from './AssistantPanel.vue'

// The router scrolls to the top after each navigation, which jsdom does not implement.
beforeEach(() => {
  vi.spyOn(window, 'scrollTo').mockImplementation(() => undefined)
})

const on = () => vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: true, model: 'gpt-x', ceiling: 'Eu', tools: [] })

async function panelAt(path: string, roles: string[], props: { docked?: boolean } = {}) {
  signedInAs(...roles)
  on()
  const router = createAppRouter(createMemoryHistory())
  await router.push(path)
  const store = useAdminAssistantStore()
  await store.loadCapabilities()
  const entity = /^\/(assistants|collections)\/(\w+)/.exec(path)
  store.setPageContext(entity ? { route: path, entityType: entity[1] === 'assistants' ? 'assistant' : 'collection', entityId: entity[2] } : { route: path })
  const wrapper = mount(AssistantPanel, { props, global: { plugins: [router] }, attachTo: document.body })
  return { wrapper, store, router }
}

const starters = (wrapper: Awaited<ReturnType<typeof panelAt>>['wrapper']) => wrapper.findAll('[data-test=assistant-starter]').map((b) => b.text().replace(/^arrow_forward/, ''))
const s = ADMIN_ASSISTANT.starters

describe('the assistant panel (admin design §18.9)', () => {
  it('offers the starter prompts of the page and the user\'s policies, at most four', async () => {
    expect(starters((await panelAt('/assistants/a1', ['rag-editor'])).wrapper)).toEqual([s.reviewInstructions, s.failsToAnswer, s.attention])
    expect(starters((await panelAt('/assistants/a1', ['rag-department-admin'])).wrapper)).toEqual([s.reviewInstructions, s.failsToAnswer, s.attention, s.whoCanUse])
    expect(starters((await panelAt('/collections/k1', ['rag-viewer'])).wrapper)).toEqual([s.failedDocuments, s.pausedSources, s.attention])
    expect(starters((await panelAt('/collections/k1', ['rag-platform-admin'])).wrapper)).toEqual([s.failedDocuments, s.pausedSources, s.attention, s.costs])
    expect(starters((await panelAt('/costs', ['rag-department-admin'])).wrapper)).toEqual([s.attention, s.costs])
    expect(starters((await panelAt('/', ['rag-platform-admin'])).wrapper)).toEqual([s.attention, s.costs])
    expect(starters((await panelAt('/', ['rag-viewer'])).wrapper)).toEqual([s.attention])
  })

  it('asks a starter prompt when it is chosen, with the page context', async () => {
    const { wrapper } = await panelAt('/assistants/a1', ['rag-editor'])
    const chat = vi.spyOn(api.adminAssistant, 'chat').mockResolvedValue()
    await wrapper.findAll('[data-test=assistant-starter]')[0]!.trigger('click')
    expect(chat.mock.calls[0]![0]).toEqual({ messages: [{ role: 'user', content: s.reviewInstructions }], pageContext: { route: '/assistants/a1', entityType: 'assistant', entityId: 'a1' } })
  })

  it('shows the page context above the input and leaves it out once removed', async () => {
    const { wrapper, store } = await panelAt('/assistants/a1', ['rag-editor'])
    expect(wrapper.get('[data-test=assistant-context]').text()).toContain('Context: this assistant')
    await wrapper.get('[data-test=assistant-context-remove]').trigger('click')
    expect(wrapper.find('[data-test=assistant-context]').exists()).toBe(false)
    expect(store.activeContext).toBeNull()
  })

  it('sends with Enter, adds a line with Shift+Enter, and does not send while an IME composes', async () => {
    const { wrapper } = await panelAt('/', ['rag-editor'])
    const chat = vi.spyOn(api.adminAssistant, 'chat').mockResolvedValue()
    const input = wrapper.get('[data-test=assistant-input]')
    await input.setValue('Hello')
    await input.trigger('keydown', { key: 'Enter', shiftKey: true })
    await input.trigger('keydown', { key: 'Enter', isComposing: true })
    expect(chat).not.toHaveBeenCalled()
    await input.trigger('keydown', { key: 'Enter' })
    expect(chat).toHaveBeenCalledTimes(1)
    expect((input.element as HTMLTextAreaElement).value).toBe('')
  })

  it('streams with the activity line and Stop in place of Send, then announces the finished answer once', async () => {
    const { wrapper } = await panelAt('/', ['rag-editor'])
    let emit!: (e: StreamEvent) => void
    let finish!: () => void
    vi.spyOn(api.adminAssistant, 'chat').mockImplementation((_body, onEvent) => {
      emit = onEvent
      return new Promise<void>((resolve) => (finish = resolve))
    })
    await wrapper.get('[data-test=assistant-input]').setValue('What needs attention?')
    await wrapper.get('form').trigger('submit')
    emit({ event: 'status', data: { step: '1', description: 'Checking knowledge bases…', done: false } })
    emit({ event: 'delta', data: { text: 'Two **sources**' } })
    await flushPromises()
    expect(wrapper.get('[data-test=assistant-question]').text()).toContain('What needs attention?')
    expect(wrapper.get('[data-test=assistant-activity]').text()).toContain('Checking knowledge bases…')
    expect(wrapper.find('[data-test=assistant-send]').exists()).toBe(false)
    expect(wrapper.find('[data-test=assistant-stop]').exists()).toBe(true)
    expect(wrapper.get('[data-test=assistant-log]').text()).toBe('')
    emit({ event: 'done', data: { conversationId: 'c1', turnId: 't', outcome: 'answered', model: 'gpt-x', residency: 'Eu', ceiling: 'Eu', inputTokens: 1, outputTokens: 1, costUsd: 0, costEstimated: false } })
    finish()
    await flushPromises()
    expect(wrapper.find('[data-test=assistant-stop]').exists()).toBe(false)
    expect(wrapper.get('[data-test=assistant-text] strong').text()).toBe('sources')
    expect(wrapper.get('[data-test=assistant-log]').text()).toBe(ADMIN_ASSISTANT.answerReady)
  })

  it('links a route in the answer that a tool result gave before the text, and no other admin path', async () => {
    const { wrapper } = await panelAt('/', ['rag-editor'])
    let emit!: (e: StreamEvent) => void
    vi.spyOn(api.adminAssistant, 'chat').mockImplementation((_body, onEvent) => {
      emit = onEvent
      return new Promise<void>(() => undefined)
    })
    await wrapper.get('[data-test=assistant-input]').setValue('Which runs failed?')
    await wrapper.get('form').trigger('submit')
    emit({ event: 'tool_read', data: { callId: '1', tool: 'list_runs', summary: 'Read the runs', links: [], routes: ['/runs/r1'] } })
    emit({ event: 'delta', data: { text: 'See [the run](/runs/r1?tab=log) and [another](/runs/r2).' } })
    await flushPromises()
    const text = wrapper.get('[data-test=assistant-text]')
    expect(text.findAll('a').map((a) => a.attributes('href'))).toEqual(['/runs/r1?tab=log'])
    expect(text.text()).toContain('and another.')
  })

  it('stops a streaming answer with Stop', async () => {
    const { wrapper, store } = await panelAt('/', ['rag-editor'])
    vi.spyOn(api.adminAssistant, 'chat').mockImplementation((_b, _e, signal) =>
      new Promise((_, reject) => signal!.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')))))
    await wrapper.get('[data-test=assistant-input]').setValue('Long')
    await wrapper.get('form').trigger('submit')
    await wrapper.get('[data-test=assistant-stop]').trigger('click')
    await flushPromises()
    expect(store.streaming).toBe(false)
    expect(wrapper.find('[data-test=assistant-stopped]').exists()).toBe(true)
  })

  it('shows an error inline and asks the question again', async () => {
    const { wrapper } = await panelAt('/', ['rag-editor'])
    const chat = vi.spyOn(api.adminAssistant, 'chat').mockRejectedValueOnce(new ApiError(409, 'POST', { code: 'admin_assistant_off' })).mockResolvedValue()
    await wrapper.get('[data-test=assistant-input]').setValue('Anything')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(wrapper.get('[role=alert]').text()).toContain(ADMIN_ASSISTANT_MESSAGES.admin_assistant_off)
    await wrapper.get('[data-test=assistant-ask-again]').trigger('click')
    expect(chat).toHaveBeenCalledTimes(2)
    expect(chat.mock.calls[1]![0].messages).toEqual([{ role: 'user', content: 'Anything' }])
  })

  it('says when the chat has gone on-prem only, until New chat', async () => {
    const { wrapper, store } = await panelAt('/', ['rag-editor'])
    store.tightened = true
    await flushPromises()
    expect(wrapper.get('[data-test=assistant-tightened]').text()).toContain(ADMIN_ASSISTANT.tightened)
    await wrapper.get('[data-test=assistant-new-chat]').trigger('click')
    expect(wrapper.find('[data-test=assistant-tightened]').exists()).toBe(false)
  })

  it('discloses the scope as a line under the header that a second click hides, naming the departments once read', async () => {
    const departments = vi.spyOn(api.organisation, 'departments').mockResolvedValue([{ id: 'd1', name: 'Bygg och miljö', costCenterCode: '1000' }] as never)
    const { wrapper } = await panelAt('/', ['rag-editor'])
    expect(departments).not.toHaveBeenCalled()
    const scope = wrapper.get('[data-test=assistant-scope]')
    const line = wrapper.get('[data-test=assistant-scope-text]')
    expect(scope.attributes()).toMatchObject({ 'aria-expanded': 'false', 'aria-controls': line.attributes('id') })
    expect(line.isVisible()).toBe(false)
    await scope.trigger('click')
    expect(scope.attributes('aria-expanded')).toBe('true')
    expect(line.isVisible()).toBe(true)
    // A line in the panel's flow between the header and the transcript, not an overlay above the transcript.
    expect(line.element.previousElementSibling?.tagName).toBe('HEADER')
    expect(wrapper.get('header').element.contains(line.element)).toBe(false)
    await flushPromises()
    expect(line.text()).toBe('Acting as Anna Andersson (editor, Bygg och miljö). Can read what you can read. Cannot change anything.')
    await scope.trigger('click')
    expect(scope.attributes('aria-expanded')).toBe('false')
    expect(line.isVisible()).toBe(false)
    await scope.trigger('click')
    expect(departments).toHaveBeenCalledTimes(1)
  })

  it('hides an open Scope line on Escape and nothing else, as a drawer and docked', async () => {
    for (const docked of [false, true]) {
      const { wrapper, store } = await panelAt('/', ['rag-editor'], { docked })
      store.setOpen(true)
      const scope = wrapper.get('[data-test=assistant-scope]')
      await scope.trigger('click')
      const input = wrapper.get('[data-test=assistant-input]')
      ;(input.element as HTMLElement).focus()
      const escape = new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true })
      input.element.dispatchEvent(escape)
      await flushPromises()
      expect(scope.attributes('aria-expanded'), String(docked)).toBe('false')
      // Cancelled, so the drawer's dialog does not close on it either.
      expect(escape.defaultPrevented, String(docked)).toBe(true)
      expect(store.open, String(docked)).toBe(true)
      expect(document.activeElement, String(docked)).toBe(input.element)
      wrapper.unmount()
    }
  })

  it('leaves Escape that ends an IME composition alone', async () => {
    const { wrapper, store } = await panelAt('/', ['rag-editor'], { docked: true })
    store.setOpen(true)
    await wrapper.get('[data-test=assistant-scope]').trigger('click')
    await wrapper.get('[data-test=assistant-input]').trigger('keydown', { key: 'Escape', isComposing: true })
    expect(wrapper.get('[data-test=assistant-scope]').attributes('aria-expanded')).toBe('true')
    await wrapper.get('[data-test=assistant-scope]').trigger('click')
    await wrapper.get('[data-test=assistant-input]').trigger('keydown', { key: 'Escape', keyCode: 229 })
    expect(store.open).toBe(true)
  })

  it('keeps the department codes when their names cannot be read, and counts past three', async () => {
    vi.spyOn(api.organisation, 'departments').mockRejectedValue(new ApiError(500, 'GET', null))
    const { wrapper } = await panelAt('/', ['rag-editor'])
    await wrapper.get('[data-test=assistant-scope]').trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-test=assistant-scope-text]').text()).toContain('(editor, 1000)')
    expect(ADMIN_ASSISTANT.scopeText('A', ['platform administrator'], ['1', '2', '3', '4', '5']))
      .toBe('Acting as A (platform administrator, 1, 2, 3, 2 more). Can read what you can read. Cannot change anything.')
  })

  it('docked, resizes with the arrow keys within 360 to 600 px', async () => {
    Object.defineProperty(window, 'innerWidth', { value: 1920, configurable: true, writable: true })
    const { wrapper, store } = await panelAt('/', ['rag-editor'], { docked: true })
    const handle = wrapper.get('[role=separator]')
    expect(handle.attributes()).toMatchObject({ 'aria-valuenow': '440', 'aria-valuemin': String(PANEL_WIDTH.min), 'aria-valuemax': String(PANEL_WIDTH.max), 'aria-label': ADMIN_ASSISTANT.resize })
    await handle.trigger('keydown', { key: 'ArrowLeft' })
    expect(store.width).toBe(460)
    await handle.trigger('keydown', { key: 'End' })
    await handle.trigger('keydown', { key: 'ArrowLeft' })
    expect(store.width).toBe(PANEL_WIDTH.max)
    await handle.trigger('keydown', { key: 'Home' })
    expect(handle.attributes('aria-valuenow')).toBe(String(PANEL_WIDTH.min))
    Object.defineProperty(window, 'innerWidth', { value: 1024, configurable: true, writable: true })
  })

  it('docked, stops at the width the window allows and says so in aria-valuemax', async () => {
    Object.defineProperty(window, 'innerWidth', { value: 1536, configurable: true, writable: true })
    const { wrapper, store } = await panelAt('/', ['rag-editor'], { docked: true })
    const handle = wrapper.get('[role=separator]')
    expect(handle.attributes('aria-valuemax')).toBe('440')
    await handle.trigger('keydown', { key: 'End' })
    await handle.trigger('keydown', { key: 'ArrowLeft' })
    expect(store.width).toBe(440)
    expect(handle.attributes('aria-valuenow')).toBe('440')
    Object.defineProperty(window, 'innerWidth', { value: 1024, configurable: true, writable: true })
  })
})

describe('the assistant in the shell (admin design §18.9)', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
    window.localStorage.clear()
  })

  /** A window `width` px wide as media queries see it; the default is where the panel docks. */
  function wideWindow(width = 1536): void {
    vi.stubGlobal('matchMedia', (query: string) => ({ matches: width >= Number(/min-width: (\d+)px/.exec(query)?.[1] ?? Infinity), addEventListener: () => undefined, removeEventListener: () => undefined }))
  }

  /** A fresh sign-in each time, so the capabilities are read again. */
  async function shell(enabled: boolean | 'fails') {
    setActivePinia(createPinia())
    signedInAs('rag-editor')
    vi.spyOn(api, 'overview').mockRejectedValue(new ApiError(500, 'GET', null))
    const capabilities = vi.spyOn(api.adminAssistant, 'capabilities')
    if (enabled === 'fails') capabilities.mockRejectedValue(new ApiError(404, 'GET', null))
    else capabilities.mockResolvedValue(enabled ? { enabled: true, model: 'gpt-x', ceiling: 'Eu', tools: [] } : { enabled: false })
    const router = createAppRouter(createMemoryHistory())
    await router.push('/collections')
    const wrapper = mount(AppShell, { global: { plugins: [router] }, attachTo: document.body })
    await flushPromises()
    return wrapper
  }

  it('has no button, and no error, while the assistant is off or its capabilities cannot be read', async () => {
    for (const state of [false, 'fails'] as const) {
      const wrapper = await shell(state)
      expect(wrapper.find('[data-test=assistant-button]').exists()).toBe(false)
      expect(wrapper.find('[role=alert]').exists()).toBe(false)
      wrapper.unmount()
    }
  })

  it('opens a drawer at 1,440 px and docks from 1,536 px', async () => {
    for (const [width, docked] of [[1440, false], [1536, true]] as const) {
      wideWindow(width)
      const wrapper = await shell(true)
      await wrapper.get('[data-test=assistant-button]').trigger('click')
      await flushPromises()
      expect(document.querySelector('dialog[data-test=assistant-drawer]') !== null, String(width)).toBe(!docked)
      expect(document.querySelector('aside#assistant-panel') !== null, String(width)).toBe(docked)
      wrapper.unmount()
      window.localStorage.clear()
    }
  })

  it('opens the drawer below 1,536 px from the top bar, named Admin assistant, with focus in the input', async () => {
    const wrapper = await shell(true)
    const button = wrapper.get('[data-test=assistant-button]')
    expect(button.attributes('aria-expanded')).toBe('false')
    await button.trigger('click')
    await flushPromises()
    const dialog = document.querySelector('dialog[data-test=assistant-drawer]')!
    expect(dialog).not.toBeNull()
    const title = document.getElementById(dialog.getAttribute('aria-labelledby')!)!
    expect(title.getAttribute('aria-label')).toBe(ADMIN_ASSISTANT.region)
    expect(document.activeElement?.id).toBe('assistant-input')
  })

  it('returns focus to the Assistant button when the drawer closes, by Escape or by Close', async () => {
    const wrapper = await shell(true)
    const button = wrapper.get('[data-test=assistant-button]').element as HTMLButtonElement
    for (const close of ['escape', 'button'] as const) {
      button.focus()
      button.click()
      await flushPromises()
      expect(document.activeElement?.id).toBe('assistant-input')
      const dialog = document.querySelector<HTMLDialogElement>('dialog[data-test=assistant-drawer]')!
      if (close === 'escape') dialog.dispatchEvent(new Event('cancel', { cancelable: true }))
      else dialog.querySelector<HTMLButtonElement>('[data-test=assistant-close]')!.click()
      await flushPromises()
      expect(document.querySelector('dialog[data-test=assistant-drawer]'), close).toBeNull()
      expect(document.activeElement, close).toBe(button)
    }
  })

  it('docked, closes on Escape with focus back on the Assistant button, keeping the conversation and the draft', async () => {
    wideWindow()
    const wrapper = await shell(true)
    const store = useAdminAssistantStore()
    const button = wrapper.get('[data-test=assistant-button]').element as HTMLButtonElement
    button.click()
    await flushPromises()
    const input = () => document.querySelector<HTMLTextAreaElement>('#assistant-panel [data-test=assistant-input]')
    expect(document.activeElement).toBe(input())
    store.messages.push({ id: 1, role: 'user', text: 'Earlier question' })
    input()!.value = 'Half a question'
    input()!.dispatchEvent(new Event('input'))
    input()!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }))
    await flushPromises()
    expect(store.open).toBe(false)
    expect(document.getElementById('assistant-panel')).toBeNull()
    expect(document.activeElement).toBe(button)
    button.click()
    await flushPromises()
    expect(input()!.value).toBe('Half a question')
    expect(document.querySelector('#assistant-panel [data-test=assistant-question]')?.textContent).toContain('Earlier question')
    expect(document.activeElement).toBe(input())
  })

  it('offers the skip link Open assistant only while the assistant is on, right after Skip to main content', async () => {
    for (const state of [false, 'fails'] as const) {
      const wrapper = await shell(state)
      expect(wrapper.find('[data-test=assistant-skip]').exists()).toBe(false)
      wrapper.unmount()
    }
    const wrapper = await shell(true)
    const skip = wrapper.get('[data-test=assistant-skip]')
    expect(skip.text()).toBe(ADMIN_ASSISTANT.skipLink)
    expect(skip.element.previousElementSibling?.getAttribute('href')).toBe('#main')
  })

  it('opens the panel from the skip link with focus in the input, docked and as a drawer that returns focus to the button', async () => {
    wideWindow()
    let wrapper = await shell(true)
    ;(wrapper.get('[data-test=assistant-skip]').element as HTMLElement).focus()
    await wrapper.get('[data-test=assistant-skip]').trigger('click')
    await flushPromises()
    expect(useAdminAssistantStore().open).toBe(true)
    expect(document.activeElement).toBe(document.querySelector('#assistant-panel [data-test=assistant-input]'))
    wrapper.unmount()
    vi.unstubAllGlobals()

    wrapper = await shell(true)
    const skip = wrapper.get('[data-test=assistant-skip]').element as HTMLElement
    skip.focus()
    skip.click()
    await flushPromises()
    const dialog = document.querySelector<HTMLDialogElement>('dialog[data-test=assistant-drawer]')!
    expect(document.activeElement?.id).toBe('assistant-input')
    dialog.dispatchEvent(new Event('cancel', { cancelable: true }))
    await flushPromises()
    expect(document.activeElement).toBe(wrapper.get('[data-test=assistant-button]').element)
  })

  it('lists the assistant in search only while it is on', async () => {
    signedInAs('rag-editor')
    const router = createAppRouter(createMemoryHistory())
    await router.push('/')
    const labels = () => [...document.querySelectorAll('[role=option]')].map((o) => o.textContent ?? '')
    const palette = mount(CommandPalette, { props: { open: true }, global: { plugins: [router] }, attachTo: document.body })
    await flushPromises()
    expect(labels().some((l) => l.includes(ADMIN_ASSISTANT.paletteDescription))).toBe(false)
    on()
    const store = useAdminAssistantStore()
    await store.loadCapabilities()
    await flushPromises()
    const entry = [...document.querySelectorAll<HTMLElement>('[role=option]')].find((o) => o.textContent?.includes(ADMIN_ASSISTANT.paletteDescription))
    expect(entry).toBeDefined()
    entry!.click()
    expect(store.open).toBe(true)
    expect(palette.emitted('update:open')).toEqual([[false]])
  })
})
