import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { api } from '@/api'
import type { StreamEvent } from '@/api/stream'
import { createAppRouter } from '@/router'
import { useAdminAssistantStore } from '@/stores/assistant'
import { confirmationEvent } from '@/test/fixtures'
import { signedInAs } from '@/test/helpers'
import { ADMIN_ASSISTANT, ADMIN_ASSISTANT_CARD as CARD } from '@/utils/labels'
import AssistantPanel from './AssistantPanel.vue'

// The router scrolls to the top after each navigation, which jsdom does not implement.
beforeEach(() => {
  vi.spyOn(window, 'scrollTo').mockImplementation(() => undefined)
})

const done: StreamEvent = {
  event: 'done',
  data: { conversationId: 'c1', turnId: 't', outcome: 'proposed', model: 'gpt-x', residency: 'Eu', ceiling: 'Eu', inputTokens: 1, outputTokens: 1, costUsd: 0, costEstimated: false },
}

async function panel(props: { docked?: boolean } = {}, writes = true) {
  signedInAs('rag-editor')
  vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: true, model: 'gpt-x', ceiling: 'Eu', writes, tools: ['pause_source'] })
  const router = createAppRouter(createMemoryHistory())
  await router.push('/')
  const store = useAdminAssistantStore()
  await store.loadCapabilities()
  const wrapper = mount(AssistantPanel, { props, global: { plugins: [router] }, attachTo: document.body })
  return { wrapper, store }
}

/** Asks with Enter in the input; the turn proposes a change and ends. */
async function askForChange(wrapper: Awaited<ReturnType<typeof panel>>['wrapper'], card = confirmationEvent()) {
  vi.spyOn(api.adminAssistant, 'chat').mockImplementation(async (_body, onEvent) => {
    onEvent({ event: 'confirmation_required', data: card })
    onEvent({ event: 'delta', data: { text: 'I proposed pausing **www.umea.se**.' } })
    onEvent(done)
  })
  const input = wrapper.get('[data-test=assistant-input]')
  ;(input.element as HTMLTextAreaElement).focus()
  await input.setValue('Pause www.umea.se')
  await input.trigger('keydown', { key: 'Enter' })
  await flushPromises()
  return input
}

describe('the proposal card in the panel (admin design §18.13)', () => {
  it('shows the card where the turn ended, with focus still in the input and the card announced once', async () => {
    const { wrapper } = await panel({ docked: true })
    const input = await askForChange(wrapper)
    const answer = wrapper.get('[data-test=assistant-answer]')
    const card = answer.get('[data-test=proposal-card]')
    // After the answer's text, before its caption.
    const order = [...answer.element.querySelectorAll('[data-test=assistant-text], [data-test=proposal-card], [data-test=assistant-caption]')].map((e) => e.getAttribute('data-test'))
    expect(order).toEqual(['assistant-text', 'proposal-card', 'assistant-caption'])
    expect(card.get('[data-test=proposal-title]').text()).toBe('Pause this source?')
    expect(document.activeElement).toBe(input.element)
    expect(document.activeElement).not.toBe(card.get('[data-test=proposal-apply]').element)
    expect(wrapper.get('[data-test=assistant-log]').text()).toBe(CARD.announced('Pause this source?'))
  })

  it('never applies on Enter in the input, with or without text', async () => {
    const { wrapper } = await panel()
    const input = await askForChange(wrapper)
    const decide = vi.spyOn(api.adminAssistant, 'decide').mockResolvedValue(undefined)
    const chat = vi.spyOn(api.adminAssistant, 'chat').mockResolvedValue()
    chat.mockClear()
    await input.setValue('')
    await input.trigger('keydown', { key: 'Enter' })
    await input.setValue('Why?')
    await input.trigger('keydown', { key: 'Enter' })
    await flushPromises()
    expect(decide).not.toHaveBeenCalled()
    expect(chat).toHaveBeenCalledTimes(1)
    expect(wrapper.get('[data-test=proposal-card]').attributes('data-state')).toBe('waiting')
  })

  it('applies on Apply and shows Applied with the page\'s link, focus on the card\'s state line', async () => {
    const { wrapper } = await panel()
    await askForChange(wrapper)
    const decide = vi.spyOn(api.adminAssistant, 'decide').mockResolvedValue({
      target: { id: '00000000-0000-0000-0000-000000000005', name: 'www.umea.se', route: '/sources/00000000-0000-0000-0000-000000000005' },
      route: '/sources/00000000-0000-0000-0000-000000000005',
      summary: 'The source is paused.',
    })
    const apply = wrapper.get('[data-test=proposal-apply]')
    ;(apply.element as HTMLElement).focus()
    await apply.trigger('click')
    await flushPromises()
    expect(decide).toHaveBeenCalledTimes(1)
    const card = wrapper.get('[data-test=proposal-card]')
    expect(card.attributes('data-state')).toBe('applied')
    expect(card.get('[data-test=proposal-state]').text()).toContain('The source is paused.')
    expect(document.activeElement).toBe(card.get('[data-test=proposal-state]').element)
  })

  it('links the card\'s target in a later answer, as a route the conversation was given', async () => {
    const { wrapper } = await panel()
    await askForChange(wrapper)
    vi.spyOn(api.adminAssistant, 'chat').mockImplementation(async (_body, onEvent) => {
      onEvent({ event: 'delta', data: { text: 'See [the source](/sources/00000000-0000-0000-0000-000000000005).' } })
      onEvent(done)
    })
    await wrapper.get('[data-test=assistant-input]').setValue('Where is it?')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    const texts = wrapper.findAll('[data-test=assistant-text]')
    expect(texts[1]!.get('a').attributes('href')).toBe('/sources/00000000-0000-0000-0000-000000000005')
  })

  it('asks the question again from an expired card', async () => {
    vi.useFakeTimers({ now: Date.parse('2026-12-02T10:00:00Z') })
    try {
      const { wrapper } = await panel()
      await askForChange(wrapper, confirmationEvent({ expiresAt: '2026-12-02T10:05:00Z' }))
      vi.advanceTimersByTime(5 * 60_000)
      await flushPromises()
      const card = wrapper.get('[data-test=proposal-card]')
      expect(card.attributes('data-state')).toBe('expired')
      expect(card.find('[data-test=proposal-apply]').exists()).toBe(false)
      const chat = vi.spyOn(api.adminAssistant, 'chat').mockResolvedValue()
      await card.get('[data-test=proposal-again]').trigger('click')
      expect(chat.mock.calls[0]![0].messages.at(-1)).toEqual({ role: 'user', content: 'Pause www.umea.se' })
    } finally {
      vi.useRealTimers()
    }
  })

  it('says in the Scope line that the assistant can propose changes while writes are on', async () => {
    for (const writes of [true, false]) {
      // A fresh sign-in each time, so the capabilities are read again.
      setActivePinia(createPinia())
      const { wrapper } = await panel({}, writes)
      await wrapper.get('[data-test=assistant-scope]').trigger('click')
      expect(wrapper.get('[data-test=assistant-scope-text]').text(), String(writes)).toBe(
        `Acting as Anna Andersson (editor, 1000). Can read what you can read. ${writes ? 'Can propose changes; each runs only when you confirm it.' : 'Cannot change anything.'}`,
      )
      wrapper.unmount()
    }
    expect(ADMIN_ASSISTANT.scopeText('A', [], [], true)).toBe('Acting as A. Can read what you can read. Can propose changes; each runs only when you confirm it.')
  })
})
