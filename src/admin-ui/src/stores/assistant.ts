import { computed, ref, watch } from 'vue'
import { defineStore } from 'pinia'
import { api } from '@/api'
import { isApiError } from '@/api/client'
import type { StreamEvent } from '@/api/stream'
import type {
  AdminAssistantActionResult,
  AdminAssistantCapabilities,
  AdminAssistantChatMessage,
  AdminAssistantChatRequest,
  AdminAssistantConfirmationEvent,
  AdminAssistantDecision,
  AdminAssistantDoneEvent,
  AdminAssistantErrorEvent,
  AdminAssistantPageContext,
  AdminAssistantStatusEvent,
  AdminAssistantToolReadEvent,
} from '@/api/types'
import { linkPath } from '@/components/assistant/markdown'
import { pageObjectChanged } from '@/composables/useAssistantContext'
import { ADMIN_ASSISTANT_ACTION_MESSAGES, ADMIN_ASSISTANT_FAILURES, ADMIN_ASSISTANT_MESSAGES, ERROR_MESSAGES } from '@/utils/messages'
import { problemMessage } from '@/utils/problem'
import { useAuthStore } from './auth'

/** The panel's open state and width, the only things of the assistant kept in the browser (admin design §18.9). */
export const ASSISTANT_PANEL_STORAGE_KEY = 'ume-assistant-panel'
export const PANEL_WIDTH = { min: 360, max: 600, initial: 440 } as const
/**
 * From this viewport width (Tailwind's `2xl`) the panel is docked beside <main>; below it, a drawer over the page. Not
 * from 1,280 px: pages built on `md:` breakpoints were squeezed beside a docked panel (user, 2026-12-01).
 */
export const DOCKED_MIN_WIDTH = 1536
export const DOCKED_QUERY = `(min-width: ${DOCKED_MIN_WIDTH}px)`
/** The side menu's width where the panel docks: the shell's `lg:w-sidebar` (`spacing.sidebar` in tailwind.config.cjs). */
export const SIDE_MENU_WIDTH = 248
/**
 * The least room the page column (beside the side menu and the docked panel) keeps: what it has at the narrowest docked
 * window with the default panel. A wider panel only comes from a wider window.
 */
export const PAGE_MIN_WIDTH = DOCKED_MIN_WIDTH - SIDE_MENU_WIDTH - PANEL_WIDTH.initial

/** The widest the docked panel may be in a window `viewport` px wide: 360 to 600 px, and never past the page's room. */
export function dockedMaxWidth(viewport: number): number {
  return Math.max(PANEL_WIDTH.min, Math.min(PANEL_WIDTH.max, viewport - SIDE_MENU_WIDTH - PAGE_MIN_WIDTH))
}
/** The request's limits (admin design §18.2). */
export const MAX_MESSAGES = 40
export const MAX_QUESTION_LENGTH = 4000
export const MAX_ANSWER_LENGTH = 16000
/** How long a proposal can be confirmed (admin design §18.11): a card never waits longer than this after it arrived. */
export const PROPOSAL_LIFETIME_MS = 5 * 60 * 1000

/**
 * A proposal card's state (admin design §18.13): waiting for the user; a decision on its way; or what the server last
 * said (applied, rejected, changed by someone else, gone, refused), or what the card knows without asking (expired, or
 * replaced by a newer proposal in the conversation). Only `waiting` takes a decision.
 */
export type ProposalState = 'waiting' | 'applying' | 'rejecting' | 'applied' | 'rejected' | 'expired' | 'replaced' | 'changed' | 'gone' | 'refused'

/** A proposal card: the event as the server sent it, and the action's state; in memory only. */
export interface Proposal {
  card: AdminAssistantConfirmationEvent
  /** When the card turns *Expired* (ms since the epoch): `expiresAt`, and never later than the lifetime after it arrived. */
  deadline: number
  state: ProposalState
  /** What an applied change changed, as the server answered. */
  result: AdminAssistantActionResult | null
  /** The sentence of a refusal, or of a choice that did not reach the server (the card then waits again). */
  message: string | null
}

export interface UserMessage {
  id: number
  role: 'user'
  text: string
}

/** An answer as it streams: its text, the activity line, the tools it ran, and how it ended. */
export interface AnswerMessage {
  id: number
  role: 'assistant'
  /** The question it answers, to ask again after an error. */
  question: string
  text: string
  activity: string | null
  tools: AdminAssistantToolReadEvent[]
  done: AdminAssistantDoneEvent | null
  error: string | null
  stopped: boolean
  streaming: boolean
  /** The change the turn proposed (`confirmation_required`), shown as a card where the turn ended. */
  proposal?: Proposal
}

export type PanelMessage = UserMessage | AnswerMessage

interface PanelPrefs {
  open: boolean
  width: number
}

const clampWidth = (width: number) => Math.round(Math.min(PANEL_WIDTH.max, Math.max(PANEL_WIDTH.min, width)))

function readPrefs(): PanelPrefs {
  try {
    const stored = JSON.parse(window.localStorage.getItem(ASSISTANT_PANEL_STORAGE_KEY) ?? 'null') as Partial<PanelPrefs> | null
    return {
      open: stored?.open === true,
      width: typeof stored?.width === 'number' && Number.isFinite(stored.width) ? clampWidth(stored.width) : PANEL_WIDTH.initial,
    }
  } catch {
    return { open: false, width: PANEL_WIDTH.initial }
  }
}

/** What identifies the page context: another object (or, without one, another page) brings a dismissed context back. */
function contextKey(context: AdminAssistantPageContext): string {
  return context.entityType ? `${context.entityType}:${context.entityId ?? ''}` : context.route
}

/** The sentence for a failed turn: the problem's code where the assistant has one, else by status. */
export function assistantErrorMessage(error: unknown, hadConversation: boolean): string {
  if (!isApiError(error)) return ADMIN_ASSISTANT_FAILURES.unknown
  const code = error.problem?.code
  if (typeof code === 'string' && ADMIN_ASSISTANT_MESSAGES[code]) return ADMIN_ASSISTANT_MESSAGES[code]
  if (error.status === 429) return ADMIN_ASSISTANT_FAILURES.rateLimited
  if (error.status === 404 && hadConversation) return ADMIN_ASSISTANT_FAILURES.conversationGone
  return problemMessage(error)
}

const isAbort = (error: unknown) => error instanceof DOMException && error.name === 'AbortError'

const stringOf = (value: unknown): string | null => (typeof value === 'string' ? value : null)

/** The event's fields as the card shows them, or null when it lacks one the card needs. Nothing else of it is kept. */
function cardOf(data: Record<string, unknown>): AdminAssistantConfirmationEvent | null {
  const target = data.target && typeof data.target === 'object' ? (data.target as Record<string, unknown>) : null
  const actionId = stringOf(data.actionId)
  const title = stringOf(data.title)
  const name = stringOf(target?.name)
  const route = stringOf(target?.route)
  const expiresAt = stringOf(data.expiresAt)
  if (!actionId || !title || name === null || route === null || !expiresAt) return null
  const changes = Array.isArray(data.changes) ? data.changes : []
  return {
    actionId,
    tool: stringOf(data.tool) ?? '',
    title,
    target: { name, route },
    changes: changes.flatMap((c: unknown) => {
      const change = c && typeof c === 'object' ? (c as Record<string, unknown>) : null
      const label = stringOf(change?.label)
      return label === null ? [] : [{ label, before: stringOf(change?.before), after: stringOf(change?.after) }]
    }),
    warnings: Array.isArray(data.warnings) ? data.warnings.filter((w): w is string => typeof w === 'string') : [],
    expiresAt,
  }
}

/**
 * What a refused decision leaves on the card (admin design §18.11): a change since the preview is *Changed by someone
 * else*; an action that is gone (expired on the server, replaced, used, not this session's) cannot be applied; the
 * route's 403, writes switched off and a validation refusal are refusals with their sentence. A choice that did not
 * reach the server or found it busy (no answer, 429, 5xx) leaves the card waiting with the sentence, to try again.
 */
function refusalOf(error: unknown): Pick<Proposal, 'state' | 'message'> {
  if (!isApiError(error) || error.status === 0 || error.status === 429 || error.status >= 500) return { state: 'waiting', message: problemMessage(error) }
  const code = error.problem?.code
  if (code === 'concurrent_change') return { state: 'changed', message: null }
  if (error.status === 404) return { state: 'gone', message: ERROR_MESSAGES.action_gone ?? null }
  if (error.status === 403) return { state: 'refused', message: ADMIN_ASSISTANT_ACTION_MESSAGES.forbidden }
  return { state: 'refused', message: problemMessage(error) }
}

/**
 * The admin assistant's panel (admin design §18.9): whether the assistant is on, the panel's open state and width, and
 * the conversation. The messages, the proposal cards and their actions' states, the conversation's id, the routes it was
 * given and the page context live in memory only; they are gone on a reload, at sign-out and on a 401. Each request
 * holds the text of the finished turns and the new question (§18.2): exactly one message until the server has named the
 * conversation in `done`, at most 40 after.
 */
export const useAdminAssistantStore = defineStore('adminAssistant', () => {
  const auth = useAuthStore()
  const prefs = readPrefs()

  const capabilities = ref<AdminAssistantCapabilities | null>(null)
  const open = ref(prefs.open)
  /** The width the user chose (stored); the panel is docked at `dockedWidth`, which the window may limit. */
  const width = ref(prefs.width)
  const viewport = ref(typeof window !== 'undefined' ? window.innerWidth : DOCKED_MIN_WIDTH)
  if (typeof window !== 'undefined') window.addEventListener('resize', () => (viewport.value = window.innerWidth))
  const maxWidth = computed(() => dockedMaxWidth(viewport.value))
  const dockedWidth = computed(() => Math.min(width.value, maxWidth.value))
  const messages = ref<PanelMessage[]>([])
  const conversationId = ref<string | null>(null)
  /**
   * The paths the conversation was given, without query and hash, for the answer's link guard (§18.9): every route of
   * its tool results (`tool_read.routes`) and the route of each page context sent.
   */
  const routes = ref(new Set<string>())
  /** The conversation went on-prem only (§18.7) while the configured ceiling is not. */
  const tightened = ref(false)
  /** The question being written, so it survives the panel moving between docked and the drawer. */
  const draft = ref('')
  const pageContext = ref<AdminAssistantPageContext | null>(null)
  const dismissedContext = ref<string | null>(null)
  /** Set when the user opens the panel, so the panel moves focus to its input once it has rendered. */
  const focusPending = ref(false)
  /** The user's departments by code, named for the Scope sentence once it is first opened; null until then. */
  const departmentNames = ref<Record<string, string> | null>(null)

  let controller: AbortController | null = null
  /** Each waiting card's expiry timer, by action id. */
  const expiries = new Map<string, ReturnType<typeof setTimeout>>()
  let capabilitiesRead: Promise<void> | null = null
  let departmentsRead: Promise<void> | null = null
  let nextId = 1

  const enabled = computed(() => capabilities.value?.enabled === true)
  /** Writes are on (§18.11): the assistant can propose changes, and the Scope line says so. */
  const writes = computed(() => capabilities.value?.writes === true)
  const streaming = computed(() => messages.value.some((m) => m.role === 'assistant' && m.streaming))
  /** The page context the next question is sent with: none once the user has removed it for this object. */
  const activeContext = computed(() =>
    pageContext.value && contextKey(pageContext.value) !== dismissedContext.value ? pageContext.value : null,
  )

  function savePrefs(): void {
    try {
      window.localStorage.setItem(ASSISTANT_PANEL_STORAGE_KEY, JSON.stringify({ open: open.value, width: width.value }))
    } catch {
      // Storage may be unavailable; the choice then lasts for the page.
    }
  }

  /** Reads whether the assistant is on, once per sign-in. Any failure (404, 403, the network) means off, without a word. */
  function loadCapabilities(): Promise<void> {
    capabilitiesRead ??= api.adminAssistant.capabilities().then(
      (c) => {
        capabilities.value = c?.enabled === true ? c : { enabled: false }
      },
      () => {
        capabilities.value = { enabled: false }
      },
    )
    return capabilitiesRead
  }

  /**
   * Reads whether the assistant is on again: after a platform admin saved its settings, so the top-bar button appears or
   * goes without a reload (admin design §18.9).
   */
  function reloadCapabilities(): Promise<void> {
    capabilitiesRead = null
    return loadCapabilities()
  }

  /** Names the user's departments, once per sign-in; on a failure the Scope sentence keeps their codes. */
  function loadDepartmentNames(): Promise<void> {
    departmentsRead ??= api.organisation.departments().then(
      (departments) => {
        departmentNames.value = Object.fromEntries(departments.map((d) => [d.costCenterCode, d.name]))
      },
      () => undefined,
    )
    return departmentsRead
  }

  /** `persist` false: a change the user did not ask for (the drawer not reopening on a phone's page load). */
  function setOpen(value: boolean, persist = true): void {
    open.value = value
    focusPending.value = value && persist
    if (persist) savePrefs()
  }

  /** `persist` false while a drag is under way; its end saves the width. */
  function setWidth(value: number, persist = true): void {
    width.value = clampWidth(value)
    if (persist) savePrefs()
  }

  function setPageContext(context: AdminAssistantPageContext | null): void {
    if (!context || !pageContext.value || contextKey(context) !== contextKey(pageContext.value)) dismissedContext.value = null
    pageContext.value = context
  }

  function dismissContext(): void {
    if (pageContext.value) dismissedContext.value = contextKey(pageContext.value)
  }

  function clearExpiry(actionId: string): void {
    clearTimeout(expiries.get(actionId))
    expiries.delete(actionId)
  }

  function proposals(): Proposal[] {
    return messages.value.flatMap((m) => (m.role === 'assistant' && m.proposal ? [m.proposal] : []))
  }

  /** A waiting card past its deadline turns *Expired* here, without a call: the server refuses it by then. */
  function expire(actionId: string): void {
    clearExpiry(actionId)
    const proposal = proposals().find((p) => p.card.actionId === actionId)
    if (proposal?.state === 'waiting') {
      proposal.state = 'expired'
      proposal.message = null
    }
  }

  /**
   * A new card: the conversation's waiting cards turn *Replaced* (the server keeps one unconsumed action per
   * conversation), its target becomes a route the conversation was given (§18.11), and it expires by itself.
   */
  function propose(answer: AnswerMessage, card: AdminAssistantConfirmationEvent): void {
    for (const earlier of proposals()) {
      if (earlier.state !== 'waiting') continue
      earlier.state = 'replaced'
      earlier.message = null
      clearExpiry(earlier.card.actionId)
    }
    const arrived = Date.now()
    const expires = Date.parse(card.expiresAt)
    const deadline = Math.min(Number.isNaN(expires) ? Infinity : expires, arrived + PROPOSAL_LIFETIME_MS)
    answer.proposal = { card, deadline, state: 'waiting', result: null, message: null }
    routes.value.add(linkPath(card.target.route))
    expiries.set(card.actionId, setTimeout(() => expire(card.actionId), Math.max(0, deadline - arrived)))
  }

  /**
   * The user's click on a card (admin design §18.11): sends the action's id and the decision, once, and only while the
   * card waits and has not expired; a click on a card in any other state sends nothing. The card then shows what the
   * server said. After *Applied*, the page behind reloads when it shows the object changed.
   */
  async function decide(actionId: string, decision: AdminAssistantDecision): Promise<void> {
    const proposal = proposals().find((p) => p.card.actionId === actionId)
    if (proposal?.state !== 'waiting') return
    if (Date.now() >= proposal.deadline) {
      expire(actionId)
      return
    }
    proposal.state = decision === 'apply' ? 'applying' : 'rejecting'
    proposal.message = null
    try {
      const result = await api.adminAssistant.decide(actionId, decision)
      clearExpiry(actionId)
      if (decision === 'reject') {
        proposal.state = 'rejected'
        return
      }
      proposal.state = 'applied'
      proposal.result = result ?? null
      if (result?.route) routes.value.add(linkPath(result.route))
      if (result?.target?.id) pageObjectChanged(result.target.id)
    } catch (error) {
      const refusal = refusalOf(error)
      Object.assign(proposal, refusal)
      if (refusal.state === 'waiting') {
        // Not sent, or not taken: the card waits again until its deadline, which may have passed meanwhile.
        if (Date.now() >= proposal.deadline) expire(actionId)
        return
      }
      clearExpiry(actionId)
      if (isApiError(error) && error.problem?.code === 'admin_assistant_writes_off') void reloadCapabilities()
    }
  }

  /** The text of the turns that ended with `done`, oldest first; a stopped or failed turn is not part of the history. */
  function history(): AdminAssistantChatMessage[] {
    return messages.value.flatMap((m) =>
      m.role === 'assistant' && m.done && !m.error
        ? [{ role: 'user' as const, content: m.question }, { role: 'assistant' as const, content: m.text.slice(0, MAX_ANSWER_LENGTH) }]
        : [],
    )
  }

  function onEvent(answer: AnswerMessage, { event, data }: StreamEvent): void {
    if (!data || typeof data !== 'object') return
    switch (event) {
      case 'status': {
        const { description } = data as AdminAssistantStatusEvent
        if (typeof description === 'string') answer.activity = description || null
        break
      }
      case 'tool_read': {
        const read = data as AdminAssistantToolReadEvent
        const given = Array.isArray(read.routes) ? read.routes.filter((r): r is string => typeof r === 'string') : []
        for (const route of given) routes.value.add(linkPath(route))
        answer.tools.push({ ...read, links: Array.isArray(read.links) ? read.links : [], routes: given })
        break
      }
      case 'confirmation_required': {
        const card = cardOf(data as Record<string, unknown>)
        if (card) propose(answer, card)
        break
      }
      case 'delta': {
        const { text } = data as { text?: unknown }
        if (typeof text === 'string') answer.text += text
        break
      }
      case 'done': {
        const done = data as AdminAssistantDoneEvent
        answer.done = done
        if (typeof done.conversationId === 'string' && done.conversationId) conversationId.value = done.conversationId
        if (done.ceiling === 'OnPrem' && capabilities.value?.ceiling !== 'OnPrem') tightened.value = true
        break
      }
      case 'error': {
        const { code } = data as AdminAssistantErrorEvent
        answer.error = (typeof code === 'string' && ADMIN_ASSISTANT_MESSAGES[code]) || ADMIN_ASSISTANT_FAILURES.unknown
        if (code === 'residency_not_met' && capabilities.value?.ceiling !== 'OnPrem') tightened.value = true
        break
      }
    }
  }

  /** Asks `text` (at most 4,000 characters) with the page context, unless an answer is still streaming. */
  async function send(text: string): Promise<void> {
    const question = text.trim().slice(0, MAX_QUESTION_LENGTH)
    if (!question || streaming.value || !enabled.value) return
    const context = activeContext.value
    const id = conversationId.value
    const request: AdminAssistantChatRequest = {
      ...(id ? { conversationId: id } : {}),
      messages: [...(id ? history() : []), { role: 'user' as const, content: question }].slice(-MAX_MESSAGES),
      ...(context ? { pageContext: { ...context } } : {}),
    }
    messages.value.push(
      { id: nextId++, role: 'user', text: question },
      { id: nextId++, role: 'assistant', question, text: '', activity: null, tools: [], done: null, error: null, stopped: false, streaming: true },
    )
    const answer = messages.value[messages.value.length - 1] as AnswerMessage
    if (context) routes.value.add(linkPath(context.route))
    const mine = new AbortController()
    controller = mine
    try {
      await api.adminAssistant.chat(request, (e) => onEvent(answer, e), mine.signal)
      if (!answer.done && !answer.error) answer.error = ADMIN_ASSISTANT_FAILURES.brokenOff
    } catch (error) {
      if (isAbort(error)) {
        if (!answer.done) answer.stopped = true
      } else if (isApiError(error) && error.status === 401) {
        reset()
      } else {
        answer.error = assistantErrorMessage(error, !!id)
      }
    } finally {
      answer.streaming = false
      answer.activity = null
      if (controller === mine) controller = null
    }
  }

  /** Stops the answer that is streaming; closing the connection cancels the turn on the server. */
  function stop(): void {
    controller?.abort()
  }

  /** A conversation from the start, at the configured ceiling and with the page context back. */
  function newChat(): void {
    stop()
    for (const handle of expiries.values()) clearTimeout(handle)
    expiries.clear()
    messages.value = []
    routes.value = new Set()
    conversationId.value = null
    tightened.value = false
    dismissedContext.value = null
  }

  /** Everything of the signed-in user: at sign-out and on a 401. The open state and the width stay. */
  function reset(): void {
    newChat()
    draft.value = ''
    capabilities.value = null
    capabilitiesRead = null
    departmentNames.value = null
    departmentsRead = null
    focusPending.value = false
  }

  // Signed out (sign-out, a 401, a failed user read); not while the user document is merely being read again.
  watch(() => auth.status, (status) => {
    if (status === 'unauthenticated' || status === 'error') reset()
  }, { flush: 'sync' })

  return {
    capabilities,
    enabled,
    writes,
    open,
    width,
    maxWidth,
    dockedWidth,
    messages,
    conversationId,
    routes,
    tightened,
    draft,
    pageContext,
    activeContext,
    focusPending,
    departmentNames,
    streaming,
    loadCapabilities,
    reloadCapabilities,
    loadDepartmentNames,
    setOpen,
    setWidth,
    setPageContext,
    dismissContext,
    send,
    decide,
    stop,
    newChat,
    reset,
  }
})
