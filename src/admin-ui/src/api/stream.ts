import { ApiError, rejectionOf, unsafeHeaders } from './client'

/** One server-sent event: its type (`message` when the stream names none) and its data parsed as JSON. */
export interface StreamEvent {
  event: string
  data: unknown
}

/**
 * Reads server-sent events (the WHATWG event-stream format) from text that arrives in pieces: lines end in CRLF, LF or
 * CR, a blank line ends an event, `data:` lines join with a newline, a line starting with `:` is a comment, and a field
 * name's value loses one leading space. `id` and `retry` mean nothing here and are skipped. An event whose data is not
 * JSON is dropped.
 */
export class EventStreamParser {
  private buffer = ''
  private type = ''
  private data: string[] = []

  constructor(private readonly emit: (event: StreamEvent) => void) {}

  /** Takes the next piece of text; a CR at its end waits for the next piece, which may start with the LF of the pair. */
  push(text: string): void {
    this.buffer += text
    let start = 0
    for (let i = 0; i < this.buffer.length; i++) {
      const c = this.buffer[i]
      if (c !== '\n' && c !== '\r') continue
      if (c === '\r' && i === this.buffer.length - 1) break
      this.line(this.buffer.slice(start, i))
      if (c === '\r' && this.buffer[i + 1] === '\n') i++
      start = i + 1
    }
    this.buffer = this.buffer.slice(start)
  }

  /** The stream ended: a last CR still ends its line, and an event without its closing blank line is dropped. */
  end(): void {
    if (this.buffer.endsWith('\r')) this.line(this.buffer.slice(0, -1))
    this.buffer = ''
    this.type = ''
    this.data = []
  }

  private line(line: string): void {
    if (line === '') {
      this.dispatch()
      return
    }
    if (line.startsWith(':')) return
    const colon = line.indexOf(':')
    const field = colon < 0 ? line : line.slice(0, colon)
    let value = colon < 0 ? '' : line.slice(colon + 1)
    if (value.startsWith(' ')) value = value.slice(1)
    if (field === 'event') this.type = value
    else if (field === 'data') this.data.push(value)
  }

  private dispatch(): void {
    const type = this.type || 'message'
    const data = this.data
    this.type = ''
    this.data = []
    if (!data.length) return
    let parsed: unknown
    try {
      parsed = JSON.parse(data.join('\n'))
    } catch {
      return
    }
    this.emit({ event: type, data: parsed })
  }
}

const abortError = () => new DOMException('The request was aborted.', 'AbortError')

/**
 * POSTs `body` as JSON and hands each server-sent event of the answer to `onEvent` as it arrives (admin design §18.9).
 * The request carries the XSRF headers as every unsafe call does, and a non-2xx answer goes through `client.ts`'s 401 and
 * 403 handling and throws its ApiError with the problem body. A network failure, before or during the answer, is an
 * ApiError with status 0. Aborting `signal` stops the reading and rejects with an `AbortError`; the closed connection is
 * what tells the server.
 */
export async function postStream(path: string, body: unknown, onEvent: (event: StreamEvent) => void, signal?: AbortSignal): Promise<void> {
  const headers: Record<string, string> = {
    Accept: 'text/event-stream, application/problem+json',
    'Content-Type': 'application/json',
    ...(await unsafeHeaders()),
  }
  if (signal?.aborted) throw abortError()

  let response: Response
  try {
    response = await fetch(path, { method: 'POST', headers, body: JSON.stringify(body), credentials: 'same-origin', signal })
  } catch (error) {
    if (signal?.aborted || (error instanceof DOMException && error.name === 'AbortError')) throw abortError()
    throw new ApiError(0, 'POST', null, 'network')
  }
  if (!response.ok) throw await rejectionOf(response, 'POST', path)
  if (!response.body) throw new ApiError(502, 'POST', null, 'No response body')

  const reader = response.body.getReader()
  const stop = () => void reader.cancel().catch(() => undefined)
  signal?.addEventListener('abort', stop)
  const decoder = new TextDecoder()
  const parser = new EventStreamParser(onEvent)
  try {
    for (;;) {
      let chunk: ReadableStreamReadResult<Uint8Array>
      try {
        chunk = await reader.read()
      } catch (error) {
        if (signal?.aborted || (error instanceof DOMException && error.name === 'AbortError')) throw abortError()
        throw new ApiError(0, 'POST', null, 'network')
      }
      if (signal?.aborted) throw abortError()
      if (chunk.done) break
      parser.push(decoder.decode(chunk.value, { stream: true }))
    }
    parser.push(decoder.decode())
    parser.end()
  } finally {
    signal?.removeEventListener('abort', stop)
  }
}
