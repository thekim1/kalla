import { beforeEach, describe, expect, it, vi } from 'vitest'
import { api } from '@/api'
import { ApiError } from '@/api/client'
import type { StreamEvent } from '@/api/stream'
import type { AdminAssistantChatRequest } from '@/api/types'
import { signedInAs } from '@/test/helpers'
import { ADMIN_ASSISTANT_FAILURES, ADMIN_ASSISTANT_MESSAGES } from '@/utils/messages'
import tailwindConfig from '../../tailwind.config.cjs?raw'
import appShell from '@/components/layout/AppShell.vue?raw'
import {
  ASSISTANT_PANEL_STORAGE_KEY, PAGE_MIN_WIDTH, PANEL_WIDTH, SIDE_MENU_WIDTH, dockedMaxWidth, useAdminAssistantStore, type AnswerMessage,
} from './assistant'

const done = (conversationId: string, extra: Record<string, unknown> = {}): StreamEvent => ({
  event: 'done',
  data: { conversationId, turnId: 't', outcome: 'answered', model: 'gpt-x', residency: 'Eu', ceiling: 'Eu', inputTokens: 10, outputTokens: 5, costUsd: 0.001, costEstimated: false, ...extra },
})
const delta = (text: string): StreamEvent => ({ event: 'delta', data: { text } })

/** Each call answers with the next script's events; the requests are kept. */
function scripted(...scripts: (StreamEvent[] | Error)[]) {
  const requests: AdminAssistantChatRequest[] = []
  const chat = vi.spyOn(api.adminAssistant, 'chat').mockImplementation(async (body, onEvent) => {
    requests.push(JSON.parse(JSON.stringify(body)) as AdminAssistantChatRequest)
    const script = scripts.shift() ?? []
    if (script instanceof Error) throw script
    for (const e of script) onEvent(e)
  })
  return { requests, chat }
}

async function enabledStore(ceiling = 'Eu') {
  vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: true, model: 'gpt-x', ceiling, tools: ['get_overview'] })
  const store = useAdminAssistantStore()
  await store.loadCapabilities()
  return store
}

beforeEach(() => {
  localStorage.clear()
  sessionStorage.clear()
  signedInAs('rag-editor')
})

describe('the admin assistant store (admin design §18.2, §18.9)', () => {
  it('is off when the capabilities read fails or says so, and reads it once', async () => {
    const read = vi.spyOn(api.adminAssistant, 'capabilities').mockRejectedValue(new ApiError(404, 'GET', null))
    const store = useAdminAssistantStore()
    await store.loadCapabilities()
    await store.loadCapabilities()
    expect(store.enabled).toBe(false)
    expect(read).toHaveBeenCalledTimes(1)
  })

  it('sends one message without a conversation id, then the id from done with the history', async () => {
    const store = await enabledStore()
    const { requests } = scripted([delta('First '), delta('answer'), done('c1')], [delta('Second'), done('c1')])
    store.setPageContext({ route: '/assistants/a1', entityType: 'assistant', entityId: 'a1' })
    await store.send('  What needs attention today?  ')
    expect(requests[0]).toEqual({
      messages: [{ role: 'user', content: 'What needs attention today?' }],
      pageContext: { route: '/assistants/a1', entityType: 'assistant', entityId: 'a1' },
    })
    expect(store.conversationId).toBe('c1')
    await store.send('And then?')
    expect(requests[1]).toEqual({
      conversationId: 'c1',
      messages: [
        { role: 'user', content: 'What needs attention today?' },
        { role: 'assistant', content: 'First answer' },
        { role: 'user', content: 'And then?' },
      ],
      pageContext: { route: '/assistants/a1', entityType: 'assistant', entityId: 'a1' },
    })
  })

  it('keeps at most 40 messages, the oldest dropped, and a question of at most 4,000 characters', async () => {
    const store = await enabledStore()
    const { requests } = scripted([done('c1')])
    store.conversationId = 'c1'
    for (let n = 0; n < 25; n++) {
      store.messages.push({ id: 1000 + n * 2, role: 'user', text: `q${n}` })
      store.messages.push({
        id: 1001 + n * 2, role: 'assistant', question: `q${n}`, text: `a${n}`, activity: null, tools: [],
        done: { conversationId: 'c1' } as AnswerMessage['done'], error: null, stopped: false, streaming: false,
      })
    }
    await store.send('x'.repeat(5000))
    const sent = requests[0]!.messages
    expect(sent).toHaveLength(40)
    expect(sent[0]).toEqual({ role: 'assistant', content: 'a5' })
    expect(sent[39]!.content).toHaveLength(4000)
  })

  it('leaves a failed or stopped turn out of the history and keeps its partial answer', async () => {
    const store = await enabledStore()
    const { requests } = scripted(
      [delta('Done'), done('c1')],
      [delta('Half an'), { event: 'error', data: { code: 'gateway_unavailable', message: 'x' } }],
      [done('c1')],
    )
    await store.send('One')
    await store.send('Two')
    const failed = store.messages[3] as AnswerMessage
    expect(failed.text).toBe('Half an')
    expect(failed.error).toBe(ADMIN_ASSISTANT_MESSAGES.gateway_unavailable)
    await store.send('Two again')
    expect(requests[2]!.messages.map((m) => m.content)).toEqual(['One', 'Done', 'Two again'])
  })

  it('says the answer broke off when the stream ends without done, and reads a refusal by its code', async () => {
    const store = await enabledStore()
    scripted([delta('Par')], new ApiError(409, 'POST', { code: 'turn_in_progress' }), new ApiError(429, 'POST', null), new ApiError(0, 'POST', null))
    await store.send('a')
    expect((store.messages[1] as AnswerMessage).error).toBe(ADMIN_ASSISTANT_FAILURES.brokenOff)
    await store.send('b')
    expect((store.messages[3] as AnswerMessage).error).toBe(ADMIN_ASSISTANT_MESSAGES.turn_in_progress)
    await store.send('c')
    expect((store.messages[5] as AnswerMessage).error).toBe(ADMIN_ASSISTANT_FAILURES.rateLimited)
    await store.send('d')
    expect((store.messages[7] as AnswerMessage).streaming).toBe(false)
  })

  it('stops a streaming answer through the abort signal', async () => {
    const store = await enabledStore()
    let signal: AbortSignal | undefined
    vi.spyOn(api.adminAssistant, 'chat').mockImplementation((_body, onEvent, s) => {
      signal = s
      onEvent(delta('Partial'))
      return new Promise((_, reject) => s!.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError'))))
    })
    const turn = store.send('Long question')
    expect(store.streaming).toBe(true)
    store.stop()
    await turn
    const answer = store.messages[1] as AnswerMessage
    expect(signal?.aborted).toBe(true)
    expect(answer).toMatchObject({ text: 'Partial', stopped: true, streaming: false, error: null })
  })

  it('goes on-prem only when done says so above an EU ceiling, or residency_not_met; New chat starts again', async () => {
    const store = await enabledStore('Eu')
    scripted([done('c1', { ceiling: 'OnPrem', residency: 'OnPrem' })], [{ event: 'error', data: { code: 'residency_not_met', message: '' } }])
    await store.send('a')
    expect(store.tightened).toBe(true)
    store.newChat()
    expect(store.tightened).toBe(false)
    expect(store.conversationId).toBeNull()
    expect(store.messages).toEqual([])
    await store.send('b')
    expect(store.tightened).toBe(true)
    expect((store.messages[1] as AnswerMessage).error).toBe('This chat touched sensitive content, which needs an on-prem model. None is available.')
  })

  it('is not tightened when the configured ceiling is on-prem already', async () => {
    const store = await enabledStore('OnPrem')
    scripted([done('c1', { ceiling: 'OnPrem', residency: 'OnPrem' })])
    await store.send('a')
    expect(store.tightened).toBe(false)
  })

  it('sends no page context once removed, until the route reaches another object', async () => {
    const store = await enabledStore()
    const { requests } = scripted([done('c1')], [done('c1')], [done('c1')])
    store.setPageContext({ route: '/assistants/a1', entityType: 'assistant', entityId: 'a1' })
    store.dismissContext()
    await store.send('a')
    store.setPageContext({ route: '/assistants/a1', entityType: 'assistant', entityId: 'a1' })
    await store.send('b')
    store.setPageContext({ route: '/collections/k1', entityType: 'collection', entityId: 'k1' })
    await store.send('c')
    expect(requests.map((r) => r.pageContext?.entityId)).toEqual([undefined, undefined, 'k1'])
  })

  it('keeps the routes the conversation was given across turns, without query and hash, until New chat', async () => {
    const store = await enabledStore()
    const read = (routes?: unknown): StreamEvent => ({ event: 'tool_read', data: { callId: '1', tool: 'get_assistant', summary: 'Read', links: [], ...(routes === undefined ? {} : { routes }) } })
    scripted([read(['/assistants/a1?tab=access', '/runs/r1#log']), delta('x'), done('c1')], [read(), read(null), read(['/sources/s1', 7]), done('c1')])
    store.setPageContext({ route: '/collections/k1', entityType: 'collection', entityId: 'k1' })
    await store.send('First')
    expect([...store.routes]).toEqual(['/collections/k1', '/assistants/a1', '/runs/r1'])
    store.dismissContext()
    await expect(store.send('Second')).resolves.toBeUndefined()
    expect([...store.routes]).toEqual(['/collections/k1', '/assistants/a1', '/runs/r1', '/sources/s1'])
    expect((store.messages[3] as AnswerMessage).tools.map((t) => t.routes)).toEqual([[], [], ['/sources/s1']])
    store.newChat()
    expect(store.routes.size).toBe(0)
  })

  it('forgets the conversation at sign-out and on a 401', async () => {
    const store = await enabledStore()
    scripted([{ event: 'tool_read', data: { callId: '1', tool: 't', summary: 's', links: [], routes: ['/runs/r1'] } }, delta('a'), done('c1')], new ApiError(401, 'POST', null))
    await store.send('a')
    expect(store.routes.size).toBe(1)
    store.draft = 'unsent'
    const auth = signedInAs('rag-editor')
    auth.status = 'unauthenticated'
    expect(store.messages).toEqual([])
    expect(store.conversationId).toBeNull()
    expect(store.draft).toBe('')
    expect(store.routes.size).toBe(0)
    expect(store.enabled).toBe(false)

    auth.status = 'authenticated'
    await store.loadCapabilities()
    store.routes.add('/runs/r1')
    await store.send('b')
    expect(store.messages).toEqual([])
    expect(store.conversationId).toBeNull()
    expect(store.routes.size).toBe(0)
  })

  it('keeps only the open state and the width in localStorage, and nothing in sessionStorage', async () => {
    const setItem = vi.spyOn(Storage.prototype, 'setItem')
    const store = await enabledStore()
    scripted([delta('secret answer'), done('c1')])
    store.setOpen(true)
    store.setWidth(9999)
    store.setPageContext({ route: '/runs/r1', entityType: 'run', entityId: 'r1' })
    await store.send('secret question')
    expect(setItem.mock.calls.map(([key]) => key)).toEqual([ASSISTANT_PANEL_STORAGE_KEY, ASSISTANT_PANEL_STORAGE_KEY])
    expect(Object.keys(localStorage)).toEqual([ASSISTANT_PANEL_STORAGE_KEY])
    expect(JSON.parse(localStorage.getItem(ASSISTANT_PANEL_STORAGE_KEY)!)).toEqual({ open: true, width: PANEL_WIDTH.max })
    expect(sessionStorage.length).toBe(0)
  })

  it('docks no wider than leaves the page its room at 1,536 px with the default panel, keeping the stored width', () => {
    expect(SIDE_MENU_WIDTH + PAGE_MIN_WIDTH + PANEL_WIDTH.initial).toBe(1536)
    expect([1000, 1536, 1616, 1696, 1920].map(dockedMaxWidth)).toEqual([360, 440, 520, 600, 600])
    Object.defineProperty(window, 'innerWidth', { value: 1536, configurable: true, writable: true })
    localStorage.setItem(ASSISTANT_PANEL_STORAGE_KEY, JSON.stringify({ open: true, width: 600 }))
    const store = useAdminAssistantStore()
    expect(store.width).toBe(600)
    expect(store.dockedWidth).toBe(440)
    Object.defineProperty(window, 'innerWidth', { value: 1656, configurable: true, writable: true })
    window.dispatchEvent(new Event('resize'))
    expect(store.dockedWidth).toBe(560)
    Object.defineProperty(window, 'innerWidth', { value: 1024, configurable: true, writable: true })
  })

  it('uses the side menu\'s width as the shell sizes it', () => {
    expect(tailwindConfig).toContain(`sidebar: '${SIDE_MENU_WIDTH}px'`)
    expect(appShell).toContain('lg:w-sidebar')
  })

  it('reads the capabilities once per sign-in, also when asked twice at once or while the user is read again', async () => {
    const read = vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: true, model: 'm', ceiling: 'Eu', tools: [] })
    const store = useAdminAssistantStore()
    await Promise.all([store.loadCapabilities(), store.loadCapabilities()])
    const auth = signedInAs('rag-editor')
    auth.status = 'loading'
    auth.status = 'authenticated'
    await store.loadCapabilities()
    expect(read).toHaveBeenCalledTimes(1)
    expect(store.enabled).toBe(true)
    auth.status = 'unauthenticated'
    auth.status = 'authenticated'
    await store.loadCapabilities()
    expect(read).toHaveBeenCalledTimes(2)
  })

  it('reads the open state and the width back, the width kept within 360 to 600 px', () => {
    localStorage.setItem(ASSISTANT_PANEL_STORAGE_KEY, JSON.stringify({ open: true, width: 100 }))
    const store = useAdminAssistantStore()
    expect(store.open).toBe(true)
    expect(store.width).toBe(PANEL_WIDTH.min)
  })
})
