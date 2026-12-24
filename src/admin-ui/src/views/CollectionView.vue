<script setup lang="ts">
import { computed, nextTick, onMounted, reactive, ref, watch, type DirectiveBinding } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api } from '@/api'
import { useKeysetList } from '@/composables/useKeysetList'
import { useTabQuery } from '@/composables/useTabQuery'
import { useUnsavedGuard } from '@/composables/useUnsavedGuard'
import { usePageObjectName } from '@/composables/useAssistantContext'
import { usePageWide } from '@/composables/usePageWide'
import type { Collection, CostQuery, CollectionRead, CollectionSetup, DocumentSummary, EvaluationOverview, Source, SourceListItem, SourceSummary } from '@/api/types'
import CollectionSharing from '@/components/collections/CollectionSharing.vue'
import DocumentFeedbackCard from '@/components/collections/DocumentFeedbackCard.vue'
import CollectionTopics from '@/components/collections/CollectionTopics.vue'
import SetupChecklist from '@/components/collections/SetupChecklist.vue'
import EvaluationTab from '@/components/evaluation/EvaluationTab.vue'
import RetrievalSettingsForm from '@/components/evaluation/RetrievalSettingsForm.vue'
import FilesPanel from '@/components/files/FilesPanel.vue'
import { createUploadSource } from '@/components/files/files'
import SourceDrawer from '@/components/sources/SourceDrawer.vue'
import CollectionEditDrawer from '@/components/collections/CollectionEditDrawer.vue'
import CollectionKeyCard from '@/components/collections/CollectionKeyCard.vue'
import SummaryTile from '@/components/ui/SummaryTile.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import CheckField from '@/components/ui/CheckField.vue'
import ConfirmDialog from '@/components/ui/ConfirmDialog.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import DetailRow from '@/components/ui/DetailRow.vue'
import InlineError from '@/components/ui/InlineError.vue'
import PageBreadcrumb from '@/components/layout/PageBreadcrumb.vue'
import type { MenuItem } from '@/components/ui/MenuButton.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import SelectField from '@/components/ui/SelectField.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiCard from '@/components/ui/UiCard.vue'
import UiDialog from '@/components/ui/UiDialog.vue'
import UiTabs from '@/components/ui/UiTabs.vue'
import { useLoadable } from '@/stores/loadable'
import CostCard from '@/components/costs/CostCard.vue'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import { formatDateTime, formatDecimal, formatNumber, quietZero } from '@/utils/format'
import { CLOSED, COLLECTION, COLLECTIONS, DELETE, DOCUMENT, EDIT_DRAWER, LEVEL_LABEL, MENU, MOVE_DEPARTMENT, PAGE, PII_DECISION, RUN_STATE_LABEL, SOURCE, SOURCE_TYPE_LABEL, UNSAVED } from '@/utils/labels'
import MoveDepartmentDrawer from '@/components/organisation/MoveDepartmentDrawer.vue'
import { needsPiiDecision, piiActionsFor } from '@/utils/pii'
import { problemMessage } from '@/utils/problem'
import PiiActions from '@/components/documents/PiiActions.vue'
import DocumentDrawer from '@/components/documents/DocumentDrawer.vue'
import { DOCUMENT_QUERY, documentRoute } from '@/components/documents/documents'

// The knowledge base (admin design §5.5.2, UX pass UX2 C): six tabs. Overview (four tiles, then Get started, the sources,
// the Gateway key, Cost and Feedback on documents cards), Content (the sources and an upload source's file list, §5.5.7;
// straight onto the file list when an upload is the only source), Documents with the personal-data filter (§4.5),
// Topics, Quality (the test questions and the evaluation, then Tune the search, §7.1) and Sharing (§3.2). A dot marks a
// tab that needs action. A department the knowledge base is shared with opens it read-only: Overview (owner, contact,
// level, document count) and Topics. The built-in handbook (§19.1, platform admins only) opens read-only: every change is absent,
// Sharing is not a tab, and Content shows its file list without upload, replace or delete.
type Tab = 'overview' | 'content' | 'documents' | 'topics' | 'quality' | 'sharing'
const props = defineProps<{ id: string }>()
const auth = useAuthStore()
const ui = useUiStore()
const router = useRouter()
const setup = ref<CollectionSetup | null>(null)
const read = useLoadable<CollectionRead | null>(null)
usePageObjectName('collection', () => props.id, () => read.data.value?.name)
/** Four tiles in a row from 1,280 px of room (the viewport less a docked admin assistant panel), two by two below. */
const tilesInRow = usePageWide(1280)
/** The owner's detail; null for a shared knowledge base. */
const collection = { data: computed<Collection | null>(() => (read.data.value && !read.data.value.shared ? read.data.value : null)) }
const shared = computed(() => (read.data.value?.shared ? read.data.value : null))
/** The built-in handbook: read-only for everyone (admin design §19.1). */
const builtIn = computed(() => collection.data.value?.kind === 'handbook')
const sources = useLoadable<SourceListItem[]>([])
const evaluation = ref<EvaluationOverview | null>(null)
// `?pii=flagged` (Home's personal-data item, B-59) opens the Documents tab with the flagged filter on.
const onlyPii = ref(router.currentRoute?.value?.query.pii === 'flagged')
// The Documents tab; toggling the filter while a page loads keeps only the newest answer (#279 review).
const documents = useKeysetList((after?: string) =>
  api.documents.list({ collectionId: props.id, pii: onlyPii.value ? 'flagged' : undefined, after, limit: 50 }))
const TABS: [Tab, ...Tab[]] = ['overview', 'content', 'documents', 'topics', 'quality', 'sharing']
/** The eight tabs' old values open the tab their content moved to (bookmarks and old links keep working). */
const ALIASES: Record<string, Tab> = { files: 'content', sources: 'content', evaluation: 'quality', retrieval: 'quality' }
const parseTab = (value: unknown): Tab => (TABS.includes(value as Tab) ? (value as Tab) : (ALIASES[String(value)] ?? TABS[0]))
/**
 * Opened as `?tab=files` (Create knowledge base with Files, an old link): Content, with the file list asked for, so a
 * missing upload source is said beside Add files.
 */
const route = useRoute()
const openedOnFiles = route?.query.tab === 'files'
/**
 * The document whose page is open over the Documents tab (`?document=`, B-104): a row's name, an attachment's e-mail or an
 * e-mail's attachment opens it, so a reload or a shared link shows the same document.
 */
const openDocumentId = computed(() => {
  const id = route?.query[DOCUMENT_QUERY]
  return typeof id === 'string' && id ? id : null
})
function closeDocument(): void {
  if (!route || !router?.replace) return
  const query = { ...route.query }
  delete query[DOCUMENT_QUERY]
  void router.replace({ query })
}
const documentName = (row: DocumentSummary) => row.title ?? row.displayName ?? row.url ?? row.id
/** The tab is kept in `?tab=` (the setup checklist links to them; a reload keeps it). */
const tab = useTabQuery(TABS, ALIASES)
/**
 * The tab that shows: the address's tab when the page has it, else Overview (a shared knowledge base's `?tab=content`
 * shows Overview), so *Help* and the admin assistant's page context name the tab on screen (admin design §18.2, §19.4).
 */
const shown = computed<Tab>(() => (tabs.value.some((t) => t.value === tab.value) ? tab.value : 'overview'))
// A tab with unsaved changes (its form's save bar, admin design §5.12 *Saving*) asks before the tab changes.
const unsaved = reactive({ sharing: false, search: false })
const confirmTabChange = () => !(unsaved.sharing || unsaved.search) || window.confirm(UNSAVED.leave)
// Leaving the page, or a tab change by a link (`?tab=`, which unmounts the form), asks while a form has changes.
useUnsavedGuard(() => unsaved.sharing || unsaved.search, {
  current: () => tab.value,
  of: (r) => parseTab(r.query.tab),
  confirm: confirmTabChange,
})
function switchTab(next: string): void {
  if (next === tab.value || !confirmTabChange()) return
  tab.value = next as typeof tab.value
}
const publishing = ref(false)
const publishError = ref<unknown>(null)
/** The assistants that use it, each with its label; the Overview links each to its page (§5.5.2). */
const users = computed(() =>
  (collection.data.value?.usedBy ?? []).map((u) => {
    // Another department's assistant is named with its department (a shared knowledge base, §3.2).
    const name = u.departmentId === collection.data.value?.departmentId ? u.name : `${u.name}, ${u.departmentName}`
    // An archived one stays listed (it still blocks deletion and can be restored) but says so (#374).
    if (u.state === 'archived') return { id: u.id, label: `${name} (${COLLECTION.archived})` }
    return { id: u.id, label: u.published ? name : `${name} (${COLLECTION.draftOnly})` }
  }),
)
const usedBy = computed(() => users.value.map((u) => u.label).join(', '))
const lastRun = computed(() =>
  sources.data.value.map((s) => s.lastRun).filter((r) => r !== null).sort((a, b) => b.startedAt.localeCompare(a.startedAt))[0] ?? null,
)
const quality = computed(() => {
  const finished = (evaluation.value?.latestRuns ?? []).filter((r) => r.finishedAt && !r.candidate && r.recallAtK !== null)
  return finished.find((r) => r.variant === 'hybrid') ?? finished[0] ?? null
})
/** Quality's latest finished run did worse than the one it was compared with (more losses than wins). */
/** Home's rule (`evaluation_worse`, AttentionList.Points): recall@k 5 points or more below the run it was compared with. */
const WORSE_POINTS = 0.05
const qualityWorse = computed(() => {
  const q = quality.value
  return !!q && q.recallAtK != null && q.comparedRecallAtK != null && q.recallAtK <= q.comparedRecallAtK - WORSE_POINTS + 1e-9
})
/** Test questions exist (generated or written): the Quality tile asks for a run, not for questions. */
const hasQuestions = computed(() => (evaluation.value?.questions ?? []).some((q) => q.count > 0))
/** The assistants' departments, for the Used by tile. */
const userDepartments = computed(() => new Set((collection.data.value?.usedBy ?? []).map((u) => u.departmentId)).size)
/** The tabs that need action (§5.5.2): a failed fetch on Content, a worse or missing evaluation on Quality. */
const attention = computed<Partial<Record<Tab, boolean>>>(() => ({
  content: sources.data.value.some((s) => s.lastRun?.state === 'failed'),
  // The handbook's test questions come with the release (M-24): no evaluation is asked of a reader there.
  quality: !builtIn.value && (collection.data.value?.documentCount ?? 0) > 0 && evaluationLoaded.value && (!quality.value || qualityWorse.value),
}))
const evaluationLoaded = ref(false)
/** The evaluation has been asked for (read or failed): until then the Quality tile shows a dash, not "Not measured". */
const evaluationRead = ref(false)
/** Content when an upload is the only source (§5.5.2): straight onto the file list, the source on one line above it. */
const uploadOnly = computed(() => sources.data.value.length === 1 && sources.data.value[0]!.type === 'upload')
/** The Overview's Cost card (admin design §8.6). */
const collectionCosts = (query: CostQuery) => api.costs.collection(collection.data.value!.id, query)
const canPublish = computed(() => auth.can('manage') && !builtIn.value)
const canEdit = computed(() => auth.can('edit') && !builtIn.value)
/** Topic rules are set by whoever may edit processing (admin design §5.5.2): only they get the upload area's link to them. */
const canEditTopics = computed(() => auth.can('edit-pipelines') && !builtIn.value)
const adding = ref(false)
const uploadSources = computed(() => sources.data.value.filter((s) => s.type === 'upload'))
const fileSourceId = ref('')
const fileSource = useLoadable<Source | null>(null)
const addingFiles = ref(false)
const addFilesError = ref<unknown>(null)
/** `?tab=files` on a knowledge base without an upload source (its creation failed, or none was made): Add files says so. */
const noFilesSource = ref(false)
// Edit (§5.5.2, #446): the own fields, the level included.
const editing = ref(false)
// Change department (#811): platform admins only, on the owner's view.
const canMove = computed(() => auth.can('admin') && !builtIn.value)
const moving = ref(false)
// Delete (Decisions "Deleting knowledge bases, sources and assistants"; admin §5.5): Manage, the name typed; while an
// assistant links it or it has a source, the dialog names them and has no delete button (the API refuses with
// collection_in_use).
const canDelete = computed(() => auth.can('manage') && !builtIn.value)
// B-63: a flagged document's highlights and Clear are Manage's (V26; the API checks the source's department).
const canManage = computed(() => auth.can('manage') && !shared.value && !builtIn.value)
/** The personal-data actions the row offers this user; none without Manage. */
const piiActions = (row: DocumentSummary) => (canManage.value ? piiActionsFor(row.piiFlagged, row.piiDecision) : [])
const sourceTypeOf = (row: DocumentSummary) => sources.data.value.find((s) => s.id === row.sourceId)?.type
/**
 * A crawled page's reject offers exclude patterns for it, to those who may edit the source (connectors §5.2): by its
 * canonical identity, what the crawler matches, and by its kept URL when that differs.
 */
const piiExclude = (row: DocumentSummary) =>
  canEdit.value && sourceTypeOf(row) === 'crawl' && (row.canonicalUrl || row.url)
    ? { sourceId: row.sourceId, urls: [row.canonicalUrl, row.url].filter((u): u is string => !!u) }
    : null
const deleting = ref(false)
const headerMenu = computed<MenuItem[]>(() => [
  ...(canEdit.value ? [{ key: 'edit', label: MENU.editNameAndContact, icon: 'edit' }] : []),
  ...(canMove.value && !shared.value ? [{ key: 'move', label: MOVE_DEPARTMENT.action, icon: 'swap_horiz' }] : []),
  ...(canDelete.value && !shared.value ? [{ key: 'delete', label: MENU.delete, icon: 'delete', danger: true }] : []),
])
function onHeaderMenu(key: string): void {
  if (key === 'edit') editing.value = true
  else if (key === 'move') moving.value = true
  else if (key === 'delete') deleting.value = true
}
const inUse = computed(() => users.value.length > 0 || sources.data.value.length > 0)
async function deleteCollection(): Promise<void> {
  const deleted = collection.data.value!
  await api.collections.remove(deleted.id, deleted.version)
  ui.notify(DELETE.knowledgeBaseDeleted(deleted.name))
  // The knowledge base is gone, and a form's unsaved changes with it: no question on the way out.
  unsaved.sharing = false
  unsaved.search = false
  void router.push({ name: 'collections' })
}
const proposal = ref<{ coverageMaxDistance?: number; coverageMinKeywordScore?: number } | null>(null)

/** A tab with a dot when it needs action (the dot's meaning is in the tab's name, set above). */
const DOT = 'fiber_manual_record'
const tabs = computed(() => shared.value ? [
  { value: 'overview' as const, label: COLLECTION.tabs.overview },
  { value: 'topics' as const, label: COLLECTION.tabs.topics },
] : [
  { value: 'overview' as const, label: COLLECTION.tabs.overview },
  // The count only once loaded (#279 review: no "(0)" while loading).
  {
    value: 'content' as const, label: sources.loaded.value ? `${COLLECTION.tabs.content} (${sources.data.value.length})` : COLLECTION.tabs.content,
    ...(attention.value.content ? { icon: DOT } : {}),
  },
  { value: 'documents' as const, label: `${COLLECTION.tabs.documents} (${formatNumber(collection.data.value?.documentCount ?? 0)})` },
  { value: 'topics' as const, label: COLLECTION.tabs.topics },
  { value: 'quality' as const, label: COLLECTION.tabs.quality, ...(attention.value.quality ? { icon: DOT } : {}) },
  ...(builtIn.value ? [] : [{ value: 'sharing' as const, label: COLLECTION.tabs.sharing }]),
])
// UiTabs (Fors, unchanged) renders an icon hidden from assistive technology: the tab's name says what the dot means. A
// directive on the tab list sets it whenever the list mounts or updates (it renders once the knowledge base has loaded).
const dotNames = computed(() => Object.fromEntries(tabs.value.map((t) => [t.value, attention.value[t.value] ? COLLECTION.needsAttention(t.label) : null])))
function nameDots(el: HTMLElement, binding: DirectiveBinding<Record<string, string | null>>): void {
  for (const [value, name] of Object.entries(binding.value)) {
    const tab = el.querySelector<HTMLElement>(`[role=tab][id$="-tab-${value}"]`)
    if (!tab) continue
    if (name) tab.setAttribute('aria-label', name)
    else tab.removeAttribute('aria-label')
  }
}
const vDotNames = { mounted: nameDots, updated: nameDots }
const sourceColumns: Column[] = [
  { key: 'name', label: COLLECTION.sourceName },
  { key: 'type', label: COLLECTION.sourceType },
  { key: 'lastRun', label: COLLECTION.sourceLastRun },
  { key: 'documents', label: COLLECTION.sourceDocuments, align: 'right' },
  { key: 'state', label: COLLECTION.sourceState },
]
const documentColumns: Column[] = [
  { key: 'title', label: COLLECTION.documentTitle },
  { key: 'fetched', label: COLLECTION.documentFetched },
  { key: 'state', label: COLLECTION.documentState },
]

async function load(): Promise<void> {
  const loaded = await read.run(() => api.collections.get(props.id))
  if (!loaded || loaded.shared) {
    if (loaded?.shared && !tabs.value.some((t) => t.value === tab.value)) tab.value = 'overview'
    return
  }
  await sources.run(() => api.collections.sources(props.id))
  pickFileSource()
  evaluation.value = await api.collections.evaluation(props.id).catch(() => null)
  evaluationLoaded.value = evaluation.value !== null
  evaluationRead.value = true
  if (builtIn.value && tab.value === 'sharing') tab.value = 'overview'
  // Kom igång (§5.4): computed by the API; hidden once done or when it can't be read. The handbook has none: nothing to set up.
  setup.value = builtIn.value ? null : await api.collections.setup(props.id).catch(() => null)
  // Opened on Documents (a link or a reload): the tab watch below fires only on a change.
  if (tab.value === 'documents' && !documents.loaded.value) void documents.reload()
}

/** The upload source Content's file list shows: the one picked while it still exists, else the first. */
function pickFileSource(): void {
  if (!uploadSources.value.some((s) => s.id === fileSourceId.value)) fileSourceId.value = uploadSources.value[0]?.id ?? ''
  // Asked for the files (`?tab=files`) without an upload source: Content says so beside Add files.
  if (openedOnFiles && !fileSourceId.value && sources.loaded.value) noFilesSource.value = true
}

async function loadFileSource(): Promise<void> {
  const id = fileSourceId.value
  if (!id || fileSource.data.value?.id === id) return
  await fileSource.run(() => api.sources.get(id))
  // Another source picked meanwhile: its answer is the one to show.
  if (fileSourceId.value !== id && !fileSource.error.value) await loadFileSource()
}

/** Add files (§5.5.7): the upload source a knowledge base of files gets, then its file list on Content. */
async function addFiles(): Promise<void> {
  if (!collection.data.value) return
  addingFiles.value = true
  addFilesError.value = null
  try {
    const source = await createUploadSource(collection.data.value)
    await sources.run(() => api.collections.sources(props.id))
    fileSourceId.value = source.id
    noFilesSource.value = false
    tab.value = 'content'
  } catch (e) {
    addFilesError.value = e
  } finally {
    addingFiles.value = false
  }
}

function edited(saved: Collection): void {
  read.data.value = saved
  ui.notify(EDIT_DRAWER.saved)
}

function moved(saved: Collection, department: string): void {
  read.data.value = saved
  ui.notify(MOVE_DEPARTMENT.moved(department))
}

async function publish(): Promise<void> {
  if (!collection.data.value) return
  publishing.value = true
  publishError.value = null
  try {
    const saved = await api.collections.publish(props.id, collection.data.value.version)
    read.data.value = saved
    ui.notify(COLLECTION.published(saved.name))
  } catch (e) {
    publishError.value = e
  } finally {
    publishing.value = false
  }
}

function sourceSaved(source: Source, syncing: boolean): void {
  ui.notify(source.closed ? CLOSED.savedWaiting(source.name) : syncing ? SOURCE.saved(source.name) : SOURCE.savedNoSync(source.name))
  // §5.4 step 6: from saving to the source page, where the run shows.
  void router.push({ name: 'source', params: { id: source.id } })
}

/** The report's coverage-threshold proposal goes to Tune the search on the same tab, filled in for the editor to save (§7.1). */
async function useProposal(values: { coverageMaxDistance?: number; coverageMinKeywordScore?: number }): Promise<void> {
  proposal.value = { ...values }
  await nextTick()
  document.getElementById('collection-tune')?.scrollIntoView?.({ block: 'start' })
}

const evaluationTab = ref<InstanceType<typeof EvaluationTab> | null>(null)
/** Try without saving started a run: the evaluation follows it and shows it when it ends; back up to it (#1049). */
function tried(jobId: string): void {
  evaluationTab.value?.follow(jobId)
  document.getElementById('collection-panel-quality')?.scrollIntoView?.({ block: 'start' })
}

function retrievalSaved(saved: Collection): void {
  read.data.value = { ...saved }
  proposal.value = null
}

function sharingSaved(saved: Collection): void {
  read.data.value = { ...saved }
}

const sourceTo = (source: SourceSummary) => ({ name: 'source', params: { id: source.id } })

watch(tab, (t) => {
  if (t === 'documents' && !documents.loaded.value) void documents.reload()
})
watch(onlyPii, () => void documents.reload())
watch([tab, fileSourceId], ([t]) => {
  if (t !== 'content') return
  if (sources.loaded.value && !fileSourceId.value) pickFileSource()
  else void loadFileSource()
})
onMounted(load)
</script>

<template>
  <AsyncState :loading="read.loading.value && !read.data.value" :error="read.error.value" @retry="load">
    <template v-if="shared">
      <PageBreadcrumb :items="[{ label: PAGE.collections.title, to: { name: 'collections' } }]" />
      <PageHeader :title="shared.name" :description="shared.departmentName" :help-tab="shown">
        <UiBadge :label="LEVEL_LABEL[shared.classification]" />
        <UiBadge v-if="shared.closed" tone="accent" :label="CLOSED.badge" data-test="closed" />
        <UiBadge tone="accent" :label="COLLECTIONS.shared" data-test="shared" />
      </PageHeader>
      <UiTabs id="collection" :model-value="shown" :tabs="tabs" :label="COLLECTION.tabsLabel" class="mb-6" @update:model-value="switchTab" />
      <div v-if="shown === 'topics'" id="collection-panel-topics" role="tabpanel" aria-labelledby="collection-tab-topics">
        <CollectionTopics :collection-id="shared.id" />
      </div>
      <div v-else id="collection-panel-overview" role="tabpanel" aria-labelledby="collection-tab-overview" class="grid gap-6">
        <UiCard :title="COLLECTIONS.state">
          <p class="mb-2" data-test="shared-with-you">{{ COLLECTION.sharedWithYou(shared.departmentName) }}</p>
          <p v-if="!shared.publishedAt" class="mb-2">{{ COLLECTIONS.notPublishedHint }}</p>
          <dl>
            <DetailRow :label="COLLECTION.owner">{{ shared.departmentName }}</DetailRow>
            <DetailRow :label="COLLECTION.contact">
              <span v-if="shared.contactName || shared.contactEmail" data-test="contact">{{ [shared.contactName, shared.contactEmail].filter(Boolean).join(', ') }}</span>
              <span v-else class="text-fg-3">{{ COLLECTION.noContact }}</span>
            </DetailRow>
            <DetailRow :label="COLLECTION.level">{{ LEVEL_LABEL[shared.classification] }}</DetailRow>
            <DetailRow :label="COLLECTION.documents"><span class="tabular" data-test="document-count">{{ formatNumber(shared.documentCount) }}</span></DetailRow>
          </dl>
        </UiCard>
      </div>
    </template>
    <template v-else-if="collection.data.value">
      <PageBreadcrumb :items="[{ label: PAGE.collections.title, to: { name: 'collections' } }]" />
      <PageHeader :title="collection.data.value.name" :menu="headerMenu" :help-tab="tab" @select="onHeaderMenu">
        <UiBadge :label="LEVEL_LABEL[collection.data.value.classification]" />
        <UiBadge v-if="collection.data.value.closed" tone="accent" :label="CLOSED.badge" data-test="closed" />
        <UiBadge v-if="builtIn" :label="COLLECTIONS.builtIn" data-test="built-in" />
        <UiBadge
          v-else
          :tone="collection.data.value.publishedAt ? 'ok' : 'neutral'"
          :label="collection.data.value.publishedAt ? COLLECTIONS.published : COLLECTIONS.notPublished"
          data-test="state"
        />
        <!-- One primary action (admin design §5.5.2, §5.12 rule 1): Publish until it is published, then Add content; the
             rest in the ⋯ menu, Delete last. -->
        <UiButton v-if="canPublish && !collection.data.value.publishedAt" variant="primary" :loading="publishing" data-test="publish" @click="publish">
          {{ COLLECTION.publish }}
        </UiButton>
        <UiButton v-else-if="canEdit" variant="primary" icon="add" data-test="add-content" @click="adding = true">{{ COLLECTION.addContent }}</UiButton>
      </PageHeader>
      <InlineError v-if="publishError" :message="problemMessage(publishError)" class="mb-4" />
      <UiTabs id="collection" v-dot-names="dotNames" :model-value="tab" :tabs="tabs" :label="COLLECTION.tabsLabel" class="mb-6" @update:model-value="switchTab" />

      <!-- Overview (§5.5.2): four summary tiles, then Get started while unpublished, the sources, and the Gateway key, Cost
           and Feedback on documents cards. A tile that needs action has a coloured border and says so. -->
      <div v-if="tab === 'overview'" id="collection-panel-overview" role="tabpanel" aria-labelledby="collection-tab-overview" class="grid gap-6">
        <p v-if="builtIn" class="text-fg-2" data-test="built-in-note">{{ COLLECTION.builtInNote }}</p>
        <p v-else-if="!collection.data.value.publishedAt" class="text-fg-2">{{ COLLECTIONS.notPublishedHint }}</p>
        <!-- Two by two on a phone (§5.12 On a phone), four in a row on a wide screen. -->
        <div class="grid gap-4" :class="tilesInRow ? 'grid-cols-4' : 'grid-cols-2'" data-test="tiles">
          <SummaryTile
            :title="COLLECTION.tiles.documents" :value="formatNumber(collection.data.value.documentCount)" :quiet="collection.data.value.documentCount === 0"
            :detail="collection.data.value.documentCount ? COLLECTION.tiles.searchable : COLLECTION.tiles.noneSearchable" data-test="tile-documents"
          />
          <SummaryTile
            :title="COLLECTION.tiles.lastFetch"
            :value="!sources.loaded.value ? '–' : lastRun ? formatDateTime(lastRun.finishedAt ?? lastRun.startedAt) : COLLECTION.tiles.never"
            :quiet="!lastRun"
            :detail="sources.error.value ? COLLECTION.tiles.unread : lastRun ? (RUN_STATE_LABEL[lastRun.state] ?? lastRun.state) : undefined"
            :attention="lastRun?.state === 'failed' ? COLLECTION.tiles.fetchFailed : null" data-test="tile-last-fetch"
          >
            <RouterLink v-if="lastRun" :to="{ name: 'run', params: { id: lastRun.id } }" class="text-accent-ink underline">{{ COLLECTION.tiles.openRun }}</RouterLink>
          </SummaryTile>
          <SummaryTile
            :title="COLLECTION.tiles.quality(quality?.k ?? 10)"
            :value="!evaluationRead ? '–' : quality ? formatDecimal(quality.recallAtK!, 2, 2) : COLLECTION.tiles.notMeasured"
            :quiet="!quality"
            :detail="quality ? formatDateTime(quality.finishedAt) : evaluationRead && !evaluationLoaded ? COLLECTION.tiles.unread : undefined"
            :attention="qualityWorse ? COLLECTION.tiles.qualityWorse : null" data-test="tile-quality"
          >
            <button v-if="evaluationLoaded && !quality && canEdit" type="button" class="text-accent-ink underline" :data-test="hasQuestions ? 'run-evaluation' : 'create-questions'" @click="switchTab('quality')">
              {{ hasQuestions ? COLLECTION.tiles.runEvaluation : COLLECTION.tiles.createQuestions }}
            </button>
          </SummaryTile>
          <SummaryTile
            :title="COLLECTION.tiles.usedBy" :value="COLLECTION.tiles.assistants(users.length)" :quiet="users.length === 0"
            :detail="users.length ? COLLECTION.tiles.departments(userDepartments) : COLLECTION.notUsed" data-test="tile-used-by"
          >
            <!-- One assistant per line: a wrapped name never leaves a comma at the start or the edge of a line. -->
            <ul v-if="users.length" class="grid gap-0.5" data-test="used-by">
              <li v-for="u in users" :key="u.id">
                <RouterLink :to="{ name: 'assistant', params: { id: u.id } }" class="inline-flex min-h-6 items-center text-accent-ink underline" :data-test="`used-by-${u.id}`">{{ u.label }}</RouterLink>
              </li>
            </ul>
          </SummaryTile>
        </div>
        <p v-if="!builtIn" data-test="contact-line">
          <span class="text-fg-2">{{ COLLECTION.contact }}: </span>
          <span v-if="collection.data.value.contactName || collection.data.value.contactEmail" data-test="contact">
            {{ [collection.data.value.contactName, collection.data.value.contactEmail].filter(Boolean).join(', ') }}
          </span>
          <span v-else class="inline-flex flex-wrap items-center gap-3">
            <span class="text-fg-3">{{ COLLECTION.noContact }}</span>
            <UiButton v-if="canEdit" size="sm" icon="add" data-test="add-contact" @click="editing = true">{{ COLLECTION.addContact }}</UiButton>
          </span>
        </p>
        <SetupChecklist v-if="setup && !setup.done" :setup="setup" />
        <section v-if="sources.data.value.length" class="grid gap-3" aria-labelledby="collection-overview-sources" data-test="overview-sources">
          <h2 id="collection-overview-sources" class="text-heading">{{ COLLECTION.sources }}</h2>
          <DataTable :columns="sourceColumns" :rows="sources.data.value" :row-key="(s) => s.id" :caption="COLLECTION.sourcesCaption" :row-to="sourceTo">
            <template #cell-name="{ row }"><span class="font-medium">{{ row.name }}</span><UiBadge v-if="row.closed" :label="CLOSED.badge" class="ml-2" data-test="source-closed" /></template>
            <template #cell-type="{ row }">{{ SOURCE_TYPE_LABEL[row.type as SourceSummary['type']] }}</template>
            <template #cell-lastRun="{ row }">
              <template v-if="row.lastRun">
                <span class="tabular">{{ formatDateTime(row.lastRun.finishedAt ?? row.lastRun.startedAt) }}</span> · {{ RUN_STATE_LABEL[row.lastRun.state] ?? row.lastRun.state }}
              </template>
              <span v-else class="text-fg-3">{{ COLLECTION.sourceNoRun }}</span>
            </template>
            <template #cell-documents="{ row }"><span class="tabular" :class="quietZero(row.documents)">{{ formatNumber(row.documents) }}</span></template>
            <template #cell-state="{ row }">{{ COLLECTION.sourceStates[row.state] ?? row.state }}</template>
          </DataTable>
        </section>
        <!-- The handbook has no department, so no gateway key of one and no department's costs (admin §19.1); its cost is in the platform's totals. -->
        <template v-if="collection.data.value.departmentId">
          <CollectionKeyCard :gateway-key-id="collection.data.value.gatewayKeyId" :department-id="collection.data.value.departmentId" />
          <!-- Admin §8.6: indexing and evaluation of the last 30 days; this panel is the owning department's (a shared one sees no cost). -->
          <CostCard
            kind="collection" :source="collectionCosts" :gateway-key-id="collection.data.value.gatewayKeyId" :department-id="collection.data.value.departmentId"
            :costs-link="canPublish ? { name: 'costs', query: { departmentId: collection.data.value.departmentId } } : null"
          />
        </template>
        <!-- Admin §8.8: the ratings of the answers that cited its documents, over every assistant; the owning department's only. -->
        <DocumentFeedbackCard :collection-id="collection.data.value.id" />
      </div>

      <!-- Content (§5.5.2, §5.5.7): the sources with Add source, then an upload source's file list (a picker with several);
           when an upload is the only source, the source folded to one line above the file list. -->
      <div v-else-if="tab === 'content'" id="collection-panel-content" role="tabpanel" aria-labelledby="collection-tab-content" class="grid gap-4">
        <div v-if="uploadOnly" class="flex flex-wrap items-center gap-3" data-test="upload-only">
          <span class="min-w-0 flex-1">{{ COLLECTION.uploadOnly(sources.data.value[0]!.name, sources.data.value[0]!.documents, formatNumber(sources.data.value[0]!.documents)) }}</span>
          <RouterLink :to="sourceTo(sources.data.value[0]!)" class="text-small text-accent-ink underline">{{ COLLECTION.openSource }}</RouterLink>
          <UiButton v-if="canEdit" icon="add" data-test="add-source" @click="adding = true">{{ SOURCE.add }}</UiButton>
        </div>
        <template v-else>
          <div v-if="canEdit" class="flex flex-wrap items-center justify-end gap-2">
            <p v-if="noFilesSource && sources.loaded.value && uploadSources.length === 0" class="mr-auto text-small text-fg-2" data-test="no-files-source">
              {{ COLLECTION.noFilesSource }}
            </p>
            <UiButton
              v-if="sources.loaded.value && uploadSources.length === 0" icon="upload_file" :loading="addingFiles" data-test="add-files" @click="addFiles"
            >
              {{ COLLECTION.addFiles }}
            </UiButton>
            <UiButton variant="primary" icon="add" data-test="add-source" @click="adding = true">{{ SOURCE.add }}</UiButton>
          </div>
          <InlineError v-if="addFilesError" :message="problemMessage(addFilesError)" />
          <AsyncState :loading="sources.loading.value" :error="sources.error.value" :empty="sources.data.value.length === 0" :empty-text="COLLECTION.noSources" @retry="load">
            <DataTable :columns="sourceColumns" :rows="sources.data.value" :row-key="(s) => s.id" :caption="COLLECTION.sources" :row-to="sourceTo">
              <template #cell-name="{ row }"><span class="font-medium">{{ row.name }}</span><UiBadge v-if="row.closed" :label="CLOSED.badge" class="ml-2" data-test="source-closed" /></template>
              <template #cell-type="{ row }">{{ SOURCE_TYPE_LABEL[row.type as SourceSummary['type']] }}</template>
              <template #cell-lastRun="{ row }">
                <template v-if="row.lastRun">
                  <span class="tabular">{{ formatDateTime(row.lastRun.finishedAt ?? row.lastRun.startedAt) }}</span> · {{ RUN_STATE_LABEL[row.lastRun.state] ?? row.lastRun.state }}
                </template>
                <span v-else class="text-fg-3">{{ COLLECTION.sourceNoRun }}</span>
              </template>
              <template #cell-documents="{ row }"><span class="tabular" :class="quietZero(row.documents)">{{ formatNumber(row.documents) }}</span></template>
              <template #cell-state="{ row }">{{ COLLECTION.sourceStates[row.state] ?? row.state }}</template>
            </DataTable>
          </AsyncState>
        </template>
        <template v-if="uploadSources.length">
          <div v-if="uploadSources.length > 1" class="max-w-sm">
            <SelectField
              id="files-source" v-model="fileSourceId" :label="COLLECTION.filesSource" :options="uploadSources.map((s) => ({ value: s.id, label: s.name }))"
            />
          </div>
          <AsyncState
            :loading="sources.loading.value || (fileSource.loading.value && fileSource.data.value?.id !== fileSourceId)" :error="fileSource.error.value"
            @retry="loadFileSource"
          >
            <FilesPanel
              v-if="fileSource.data.value && fileSource.data.value.id === fileSourceId" :key="fileSource.data.value.id" :source="fileSource.data.value"
              :can-edit="canEdit" :topics-link="canEditTopics" :used-by="usedBy" @topics="tab = 'topics'"
            />
          </AsyncState>
        </template>
      </div>

      <div v-else-if="tab === 'topics'" id="collection-panel-topics" role="tabpanel" aria-labelledby="collection-tab-topics">
        <!-- The handbook's topics come from its files' front matter: shown as a reader sees them, without rules (§19.2). -->
        <CollectionTopics :collection-id="collection.data.value.id" :sources="builtIn ? undefined : sources.data.value" />
      </div>

      <div v-else-if="tab === 'sharing'" id="collection-panel-sharing" role="tabpanel" aria-labelledby="collection-tab-sharing">
        <CollectionSharing :collection="collection.data.value" :can-manage="canPublish" @saved="sharingSaved" @dirty="unsaved.sharing = $event" />
      </div>

      <!-- Quality (§5.5.2, §7.1): the test questions and the latest evaluation, then the search settings under Tune the search. -->
      <div v-else-if="tab === 'quality'" id="collection-panel-quality" role="tabpanel" aria-labelledby="collection-tab-quality" class="grid gap-8">
        <EvaluationTab ref="evaluationTab" :collection-id="collection.data.value.id" :can-edit="canEdit" @use-proposal="useProposal" />
        <!-- Tune the search: the card's own title (§5.12: the title inside the card). -->
        <div id="collection-tune" data-test="tune-search">
          <RetrievalSettingsForm
            :collection="collection.data.value" :can-edit="canEdit" :proposal="proposal" @saved="retrievalSaved" @tried="tried"
            @dirty="unsaved.search = $event"
          />
        </div>
      </div>

      <div v-else id="collection-panel-documents" role="tabpanel" aria-labelledby="collection-tab-documents">
        <CheckField v-model="onlyPii" :label="COLLECTION.onlyPii" class="mb-4" />
        <AsyncState
          :loading="documents.loading.value && documents.items.value.length === 0" :error="documents.error.value"
          :empty="documents.items.value.length === 0" :empty-text="onlyPii ? COLLECTION.noPiiDocuments : COLLECTION.noDocuments" @retry="documents.reload()"
        >
          <DataTable :columns="documentColumns" :rows="documents.items.value" :row-key="(d) => d.id" :caption="COLLECTION.documents">
            <template #cell-title="{ row }">
              <RouterLink
                :to="documentRoute(props.id, row.id)" class="font-medium hover:underline" lang="sv" :aria-label="COLLECTION.openDocument(documentName(row))"
                :data-test="`document-${row.id}`"
              >
                {{ documentName(row) }}
              </RouterLink>
              <span v-if="row.url" class="block text-small text-fg-3">{{ row.url }}</span>
              <!-- An e-mail's attachment names its e-mail (connectors design §10), linking the e-mail's page. -->
              <span v-if="row.parentDocumentId" class="block text-small text-fg-2" :data-test="`attachment-of-${row.id}`">
                {{ DOCUMENT.attachmentOf }}
                <RouterLink
                  :to="documentRoute(props.id, row.parentDocumentId)" class="text-accent-ink underline" lang="sv"
                  :aria-label="DOCUMENT.openEmail(row.parentTitle ?? DOCUMENT.noSubject)" :data-test="`parent-${row.id}`"
                >{{ row.parentTitle ?? DOCUMENT.noSubject }}</RouterLink>
              </span>
            </template>
            <template #cell-fetched="{ row }"><span class="tabular text-fg-2">{{ formatDateTime(row.fetchedAt) }}</span></template>
            <template #cell-state="{ row }">
              <span class="flex flex-wrap gap-1">
                <UiBadge :tone="row.live ? 'ok' : 'neutral'" :label="row.live ? COLLECTION.live : COLLECTION.notLive" />
                <UiBadge v-if="needsPiiDecision(row.piiFlagged, row.piiDecision)" tone="warn" :label="COLLECTION.pii" data-test="pii" />
                <UiBadge v-if="row.piiDecision" tone="accent" :label="PII_DECISION[row.piiDecision] ?? row.piiDecision" data-test="pii-decision" />
                <UiBadge v-if="row.held" tone="warn" :label="COLLECTION.held" />
              </span>
              <PiiActions
                v-if="piiActions(row).length" class="mt-1" :actions="piiActions(row)" :document-id="row.id" :title="row.title ?? row.displayName ?? row.url ?? row.id"
                :rejected="row.piiDecision === 'rejected'" :exclude="piiExclude(row)" :upload="sourceTypeOf(row) === 'upload'"
                @cleared="documents.reload()" @rejected="documents.reload()"
              />
            </template>
          </DataTable>
          <UiButton v-if="documents.next.value" class="mt-4" :loading="documents.loading.value" @click="documents.more()">{{ COLLECTION.more }}</UiButton>
        </AsyncState>
        <DocumentDrawer :collection-id="props.id" :document-id="openDocumentId" @close="closeDocument" />
      </div>
      <SourceDrawer v-model:open="adding" :collection="collection.data.value" @saved="sourceSaved" />
      <CollectionEditDrawer v-if="canEdit" v-model:open="editing" :collection="collection.data.value" @saved="edited" />
      <MoveDepartmentDrawer
        v-if="canMove && !shared && collection.data.value.departmentId" :id="collection.data.value.id" v-model:open="moving" kind="collection"
        :department-id="collection.data.value.departmentId" :version="collection.data.value.version" @moved-collection="moved"
      />
      <template v-if="canDelete && !shared">
        <UiDialog v-if="inUse" v-model:open="deleting" :title="DELETE.inUseTitle" icon="block" tone="warn">
          <template #description>
            <p v-if="users.length > 0" data-test="in-use-assistants">{{ DELETE.inUseAssistants(usedBy) }}</p>
            <p v-if="sources.data.value.length > 0" data-test="in-use-sources">{{ DELETE.inUseSources(formatNumber(sources.data.value.length)) }}</p>
          </template>
          <template #actions><UiButton @click="deleting = false">{{ DELETE.close }}</UiButton></template>
        </UiDialog>
        <ConfirmDialog
          v-else v-model:open="deleting" :title="DELETE.knowledgeBaseTitle" :confirm-label="DELETE.action" danger
          :consequence="DELETE.knowledgeBaseConsequence(formatNumber(collection.data.value.documentCount))"
          :confirm-name="collection.data.value.name" :confirm-name-label="DELETE.typeName(collection.data.value.name)" :action="deleteCollection"
        />
      </template>
    </template>
  </AsyncState>
</template>
