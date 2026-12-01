import { afterEach, describe, expect, it, vi } from 'vitest'
import { ApiError, configureClient } from './client'
import { EventStreamParser, postStream, type StreamEvent } from './stream'

afterEach(() => {
  vi.unstubAllGlobals()
  configureClient({ onUnauthorized: undefined, onForbidden: undefined })
  document.cookie = 'RAG-XSRF-TOKEN=; Max-Age=0; path=/'
})

/** A 200 event stream that delivers `chunks` one by one and then ends. */
function streamOf(chunks: Uint8Array[]): Response {
  return new Response(new ReadableStream<Uint8Array>({
    start(controller) {
      for (const chunk of chunks) controller.enqueue(chunk)
      controller.close()
    },
  }), { headers: { 'Content-Type': 'text/event-stream' } })
}

// Multi-byte characters (ä, –, an emoji outside the BMP), CRLF and CR line ends, a comment, a two-line data field and an
// event without a type: every way an event can be split.
const wire =
  ': keep-alive\r\n' +
  'event: status\r\ndata: {"step":"1","description":"Checking knowledge bases…","done":false}\r\n\r\n' +
  'event: delta\ndata: {"text":"Källa – 😀 "}\n\n' +
  'event: delta\rdata: {"text":\rdata: "| a | b |"}\r\r' +
  'data: {"text":"no type"}\n\n' +
  'event: done\ndata: {"conversationId":"c1"}\n\n'
const expected: StreamEvent[] = [
  { event: 'status', data: { step: '1', description: 'Checking knowledge bases…', done: false } },
  { event: 'delta', data: { text: 'Källa – 😀 ' } },
  { event: 'delta', data: { text: '| a | b |' } },
  { event: 'message', data: { text: 'no type' } },
  { event: 'done', data: { conversationId: 'c1' } },
]

async function read(chunks: Uint8Array[]): Promise<StreamEvent[]> {
  const events: StreamEvent[] = []
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(streamOf(chunks)))
  await postStream('/api/admin-assistant/chat', {}, (e) => events.push(e))
  return events
}

describe('postStream (admin design §18.9)', () => {
  it('reads the same events whatever byte the stream is split at', async () => {
    document.cookie = 'RAG-XSRF-TOKEN=token; path=/'
    const bytes = new TextEncoder().encode(wire)
    expect(await read([bytes])).toEqual(expected)
    for (let at = 1; at < bytes.length; at++) {
      expect(await read([bytes.slice(0, at), bytes.slice(at)]), `split at byte ${at}`).toEqual(expected)
    }
    expect(await read([...bytes].map((b) => Uint8Array.of(b))), 'one byte at a time').toEqual(expected)
  })

  it('sends the question as JSON with the anti-forgery headers, as every unsafe call', async () => {
    document.cookie = 'RAG-XSRF-TOKEN=test-token; path=/'
    const fetch = vi.fn().mockResolvedValue(streamOf([]))
    vi.stubGlobal('fetch', fetch)
    await postStream('/api/admin-assistant/chat', { messages: [{ role: 'user', content: 'Hej' }] }, () => undefined)
    expect(fetch).toHaveBeenCalledWith('/api/admin-assistant/chat', expect.objectContaining({
      method: 'POST',
      credentials: 'same-origin',
      body: '{"messages":[{"role":"user","content":"Hej"}]}',
      headers: expect.objectContaining({ 'X-XSRF-TOKEN': 'test-token', 'X-Requested-With': 'XMLHttpRequest', 'Content-Type': 'application/json' }),
    }))
  })

  it('drops an event left without its closing blank line when the stream ends, and one that is not JSON', async () => {
    document.cookie = 'RAG-XSRF-TOKEN=token; path=/'
    const events = await read([new TextEncoder().encode('event: delta\ndata: not json\n\nevent: delta\ndata: {"text":"a"}\n\nevent: done\ndata: {}')])
    expect(events).toEqual([{ event: 'delta', data: { text: 'a' } }])
  })

  it('stops reading and rejects with an AbortError when aborted mid-stream', async () => {
    document.cookie = 'RAG-XSRF-TOKEN=token; path=/'
    // A stream that sends one event and then stays open, as a turn still working.
    const body = new ReadableStream<Uint8Array>({
      start(controller) {
        controller.enqueue(new TextEncoder().encode('event: delta\ndata: {"text":"Hal"}\n\n'))
      },
    })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(body)))
    const abort = new AbortController()
    const events: StreamEvent[] = []
    const done = postStream('/api/admin-assistant/chat', {}, (e) => {
      events.push(e)
      abort.abort()
    }, abort.signal)
    await expect(done).rejects.toMatchObject({ name: 'AbortError' })
    expect(events).toHaveLength(1)
  })

  it('calls the unauthorized hook on a 401 and the forbidden hook on a 403, as client.ts does', async () => {
    document.cookie = 'RAG-XSRF-TOKEN=token; path=/'
    const onUnauthorized = vi.fn()
    const onForbidden = vi.fn()
    configureClient({ onUnauthorized, onForbidden })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('', { status: 401 })))
    await expect(postStream('/api/admin-assistant/chat', {}, () => undefined)).rejects.toMatchObject({ status: 401 })
    expect(onUnauthorized).toHaveBeenCalledTimes(1)
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('', { status: 403 })))
    await expect(postStream('/api/admin-assistant/chat', {}, () => undefined)).rejects.toMatchObject({ status: 403 })
    expect(onForbidden).toHaveBeenCalledWith('POST', '/api/admin-assistant/chat')
  })

  it('throws the problem body of a refusal, so the caller can read its code', async () => {
    document.cookie = 'RAG-XSRF-TOKEN=token; path=/'
    const problem = (code: string, status: number, headers: Record<string, string> = {}) =>
      new Response(JSON.stringify({ status, code }), { status, headers: { 'Content-Type': 'application/problem+json', ...headers } })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(problem('turn_in_progress', 409)))
    const error = await postStream('/api/admin-assistant/chat', {}, () => undefined).catch((e: unknown) => e)
    expect(error).toBeInstanceOf(ApiError)
    expect(error).toMatchObject({ status: 409, problem: { code: 'turn_in_progress' } })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(problem('rate_limited', 429, { 'Retry-After': '30' })))
    await expect(postStream('/api/admin-assistant/chat', {}, () => undefined)).rejects.toMatchObject({ status: 429, problem: { retryAfter: 30 } })
  })

  it('reports a network failure as status 0, before the answer and during it', async () => {
    document.cookie = 'RAG-XSRF-TOKEN=token; path=/'
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')))
    await expect(postStream('/api/admin-assistant/chat', {}, () => undefined)).rejects.toMatchObject({ status: 0 })
    const broken = new ReadableStream<Uint8Array>({
      start(controller) {
        controller.enqueue(new TextEncoder().encode('event: delta\ndata: {"text":"a"}\n\n'))
        controller.error(new TypeError('network error'))
      },
    })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(broken)))
    await expect(postStream('/api/admin-assistant/chat', {}, () => undefined)).rejects.toMatchObject({ status: 0 })
  })
})

describe('EventStreamParser', () => {
  it('waits for the LF after a CR that ends a piece, so CRLF split there is one line end', () => {
    const events: StreamEvent[] = []
    const parser = new EventStreamParser((e) => events.push(e))
    parser.push('data: {"a":1}\r')
    parser.push('\n\r')
    parser.push('\n')
    expect(events).toEqual([{ event: 'message', data: { a: 1 } }])
  })
})
