import type { ProblemDetails } from './types'

export const XSRF_COOKIE = 'RAG-XSRF-TOKEN'
export const XSRF_HEADER = 'X-XSRF-TOKEN'
/** Set by the admin API when a change is saved but the gateways could not be told at once (Redis unavailable). */
export const PROPAGATION_HEADER = 'Ume-Change-Propagation'

export type HttpMethod = 'GET' | 'POST' | 'PUT' | 'DELETE'
export type QueryValue = string | number | boolean | null | undefined
export type Query = Record<string, QueryValue>

export class ApiError extends Error {
  readonly status: number
  readonly problem: ProblemDetails | null
  readonly method: HttpMethod

  constructor(status: number, method: HttpMethod, problem: ProblemDetails | null, message?: string) {
    super(message ?? problem?.detail ?? problem?.title ?? `HTTP ${status}`)
    this.name = 'ApiError'
    this.status = status
    this.method = method
    this.problem = problem
  }

  get fieldErrors(): Record<string, string[]> {
    return this.problem?.errors ?? {}
  }

  get isNetworkError(): boolean {
    return this.status === 0
  }
}

export function isApiError(error: unknown): error is ApiError {
  return error instanceof ApiError
}

export interface ClientHooks {
  /** Called on any 401 – the session has expired or the user is not signed in. */
  onUnauthorized?: () => void
  /** Called on 403. */
  onForbidden?: (method: HttpMethod, path: string) => void
  /** Called when a change was saved but reaches the gateways only when their cache expires. */
  onChangeDelayed?: () => void
}

let hooks: ClientHooks = {}

export function configureClient(next: ClientHooks): void {
  hooks = { ...hooks, ...next }
}

export function readCookie(name: string): string | null {
  if (typeof document === 'undefined') return null
  const prefix = `${name}=`
  for (const part of document.cookie.split(';')) {
    const trimmed = part.trim()
    if (trimmed.startsWith(prefix)) return decodeURIComponent(trimmed.slice(prefix.length))
  }
  return null
}

export function buildUrl(path: string, query?: Query): string {
  if (!query) return path
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(query)) {
    if (value === undefined || value === null || value === '') continue
    params.append(key, String(value))
  }
  const qs = params.toString()
  return qs ? `${path}${path.includes('?') ? '&' : '?'}${qs}` : path
}

/** The XSRF cookie is set by GET /bff/user. If it is missing (e.g. expired), fetch it once. */
async function getCsrfToken(): Promise<string> {
  let token = readCookie(XSRF_COOKIE)
  if (!token) {
    try {
      const response = await fetch('/bff/user', { credentials: 'same-origin', headers: { Accept: 'application/json' } })
      if (!response.ok) throw new ApiError(response.status, 'GET', null)
    } catch (error) {
      if (isApiError(error)) throw error
      throw new ApiError(0, 'GET', null, 'network')
    }
    token = readCookie(XSRF_COOKIE)
  }
  if (!token) throw new ApiError(400, 'GET', null, 'CSRF cookie missing')
  return token
}

async function parseBody(response: Response, method: HttpMethod): Promise<unknown> {
  if (response.status === 204 || response.status === 205) return undefined
  const contentType = response.headers.get('content-type') ?? ''
  const text = await response.text()
  if (!text) return undefined
  if (contentType.includes('json')) {
    try {
      return JSON.parse(text)
    } catch {
      throw new ApiError(response.ok ? 502 : response.status, method, null, 'Invalid JSON response')
    }
  }
  return text
}

export interface RequestOptions {
  query?: Query
  body?: unknown
  /** A raw body (a file) sent as is, with `headers`; `body` is ignored then. */
  raw?: Blob
  headers?: Record<string, string>
  signal?: AbortSignal
  /** A 401 that is not about the admin session (the setup session, identity design §19): the unauthorized hook is not called. */
  ownSession?: boolean
}

/**
 * The headers of an unsafe request (admin design §2.3): `X-Requested-With` and the XSRF token, the cookie fetched once
 * when it is missing.
 */
export async function unsafeHeaders(): Promise<Record<string, string>> {
  const headers: Record<string, string> = { 'X-Requested-With': 'XMLHttpRequest' }
  const token = await getCsrfToken()
  if (token) headers[XSRF_HEADER] = token
  return headers
}

/**
 * A non-2xx answer as the ApiError its caller reads: the problem body, a 429's Retry-After, and the unauthorized (not for
 * `ownSession`) and forbidden hooks called on the way.
 */
export function rejection(response: Response, method: HttpMethod, path: string, payload: unknown, ownSession = false): ApiError {
  const problem: ProblemDetails | null =
    payload && typeof payload === 'object' ? (payload as ProblemDetails) : null
  // A 429's Retry-After header, in seconds, where retryAfterSeconds (utils/problem.ts) reads it.
  const retryAfter = response.status === 429 ? Number(response.headers.get('Retry-After')) : NaN
  if (problem && problem.retryAfter === undefined && Number.isFinite(retryAfter) && retryAfter > 0) problem.retryAfter = retryAfter
  if (response.status === 401 && !ownSession) hooks.onUnauthorized?.()
  if (response.status === 403) hooks.onForbidden?.(method, path)
  return new ApiError(response.status, method, problem)
}

/** `rejection` for a response whose body has not been read; a body that is not valid JSON leaves the problem empty. */
export async function rejectionOf(response: Response, method: HttpMethod, path: string): Promise<ApiError> {
  let payload: unknown
  try {
    payload = await parseBody(response, method)
  } catch {
    payload = undefined
  }
  return rejection(response, method, path, payload)
}

export async function request<T>(method: HttpMethod, path: string, options: RequestOptions = {}): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json, application/problem+json' }
  if (method !== 'GET') Object.assign(headers, await unsafeHeaders())
  let body: BodyInit | undefined
  if (options.raw !== undefined) {
    Object.assign(headers, { 'Content-Type': options.raw.type || 'application/octet-stream' }, options.headers)
    body = options.raw
  } else if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json'
    body = JSON.stringify(options.body)
  }

  let response: Response
  try {
    response = await fetch(buildUrl(path, options.query), {
      method,
      headers,
      body,
      credentials: 'same-origin',
      signal: options.signal,
    })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError(0, method, null, 'network')
  }

  const payload = await parseBody(response, method)

  if (!response.ok) throw rejection(response, method, path, payload, options.ownSession)

  if (response.headers.get(PROPAGATION_HEADER) === 'delayed') hooks.onChangeDelayed?.()
  return payload as T
}

export const http = {
  get: <T>(path: string, query?: Query, signal?: AbortSignal) => request<T>('GET', path, { query, signal }),
  post: <T>(path: string, body?: unknown) => request<T>('POST', path, { body }),
  put: <T>(path: string, body?: unknown) => request<T>('PUT', path, { body }),
  del: <T = void>(path: string) => request<T>('DELETE', path),
}

/**
 * POST /bff/logout. The BFF may answer with a redirect to the identity provider's end-session
 * endpoint; the caller navigates to the URL returned in the JSON response.
 */
export async function postLogout(): Promise<string> {
  const token = await getCsrfToken()
  const headers: Record<string, string> = {
    Accept: 'application/json',
    'X-Requested-With': 'XMLHttpRequest',
  }
  if (token) headers[XSRF_HEADER] = token
  let response: Response
  try {
    response = await fetch('/bff/logout', {
      method: 'POST',
      headers,
      credentials: 'same-origin',
      redirect: 'manual',
    })
  } catch {
    throw new ApiError(0, 'POST', null, 'network')
  }
  const payload = await parseBody(response, 'POST')
  if (!response.ok) throw new ApiError(response.status, 'POST', payload && typeof payload === 'object' ? payload as ProblemDetails : null)
  if (payload && typeof payload === 'object' && 'redirectUrl' in payload && typeof payload.redirectUrl === 'string') return payload.redirectUrl
  throw new ApiError(502, 'POST', null, 'Invalid logout response')
}
