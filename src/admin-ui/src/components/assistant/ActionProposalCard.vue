<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, useId, watch } from 'vue'
import { RouterLink, useRouter } from 'vue-router'
import type { AdminAssistantDecision } from '@/api/types'
import AppIcon from '@/components/ui/AppIcon.vue'
import UiButton from '@/components/ui/UiButton.vue'
import type { Proposal } from '@/stores/assistant'
import { ADMIN_ASSISTANT, ADMIN_ASSISTANT_CARD as CARD } from '@/utils/labels'
import { isLongText, lineDiff, withContext, withWords, type DiffRow } from './lineDiff'
import { adminRoute } from './markdown'

/**
 * A change the assistant proposed (admin design §18.13), inline in the transcript where the turn ended: the server's
 * fixed title, the target as a link, the changes as a before and after table (a long text as a line diff, folded past ten
 * lines), the warnings, *Apply* and *Reject*, and a quiet line with the time left. Only the event's fields are shown, and
 * the values as plain text: no Markdown, no HTML, no link made from them. The state is the store's (what the server last
 * said, or expired and replaced, which the card knows without asking); only a waiting card has the two buttons. Nothing
 * here takes focus when the card appears; after a click, focus moves to the card's state line rather than being lost
 * with the buttons, and that line, a polite live region, says how it ended.
 */
const props = withDefaults(defineProps<{ proposal: Proposal; touch?: boolean }>(), { touch: false })
const emit = defineEmits<{
  (e: 'decide', actionId: string, decision: AdminAssistantDecision): void
  (e: 'ask-again'): void
}>()
const router = useRouter()

const id = useId()
const root = ref<HTMLElement | null>(null)
const stateLine = ref<HTMLElement | null>(null)

const card = computed(() => props.proposal.card)
const state = computed(() => props.proposal.state)
const targetTo = computed(() => adminRoute(router, card.value.target.route))
const result = computed(() => props.proposal.result)
const resultTo = computed(() => (result.value ? adminRoute(router, result.value.route) : null))

/**
 * Each row in the server's order: one whose value stays the same (empty and null alike) is a fact about the object,
 * shown once; a short change side by side; a long one as its diff with unchanged runs folded.
 */
const changes = computed(() =>
  card.value.changes.map((c) => {
    const context = (c.before ?? '') === (c.after ?? '')
    return {
      ...c,
      context,
      diff: !context && (isLongText(c.before) || isLongText(c.after)) ? withContext(withWords(lineDiff(c.before, c.after))) : null,
    }
  }),
)
/** The Before and After headers head the short changes only; a card of facts alone changes nothing and says so. */
const hasShort = computed(() => changes.value.some((c) => !c.context && !c.diff))
const changesNothing = computed(() => changes.value.every((c) => c.context))
const FOLD = 10
const unfolded = ref(new Set<number>())
function shown(rows: DiffRow[], index: number): DiffRow[] {
  return rows.length > FOLD && !unfolded.value.has(index) ? rows.slice(0, FOLD) : rows
}
function toggleFold(index: number): void {
  const next = new Set(unfolded.value)
  if (!next.delete(index)) next.add(index)
  unfolded.value = next
}

// ---------- Time left ----------
const now = ref(Date.now())
let ticker: ReturnType<typeof setInterval> | null = null
watch(state, (s) => {
  if (s === 'waiting' && !ticker) ticker = setInterval(() => (now.value = Date.now()), 1000)
  else if (s !== 'waiting' && ticker) {
    clearInterval(ticker)
    ticker = null
  }
}, { immediate: true })
onBeforeUnmount(() => {
  if (ticker) clearInterval(ticker)
})
const minutesLeft = computed(() => Math.max(1, Math.ceil((props.proposal.deadline - now.value) / 60_000)))

// ---------- State ----------
const STATE_TEXT: Partial<Record<Proposal['state'], string>> = {
  applying: CARD.applying,
  rejecting: CARD.rejecting,
  applied: CARD.applied,
  rejected: CARD.rejected,
  expired: CARD.expired,
  replaced: CARD.replaced,
  changed: CARD.changed,
  gone: CARD.notApplied,
  refused: CARD.notApplied,
}
const stateText = computed(() => STATE_TEXT[state.value] ?? '')
const busy = computed(() => state.value === 'applying' || state.value === 'rejecting')
const again = computed(() =>
  state.value === 'expired' || state.value === 'gone' ? ADMIN_ASSISTANT.askAgain : state.value === 'changed' ? CARD.previewAgain : null,
)

/** The click: the store sends it only while the card waits. Focus follows to the state line once the buttons are gone. */
function choose(decision: AdminAssistantDecision): void {
  const hadFocus = !!root.value?.contains(document.activeElement)
  emit('decide', card.value.actionId, decision)
  if (hadFocus) void nextTick(() => stateLine.value?.focus())
}

const VALUE = 'whitespace-pre-wrap break-words'
</script>

<template>
  <section
    ref="root"
    role="group"
    :aria-labelledby="`${id}-title`"
    class="mt-3 grid min-w-0 gap-3 rounded-tile bg-surface p-4 shadow-1"
    data-test="proposal-card"
    :data-state="state"
  >
    <h4 :id="`${id}-title`" class="text-heading" data-test="proposal-title">{{ card.title }}</h4>
    <p class="min-w-0 break-words text-small">
      <span class="text-fg-3">{{ CARD.target }}</span>{{ ' ' }}
      <RouterLink v-if="targetTo" :to="targetTo" class="underline underline-offset-2" data-test="proposal-target">{{ card.target.name }}</RouterLink>
      <span v-else data-test="proposal-target">{{ card.target.name }}</span>
    </p>

    <table v-if="changes.length" class="w-full table-fixed text-small" data-test="proposal-changes">
      <caption :class="changesNothing ? 'pb-1 text-left text-small text-fg-2' : 'sr-only'" data-test="proposal-caption">
        {{ changesNothing ? CARD.noChanges : CARD.changes }}
      </caption>
      <thead v-if="hasShort">
        <tr>
          <th :id="`${id}-before`" scope="col" class="border-b border-border-strong py-1.5 pr-2 text-left align-bottom font-semibold">{{ CARD.before }}</th>
          <th :id="`${id}-after`" scope="col" class="border-b border-border-strong py-1.5 pl-2 text-left align-bottom font-semibold">{{ CARD.after }}</th>
        </tr>
      </thead>
      <tbody v-for="(change, i) in changes" :key="i" data-test="proposal-change">
        <tr>
          <th :id="`${id}-c${i}`" colspan="2" scope="rowgroup" class="pt-2 text-left text-caption text-fg-2">{{ change.label }}</th>
        </tr>
        <!-- A fact about the object: its value once, across both columns, quieter than a change; read with its label only. -->
        <tr v-if="change.context" class="border-b border-border" data-test="proposal-context">
          <td :headers="`${id}-c${i}`" colspan="2" :class="VALUE" class="py-1.5 align-top text-fg-2">
            <template v-if="change.before">{{ change.before }}</template>
            <span v-else class="text-fg-3">{{ CARD.empty }}</span>
          </td>
        </tr>
        <tr v-else-if="!change.diff" class="border-b border-border">
          <td :headers="`${id}-c${i} ${id}-before`" :class="VALUE" class="py-1.5 pr-2 align-top" data-test="proposal-before">
            <template v-if="change.before !== null && change.before !== ''">{{ change.before }}</template>
            <span v-else class="text-fg-3">{{ CARD.empty }}</span>
          </td>
          <td :headers="`${id}-c${i} ${id}-after`" :class="VALUE" class="py-1.5 pl-2 align-top" data-test="proposal-after">
            <template v-if="change.after !== null && change.after !== ''">{{ change.after }}</template>
            <span v-else class="text-fg-3">{{ CARD.empty }}</span>
          </td>
        </tr>
        <tr v-else class="border-b border-border">
          <td :headers="`${id}-c${i}`" colspan="2" class="py-1.5 align-top">
            <ol :id="`${id}-diff${i}`" class="grid rounded-control bg-sunken py-1 font-mono text-small" data-test="proposal-diff">
              <li
                v-for="(row, r) in shown(change.diff, i)"
                :key="r"
                class="flex min-w-0 gap-2 px-2"
                :class="row.kind === 'removed' ? 'bg-danger-soft' : row.kind === 'added' ? 'bg-ok-soft' : row.kind === 'skipped' ? 'text-fg-3' : ''"
                :data-kind="row.kind"
              >
                <template v-if="row.kind === 'skipped'">
                  <span aria-hidden="true" class="w-3 shrink-0">⋯</span><span>{{ CARD.unchanged(row.count) }}</span>
                </template>
                <template v-else>
                  <span aria-hidden="true" class="w-3 shrink-0">{{ row.kind === 'removed' ? '−' : row.kind === 'added' ? '+' : '' }}</span>
                  <span v-if="row.kind !== 'same'" class="sr-only">{{ row.kind === 'removed' ? CARD.removed : CARD.added }}</span>
                  <!-- A replaced line marks the words only it has: struck through and deleted, or underlined and inserted;
                       the marks survive forced colours, and del and ins tell a screen reader which is which. -->
                  <span v-if="row.segments" :class="VALUE" class="min-w-0 flex-1" data-test="proposal-words">
                    <template v-for="(segment, w) in row.segments" :key="w">
                      <del v-if="segment.changed && row.kind === 'removed'" class="line-through decoration-2" data-test="proposal-word">{{ segment.text }}</del>
                      <ins v-else-if="segment.changed" class="font-semibold underline decoration-2 underline-offset-2" data-test="proposal-word">{{ segment.text }}</ins>
                      <template v-else>{{ segment.text }}</template>
                    </template>
                  </span>
                  <span v-else :class="VALUE" class="min-w-0 flex-1">{{ row.text || ' ' }}</span>
                </template>
              </li>
            </ol>
            <button
              v-if="change.diff.length > FOLD"
              type="button"
              class="mt-1 inline-flex items-center gap-1 rounded-control pr-1 text-small text-fg-2 underline underline-offset-2 hover:text-fg"
              :class="touch ? 'min-h-11' : 'min-h-6'"
              :aria-expanded="unfolded.has(i) ? 'true' : 'false'"
              :aria-controls="`${id}-diff${i}`"
              data-test="proposal-fold"
              @click="toggleFold(i)"
            >{{ unfolded.has(i) ? CARD.showFewer : CARD.showAll(change.diff.length) }}</button>
          </td>
        </tr>
      </tbody>
    </table>

    <ul v-if="card.warnings.length" class="grid gap-1.5 rounded-control bg-warn-soft p-3 text-small text-warn" data-test="proposal-warnings">
      <li v-for="(warning, i) in card.warnings" :key="i" class="flex items-start gap-2">
        <AppIcon name="warning" :size="18" filled class="mt-px shrink-0" />
        <span class="min-w-0"><span class="sr-only">{{ CARD.warning }} </span>{{ warning }}</span>
      </li>
    </ul>

    <div v-if="state === 'waiting'" class="flex flex-wrap items-center gap-x-3 gap-y-2">
      <UiButton variant="primary" :size="touch ? 'lg' : 'sm'" data-test="proposal-apply" @click="choose('apply')">{{ CARD.apply }}</UiButton>
      <UiButton :size="touch ? 'lg' : 'sm'" data-test="proposal-reject" @click="choose('reject')">{{ CARD.reject }}</UiButton>
      <span class="text-small text-fg-3" data-test="proposal-expires">{{ CARD.expiresIn(minutesLeft) }}</span>
    </div>

    <!-- The state line: empty while the card waits, then what happened. Present from the start, so a screen reader
         announces its changes. -->
    <p
      ref="stateLine"
      role="status"
      tabindex="-1"
      class="flex min-w-0 flex-wrap items-center gap-x-1.5 text-small outline-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus"
      :class="[state === 'applied' ? 'text-fg' : 'text-fg-2', { '-mt-3': !stateText && !proposal.message }]"
      data-test="proposal-state"
    >
      <AppIcon v-if="busy" name="progress_activity" :size="16" class="motion-safe:animate-spin" />
      <AppIcon v-else-if="state === 'applied'" name="check_circle" :size="16" filled class="text-ok" />
      <span v-if="stateText">{{ stateText }}</span>
      <span v-if="proposal.message" :class="{ 'text-danger': state === 'waiting' }" data-test="proposal-message">{{ proposal.message }}</span>
      <template v-if="state === 'applied' && result">
        <span>{{ result.summary }}</span>
        <RouterLink v-if="resultTo" :to="resultTo" class="underline underline-offset-2" data-test="proposal-result">{{ result.target.name }}</RouterLink>
      </template>
    </p>

    <div v-if="again">
      <UiButton :size="touch ? 'lg' : 'sm'" icon="refresh" data-test="proposal-again" @click="emit('ask-again')">{{ again }}</UiButton>
    </div>
  </section>
</template>
