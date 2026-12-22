<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api'
import type { PiiVerdict, PreviewChunks, PreviewPii } from '@/api/types'
import { useJobPoll } from '@/composables/useJobPoll'
import AppIcon from '@/components/ui/AppIcon.vue'
import CheckField from '@/components/ui/CheckField.vue'
import InlineError from '@/components/ui/InlineError.vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDialog from '@/components/ui/UiDialog.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import { useUiStore } from '@/stores/ui'
import { COMMON, PII_ACTIONS as L, PREVIEW } from '@/utils/labels'
import type { PiiAction } from '@/utils/pii'
import { problemMessage } from '@/utils/problem'

// A flagged document's personal-data actions (admin design §4.5, §5.5.2, §5.5.3, V26; B-63), for Manage holders
// of the source's department: Show highlights (the pii-preview job's spans over the chunks' text, the wait while it runs) and
// three decisions, each with its reason dialog of at least 10 characters (processing §9.5): Approve (the held set is
// released, later sets covered while no count rises), False positive (as approve, with the fired types that were wrong
// ticked, at least one) and Reject (the document leaves the index in every collection until someone clears it). Which of them
// the document's state offers is `piiActionsFor`'s, passed by the page. For a crawled page (`exclude`, given only to
// those who may edit the source) the reject dialog offers to add exclude patterns for it to the source (connectors §5.2),
// saved as the source's edit form saves a scope change: one for each form the crawler matches a page by, its canonical
// identity (a link found, a stored page) and its kept URL when that differs (a host whose identity rule maps the path). For
// an uploaded file it points to removing the file. The
// fired types come from `typesFired` when the page has them (the report), else from the document.
const props = defineProps<{
  documentId: string
  title: string
  /** What the document's state offers (`piiActionsFor`). */
  actions: readonly PiiAction[]
  typesFired?: string[]
  rejected?: boolean
  /** The page's source and the URLs the crawler matches it by (canonical identity first), duplicates allowed. */
  exclude?: { sourceId: string; urls: string[] } | null
  upload?: boolean
}>()
const emit = defineEmits<{ (e: 'cleared'): void; (e: 'rejected'): void }>()
const ui = useUiStore()

/** V26: a clearance's reason, trimmed, has at least this many characters. */
const MIN_REASON = 10

const highlightsOpen = ref(false)
const highlights = useJobPoll<unknown>()
const startError = ref<unknown>(null)
const chunks = ref<PreviewChunks['chunks']>([])
const spans = ref<NonNullable<PreviewPii['spans']>>([])
const outputError = ref(false)

const clearOpen = ref(false)
const verdict = ref<PiiVerdict>('approved')
const reason = ref('')
const reasonError = ref<string | null>(null)
/** The fired types a false positive picks from, and those ticked. */
const fired = ref<string[]>([])
const firedLoading = ref(false)
const firedError = ref<unknown>(null)
const wrong = ref<string[]>([])
const typesError = ref<string | null>(null)
const clearError = ref<unknown>(null)
/** Our own text about the clearance's outcome (its job failed, or its state could not be read). */
const clearNotice = ref<string | null>(null)
const clearing = useJobPoll<unknown>()
const sending = ref(false)

const highlightsState = computed(() => {
  // The poll's `failed` is never "still finding".
  if (startError.value || outputError.value || highlights.failed.value) return 'failed'
  if (highlights.polling.value || !highlights.job.value) return 'running'
  return 'done'
})

/** The chunks with a match, each cut into plain and marked pieces in text order. */
const marked = computed(() => chunks.value
  .map((c) => {
    const own = spans.value.filter((s) => s.ordinal === c.ordinal).sort((a, b) => a.start - b.start)
    const pieces: { text: string; type: string | null }[] = []
    let at = 0
    for (const s of own) {
      if (s.start < at) continue
      if (s.start > at) pieces.push({ text: c.text.slice(at, s.start), type: null })
      pieces.push({ text: c.text.slice(s.start, s.start + s.length), type: s.type })
      at = s.start + s.length
    }
    if (at < c.text.length) pieces.push({ text: c.text.slice(at), type: null })
    return { ordinal: c.ordinal, pieces, matches: own.length }
  })
  .filter((c) => c.matches > 0))

const typeName = (type: string) => PREVIEW.piiTypes[type] ?? type

async function showHighlights(): Promise<void> {
  highlightsOpen.value = true
  startError.value = null
  outputError.value = false
  chunks.value = []
  spans.value = []
  try {
    const { jobId } = await api.documents.piiPreview(props.documentId)
    highlights.start(jobId)
  } catch (e) {
    startError.value = e
  }
}

watch(() => highlights.job.value?.state, async (state) => {
  if (state !== 'succeeded' || !highlights.job.value) return
  try {
    const jobId = highlights.job.value.id
    const [chunkOutput, piiOutput] = await Promise.all([
      api.previews.output<PreviewChunks>(jobId, props.documentId, 'chunk'),
      api.previews.output<PreviewPii>(jobId, props.documentId, 'personal-data'),
    ])
    chunks.value = chunkOutput.value?.chunks ?? []
    spans.value = piiOutput.value?.spans ?? []
  } catch {
    outputError.value = true
  }
})

const falsePositive = computed(() => verdict.value === 'false_positive')

const rejectOpen = ref(false)
const rejectReason = ref('')
const rejectReasonError = ref<string | null>(null)
const rejectError = ref<unknown>(null)
/** Our own text about the reject's outcome (its job failed, its state could not be read, or the pattern was not added). */
const rejectNotice = ref<string | null>(null)
const addExclude = ref(false)
/** The reject is done and the dialog only reports what followed it. */
const rejectDone = ref(false)
const addingExclude = ref(false)
const rejecting = useJobPoll<unknown>()
const rejectSending = ref(false)

/**
 * The exclude pattern for one URL of the page (connectors §5.2), matched as the crawler matches (`UrlPattern`): the URL
 * without its scheme, a glob whose only special character is `*`; a URL with a `*` in it becomes an anchored `re:` pattern.
 */
function excludePatternFor(url: string): string {
  const bare = url.replace(/^https?:\/\//i, '')
  return bare.includes('*') ? `re:^${bare.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}$` : bare
}
/** One pattern per distinct form the crawler matches the page by. */
const excludePatterns = computed(() => [...new Set((props.exclude?.urls ?? []).filter(Boolean).map(excludePatternFor))])

/** The types that fired on the document's flagged sets: held, or the live one (the API checks the same). */
async function loadFired(): Promise<void> {
  if (props.typesFired) {
    fired.value = [...props.typesFired]
    return
  }
  firedLoading.value = true
  firedError.value = null
  try {
    const d = await api.documents.get(props.documentId)
    // A rejected document's held and current sets count flagged or not: a clear is its undo (the API reads the same).
    const types = new Set(d.chunkSets
      .filter((s) => (s.pii.flagged || props.rejected) && (s.state === 'held' || s.id === d.liveChunkSetId))
      .flatMap((s) => s.pii.typesFired))
    fired.value = Object.keys(PREVIEW.piiTypes).filter((t) => types.has(t))
  } catch (e) {
    firedError.value = e
  } finally {
    firedLoading.value = false
  }
}

function openClear(kind: PiiVerdict): void {
  verdict.value = kind
  reason.value = ''
  reasonError.value = null
  typesError.value = null
  wrong.value = []
  clearError.value = null
  clearNotice.value = null
  clearOpen.value = true
  if (kind === 'false_positive') void loadFired()
}

function tick(type: string, on: boolean): void {
  wrong.value = on ? [...wrong.value, type] : wrong.value.filter((t) => t !== type)
}

async function clear(): Promise<void> {
  const shortReason = reason.value.trim().length < MIN_REASON
  const noTypes = falsePositive.value && wrong.value.length === 0
  reasonError.value = shortReason ? L.reasonTooShort : null
  typesError.value = noTypes ? L.typesRequired : null
  if (shortReason || noTypes) return
  clearError.value = null
  clearNotice.value = null
  sending.value = true
  try {
    const types = falsePositive.value ? fired.value.filter((t) => wrong.value.includes(t)) : undefined
    const { jobId } = await api.documents.piiClear(props.documentId, reason.value.trim(), verdict.value, types)
    clearing.start(jobId)
  } catch (e) {
    clearError.value = e
  } finally {
    sending.value = false
  }
}

watch(() => clearing.job.value?.state, (state) => {
  if (state !== 'succeeded') return
  clearOpen.value = false
  ui.notify(falsePositive.value ? L.markedFalsePositive : L.cleared)
  emit('cleared')
})

// A failed job could not clear; a failed status read leaves the outcome unknown.
watch(() => clearing.failed.value, (failed) => {
  if (failed) clearNotice.value = clearing.error.value ? L.clearUnknown : L.clearFailed
})

function openReject(): void {
  rejectReason.value = ''
  rejectReasonError.value = null
  rejectError.value = null
  rejectNotice.value = null
  addExclude.value = false
  rejectDone.value = false
  rejectOpen.value = true
}

async function reject(): Promise<void> {
  if (rejectReason.value.trim().length < MIN_REASON) {
    rejectReasonError.value = L.reasonTooShort
    return
  }
  rejectReasonError.value = null
  rejectError.value = null
  rejectNotice.value = null
  rejectSending.value = true
  try {
    const { jobId } = await api.documents.piiReject(props.documentId, rejectReason.value.trim())
    rejecting.start(jobId)
  } catch (e) {
    rejectError.value = e
  } finally {
    rejectSending.value = false
  }
}

/** Adds the page's exclude patterns to its source, as the source's edit form saves a scope change (impact, then its token). */
async function addExcludePatterns(sourceId: string, patterns: string[]): Promise<void> {
  const source = await api.sources.get(sourceId)
  const exclude = Array.isArray(source.settings.exclude) ? source.settings.exclude.map(String) : []
  const missing = patterns.filter((p) => !exclude.includes(p))
  if (!missing.length) return
  const settings = { ...source.settings, exclude: [...exclude, ...missing] }
  const impact = await api.sources.impact(sourceId, { settings })
  await api.sources.update(sourceId, {
    name: source.name, classification: source.classification, settings, schedule: source.schedule, version: source.version,
    ...(impact.impactToken ? { impactToken: impact.impactToken } : {}),
  })
}

watch(() => rejecting.job.value?.state, async (state) => {
  if (state !== 'succeeded') return
  if (addExclude.value && props.exclude && excludePatterns.value.length) {
    addingExclude.value = true
    try {
      await addExcludePatterns(props.exclude.sourceId, excludePatterns.value)
    } catch (e) {
      // The reject stands; only the pattern is missing, and the dialog says so.
      rejectDone.value = true
      rejectNotice.value = L.excludeFailed(problemMessage(e))
      emit('rejected')
      return
    } finally {
      addingExclude.value = false
    }
    rejectOpen.value = false
    ui.notify(L.rejectedExcluded)
    emit('rejected')
    return
  }
  rejectOpen.value = false
  ui.notify(L.rejected)
  emit('rejected')
})

watch(() => rejecting.failed.value, (failed) => {
  if (failed) rejectNotice.value = rejecting.error.value ? L.rejectUnknown : L.rejectFailed
})
</script>

<template>
  <span class="flex flex-wrap gap-1">
    <UiButton v-if="actions.includes('highlights')" size="sm" data-test="pii-highlights" @click="showHighlights">{{ L.showHighlights }}</UiButton>
    <UiButton v-if="actions.includes('approve')" size="sm" data-test="pii-clear" @click="openClear('approved')">{{ L.approve }}</UiButton>
    <UiButton v-if="actions.includes('false-positive')" size="sm" data-test="pii-false-positive" @click="openClear('false_positive')">
      {{ L.falsePositive }}
    </UiButton>
    <UiButton v-if="actions.includes('reject')" size="sm" variant="danger" data-test="pii-reject" @click="openReject">{{ L.reject }}</UiButton>
  </span>

  <UiDrawer v-model:open="highlightsOpen" :title="L.highlightsTitle(title)" wide>
    <p class="mb-4 text-fg-2">{{ L.highlightsLead }}</p>
    <p v-if="highlightsState === 'running'" role="status" data-test="pii-highlights-running">{{ L.running }}</p>
    <InlineError v-else-if="highlightsState === 'failed'" :message="startError ? problemMessage(startError) : L.failed" data-test="pii-highlights-failed" />
    <p v-else-if="!marked.length" data-test="pii-highlights-none">{{ L.none }}</p>
    <ol v-else class="grid gap-4" data-test="pii-highlights-list">
      <li v-for="c in marked" :key="c.ordinal" class="grid gap-1">
        <span class="text-small text-fg-3">{{ L.passage(c.ordinal + 1) }}</span>
        <p class="whitespace-pre-wrap rounded-card border border-border p-3" lang="sv">
          <template v-for="(p, i) in c.pieces" :key="i">
            <!-- eslint-disable-next-line vue/max-len -->
            <mark v-if="p.type" class="rounded bg-warn-soft px-0.5 font-medium text-fg" :title="L.match(typeName(p.type))"><span class="sr-only">{{ L.match(typeName(p.type)) }}: </span>{{ p.text }}</mark>
            <template v-else>{{ p.text }}</template>
          </template>
        </p>
      </li>
    </ol>
  </UiDrawer>

  <UiDialog
    :open="clearOpen" :title="falsePositive ? L.falsePositiveTitle(title) : L.clearTitle(title)" tone="neutral" @update:open="clearOpen = $event"
  >
    <template #description>{{ falsePositive ? L.falsePositiveConsequence : L.clearConsequence }}</template>
    <form id="pii-clear-form" class="grid gap-3" novalidate @submit.prevent="clear">
      <fieldset v-if="falsePositive" class="m-0 grid gap-1 border-0 p-0" :aria-describedby="typesError ? 'pii-types-error' : undefined" data-test="pii-types">
        <legend class="mb-1 p-0 font-medium">{{ L.typesLegend }}</legend>
        <p v-if="firedLoading" class="text-small text-fg-2" role="status">{{ L.typesLoading }}</p>
        <InlineError v-else-if="firedError" :message="problemMessage(firedError)" />
        <p v-else-if="!fired.length" class="text-small text-fg-2">{{ L.typesNone }}</p>
        <template v-else>
          <CheckField
            v-for="t in fired" :key="t" :label="typeName(t)" :model-value="wrong.includes(t)" :data-test="`pii-type-${t}`"
            @update:model-value="tick(t, $event)"
          />
        </template>
        <span v-if="typesError" id="pii-types-error" class="flex items-start gap-1 text-small text-danger" data-test="pii-types-error">
          <AppIcon name="error" :size="16" filled class="mt-px" />{{ typesError }}
        </span>
      </fieldset>
      <TextAreaField
        id="pii-clear-reason" v-model="reason" :label="falsePositive ? L.falsePositiveReason : L.reason"
        :hint="falsePositive ? L.falsePositiveReasonHint : L.reasonHint" :rows="3" :error="reasonError"
      />
      <p v-if="clearing.polling.value" role="status">{{ L.clearing }}</p>
      <InlineError v-if="clearNotice || clearError" :message="clearNotice ?? problemMessage(clearError)" data-test="pii-clear-error" />
    </form>
    <template #actions>
      <UiButton @click="clearOpen = false">{{ COMMON.cancel }}</UiButton>
      <UiButton variant="primary" type="submit" form="pii-clear-form" :loading="sending || clearing.polling.value" data-test="pii-clear-confirm">
        {{ falsePositive ? L.falsePositive : L.approve }}
      </UiButton>
    </template>
  </UiDialog>

  <UiDialog :open="rejectOpen" :title="L.rejectTitle(title)" icon="block" tone="danger" @update:open="rejectOpen = $event">
    <template #description>{{ L.rejectConsequence }}</template>
    <form id="pii-reject-form" class="grid gap-3" novalidate @submit.prevent="reject">
      <TextAreaField id="pii-reject-reason" v-model="rejectReason" :label="L.rejectReason" :hint="L.rejectReasonHint" :rows="3" :error="rejectReasonError" />
      <div v-if="exclude && excludePatterns.length" class="grid gap-1" data-test="pii-reject-exclude">
        <CheckField v-model="addExclude" :label="L.excludeOffer" :description="L.excludeHint" :disabled="rejectDone" describedby="pii-reject-patterns" />
        <ul id="pii-reject-patterns" class="ml-9 grid gap-0.5" :aria-label="L.excludePatterns">
          <li v-for="p in excludePatterns" :key="p"><code class="break-all text-small text-fg-2" data-test="pii-reject-pattern">{{ p }}</code></li>
        </ul>
      </div>
      <p v-else-if="upload" class="text-small text-fg-2" data-test="pii-reject-upload">{{ L.rejectUpload }}</p>
      <p v-if="rejecting.polling.value" role="status">{{ L.rejecting }}</p>
      <p v-else-if="addingExclude" role="status">{{ L.addingExclude }}</p>
      <InlineError v-if="rejectNotice || rejectError" :message="rejectNotice ?? problemMessage(rejectError)" data-test="pii-reject-error" />
    </form>
    <template #actions>
      <UiButton @click="rejectOpen = false">{{ rejectDone ? COMMON.close : COMMON.cancel }}</UiButton>
      <UiButton
        v-if="!rejectDone" variant="danger" type="submit" form="pii-reject-form" :loading="rejectSending || rejecting.polling.value || addingExclude"
        data-test="pii-reject-confirm"
      >
        {{ L.reject }}
      </UiButton>
    </template>
  </UiDialog>
</template>
