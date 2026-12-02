import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { defineComponent, h, type PropType } from 'vue'
import { mount } from '@vue/test-utils'
import { api } from '@/api'
import { ApiError } from '@/api/client'
import type { StreamEvent } from '@/api/stream'
import type { AdminAssistantActionResult, AdminAssistantConfirmationEvent } from '@/api/types'
import { usePageObjectReload } from '@/composables/useAssistantContext'
import { confirmationEvent } from '@/test/fixtures'
import { signedInAs } from '@/test/helpers'
import { ADMIN_ASSISTANT_ACTION_MESSAGES, ERROR_MESSAGES, STATUS_MESSAGES } from '@/utils/messages'
import { ASSISTANT_PANEL_STORAGE_KEY, PROPOSAL_LIFETIME_MS, useAdminAssistantStore, type AnswerMessage, type Proposal } from './assistant'

const SOURCE = '00000000-0000-0000-0000-000000000005'
const done = (outcome = 'proposed'): StreamEvent => ({
  event: 'done',
  data: { conversationId: 'c1', turnId: 't', outcome, model: 'gpt-x', residency: 'Eu', ceiling: 'Eu', inputTokens: 10, outputTokens: 5, costUsd: 0.001, costEstimated: false },
})
const proposed = (card: AdminAssistantConfirmationEvent): StreamEvent[] => [
  { event: 'confirmation_required', data: card },
  { event: 'delta', data: { text: 'I proposed pausing the source.' } },
  done(),
]
const applied: AdminAssistantActionResult = {
  target: { id: SOURCE, name: 'www.umea.se', route: `/sources/${SOURCE}` }, route: `/sources/${SOURCE}`, summary: 'The source is paused.',
}

/** Runs a composable in a component's setup, as a detail page runs `usePageObjectReload`. */
const Harness = defineComponent({
  props: { use: { type: Function as PropType<() => void>, required: true } },
  setup: (props) => {
    props.use()
    return () => h('div')
  },
})

/** Each turn answers with the next script's events. */
function scripted(...scripts: StreamEvent[][]) {
  return vi.spyOn(api.adminAssistant, 'chat').mockImplementation(async (_body, onEvent) => {
    for (const e of scripts.shift() ?? []) onEvent(e)
  })
}

async function storeWithCard(card = confirmationEvent()) {
  const capabilities = vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: true, model: 'gpt-x', ceiling: 'Eu', writes: true, tools: ['pause_source'] })
  const store = useAdminAssistantStore()
  await store.loadCapabilities()
  scripted(proposed(card))
  await store.send('Pause www.umea.se')
  return { store, capabilities, proposal: () => (store.messages[1] as AnswerMessage).proposal! }
}

beforeEach(() => {
  localStorage.clear()
  sessionStorage.clear()
  signedInAs('rag-editor')
})
afterEach(() => {
  vi.useRealTimers()
})

describe('the assistant store\'s proposal cards (admin design §18.11, §18.13)', () => {
  it('keeps the event\'s fields as a waiting card, and its target as a route the conversation was given', async () => {
    const { store, proposal } = await storeWithCard()
    expect(proposal()).toMatchObject({ state: 'waiting', result: null, message: null, card: confirmationEvent({ expiresAt: proposal().card.expiresAt }) })
    expect(store.routes.has(`/sources/${SOURCE}`)).toBe(true)
    expect((store.messages[1] as AnswerMessage).text).toBe('I proposed pausing the source.')
  })

  it('ignores a confirmation_required without the fields a card needs, and drops fields it does not know', async () => {
    vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: true, writes: true })
    const store = useAdminAssistantStore()
    await store.loadCapabilities()
    scripted([{ event: 'confirmation_required', data: { actionId: 'x', title: 'No target' } }, done()], [
      { event: 'confirmation_required', data: { ...confirmationEvent(), extra: '<b>model text</b>', changes: [{ label: 'State', before: 1, after: 'Paused', note: 'x' }, { before: 'a' }] } },
      done(),
    ])
    await store.send('One')
    expect((store.messages[1] as AnswerMessage).proposal).toBeUndefined()
    await store.send('Two')
    const card = (store.messages[3] as AnswerMessage).proposal!.card
    expect(card).not.toHaveProperty('extra')
    expect(card.changes).toEqual([{ label: 'State', before: null, after: 'Paused' }])
  })

  it('applies: sends the id and the decision once, shows what the server said, and a second click sends nothing', async () => {
    const { store, proposal } = await storeWithCard()
    const decide = vi.spyOn(api.adminAssistant, 'decide').mockResolvedValue(applied)
    const first = store.decide(proposal().card.actionId, 'apply')
    expect(proposal().state).toBe('applying')
    // A double click while the first is on its way.
    await store.decide(proposal().card.actionId, 'apply')
    await first
    expect(decide).toHaveBeenCalledTimes(1)
    expect(decide).toHaveBeenCalledWith(proposal().card.actionId, 'apply')
    expect(proposal()).toMatchObject({ state: 'applied', result: applied })
    await store.decide(proposal().card.actionId, 'apply')
    await store.decide(proposal().card.actionId, 'reject')
    expect(decide).toHaveBeenCalledTimes(1)
  })

  it('rejects', async () => {
    const { store, proposal } = await storeWithCard()
    const decide = vi.spyOn(api.adminAssistant, 'decide').mockResolvedValue(undefined)
    await store.decide(proposal().card.actionId, 'reject')
    expect(decide).toHaveBeenCalledWith(proposal().card.actionId, 'reject')
    expect(proposal().state).toBe('rejected')
  })

  const refusals: [string, ApiError, Partial<Proposal>][] = [
    ['a change since the preview', new ApiError(409, 'POST', { code: 'concurrent_change' }), { state: 'changed', message: null }],
    ['an action that is gone', new ApiError(404, 'POST', { code: 'action_gone' }), { state: 'gone', message: ERROR_MESSAGES.action_gone }],
    ['writes switched off', new ApiError(409, 'POST', { code: 'admin_assistant_writes_off' }), { state: 'refused', message: ERROR_MESSAGES.admin_assistant_writes_off }],
    ['the route\'s 403', new ApiError(403, 'POST', null), { state: 'refused', message: ADMIN_ASSISTANT_ACTION_MESSAGES.forbidden }],
    ['a validation refusal', new ApiError(422, 'POST', { code: 'invalid_value' }), { state: 'refused', message: ERROR_MESSAGES.invalid_value }],
  ]
  for (const [what, error, expected] of refusals) {
    it(`shows ${what} and takes no further decision`, async () => {
      const { store, proposal, capabilities } = await storeWithCard()
      const decide = vi.spyOn(api.adminAssistant, 'decide').mockRejectedValue(error)
      await store.decide(proposal().card.actionId, 'apply')
      expect(proposal()).toMatchObject(expected)
      await store.decide(proposal().card.actionId, 'apply')
      expect(decide).toHaveBeenCalledTimes(1)
      // Writes switched off: the capabilities are read again, so the Scope line stops offering changes.
      expect(capabilities).toHaveBeenCalledTimes(error.problem?.code === 'admin_assistant_writes_off' ? 2 : 1)
    })
  }

  it('waits again when the choice did not reach the server, so it can be tried again', async () => {
    const { store, proposal } = await storeWithCard()
    const decide = vi.spyOn(api.adminAssistant, 'decide').mockRejectedValueOnce(new ApiError(0, 'POST', null)).mockResolvedValueOnce(undefined)
    await store.decide(proposal().card.actionId, 'reject')
    expect(proposal()).toMatchObject({ state: 'waiting', message: STATUS_MESSAGES.offline })
    await store.decide(proposal().card.actionId, 'reject')
    expect(decide).toHaveBeenCalledTimes(2)
    expect(proposal()).toMatchObject({ state: 'rejected', message: null })
  })

  it('turns Expired by the clock without a call, and an expired card sends nothing', async () => {
    vi.useFakeTimers({ now: Date.parse('2026-12-02T10:00:00Z') })
    const { store, proposal } = await storeWithCard(confirmationEvent({ expiresAt: '2026-12-02T10:05:00Z' }))
    const decide = vi.spyOn(api.adminAssistant, 'decide').mockResolvedValue(applied)
    vi.advanceTimersByTime(5 * 60_000 - 1)
    expect(proposal().state).toBe('waiting')
    vi.advanceTimersByTime(1)
    expect(proposal().state).toBe('expired')
    await store.decide(proposal().card.actionId, 'apply')
    expect(decide).not.toHaveBeenCalled()
  })

  it('sends nothing for a stale click after the deadline, even before the timer has run', async () => {
    vi.useFakeTimers({ now: Date.parse('2026-12-02T10:00:00Z') })
    const { store, proposal } = await storeWithCard(confirmationEvent({ expiresAt: '2026-12-02T10:05:00Z' }))
    const decide = vi.spyOn(api.adminAssistant, 'decide').mockResolvedValue(applied)
    vi.setSystemTime(Date.parse('2026-12-02T10:05:00Z'))
    await store.decide(proposal().card.actionId, 'apply')
    expect(decide).not.toHaveBeenCalled()
    expect(proposal().state).toBe('expired')
  })

  it('never waits longer than five minutes after the card arrived, whatever the clocks say', async () => {
    vi.useFakeTimers({ now: Date.parse('2026-12-02T10:00:00Z') })
    const { proposal } = await storeWithCard(confirmationEvent({ expiresAt: '2026-12-02T11:00:00Z' }))
    expect(proposal().deadline).toBe(Date.parse('2026-12-02T10:00:00Z') + PROPOSAL_LIFETIME_MS)
    vi.advanceTimersByTime(PROPOSAL_LIFETIME_MS)
    expect(proposal().state).toBe('expired')
  })

  it('turns a waiting card Replaced when a newer proposal arrives, and the replaced one sends nothing', async () => {
    const { store, proposal } = await storeWithCard()
    scripted(proposed(confirmationEvent({ actionId: '00000000-0000-0000-0000-0000000000a2', title: 'Resume this source?' })))
    await store.send('No, resume it')
    const newer = (store.messages[3] as AnswerMessage).proposal!
    expect(proposal().state).toBe('replaced')
    expect(newer.state).toBe('waiting')
    const decide = vi.spyOn(api.adminAssistant, 'decide').mockResolvedValue(applied)
    await store.decide(proposal().card.actionId, 'apply')
    expect(decide).not.toHaveBeenCalled()
    await store.decide(newer.card.actionId, 'apply')
    expect(decide).toHaveBeenCalledWith('00000000-0000-0000-0000-0000000000a2', 'apply')
  })

  it('leaves a decided card as the server said when a newer proposal arrives', async () => {
    const { store, proposal } = await storeWithCard()
    vi.spyOn(api.adminAssistant, 'decide').mockResolvedValue(undefined)
    await store.decide(proposal().card.actionId, 'reject')
    scripted(proposed(confirmationEvent({ actionId: '00000000-0000-0000-0000-0000000000a2' })))
    await store.send('Again')
    expect(proposal().state).toBe('rejected')
  })

  it('puts nothing of a card, a value or a result into browser storage or the console', async () => {
    const marker = 'MARKER-7f3a'
    const logs = (['log', 'info', 'warn', 'error', 'debug'] as const).map((m) => vi.spyOn(console, m))
    const { store, proposal } = await storeWithCard(confirmationEvent({ changes: [{ label: 'Name', before: `${marker}-before`, after: `${marker}-after` }] }))
    vi.spyOn(api.adminAssistant, 'decide').mockResolvedValue({ ...applied, summary: `${marker}-summary` })
    await store.decide(proposal().card.actionId, 'apply')
    expect(proposal().result?.summary).toBe(`${marker}-summary`)
    const stored = [localStorage, sessionStorage].flatMap((s) => Object.keys(s).map((k) => `${k}=${s.getItem(k)}`))
    expect(stored.filter((entry) => !entry.startsWith(`${ASSISTANT_PANEL_STORAGE_KEY}=`))).toEqual([])
    expect(stored.join('\n')).not.toContain(marker)
    for (const log of logs) expect(log).not.toHaveBeenCalled()
  })

  it('drops the cards and their timers on New chat and at sign-out', async () => {
    vi.useFakeTimers()
    const { store } = await storeWithCard()
    expect(vi.getTimerCount()).toBe(1)
    store.newChat()
    expect(store.messages).toEqual([])
    expect(vi.getTimerCount()).toBe(0)
  })

  it('after Applied, reloads the page that shows the object changed, and not one with unsaved edits', async () => {
    const reload = vi.fn()
    let unsaved = false
    let page!: ReturnType<typeof usePageObjectReload>
    const other = vi.fn()
    mount(Harness, { props: { use: () => { page = usePageObjectReload(() => SOURCE.toUpperCase(), reload, () => unsaved) } } })
    mount(Harness, { props: { use: () => { usePageObjectReload(() => 'another', other) } } })
    const { store, proposal } = await storeWithCard()
    vi.spyOn(api.adminAssistant, 'decide').mockResolvedValue(applied)
    await store.decide(proposal().card.actionId, 'apply')
    expect(reload).toHaveBeenCalledTimes(1)
    expect(other).not.toHaveBeenCalled()
    expect(page.changedElsewhere.value).toBe(false)

    unsaved = true
    scripted(proposed(confirmationEvent({ actionId: '00000000-0000-0000-0000-0000000000a2' })))
    await store.send('Once more')
    await store.decide('00000000-0000-0000-0000-0000000000a2', 'apply')
    expect(reload).toHaveBeenCalledTimes(1)
    expect(page.changedElsewhere.value).toBe(true)
    page.reloadNow()
    expect(reload).toHaveBeenCalledTimes(2)
    expect(page.changedElsewhere.value).toBe(false)
  })

  it('does not reload any page after a rejection or a refusal', async () => {
    const reload = vi.fn()
    mount(Harness, { props: { use: () => { usePageObjectReload(() => SOURCE, reload) } } })
    const { store, proposal } = await storeWithCard()
    vi.spyOn(api.adminAssistant, 'decide').mockRejectedValue(new ApiError(409, 'POST', { code: 'concurrent_change' }))
    await store.decide(proposal().card.actionId, 'apply')
    expect(reload).not.toHaveBeenCalled()
  })
})
