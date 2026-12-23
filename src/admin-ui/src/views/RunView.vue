<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { api } from '@/api'
import type { FailureReasonEntry, Run } from '@/api/types'
import CancelRunButton from '@/components/runs/CancelRunButton.vue'
import ContinueRunButton from '@/components/runs/ContinueRunButton.vue'
import SiteProfileCard from '@/components/runs/SiteProfileCard.vue'
import DeletionDecision from '@/components/sources/DeletionDecision.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import CheckField from '@/components/ui/CheckField.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import DetailRow from '@/components/ui/DetailRow.vue'
import MetricTile from '@/components/ui/MetricTile.vue'
import PageBreadcrumb from '@/components/layout/PageBreadcrumb.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiCard from '@/components/ui/UiCard.vue'
import { useKeysetList } from '@/composables/useKeysetList'
import { usePoll } from '@/composables/usePoll'
import { usePageObjectName, usePageObjectReload } from '@/composables/useAssistantContext'
import { usePageWide } from '@/composables/usePageWide'
import { reportDifferences } from '@/platform/politeness'
import { useLoadable } from '@/stores/loadable'
import { formatDateTime, formatNumber, quietZero } from '@/utils/format'
import { CONTINUE_RUN, FILTERS, PAGE, PLATFORM, RUN_OUTCOME_LABEL, RUN_PAGE, RUN_PROGRESS, RUN_STATE_LABEL } from '@/utils/labels'
import { jobMessage } from '@/utils/messages'
import { runProgressText } from '@/utils/runs'

// Körning (admin design §5.5.3, §5.4 step 6; #278 slice 2): live counters and progress while it runs (polled as §4.7,
// derived from the items so far, #803; the documents table refreshes with them until the user pages), the crawl
// report (completeness and its reasons, the verdict, the websites fetched with their own politeness, connectors design
// §6.6, and for a browser source the rendered pages, those with no main text, render failures and pages kept from their
// last good content, §8.6), the cards of the stored report sections (§5.5, K-40: failures by reason with their examples
// and a link that filters the items to the reason, broken links apart, traps, deletions per reason and decision, and the
// websites compared with their site profile; the lastmod skips on the report card), the deletion decision when the guard held deletions back, and the run's documents with
// their outcome and reason. Cancel run while it is running or waiting for the deletion decision (#488 part 3). Continue on the
// latest crawl run that left pages open or failed (#804), which opens the source page with the new run; a continue run
// says which run it went on from and what it took over.
const props = defineProps<{ id: string }>()
const router = useRouter()
const run = useLoadable<Run | null>(null)
const onlyFailed = ref(false)
/** A failure reason chosen on the failures card: the list shows every item with it, earlier attempts included. */
const reasonFilter = ref<string | null>(null)
const runItems = useKeysetList((after?: number) =>
  api.runs.items(props.id, { outcome: onlyFailed.value ? 'failed' : undefined, reason: reasonFilter.value ?? undefined, after, limit: 50 }),
)
// The user asked for more rows: a running poll no longer replaces the table's first page.
const paged = ref(false)

const columns: Column[] = [
  { key: 'identity', label: RUN_PAGE.document },
  { key: 'outcome', label: RUN_PAGE.outcome },
  { key: 'reason', label: RUN_PAGE.reason },
]
const deletionColumns: Column[] = [
  { key: 'reason', label: RUN_PAGE.reason },
  { key: 'waiting', label: RUN_PAGE.deletionWaiting, align: 'right' },
  { key: 'removed', label: RUN_PAGE.deletionRemoved, align: 'right' },
  { key: 'kept', label: RUN_PAGE.deletionKept, align: 'right' },
  { key: 'dropped', label: RUN_PAGE.deletionDropped, align: 'right' },
  { key: 'superseded', label: RUN_PAGE.deletionSuperseded, align: 'right' },
]
/** An e-mail attachment's item (`upload:<id>#att/<n>`): its ordinal, shown after the e-mail's file name. */
function attachmentOrdinal(identity: string): number | null {
  const match = /#att\/(\d+)$/.exec(identity)
  return match ? Number(match[1]) : null
}
const summary = computed(() => run.data.value?.run)
/** The five counts in a row from 768 px of room (the viewport less a docked admin assistant panel), two by two below. */
const countsInRow = usePageWide(768)
usePageObjectName('run', () => props.id, () => (summary.value ? `${RUN_PAGE.title} ${formatDateTime(summary.value.startedAt)}` : null))
usePageObjectReload(() => props.id, load)
// The breadcrumb (admin design §5.12): the knowledge bases, then the run's source by name once it has loaded.
const sourceName = ref<string | null>(null)
const crumbs = computed(() => [
  { label: PAGE.collections.title, to: { name: 'collections' } },
  ...(run.data.value ? [{ label: sourceName.value ?? PAGE.source.title, to: { name: 'source', params: { id: run.data.value.sourceId } } }] : []),
])
const progress = computed(() => runProgressText(summary.value))
const completeness = computed(() => run.data.value?.report?.completeness)
// "www.umea.se: Fast · 20 requests a second · robots.txt ignored: own site, web team consent"
const politeness = computed(() =>
  (run.data.value?.report?.politeness ?? []).map((p) => ({
    host: p.host,
    text: [
      PLATFORM.politeness.presets[p.preset] ?? p.preset,
      ...reportDifferences(p),
      ...(p.robotsIgnoredReason ? [RUN_PAGE.robotsIgnored(p.robotsIgnoredReason)] : []),
    ].join(' · '),
  })),
)
const render = computed(() => run.data.value?.report?.render)
const continued = computed(() => run.data.value?.report?.continued)
const lastmodSkipped = computed(() => run.data.value?.report?.summary?.lastmodSkipped ?? 0)
// The stored report sections (connectors design §5.5): each card shows only when its section has an entry.
const failures = computed(() => {
  const section = run.data.value?.report?.failures
  return section && (section.byReason.length > 0 || section.brokenLinks.count > 0) ? section : null
})
const traps = computed(() => Object.entries(run.data.value?.report?.traps ?? {}).map(([kind, trap]) => ({ kind, ...trap })))
const deletions = computed(() =>
  Object.entries(run.data.value?.report?.deletions ?? {}).map(([reason, c]) => ({
    reason, waiting: c.pending, removed: c.applied + c.confirmed, kept: c.rejected, dropped: c.dropped, superseded: c.superseded,
  })),
)
const siteProfiles = computed(() => run.data.value?.report?.siteProfiles ?? [])
const verdictReasons = computed(() =>
  [run.data.value?.report?.verdict?.runFailure, run.data.value?.report?.verdict?.runDegradation].filter((r): r is string => !!r),
)

/** "Blocked: The website’s robots.txt does not allow …"; a `failed` row says only its reason. */
function failureText(entry: FailureReasonEntry): string {
  const outcome = RUN_OUTCOME_LABEL[entry.outcome] ?? entry.outcome
  if (!entry.reason) return outcome
  return entry.outcome === 'failed' ? jobMessage(entry.reason) : `${outcome}: ${jobMessage(entry.reason)}`
}

// The reason filter beside Only failed: set from a failures row (a reason of another outcome than failed unticks Only
// failed, which would hide it), focus moves to the filter so the list's change is announced; removing it moves focus to
// Only failed.
const filterRow = ref<HTMLElement | null>(null)
const reasonChip = ref<HTMLElement | null>(null)
function showReason(entry: FailureReasonEntry): void {
  if (!entry.reason) return
  if (entry.outcome !== 'failed') onlyFailed.value = false
  reasonFilter.value = entry.reason
  void nextTick(() => reasonChip.value?.focus())
}
function clearReason(): void {
  reasonFilter.value = null
  void nextTick(() => filterRow.value?.querySelector('input')?.focus())
}

function moreItems(): void {
  paged.value = true
  void runItems.more()
}

// Reads the run until it no longer runs; a failed read ends the poll and shows its error with Retry.
const poll = usePoll(async (current) => {
  await run.run(() => api.runs.get(props.id))
  if (!current()) return true
  if (run.error.value) throw run.error.value
  const running = summary.value?.state === 'running'
  if (!running || !paged.value) void runItems.reload()
  return !running
})

/** A reload after Cancel run or the deletion decision replaces the running poll. */
function load(): void {
  poll.start()
}

watch(
  () => run.data.value?.sourceId,
  (id) => {
    if (id) void api.sources.get(id).then((source) => (sourceName.value = source.name)).catch(() => undefined)
  },
)

watch([onlyFailed, reasonFilter], () => {
  paged.value = false
  void runItems.reload()
})
onMounted(load)
</script>

<template>
  <AsyncState :loading="run.loading.value && !run.data.value" :error="run.error.value" @retry="load">
    <template v-if="summary && run.data.value">
      <PageBreadcrumb :items="crumbs" />
      <PageHeader :title="`${RUN_PAGE.title} ${formatDateTime(summary.startedAt)}`">
        <UiBadge :label="RUN_STATE_LABEL[summary.state] ?? summary.state" data-test="state" />
        <CancelRunButton :run-id="summary.id" :state="summary.state" @cancelled="load" />
        <ContinueRunButton
          :run-id="summary.id" :can-continue="run.data.value.canContinue"
          @started="router.push({ name: 'source', params: { id: run.data.value.sourceId } })"
        />
      </PageHeader>
      <UiCard v-if="continued" class="mb-6" data-test="continued">
        <p>
          {{ CONTINUE_RUN.continuedFrom }}
          <RouterLink :to="{ name: 'run', params: { id: continued.from } }" class="text-accent-ink underline">{{ CONTINUE_RUN.earlierRun }}</RouterLink>.
          {{ CONTINUE_RUN.carried(formatNumber(continued.open), formatNumber(continued.failed)) }}
        </p>
        <p v-if="continued.dropped" class="mt-2 text-small text-fg-2">{{ CONTINUE_RUN.dropped(formatNumber(continued.dropped)) }}</p>
        <p v-if="continued.admitted < continued.open + continued.failed" class="mt-2 text-small text-warn">
          {{ CONTINUE_RUN.limit(formatNumber(continued.admitted)) }}
        </p>
      </UiCard>
      <UiCard v-if="progress" class="mb-6" data-test="progress">
        <h2 class="mb-2 font-medium">{{ RUN_PROGRESS.title }}</h2>
        <p class="tabular" aria-live="polite">{{ progress }}</p>
        <p v-if="summary.progress?.limitHit" class="mt-2 text-warn">{{ RUN_PROGRESS.limitHit }}</p>
        <p v-if="summary.progress?.seedsFailed" class="mt-2 text-warn">{{ RUN_PROGRESS.seedsFailed(summary.progress.seedsFailed, summary.progress.seeds ?? 0) }}</p>
        <p class="mt-2 text-small text-fg-2">{{ RUN_PROGRESS.refreshing }}</p>
      </UiCard>
      <div class="mb-6 grid gap-3" :class="countsInRow ? 'grid-cols-5' : 'grid-cols-2'" data-test="counts">
        <MetricTile :label="RUN_PAGE.added" :value="formatNumber(summary.added)" />
        <MetricTile :label="RUN_PAGE.updated" :value="formatNumber(summary.updated)" />
        <MetricTile :label="RUN_PAGE.unchanged" :value="formatNumber(summary.unchanged)" />
        <MetricTile :label="RUN_PAGE.deleted" :value="formatNumber(summary.deleted)" />
        <MetricTile :label="RUN_PAGE.failed" :value="formatNumber(summary.failed)" />
      </div>
      <DeletionDecision
        v-if="summary.state === 'awaiting-deletion-confirmation'" :run-id="summary.id" :proposed-count="summary.proposedDeletions" class="mb-6"
        @decided="load"
      />
      <p v-if="run.data.value?.report?.malwareScan === 'off'" class="mb-6 text-warn" role="note" data-test="not-scanned">{{ RUN_PAGE.notScanned }}</p>
      <UiCard v-if="completeness || verdictReasons.length || lastmodSkipped > 0" class="mb-6" data-test="report">
        <p v-if="completeness?.complete">{{ RUN_PAGE.complete }}</p>
        <template v-else-if="completeness">
          <p>{{ RUN_PAGE.incomplete }}</p>
          <ul class="ml-5 list-disc">
            <li v-for="r in completeness.reasons" :key="r">{{ jobMessage(r) }}</li>
          </ul>
        </template>
        <p v-if="completeness" class="mt-2 text-small text-fg-2">{{ RUN_PAGE.seeds(completeness.seedsResolved, completeness.seeds) }}</p>
        <p v-if="lastmodSkipped > 0" class="mt-2 text-small text-fg-2" data-test="lastmod-skipped">{{ RUN_PAGE.lastmodSkipped(formatNumber(lastmodSkipped)) }}</p>
        <p v-for="r in verdictReasons" :key="r" class="mt-2 text-warn">{{ jobMessage(r) }}</p>
      </UiCard>
      <UiCard v-if="failures" class="mb-6" data-test="failures">
        <h2 class="mb-2 font-medium">{{ RUN_PAGE.failures }}</h2>
        <ul class="grid gap-3">
          <li
            v-for="(f, i) in failures.byReason" :key="`${f.outcome} ${f.reason ?? ''}`" class="grid gap-1 border-b border-border pb-3 last:border-b-0 last:pb-0"
            data-test="failure-reason"
          >
            <p class="flex items-baseline justify-between gap-3">
              <span :id="`failure-reason-${i}`">{{ failureText(f) }}</span> <span class="shrink-0 tabular">{{ formatNumber(f.count) }}</span>
            </p>
            <!-- The filter button and the examples stack, each on a line of its own, so neither squeezes the other at 320 px;
                 each is described by its row's reason, as every row repeats the same two names. -->
            <div class="grid justify-items-start gap-1 text-small">
              <button
                v-if="f.reason" type="button" class="text-left text-accent-ink underline max-md:min-h-11" :aria-describedby="`failure-reason-${i}`"
                data-test="reason-items" @click="showReason(f)"
              >
                {{ RUN_PAGE.showReasonItems }}
              </button>
              <details v-if="f.examples.length" class="w-full">
                <summary class="cursor-pointer py-1 max-md:py-3" :aria-describedby="`failure-reason-${i}`">{{ RUN_PAGE.examples }}</summary>
                <ul class="mt-1 grid gap-0.5 break-all font-mono text-fg-2">
                  <li v-for="u in f.examples" :key="u">{{ u }}</li>
                </ul>
              </details>
            </div>
          </li>
        </ul>
        <div v-if="failures.brokenLinks.count > 0" class="grid gap-1" :class="{ 'mt-3 border-t border-border pt-3': failures.byReason.length }" data-test="broken-links">
          <p class="flex items-baseline justify-between gap-3">
            <span id="broken-links-label">{{ RUN_PAGE.brokenLinks }}</span> <span class="shrink-0 tabular">{{ formatNumber(failures.brokenLinks.count) }}</span>
          </p>
          <details v-if="failures.brokenLinks.examples.length" class="text-small">
            <summary class="cursor-pointer py-1 max-md:py-3" aria-describedby="broken-links-label">{{ RUN_PAGE.examples }}</summary>
            <ul class="mt-1 grid gap-0.5 break-all font-mono text-fg-2">
              <li v-for="u in failures.brokenLinks.examples" :key="u">{{ u }}</li>
            </ul>
          </details>
        </div>
      </UiCard>
      <UiCard v-if="traps.length" class="mb-6" data-test="traps">
        <h2 class="mb-2 font-medium">{{ RUN_PAGE.traps }}</h2>
        <ul class="grid gap-3">
          <li v-for="t in traps" :key="t.kind" class="grid gap-1">
            <p class="flex items-baseline justify-between gap-3"><span>{{ jobMessage(t.kind) }}</span> <span class="shrink-0 tabular">{{ formatNumber(t.count) }}</span></p>
            <p class="text-small text-fg-2">{{ RUN_PAGE.example }}: <span class="break-all font-mono">{{ t.example }}</span></p>
          </li>
        </ul>
      </UiCard>
      <UiCard v-if="deletions.length" class="mb-6" data-test="deletion-report">
        <h2 class="mb-2 font-medium">{{ RUN_PAGE.deletions }}</h2>
        <DataTable :columns="deletionColumns" :rows="deletions" :row-key="(d) => d.reason" :caption="RUN_PAGE.deletions">
          <template #cell-reason="{ row }">{{ jobMessage(row.reason) }}</template>
          <template #cell-waiting="{ row }"><span :class="quietZero(row.waiting)">{{ formatNumber(row.waiting) }}</span></template>
          <template #cell-removed="{ row }"><span :class="quietZero(row.removed)">{{ formatNumber(row.removed) }}</span></template>
          <template #cell-kept="{ row }"><span :class="quietZero(row.kept)">{{ formatNumber(row.kept) }}</span></template>
          <template #cell-dropped="{ row }"><span :class="quietZero(row.dropped)">{{ formatNumber(row.dropped) }}</span></template>
          <template #cell-superseded="{ row }"><span :class="quietZero(row.superseded)">{{ formatNumber(row.superseded) }}</span></template>
        </DataTable>
      </UiCard>
      <SiteProfileCard v-if="siteProfiles.length" :entries="siteProfiles" :profile-ids="run.data.value.siteProfileIds ?? {}" class="mb-6" />
      <UiCard v-if="render" class="mb-6" data-test="render">
        <h2 class="mb-2 font-medium">{{ RUN_PAGE.render }}</h2>
        <dl class="m-0">
          <DetailRow :label="RUN_PAGE.rendered"><span class="tabular" :class="quietZero(render.rendered)">{{ formatNumber(render.rendered) }}</span></DetailRow>
          <DetailRow :label="RUN_PAGE.renderedEmpty"><span class="tabular" :class="quietZero(render.empty)">{{ formatNumber(render.empty) }}</span></DetailRow>
          <DetailRow :label="RUN_PAGE.renderFailures"><span class="tabular" :class="quietZero(render.failures)">{{ formatNumber(render.failures) }}</span></DetailRow>
          <DetailRow :label="RUN_PAGE.keptFromLastGood"><span class="tabular" :class="quietZero(render.keptFromLastGood)">{{ formatNumber(render.keptFromLastGood) }}</span></DetailRow>
        </dl>
      </UiCard>
      <UiCard v-if="politeness.length" class="mb-6" data-test="politeness">
        <h2 class="mb-2 font-medium">{{ RUN_PAGE.politeness }}</h2>
        <ul class="grid gap-1">
          <li v-for="p in politeness" :key="p.host"><span class="font-mono">{{ p.host }}</span>: {{ p.text }}</li>
        </ul>
      </UiCard>

      <UiCard :title="RUN_PAGE.items" data-test="items">
      <div ref="filterRow" class="mb-4 flex flex-wrap items-center gap-3">
        <CheckField v-model="onlyFailed" :label="RUN_PAGE.onlyFailed" />
        <span
          v-if="reasonFilter" ref="reasonChip" tabindex="-1"
          class="inline-flex min-h-ctl max-w-full items-center gap-1 rounded-control bg-accent-soft py-1 pl-3 text-small text-accent-ink shadow-inset-selected"
          data-test="reason-filter"
        >
          <span class="min-w-0"><span class="font-medium">{{ RUN_PAGE.reason }}:</span> {{ jobMessage(reasonFilter) }}</span>
          <button
            type="button" class="mr-1 grid size-7 shrink-0 place-items-center rounded-full hover:bg-hover focus-visible:-outline-offset-2 max-md:size-11"
            :aria-label="FILTERS.remove(RUN_PAGE.reason)" data-test="reason-filter-remove" @click="clearReason"
          >
            <span aria-hidden="true" class="text-heading leading-none">×</span>
          </button>
        </span>
      </div>
      <p v-if="reasonFilter" class="-mt-2 mb-4 text-small text-fg-2">{{ RUN_PAGE.reasonFilterNote }}</p>
      <AsyncState :loading="runItems.loading.value && runItems.items.value.length === 0" :error="runItems.error.value" :empty="runItems.items.value.length === 0" :empty-text="RUN_PAGE.noItems" @retry="runItems.reload()">
        <DataTable :columns="columns" :rows="runItems.items.value" :row-key="(i) => String(i.id)" :caption="RUN_PAGE.items">
          <template #cell-identity="{ row }">
            <!-- An upload's item by its file name, never its id (admin design §5.5.7); any other by its address. -->
            <span v-if="row.name" class="break-all" data-test="item-name"><span lang="sv">{{ row.name }}</span><template v-if="attachmentOrdinal(row.identity)">{{ RUN_PAGE.attachmentSuffix(attachmentOrdinal(row.identity)!) }}</template></span>
            <span v-else class="break-all font-mono text-small">{{ row.identity }}</span>
          </template>
          <template #cell-outcome="{ row }">{{ RUN_OUTCOME_LABEL[row.outcome] ?? row.outcome }}</template>
          <template #cell-reason="{ row }"><span v-if="row.reason">{{ jobMessage(row.reason) }}</span></template>
        </DataTable>
        <UiButton v-if="runItems.next.value" class="mt-4" :loading="runItems.loading.value" @click="moreItems">{{ RUN_PAGE.more }}</UiButton>
      </AsyncState>
      </UiCard>
    </template>
  </AsyncState>
</template>
