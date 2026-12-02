<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import type { Role } from '@/api/types'
import AppIcon from '@/components/ui/AppIcon.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { useAssistantContext } from '@/composables/useAssistantContext'
import { MAX_QUESTION_LENGTH, PANEL_WIDTH, useAdminAssistantStore } from '@/stores/assistant'
import { useAuthStore } from '@/stores/auth'
import { formatNumber } from '@/utils/format'
import { ADMIN_ASSISTANT, ADMIN_ASSISTANT_CARD, ROLE_LABEL } from '@/utils/labels'
import AssistantMessage from './AssistantMessage.vue'
import AssistantStarterPrompts from './AssistantStarterPrompts.vue'

/**
 * The admin assistant's panel (admin design §18.9): the header (*Assistant*, *Scope*, *New chat*, *Close*), the Scope
 * line *Scope* discloses, the tightened line, the transcript (the starter prompts while it is empty) and the composer
 * pinned at the bottom with the page context above it. Docked (≥ 1,536 px) it is the shell's right-hand rail, resizable
 * from its left edge; as a drawer (ModalDialog, `titleId` names it) its targets are 44 px. Escape hides an open Scope
 * line first, then closes the panel either way, and focus goes back to the top bar's button. The conversation and the
 * draft are the store's, so closing and reopening the panel, or its moving between the two, loses neither. A finished
 * answer is announced once in a polite log, as the test panel does, and a turn that ends with a proposal card announces
 * the card instead (§18.13); the transcript itself is not a live region. A card never takes focus: it stays in the
 * input, and Enter there only ever sends a question.
 */
const props = withDefaults(defineProps<{ docked?: boolean; titleId?: string }>(), { docked: false, titleId: undefined })

const store = useAdminAssistantStore()
const auth = useAuthStore()
const { label: contextLabel } = useAssistantContext()

const touch = computed(() => !props.docked)
const root = ref<HTMLElement | null>(null)
const scroller = ref<HTMLElement | null>(null)
const input = ref<HTMLTextAreaElement | null>(null)

// ---------- Scope ----------
const scopeOpen = ref(false)
/** The user's departments by name once read (on the first opening), by code until then or when the read fails. */
const scopeText = computed(() => ADMIN_ASSISTANT.scopeText(
  auth.user?.name ?? auth.user?.email ?? '',
  auth.roles.map((r) => ROLE_LABEL[r as Role]).filter(Boolean).map((r) => r.toLowerCase()),
  auth.departmentCodes.map((code) => store.departmentNames?.[code] ?? code),
  store.writes,
))

/** A disclosure: the sentence shows as a line under the header, pushing the transcript down; a second click hides it. */
function toggleScope(): void {
  scopeOpen.value = !scopeOpen.value
  if (scopeOpen.value) void store.loadDepartmentNames()
}

// ---------- Header actions ----------
function close(): void {
  store.setOpen(false)
  // Docked, focus goes back to the top bar's button; the drawer returns it to its opener itself.
  if (props.docked) void nextTick(() => document.getElementById('assistant-button')?.focus())
}

function newChat(): void {
  store.newChat()
  void nextTick(() => input.value?.focus())
}

// ---------- Transcript ----------
let pinned = true
function onScroll(): void {
  const el = scroller.value
  if (el) pinned = el.scrollHeight - el.scrollTop - el.clientHeight < 32
}
watch(() => store.messages, () => {
  const el = scroller.value
  if (el && pinned) el.scrollTop = el.scrollHeight
}, { deep: true, flush: 'post' })

const announcements = ref<string[]>([])
watch(() => store.streaming, (now, before) => {
  const last = store.messages[store.messages.length - 1]
  if (!before || now || last?.role !== 'assistant') return
  const announcement = last.proposal?.state === 'waiting'
    ? ADMIN_ASSISTANT_CARD.announced(last.proposal.card.title)
    : last.done && !last.error ? ADMIN_ASSISTANT.answerReady : null
  if (announcement) announcements.value = [...announcements.value, announcement]
})

function ask(question: string): void {
  pinned = true
  void store.send(question)
}

// ---------- Composer ----------
const left = computed(() => MAX_QUESTION_LENGTH - store.draft.length)

function grow(): void {
  const el = input.value
  if (!el) return
  el.style.height = 'auto'
  el.style.height = `${Math.min(el.scrollHeight, 192)}px`
}
watch(() => store.draft, () => void nextTick(grow))

function submit(): void {
  if (store.streaming || !store.draft.trim()) return
  const question = store.draft
  store.draft = ''
  ask(question)
}

/** Enter sends and Shift+Enter starts a new line; Enter that ends an IME composition does neither. */
function onEnter(event: KeyboardEvent): void {
  if (event.shiftKey || event.isComposing || event.keyCode === 229) return
  event.preventDefault()
  submit()
}

// ---------- Resizing (docked) ----------
let drag: { x: number; width: number } | null = null

function onPointerDown(event: PointerEvent): void {
  if (event.button !== 0) return
  drag = { x: event.clientX, width: store.dockedWidth }
  ;(event.currentTarget as HTMLElement).setPointerCapture?.(event.pointerId)
  event.preventDefault()
}
function onPointerMove(event: PointerEvent): void {
  // The handle is on the panel's left edge: moving it left makes the panel wider, up to what the window allows.
  if (drag) store.setWidth(Math.min(store.maxWidth, drag.width + drag.x - event.clientX), false)
}
function onPointerUp(): void {
  if (!drag) return
  drag = null
  store.setWidth(store.width)
}
function onSeparatorKey(event: KeyboardEvent): void {
  const step = 20
  const now = store.dockedWidth
  const to = { ArrowLeft: now + step, ArrowRight: now - step, Home: PANEL_WIDTH.min, End: store.maxWidth }[event.key]
  if (to === undefined) return
  event.preventDefault()
  store.setWidth(Math.min(store.maxWidth, to))
}

// ---------- Focus ----------
/**
 * Escape hides an open Scope line and nothing else; the panel waits for the next one. Docked, Escape then closes the
 * panel (the drawer closes on Escape through its dialog). Escape that ends an IME composition does neither.
 */
function onRootKey(event: KeyboardEvent): void {
  if (event.key !== 'Escape' || event.defaultPrevented || event.isComposing || event.keyCode === 229) return
  if (scopeOpen.value) {
    // Cancelling the keydown also keeps the drawer's dialog from closing on it.
    event.preventDefault()
    event.stopPropagation()
    scopeOpen.value = false
  } else if (props.docked) {
    event.preventDefault()
    close()
  }
}

/**
 * Docked, opening moves focus to the input. The drawer leaves that to ModalDialog, which focuses the input
 * (`data-autofocus`) after taking the focused element as the opener it returns focus to; focusing here first, from the
 * panel's mount, would make the input that opener, and closing would leave focus nowhere.
 */
function focusInputIfAsked(): void {
  if (!store.focusPending) return
  store.focusPending = false
  if (props.docked) input.value?.focus()
}
watch(() => store.focusPending, (pending) => {
  if (pending) void nextTick(focusInputIfAsked)
})

onMounted(() => {
  root.value?.addEventListener('keydown', onRootKey)
  grow()
  const el = scroller.value
  if (el) el.scrollTop = el.scrollHeight
  focusInputIfAsked()
})
onBeforeUnmount(() => {
  root.value?.removeEventListener('keydown', onRootKey)
  // Moving between docked and the drawer while open: the other one takes focus back into its input.
  if (store.open && root.value?.contains(document.activeElement)) store.focusPending = true
})
</script>

<template>
  <div ref="root" class="relative flex h-full min-h-0 w-full flex-col" data-test="assistant-panel">
    <!-- APG window splitter: the panel's width, by pointer or by the arrow keys, Home and End. A focusable separator is
         a widget (WAI-ARIA), which the lint rule does not know. -->
    <!-- eslint-disable-next-line vuejs-accessibility/no-static-element-interactions -->
    <div
      v-if="docked"
      role="separator"
      tabindex="0"
      aria-orientation="vertical"
      :aria-label="ADMIN_ASSISTANT.resize"
      :aria-valuenow="store.dockedWidth"
      :aria-valuemin="PANEL_WIDTH.min"
      :aria-valuemax="store.maxWidth"
      class="group absolute inset-y-0 -left-3 z-10 flex w-6 cursor-col-resize touch-none justify-center outline-none"
      data-test="assistant-resize"
      @pointerdown="onPointerDown"
      @pointermove="onPointerMove"
      @pointerup="onPointerUp"
      @pointercancel="onPointerUp"
      @keydown="onSeparatorKey"
    >
      <span class="h-full w-0.5 group-hover:bg-border-strong group-focus-visible:bg-focus" aria-hidden="true" />
    </div>

    <header class="flex h-topbar shrink-0 items-center gap-2 border-b border-border pl-5 pr-3">
      <h2 :id="titleId" :aria-label="titleId ? ADMIN_ASSISTANT.region : undefined" class="min-w-0 flex-1 truncate text-heading">{{ ADMIN_ASSISTANT.title }}</h2>
      <button
        type="button"
        class="inline-flex shrink-0 items-center gap-1 rounded-chip bg-surface px-2 text-caption text-fg-2 shadow-inset-strong hover:bg-surface-2 hover:text-fg"
        :class="touch ? 'h-11' : 'h-7'"
        :aria-expanded="scopeOpen ? 'true' : 'false'"
        aria-controls="assistant-scope"
        data-test="assistant-scope"
        @click="toggleScope"
      >
        <AppIcon name="shield_lock" :size="14" />{{ ADMIN_ASSISTANT.scope }}
      </button>
      <UiButton
        variant="quiet"
        icon="add"
        :size="touch ? 'lg' : 'sm'"
        class="shrink-0 max-sm:w-11 max-sm:!px-0"
        data-test="assistant-new-chat"
        @click="newChat"
      ><span class="max-sm:sr-only">{{ ADMIN_ASSISTANT.newChat }}</span></UiButton>
      <button
        type="button"
        :aria-label="ADMIN_ASSISTANT.close"
        class="grid shrink-0 place-items-center rounded-control text-fg-2 hover:bg-hover hover:text-fg"
        :class="touch ? 'size-11' : 'size-8'"
        data-test="assistant-close"
        @click="close"
      >
        <AppIcon name="close" />
      </button>
    </header>

    <p v-show="scopeOpen" id="assistant-scope" class="shrink-0 border-b border-border px-5 py-2 text-small text-fg-3" data-test="assistant-scope-text">{{ scopeText }}</p>

    <p v-if="store.tightened" class="flex shrink-0 items-center gap-2 border-b border-border px-5 py-2 text-small text-fg-3" data-test="assistant-tightened">
      <AppIcon name="shield_lock" :size="16" />{{ ADMIN_ASSISTANT.tightened }}
    </p>

    <div
      ref="scroller"
      role="region"
      tabindex="0"
      :aria-label="ADMIN_ASSISTANT.transcript"
      class="min-h-0 flex-1 overflow-y-auto overscroll-contain px-5 py-5 focus-visible:-outline-offset-2"
      data-test="assistant-transcript"
      @scroll.passive="onScroll"
    >
      <AssistantStarterPrompts v-if="!store.messages.length" :entity-type="store.activeContext?.entityType" :touch="touch" @ask="ask" />
      <div v-else class="grid gap-6">
        <AssistantMessage
          v-for="m in store.messages"
          :key="m.id"
          :message="m"
          :routes="store.routes"
          :touch="touch"
          @ask-again="ask"
          @decide="(actionId, decision) => void store.decide(actionId, decision)"
        />
      </div>
    </div>
    <div role="log" aria-live="polite" class="sr-only" data-test="assistant-log"><p v-for="(a, i) in announcements" :key="i">{{ a }}</p></div>

    <form
      class="shrink-0 px-4 pt-2"
      :class="docked ? 'pb-4' : 'pb-[max(16px,env(safe-area-inset-bottom))]'"
      data-test="assistant-composer"
      @submit.prevent="submit"
    >
      <p v-if="store.activeContext" class="mb-2 flex" data-test="assistant-context">
        <span class="inline-flex min-w-0 items-center gap-0.5 rounded-chip bg-surface pl-2 text-caption text-fg-2 shadow-inset-strong" :class="touch ? 'min-h-11' : 'h-7'">
          <span class="min-w-0 truncate">{{ contextLabel }}</span>
          <button
            type="button"
            :aria-label="ADMIN_ASSISTANT.removeContext"
            class="grid shrink-0 place-items-center rounded-chip text-fg-3 hover:bg-hover hover:text-fg"
            :class="touch ? 'size-11' : 'size-6'"
            data-test="assistant-context-remove"
            @click="store.dismissContext()"
          >
            <AppIcon name="close" :size="14" />
          </button>
        </span>
      </p>
      <div class="rounded-tile bg-surface shadow-inset-input has-[textarea:focus-visible]:outline-2 has-[textarea:focus-visible]:outline-offset-2 has-[textarea:focus-visible]:outline-focus has-[textarea:focus-visible]:outline-solid">
        <label for="assistant-input" class="sr-only">{{ ADMIN_ASSISTANT.input }}</label>
        <textarea
          id="assistant-input"
          ref="input"
          v-model="store.draft"
          data-autofocus
          rows="1"
          :maxlength="MAX_QUESTION_LENGTH"
          :placeholder="ADMIN_ASSISTANT.placeholder"
          aria-describedby="assistant-input-hint"
          class="block max-h-48 w-full resize-none bg-transparent px-3 pt-2.5 text-body text-fg outline-none placeholder:text-fg-3"
          data-test="assistant-input"
          @keydown.enter="onEnter"
        />
        <p id="assistant-input-hint" class="sr-only">{{ ADMIN_ASSISTANT.inputHint }}</p>
        <div class="flex items-center justify-end gap-3 px-2 pb-2">
          <span v-if="left <= 500" class="tabular text-caption text-fg-3" data-test="assistant-left">{{ ADMIN_ASSISTANT.charactersLeft(formatNumber(left)) }}</span>
          <UiButton v-if="store.streaming" :size="touch ? 'lg' : 'sm'" data-test="assistant-stop" @click="store.stop()">{{ ADMIN_ASSISTANT.stop }}</UiButton>
          <UiButton v-else type="submit" variant="primary" :size="touch ? 'lg' : 'sm'" :disabled="!store.draft.trim()" data-test="assistant-send">{{ ADMIN_ASSISTANT.send }}</UiButton>
        </div>
      </div>
    </form>
  </div>
</template>
