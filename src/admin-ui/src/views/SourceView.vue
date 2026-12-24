<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { api } from '@/api'
import type { Collection, PiiReport, RunSummary, Source } from '@/api/types'
import CancelRunButton from '@/components/runs/CancelRunButton.vue'
import ContinueRunButton from '@/components/runs/ContinueRunButton.vue'
import FilesPanel from '@/components/files/FilesPanel.vue'
import SourceApprovalCard from '@/components/sources/SourceApprovalCard.vue'
import SourceCloseDrawer from '@/components/sources/SourceCloseDrawer.vue'
import SourceEditDrawer from '@/components/sources/SourceEditDrawer.vue'
import { describeSchedule } from '@/components/sources/schedule'
import HeldDocuments from '@/components/sources/HeldDocuments.vue'
import PipelineCard from '@/components/sources/PipelineCard.vue'
import SourceQuarantine from '@/components/sources/SourceQuarantine.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import ConfirmDialog from '@/components/ui/ConfirmDialog.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import DetailRow from '@/components/ui/DetailRow.vue'
import InlineError from '@/components/ui/InlineError.vue'
import PageBreadcrumb from '@/components/layout/PageBreadcrumb.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import ToggleChip from '@/components/ui/ToggleChip.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiCard from '@/components/ui/UiCard.vue'
import { useLoadable } from '@/stores/loadable'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import { formatDate, formatDateTime, formatNumber } from '@/utils/format'
import { CLOSED, DELETE, LEVEL_LABEL, MENU, PAGE, PII_ACTIONS, PII_DECISION, RUN_STATE_LABEL, SOURCE, SOURCE_EDIT, SOURCE_PAGE, SOURCE_TYPE_LABEL } from '@/utils/labels'
import { useKeysetList } from '@/composables/useKeysetList'
import { usePoll } from '@/composables/usePoll'
import { usePageObjectName, usePageObjectReload } from '@/composables/useAssistantContext'
import { runProgressText, runStateTone } from '@/utils/runs'
import { needsPiiDecision, piiActionsFor } from '@/utils/pii'
import { problemMessage } from '@/utils/problem'
import { isApiError } from '@/api/client'
import PiiActions from '@/components/documents/PiiActions.vue'

// Källa (admin design §5.5.3, §5.4 step 6; #278 slice 2): the source's settings with Ändra (impact confirmation, V25),
// Hämta nu, Avbryt körning on an active run (#488 part 3), the schedule in force with the next scheduled fetch (engine
// design §9.6), its runs (each opens the run page with the crawl report) and the personal-data report (§4.5 pii-report).
const props = defineProps<{ id: string }>()
const auth = useAuthStore()
const ui = useUiStore()
const source = useLoadable<Source | null>(null)
usePageObjectName('source', () => props.id, () => source.data.value?.name)
usePageObjectReload(() => props.id, load)
const runs = useKeysetList((after?: string) => api.sources.runs(props.id, after))
const pii = ref<PiiReport | null>(null)
const syncing = ref(false)
const syncError = ref<unknown>(null)
const editing = ref(false)
const router = useRouter()
// Delete (Decisions "Deleting knowledge bases, sources and assistants"; admin §5.5): Manage, at any time, the name typed;
// the dialog says how many documents leave the search (the collection's source list carries the count).
/** The built-in handbook's source (admin design §19.1): read-only for everyone, every change absent. */
const builtIn = computed(() => source.data.value?.builtIn === true)
const canDelete = computed(() => auth.can('manage') && !builtIn.value)
const deleting = ref(false)
// A website that isn't open to everyone (Manage): asked for in the ⋯ menu, never by the page, and not once it is marked.
const canClose = computed(() => auth.can('manage') && !builtIn.value && !source.data.value?.closed && source.data.value?.type !== 'upload')
const closing = ref(false)
const menu = computed(() => [
  ...(canClose.value ? [{ key: 'close', label: CLOSED.menu, icon: 'lock' }] : []),
  ...(canDelete.value ? [{ key: 'delete', label: MENU.delete, icon: 'delete', danger: true }] : []),
])
function select(key: string): void {
  if (key === 'delete') void openDelete()
  else closing.value = true
}
function approvalSaved(updated: Source): void {
  source.data.value = updated
  void loadContinuable()
}
function marked(updated: Source): void {
  source.data.value = updated
  collection.value = null // its own mark and version have moved
  ui.notify(CLOSED.marked)
}
/** A website that isn't open to everyone is fetched only while its approval holds: the API refuses a fetch before and after. */
const fetchable = computed(() => !source.data.value?.closed || source.data.value.closed.approval.state === 'approved')
const documentCount = ref<number | null>(null)
async function openDelete(): Promise<void> {
  const current = source.data.value!
  documentCount.value = await api.collections.sources(current.collectionId)
    .then((list) => list.find((s) => s.id === current.id)?.documents ?? null)
    .catch(() => null)
  deleting.value = true
}
async function deleteSource(): Promise<void> {
  const deleted = source.data.value!
  await api.sources.remove(deleted.id, deleted.version)
  ui.notify(DELETE.sourceDeleted(deleted.name))
  void router.push({ name: 'collection', params: { id: deleted.collectionId } })
}
const collection = ref<Collection | null>(null)
// The breadcrumb (admin design §5.12): the knowledge bases, then the source's knowledge base by name once it has loaded.
const collectionName = ref<string | null>(null)
const crumbs = computed(() => [
  { label: PAGE.collections.title, to: { name: 'collections' } },
  ...(source.data.value && collectionName.value ? [{ label: collectionName.value, to: { name: 'collection', params: { id: source.data.value.collectionId } } }] : []),
])
// The report's numbers and type names (#217): the types whose rule fired and the non-zero counts; never values.
const piiType = (type: string) => SOURCE_PAGE.piiTypes[type] ?? type
const piiTypeList = (types: string[]) => types.map(piiType).join(', ')
const piiCountList = (counts: Record<string, number>) =>
  Object.entries(counts).map(([type, count]) => SOURCE_PAGE.piiCount(piiType(type), formatNumber(count))).join(', ')
type PiiDocument = PiiReport['documents'][number]
const piiNotReviewed = (d: PiiDocument) => needsPiiDecision(d.flagged, d.piiDecision)
/** The personal-data actions the row offers this user; none without Manage. */
const piiActions = (d: PiiDocument) => (canManage.value ? piiActionsFor(d.flagged, d.piiDecision) : [])
/** The report as a table, not reviewed documents first (admin design §5.5.3); otherwise in the report's order. */
const piiRows = computed(() => {
  const documents = pii.value?.documents ?? []
  return [...documents.filter(piiNotReviewed), ...documents.filter((d) => !piiNotReviewed(d))]
})
const piiNotReviewedCount = computed(() => piiRows.value.filter(piiNotReviewed).length)
/** The report's Not reviewed filter (`notReviewed`, admin §4.5), read again from the API when it changes. */
const piiOnlyNotReviewed = ref(false)
const piiColumns: Column[] = [
  { key: 'document', label: SOURCE_PAGE.piiDocument },
  { key: 'fired', label: SOURCE_PAGE.piiFlaggedFor },
  { key: 'counts', label: SOURCE_PAGE.piiCounts },
  { key: 'state', label: SOURCE_PAGE.state },
  { key: 'decision', label: SOURCE_PAGE.piiDecision },
  { key: 'actions', label: PII_ACTIONS.actions, hideLabel: true, align: 'right' },
]
const piiDecider = (d: PiiDocument) => SOURCE_PAGE.piiDecided(d.piiDecidedByName ?? d.piiDecidedBy ?? '', formatDateTime(d.piiDecidedAt))
// B-63: a flagged document's highlights and Clear are Manage's (V26; the API checks the source's department).
const canManage = computed(() => auth.can('manage') && !builtIn.value)
const canEdit = computed(() => auth.can('edit') && !builtIn.value)
// The run Cancel run stops (#488 part 3): the newest one still running or waiting for the deletion decision.
const activeRun = computed(() => runs.items.value.find((r) => r.state === 'running' || r.state === 'awaiting-deletion-confirmation'))
const activeProgress = computed(() => runProgressText(activeRun.value))
// #803: a running run is polled (admin design §4.7) and its row replaced in place, so paging through older runs is kept;
// when it stops, the list is loaded again. A failed read ends the poll; the row keeps its last state.
const runPoll = usePoll(async (current) => {
  const running = activeRun.value
  if (running?.state !== 'running') return true
  const fresh = (await api.runs.get(running.id)).run
  if (!current()) return true
  runs.items.value = runs.items.value.map((r) => (r.id === fresh.id ? fresh : r))
  if (fresh.state === 'running') return false
  void loadRuns()
  if (oldLevelText.value) void refreshSource()
  return true
})
// A poll's own patch replaces the row too, so a poll already running is left to go on.
watch(
  () => (activeRun.value?.state === 'running' ? activeRun.value : null),
  (running) => {
    if (!running) runPoll.stop()
    else if (!runPoll.polling.value) runPoll.start(false)
  },
)

const runColumns: Column[] = [
  { key: 'started', label: SOURCE_PAGE.started },
  { key: 'state', label: SOURCE_PAGE.state },
  { key: 'counts', label: SOURCE_PAGE.counts },
]
const addresses = computed(() => {
  const settings = source.data.value?.settings ?? {}
  const list = (settings.startUrls ?? settings.urls ?? []) as string[]
  return list
})
const sitemaps = computed(() => ((source.data.value?.settings.sitemaps ?? []) as string[]))
const scheduleText = computed(() => {
  const current = source.data.value
  const text = describeSchedule(current?.scheduleInForce ?? null)
  if (!current || !text) return null
  return current.schedule ? text : SOURCE_PAGE.scheduleDefault(text)
})
const nextRunText = computed(() => {
  const current = source.data.value
  if (!current) return null
  if (current.state === 'paused') return SOURCE_PAGE.nextRunPaused
  if (!fetchable.value) return SOURCE_PAGE.nextRunApproval
  if (!current.nextRunAt) return null
  return new Date(current.nextRunAt).getTime() <= Date.now() ? SOURCE_PAGE.nextRunDue : formatDateTime(current.nextRunAt)
})
const demoted = computed(() =>
  ((source.data.value?.settings.demote ?? []) as { pattern: string; factor?: number }[]).map((d) => `${d.pattern} ×${String(d.factor ?? 0.5).replace('.', ',')}`),
)

// The source got another information class: how many documents it has not reached yet, read again when a run ends.
const oldLevelText = computed(() => {
  const current = source.data.value
  if (!current?.documentsAtOldLevel) return null
  return (current.type === 'upload' ? SOURCE_PAGE.oldLevelFiles : SOURCE_PAGE.oldLevel)(current.documentsAtOldLevel, LEVEL_LABEL[current.classification])
})
/** The run that a new information class starts by itself, within a minute: looked for until it is there, then followed as any run. */
let newestAtSave: string | undefined
const startPoll = usePoll(async (current) => {
  await loadRuns()
  if (!current() || !oldLevelText.value) return true
  const newest = runs.items.value[0]
  if (!newest || newest.id === newestAtSave) return false
  // Over between two looks, which a browser spreads out in a tab in the background: nobody saw it going, so its end is read here.
  if (newest.state !== 'running') void refreshSource()
  return true
})
async function refreshSource(): Promise<void> {
  const id = props.id
  const fresh = await api.sources.get(id).catch(() => null)
  if (fresh && id === props.id) source.data.value = fresh
}

async function edit(): Promise<void> {
  // A source's knowledge base is the caller's own, so this is the owner's detail.
  collection.value ??= await api.collections.get(source.data.value!.collectionId).then((c) => (c.shared ? null : c)).catch(() => null)
  editing.value = true
}

async function saved(updated: Source): Promise<void> {
  source.data.value = updated
  const level = !!oldLevelText.value
  ui.notify(level ? SOURCE_EDIT.savedLevel : updated.type === 'upload' ? SOURCE_EDIT.savedFiles : SOURCE_EDIT.saved)
  if (!level || paused.value) return
  // The list may be from before a run that is going now, such as that of files just uploaded.
  await loadRuns()
  newestAtSave = runs.items.value[0]?.id
  startPoll.start(false)
}

async function loadRuns(): Promise<void> {
  await runs.reload()
  await loadContinuable()
}

// Continue beside Sync now (#804): the latest run of a crawl source, when it ended with pages left or failed.
const continuable = ref<string | null>(null)
async function loadContinuable(): Promise<void> {
  const latest = runs.items.value[0]
  continuable.value = null
  if (source.data.value?.type !== 'crawl' || !latest || latest.state === 'running' || latest.state === 'awaiting-deletion-confirmation') return
  continuable.value = (await api.runs.get(latest.id).catch(() => null))?.canContinue ? latest.id : null
}

async function load(): Promise<void> {
  await source.run(() => api.sources.get(props.id))
  const collectionId = source.data.value?.collectionId
  // One read of the knowledge base: its name for the breadcrumb, and (when it is the caller's own) the edit drawer's copy.
  if (collectionId) {
    void api.collections.get(collectionId).then((c) => {
      collectionName.value = c.name
      if (!c.shared) collection.value ??= c
    }).catch(() => undefined)
  }
  await loadRuns()
  pii.value = await api.sources.piiReport(props.id, piiOnlyNotReviewed.value).catch(() => null)
}

// Pause and resume (admin design §5.5.3; B-70): the source's version goes with the call; a version conflict reloads the
// source and says so, so a second try acts on what is saved now.
const paused = computed(() => source.data.value?.state === 'paused')
// An upload source has no schedule, and the API refuses to pause one (source_not_pausable, #1007).
const pausable = computed(() => source.data.value?.type !== 'upload')
const filesPanel = ref<InstanceType<typeof FilesPanel> | null>(null)
const pausing = ref(false)
async function togglePause(): Promise<void> {
  const current = source.data.value
  if (!current) return
  pausing.value = true
  syncError.value = null
  try {
    source.data.value = paused.value ? await api.sources.resume(current.id, current.version) : await api.sources.pause(current.id, current.version)
    ui.notify(paused.value ? SOURCE_PAGE.pausedNotice : SOURCE_PAGE.resumed)
    // The API offers Continue only on a source that is not paused: ask again after a pause or resume.
    await loadContinuable()
  } catch (e) {
    if (isApiError(e) && e.problem?.code === 'concurrent_change') {
      await source.run(() => api.sources.get(props.id))
      ui.notify(SOURCE_PAGE.pauseConflict)
    } else {
      syncError.value = e
    }
  } finally {
    pausing.value = false
  }
}

async function syncNow(): Promise<void> {
  syncing.value = true
  syncError.value = null
  try {
    const started = await api.sources.sync(props.id)
    ui.notify(started.alreadyRunning ? SOURCE_PAGE.alreadyRunning : SOURCE_PAGE.syncStarted)
    await loadRuns()
  } catch (e) {
    syncError.value = e
  } finally {
    syncing.value = false
  }
}

const runTo = (run: RunSummary) => ({ name: 'run', params: { id: run.id } })

onMounted(load)

async function reloadPii(): Promise<void> {
  pii.value = await api.sources.piiReport(props.id, piiOnlyNotReviewed.value).catch(() => pii.value)
}

watch(piiOnlyNotReviewed, () => void reloadPii())
</script>

<template>
  <AsyncState :loading="source.loading.value && !source.data.value" :error="source.error.value" @retry="load">
    <template v-if="source.data.value">
      <PageBreadcrumb :items="crumbs" />
      <PageHeader :title="source.data.value.name" :menu="menu" @select="select">
        <UiBadge :label="SOURCE_TYPE_LABEL[source.data.value.type]" />
        <UiBadge :label="LEVEL_LABEL[source.data.value.classification]" />
        <UiBadge v-if="source.data.value.closed" tone="accent" :label="CLOSED.badge" data-test="closed" />
        <UiBadge v-if="paused" tone="warn" :label="SOURCE_PAGE.pausedBadge" data-test="paused" />
        <!-- While paused, Resume is the primary action and Fetch now and Continue are not shown: the API refuses both with
             source_paused (admin design §5.5.3, #1007). -->
        <UiButton v-if="canEdit && paused" variant="primary" icon="play_arrow" :loading="pausing" data-test="resume" @click="togglePause">
          {{ SOURCE_PAGE.resume }}
        </UiButton>
        <!-- The primary action follows the type (admin design §5.5.3, §5.12 rule 1): Fetch now for a website or an address
             list, beside Pause; Upload files for an upload source, which has neither, beside Edit (it has no Settings card to
             hold it). Delete is in the ⋯ menu. -->
        <template v-if="canEdit && !paused">
          <UiButton v-if="pausable && fetchable" variant="primary" icon="sync" :loading="syncing" data-test="sync" @click="syncNow">{{ SOURCE_PAGE.syncNow }}</UiButton>
          <UiButton v-if="!pausable" variant="primary" icon="upload_file" data-test="upload-files" @click="filesPanel?.upload()">{{ SOURCE_PAGE.uploadFiles }}</UiButton>
          <UiButton v-if="pausable" :loading="pausing" data-test="pause" @click="togglePause">{{ SOURCE_PAGE.pause }}</UiButton>
          <UiButton v-else icon="edit" data-test="edit-source" @click="edit">{{ SOURCE_EDIT.edit }}</UiButton>
        </template>
        <ContinueRunButton v-if="continuable && fetchable && !activeRun && !paused && !builtIn" :run-id="continuable" can-continue @started="loadRuns()" />
        <CancelRunButton v-if="activeRun && !builtIn" :run-id="activeRun.id" :state="activeRun.state" @cancelled="loadRuns()" />
      </PageHeader>
      <p v-if="builtIn" class="mb-4 text-fg-2" data-test="built-in-note">{{ SOURCE.builtInNote }}</p>
      <p v-if="paused" role="status" class="mb-4 rounded-card bg-warn-soft p-4 text-warn" data-test="paused-banner">{{ SOURCE_PAGE.paused }}</p>
      <p v-if="oldLevelText" role="status" class="mb-4 rounded-card bg-warn-soft p-4 text-warn" data-test="old-level">{{ oldLevelText }}</p>
      <p v-if="source.data.value.skippedHosts?.length" role="status" class="mb-4 rounded-card bg-warn-soft p-4 text-warn" data-test="skipped-hosts">{{ SOURCE_PAGE.skippedHosts(CLOSED.hosts(source.data.value.skippedHosts)) }}</p>
      <InlineError v-if="syncError" :message="problemMessage(syncError)" class="mb-4" />
      <p v-if="activeProgress && activeRun" class="mb-4 tabular" aria-live="polite" data-test="run-progress">
        <RouterLink :to="runTo(activeRun)" class="text-accent-ink underline">{{ activeProgress }}</RouterLink>
      </p>

      <SourceApprovalCard v-if="source.data.value.closed" :source="source.data.value" :built-in="builtIn" class="mb-6" @saved="approvalSaved" @conflict="refreshSource" />
      <UiCard v-if="source.data.value.type !== 'upload'" :title="SOURCE_PAGE.settings" class="mb-6">
        <dl class="m-0">
          <DetailRow :label="source.data.value.type === 'crawl' ? SOURCE_PAGE.startAddresses : SOURCE_PAGE.addresses">
            <span class="font-mono text-small" data-test="addresses">{{ addresses.join(', ') }}</span>
          </DetailRow>
          <DetailRow v-if="sitemaps.length" :label="SOURCE_PAGE.sitemaps">
            <span class="font-mono text-small" data-test="sitemaps">{{ sitemaps.join(', ') }}</span>
          </DetailRow>
          <DetailRow :label="SOURCE.fetchMode">
            <span data-test="fetch-mode">{{ SOURCE.fetchModes[source.data.value.settings.fetchMode === 'browser' ? 'browser' : 'http'] }}</span>
          </DetailRow>
          <DetailRow v-if="source.data.value.type === 'crawl'" :label="SOURCE_PAGE.maxPages">
            <span class="tabular">{{ formatNumber(Number(source.data.value.settings.maxPages ?? 10000)) }}</span>
          </DetailRow>
          <DetailRow v-if="scheduleText" :label="SOURCE_PAGE.schedule">
            <span data-test="schedule">{{ scheduleText }}</span>
          </DetailRow>
          <DetailRow v-if="nextRunText" :label="SOURCE_PAGE.nextRun">
            <span class="tabular" data-test="next-run">{{ nextRunText }}</span>
          </DetailRow>
          <DetailRow v-if="demoted.length" :label="SOURCE_EDIT.demoted">
            <span class="font-mono text-small" data-test="demoted">{{ demoted.join(', ') }}</span>
          </DetailRow>
          <template v-if="source.data.value.closed">
            <DetailRow :label="CLOSED.readersTitle"><span data-test="readers">{{ CLOSED.readers[source.data.value.closed.readers] }}</span></DetailRow>
            <DetailRow :label="CLOSED.owner">
              <span data-test="owner-agreed">{{ CLOSED.confirmedValue(source.data.value.closed.ownerAgreedBy, formatDate(source.data.value.closed.ownerAgreedOn)) }}</span>
            </DetailRow>
            <DetailRow :label="CLOSED.confirmed">
              <span data-test="closed-by">{{ CLOSED.confirmedValue(source.data.value.closed.closedByName ?? source.data.value.closed.closedBy, formatDateTime(source.data.value.closed.closedAt)) }}</span>
            </DetailRow>
          </template>
        </dl>
        <div v-if="canEdit" class="mt-4">
          <UiButton icon="edit" data-test="edit-source" @click="edit">{{ SOURCE_EDIT.edit }}</UiButton>
        </div>
      </UiCard>
      <SourceEditDrawer v-model:open="editing" :source="source.data.value" :collection="collection" @saved="saved" />
      <SourceCloseDrawer v-if="canClose" v-model:open="closing" :source="source.data.value" @saved="marked" />
      <PipelineCard :source="source.data.value" class="mb-6" />

      <!-- Section titles inside their cards (admin design §5.12, Every page). -->
      <UiCard :title="SOURCE_PAGE.runs" class="mb-6" data-test="runs">
      <AsyncState :loading="runs.loading.value && runs.items.value.length === 0" :error="runs.error.value" :empty="runs.items.value.length === 0" :empty-text="fetchable ? SOURCE_PAGE.noRuns : SOURCE_PAGE.noRunsApproval" @retry="loadRuns()">
        <DataTable :columns="runColumns" :rows="runs.items.value" :row-key="(r) => r.id" :caption="SOURCE_PAGE.runs" :row-to="runTo">
          <template #cell-started="{ row }"><span class="tabular">{{ formatDateTime(row.startedAt) }}</span></template>
          <template #cell-state="{ row }"><UiBadge :tone="runStateTone(row.state)" :label="RUN_STATE_LABEL[row.state] ?? row.state" /></template>
          <template #cell-counts="{ row }">
            <span class="tabular text-small">{{ SOURCE_PAGE.runCounts(formatNumber(row.added), formatNumber(row.updated), formatNumber(row.deleted)) }}<span
              v-if="row.failed" class="text-danger"
            >, <RouterLink :to="{ name: 'run', params: { id: row.id } }" class="inline-flex min-h-6 items-center text-danger underline" data-test="run-failed" @click.stop>{{
              SOURCE_PAGE.runFailed(formatNumber(row.failed)) }}</RouterLink></span></span>
          </template>
        </DataTable>
        <UiButton v-if="runs.next.value" class="mt-4" :loading="runs.loading.value" @click="runs.more()">{{ SOURCE_PAGE.more }}</UiButton>
      </AsyncState>
      </UiCard>
      <!-- Then the files of an upload source (admin design §5.5.3: what it fetches, its runs, its files, held and quarantined). -->
      <FilesPanel v-if="source.data.value.type === 'upload'" ref="filesPanel" :source="source.data.value" :can-edit="canEdit" class="mb-6" @committed="loadRuns()" />

      <!-- Folded by default, with the counts in the summary; documents not reviewed first (admin design §5.5.3), each with
           its decision and, for Manage, the decisions. There is no document page to link to, so the names are plain text. -->
      <UiCard v-if="pii && pii.applies && (pii.documents.length || piiOnlyNotReviewed)" as="details" class="mb-6" data-test="pii">
        <summary class="cursor-pointer">
          <h2 class="inline text-heading" data-test="pii-summary">{{ SOURCE_PAGE.piiSummary(piiRows.length, piiNotReviewedCount) }}</h2>
        </summary>
        <div class="mt-3 flex flex-wrap gap-2">
          <ToggleChip v-model="piiOnlyNotReviewed" :label="SOURCE_PAGE.piiNotReviewedFilter" data-test="pii-not-reviewed" />
        </div>
        <p v-if="!piiRows.length" class="mt-3 text-fg-2" data-test="pii-none-not-reviewed">{{ SOURCE_PAGE.piiNoneNotReviewed }}</p>
        <DataTable v-else :columns="piiColumns" :rows="piiRows" :row-key="(d) => d.documentId" :caption="SOURCE_PAGE.pii" class="mt-3">
          <template #cell-document="{ row }"><span data-test="pii-document">{{ row.title ?? row.displayName ?? row.url }}</span></template>
          <template #cell-fired="{ row }">
            <span v-if="row.typesFired.length" class="text-small text-warn" data-test="pii-fired">{{ piiTypeList(row.typesFired) }}</span>
          </template>
          <template #cell-counts="{ row }">
            <span v-if="Object.keys(row.counts).length" class="tabular text-small text-fg-2" data-test="pii-counts">{{ piiCountList(row.counts) }}</span>
          </template>
          <template #cell-state="{ row }">
            <UiBadge :tone="row.state === 'held' ? 'warn' : 'neutral'" :label="row.state === 'held' ? SOURCE_PAGE.piiHeld : SOURCE_PAGE.piiLive" />
          </template>
          <template #cell-decision="{ row }">
            <span v-if="row.piiDecision" class="grid gap-0.5" data-test="pii-decision">
              <UiBadge tone="accent" :label="PII_DECISION[row.piiDecision] ?? row.piiDecision" />
              <span class="text-small text-fg-2">{{ piiDecider(row) }}</span>
              <span v-if="row.piiFalsePositiveTypes?.length" class="text-small text-fg-2">
                {{ SOURCE_PAGE.piiFalsePositiveTypes(piiTypeList(row.piiFalsePositiveTypes)) }}
              </span>
            </span>
            <UiBadge v-else-if="row.flagged" tone="warn" :label="SOURCE_PAGE.piiNotReviewed" data-test="pii-not-reviewed-badge" />
            <span v-else-if="row.nerPending" class="text-small text-fg-2" data-test="pii-ner-pending">{{ SOURCE_PAGE.piiNerPending }}</span>
          </template>
          <template #cell-actions="{ row }">
            <PiiActions
              v-if="piiActions(row).length" :actions="piiActions(row)" :document-id="row.documentId" :title="row.title ?? row.displayName ?? row.url ?? row.documentId"
              :types-fired="row.piiDecision === 'rejected' ? undefined : row.typesFired" :rejected="row.piiDecision === 'rejected'"
              :exclude="canEdit && source.data.value.type === 'crawl' && (row.canonicalUrl || row.url) ? { sourceId: source.data.value.id, urls: [row.canonicalUrl, row.url].filter((u): u is string => !!u) } : null"
              :upload="source.data.value.type === 'upload'" @cleared="reloadPii" @rejected="reloadPii"
            />
          </template>
        </DataTable>
      </UiCard>
      <UiCard v-else :title="SOURCE_PAGE.pii" class="mb-6">
        <!-- The report applies to every source of a public knowledge base (processing §9.5). -->
        <p v-if="pii && !pii.applies" class="text-fg-2" data-test="pii-not-applies">{{ SOURCE_PAGE.piiNotApplies }}</p>
        <p v-else-if="pii" class="text-fg-2">{{ SOURCE_PAGE.piiNone }}</p>
      </UiCard>

      <!-- Kept documents and quarantined files, under a name that says what they are (admin design §5.7); neither is about
           personal data. -->
      <UiCard :title="SOURCE_PAGE.heldAndQuarantined" class="mt-8" data-test="held-and-quarantined">
        <HeldDocuments :source-id="source.data.value.id" />
        <SourceQuarantine :source-id="source.data.value.id" class="mt-6" />
      </UiCard>
      <ConfirmDialog
        v-if="canDelete" v-model:open="deleting" :title="DELETE.sourceTitle" :confirm-label="DELETE.action" danger
        :consequence="DELETE.sourceConsequence(documentCount === null ? '–' : formatNumber(documentCount))"
        :confirm-name="source.data.value.name" :confirm-name-label="DELETE.typeName(source.data.value.name)" :action="deleteSource"
      />
    </template>
  </AsyncState>
</template>
