<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { api } from '@/api'
import type { Level, Skill, SkillDraft, SkillEval, SkillEvals, SkillGateEstimate, SkillGateReport, SkillValidation, SkillVersionSummary } from '@/api/types'
import PageBreadcrumb from '@/components/layout/PageBreadcrumb.vue'
import SkillFiles, { type FileRow } from '@/components/skills/SkillFiles.vue'
import SkillTestQuestions from '@/components/skills/SkillTestQuestions.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import CheckField from '@/components/ui/CheckField.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import MenuButton from '@/components/ui/MenuButton.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import SaveBar from '@/components/ui/SaveBar.vue'
import SelectField from '@/components/ui/SelectField.vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import TextField from '@/components/ui/TextField.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiCard from '@/components/ui/UiCard.vue'
import UiDialog from '@/components/ui/UiDialog.vue'
import UiTabs from '@/components/ui/UiTabs.vue'
import { useDirty } from '@/composables/useDirty'
import { useTabQuery } from '@/composables/useTabQuery'
import { useUnsavedGuard } from '@/composables/useUnsavedGuard'
import { isApiError } from '@/api/client'
import { useLoadable } from '@/stores/loadable'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import { actorText, formatDate, formatDateTime, formatDecimal, formatNumber, formatRatio, formatUsdCost } from '@/utils/format'
import { COMMON, LEVEL_LABEL, PAGE, SKILL, UNSAVED } from '@/utils/labels'
import { ERROR_MESSAGES } from '@/utils/messages'
import { problemMessage } from '@/utils/problem'
import { compareLabels, estimateTokens, isVersionLabel, numbered, problemText, refusalLines, SKILL_LIMITS } from '@/utils/skills'

// A skill (tools design §3.5–§3.7, §3.10; admin design §5.12): the draft editor of §3.6's workflow (description, the body
// with a token estimate, files, tool links, level, test questions) with one save bar, Validate and Publish draft in the
// header, Versions with Serve, Roll back and Retire, and the share list. Every refusal is shown in plain words with the
// objects it names; serve's lists the assistants it would break. The Versions tab shows a version's gate report (B-96, tools
// §3.7): each model's retrieval, tool use and restraint against the served version, what got worse, Run again; the publish
// dialog shows what the gate run will cost. Tool links are kept as loaded until the Tool servers page (B-98) lists tools to pick from.
type Tab = 'draft' | 'versions' | 'sharing'
const props = defineProps<{ id: string }>()
const ui = useUiStore()
const auth = useAuthStore()
const skill = useLoadable<Skill | null>(null)
const draft = ref<SkillDraft | null>(null)
const TABS: [Tab, ...Tab[]] = ['draft', 'versions', 'sharing']
const tab = useTabQuery<Tab>(TABS)
const LEVELS: Level[] = ['public', 'internal', 'sensitive']
const levelOptions = LEVELS.map((l) => ({ value: l, label: LEVEL_LABEL[l] }))

// The form: the draft's fields; the manifest, the tool links and the test file's other members go back as loaded.
const description = ref('')
const instructions = ref('')
const license = ref('')
const classification = ref<Level>('internal')
const files = ref<FileRow[]>([])
const questions = ref<SkillEval[]>([])
let evalsRest: Omit<SkillEvals, 'evals'> = {}
const dirty = useDirty(() => ({
  description: description.value, instructions: instructions.value, license: license.value, classification: classification.value,
  files: files.value, questions: questions.value,
}))

const busy = ref<'' | 'save' | 'validate' | 'shares' | 'report'>('')
/** The last refusal, line by line (admin design §4.2, §4.6). */
const refusal = ref<string[]>([])
const validation = ref<SkillValidation | null>(null)

const owner = computed(() => draft.value !== null)
// The API's canEdit is the skill's ownership; the routes that write also need EditSkills (admin design §3.3), which a
// viewer, reviewer or editor of the owning department lacks.
const canEdit = computed(() => !!skill.data.value?.canEdit && auth.can('edit-skills'))
const readOnly = computed(() => !canEdit.value)
/** A department skill its own department owns has a share list (a platform skill is everyone's). */
const hasSharing = computed(() => canEdit.value && !!skill.data.value?.departmentId)
const tabs = computed(() => [
  ...(owner.value ? [{ value: 'draft' as const, label: SKILL.tabs.draft }] : []),
  { value: 'versions' as const, label: SKILL.tabs.versions },
  ...(hasSharing.value ? [{ value: 'sharing' as const, label: SKILL.tabs.sharing }] : []),
])
/** The tab that shows: a tab the caller does not have opens Versions. */
const shown = computed<Tab>(() => (tabs.value.some((t) => t.value === tab.value) ? tab.value : 'versions'))
const served = computed(() => skill.data.value?.servedVersion ?? null)
const latest = computed(() => skill.data.value?.versions[0]?.label ?? null)
const hasDraft = computed(() => !!draft.value?.version)

const tokens = computed(() => estimateTokens(instructions.value))
const draftLead = computed(() => {
  if (readOnly.value) return SKILL.draftLead.readOnly(latest.value)
  if (draft.value && !draft.value.version && latest.value) return SKILL.draftLead.fromLatest(latest.value)
  return served.value ? SKILL.draftLead.served(served.value) : SKILL.draftLead.none
})
const warnings = computed(() => (draft.value?.warnings ?? []).map(problemText))
const advice = computed(() => (draft.value?.advice ?? []).map(problemText))

function fill(d: SkillDraft | null): void {
  draft.value = d
  description.value = d?.description ?? ''
  instructions.value = d?.instructions ?? ''
  license.value = d?.license ?? ''
  classification.value = d?.classification ?? skill.data.value?.classification ?? 'internal'
  files.value = (d?.files ?? []).map((f) => ({ path: f.path, content: f.content }))
  const { evals, ...rest } = d?.testQuestions ?? { evals: [] }
  evalsRest = rest
  questions.value = (evals ?? []).map((e) => ({ ...e }))
  dirty.reset()
}

async function load(): Promise<void> {
  const s = await skill.run(() => api.skills.get(props.id))
  if (!s) return
  // The draft is the owning department's (admin design §3.2): a skill seen through a share, or a platform skill seen by a
  // department, has none to show.
  const ownedHere = (s.canEdit && auth.can('edit-skills')) || (!s.shared && s.departmentId !== null)
  // A 404 means no draft to show; any other failure is the page's error.
  try {
    fill(ownedHere ? await api.skills.draft(props.id) : null)
  } catch (e) {
    if (!isApiError(e) || e.status !== 404) skill.error.value = e
    fill(null)
  }
}

async function act(kind: typeof busy.value, action: () => Promise<void>): Promise<void> {
  busy.value = kind
  refusal.value = []
  try {
    await action()
  } catch (e) {
    refusal.value = refusalLines(e)
  } finally {
    busy.value = ''
  }
}

const save = () => act('save', async () => {
  const saved = await api.skills.saveDraft(props.id, {
    version: draft.value?.version ?? null, description: description.value, instructions: instructions.value, license: license.value.trim() || null,
    classification: classification.value, files: files.value, toolIds: draft.value?.toolIds ?? [],
    testQuestions: numbered({ ...evalsRest, evals: questions.value }), manifest: draft.value?.manifest ?? {},
  })
  fill(saved)
  validation.value = null
  skill.data.value = await api.skills.get(props.id)
  ui.notify(SKILL.draftSaved)
})

const validate = () => act('validate', async () => {
  validation.value = await api.skills.validate(props.id)
})

// Publish, Serve, Roll back and Retire each ask once in a dialog, which shows a refusal in it.
type Pending = { kind: 'publish' } | { kind: 'serve' | 'rollback' | 'retire'; label: string }
const pending = ref<Pending | null>(null)
const pendingBusy = ref(false)
const pendingRefusal = ref<string[]>([])
const versionLabel = ref('')
const versionLabelError = ref<string | undefined>(undefined)
const pendingText = computed(() => {
  const p = pending.value
  if (!p) return { title: '', consequence: '', confirm: '' }
  if (p.kind === 'publish') return { title: SKILL.publishTitle, consequence: SKILL.publishConsequence, confirm: SKILL.publish }
  if (p.kind === 'serve') return { title: SKILL.serveTitle(p.label), consequence: SKILL.serveConsequence(p.label), confirm: SKILL.serve }
  if (p.kind === 'rollback') return { title: SKILL.rollBackTitle(p.label), consequence: SKILL.rollBackConsequence(p.label), confirm: SKILL.rollBack }
  return { title: SKILL.retireTitle(p.label), consequence: SKILL.retireConsequence, confirm: SKILL.retire }
})

/** The publish dialog's cost of the gate run (tools design §3.7). */
const estimate = ref<SkillGateEstimate | null>(null)
const estimateText = computed(() => {
  const e = estimate.value
  if (!e) return ''
  if (e.models.length === 0) return SKILL.estimateNoModels
  const models = SKILL.modelCount(e.models.length)
  return e.estimatedUsd === null ? SKILL.estimateUnknown(formatNumber(e.questions), models) : SKILL.estimate(formatNumber(e.questions), models, formatUsdCost(e.estimatedUsd))
})

function ask(p: Pending): void {
  pending.value = p
  pendingRefusal.value = []
  estimate.value = null
  if (p.kind === 'publish') void api.skills.gateEstimate(props.id).then((e) => (estimate.value = e)).catch(() => undefined)
  versionLabel.value = draft.value?.nextLabel ?? '1.0.0'
  versionLabelError.value = undefined
}

async function confirmPending(): Promise<void> {
  const p = pending.value!
  const s = skill.data.value!
  if (p.kind === 'publish' && !isVersionLabel(versionLabel.value)) {
    versionLabelError.value = SKILL.publishLabelInvalid
    return
  }
  pendingBusy.value = true
  pendingRefusal.value = []
  try {
    if (p.kind === 'publish') {
      const published = await api.skills.publish(props.id, { versionLabel: versionLabel.value.trim(), version: draft.value!.version! })
      ui.notify(SKILL.published(published.label))
      validation.value = null // the check was of a draft that is now a version (#1317)
      await load()
    } else if (p.kind === 'retire') {
      skill.data.value = await api.skills.retire(props.id, p.label, s.version)
      ui.notify(SKILL.retiredDone(p.label))
    } else {
      const call = p.kind === 'serve' ? api.skills.serve : api.skills.rollback
      skill.data.value = await call(props.id, { versionLabel: p.label, version: s.version })
      ui.notify(SKILL.servedDone(p.label))
    }
    pending.value = null
  } catch (e) {
    pendingRefusal.value = refusalLines(e)
  } finally {
    pendingBusy.value = false
  }
}

// Versions (§3.5): Serve moves forward from the served version, Roll back to an older published one; Retire (rare, in the
// row's ⋯ menu) any published version that is not served.
const versionColumns: Column[] = [
  { key: 'label', label: SKILL.version },
  { key: 'state', label: SKILL.state },
  { key: 'by', label: SKILL.publishedBy },
  { key: 'when', label: SKILL.publishedAt },
  { key: 'actions', label: SKILL.actions, hideLabel: true, align: 'right' },
]
const servable = (v: SkillVersionSummary) => v.state === 'published' && !v.served
const forward = (v: SkillVersionSummary) => !served.value || compareLabels(v.label, served.value) > 0

// The gate report (tools design §3.7, admin design §7.2): of the version chosen (the newest that is not retired), polled
// while its run is going; Run again for an editor; Serve once it has finished.
const REPORT_POLL_MS = 5000
const reportLabel = ref<string | null>(null)
const report = ref<SkillGateReport | null>(null)
const reportMissing = ref(false)
const reportBusy = ref(false)
const reportOptions = computed(() => (skill.data.value?.versions ?? []).map((v) => ({ value: v.label, label: v.label })))
const reportVersion = computed(() => skill.data.value?.versions.find((v) => v.label === reportLabel.value) ?? null)
let poll: ReturnType<typeof setTimeout> | undefined
async function loadReport(): Promise<void> {
  clearTimeout(poll)
  const label = reportLabel.value
  if (!label) {
    report.value = null
    return
  }
  try {
    report.value = await api.skills.gate(props.id, label)
    reportMissing.value = false
  } catch (e) {
    if (!isApiError(e) || e.status !== 404) throw e
    report.value = null
    reportMissing.value = true
  }
  if (report.value?.state === 'running') poll = setTimeout(() => void loadReport(), REPORT_POLL_MS)
}
const runAgain = () => act('report', async () => {
  report.value = await api.skills.runGate(props.id, reportLabel.value!)
  reportMissing.value = false
  ui.notify(SKILL.runAgainStarted)
  if (report.value.state === 'running') poll = setTimeout(() => void loadReport(), REPORT_POLL_MS)
})
watch([shown, () => skill.data.value?.versions], ([t]) => {
  if (t !== 'versions') return
  const versions = skill.data.value?.versions ?? []
  if (!reportLabel.value || !versions.some((v) => v.label === reportLabel.value)) {
    reportLabel.value = (versions.find((v) => v.state !== 'retired') ?? versions[0])?.label ?? null
  }
  void loadReport()
}, { immediate: true })
watch(reportLabel, () => void loadReport())
onUnmounted(() => clearTimeout(poll))
/** A share (0–1) with the compared run's, as the report's line says it. */
const measureLine = (value: number | null, questions: number) => SKILL.measureValue(formatRatio(value), formatNumber(questions))

// Sharing (§3.6): the departments whose assistants may link the skill, with one save bar.
const departmentNames = ref<{ id: string; name: string }[]>([])
const shareIds = ref<string[]>([])
const sharesDirty = useDirty(() => ({ shares: [...shareIds.value].sort() }))
const shareCandidates = computed(() => departmentNames.value.filter((d) => d.id !== skill.data.value?.departmentId))
function fillShares(s: Skill | null): void {
  shareIds.value = (s?.sharedWith ?? []).map((x) => x.departmentId)
  sharesDirty.reset()
}
function toggleShare(id: string, on: boolean): void {
  shareIds.value = on ? [...new Set([...shareIds.value, id])] : shareIds.value.filter((x) => x !== id)
}
/** A refused share list, shown beside the departments (#1317): the refusal and, listed, the assistants it names (tools §3.6). */
const sharesRefusal = ref<{ message: string; assistants: string[] } | null>(null)
async function saveShares(): Promise<void> {
  busy.value = 'shares'
  sharesRefusal.value = null
  try {
    await api.skills.setShares(props.id, { departmentIds: shareIds.value, version: skill.data.value!.version })
    skill.data.value = await api.skills.get(props.id)
    ui.notify(SKILL.sharingSaved)
  } catch (e) {
    const problem = isApiError(e) ? e.problem : undefined
    const affected = Array.isArray(problem?.affected) ? (problem.affected as string[]) : []
    sharesRefusal.value = affected.length
      ? { message: ERROR_MESSAGES[String(problem?.code)] ?? problemMessage(e), assistants: affected }
      : { message: refusalLines(e).join(' '), assistants: [] }
  } finally {
    busy.value = ''
  }
}
const sharedEntry = (id: string) => skill.data.value?.sharedWith.find((x) => x.departmentId === id)
watch(() => skill.data.value, fillShares)
watch(shown, async (t) => {
  if (t === 'sharing' && departmentNames.value.length === 0) departmentNames.value = await api.organisation.departmentNames().catch(() => [])
}, { immediate: true })

useUnsavedGuard(() => dirty.dirty.value || sharesDirty.dirty.value)
function switchTab(next: Tab): void {
  const leaving = shown.value === 'draft' ? dirty.dirty.value : shown.value === 'sharing' ? sharesDirty.dirty.value : false
  if (next === shown.value || (leaving && !window.confirm(UNSAVED.switchTabKept))) return
  tab.value = next
}

// A refusal is of what was sent: it goes once the user edits (#1317).
watch(() => dirty.changes.value, () => {
  refusal.value = []
})

onMounted(load)
watch(() => props.id, () => {
  refusal.value = []
  validation.value = null
  void load()
})
</script>

<template>
  <AsyncState :loading="skill.loading.value && !skill.data.value" :error="skill.error.value" @retry="load">
    <template v-if="skill.data.value">
      <PageBreadcrumb :items="[{ label: PAGE.skills.title, to: { name: 'skills' } }]" />
      <PageHeader :title="skill.data.value.name" :help-tab="shown">
        <UiBadge :label="LEVEL_LABEL[skill.data.value.classification]" />
        <UiBadge v-if="served" tone="ok" :label="SKILL.servedVersion(served)" data-test="served" />
        <UiBadge v-else :dot="false" :label="SKILL.notServed" data-test="not-served" />
        <UiBadge v-if="hasDraft" :label="latest ? SKILL.draftBadge : SKILL.draftNew" data-test="draft-badge" />
        <UiBadge v-if="!skill.data.value.departmentId" tone="accent" :label="SKILL.platformBadge" />
        <UiBadge v-if="skill.data.value.shared" tone="accent" :label="SKILL.sharedBadge" />
        <template v-if="canEdit && hasDraft">
          <UiButton icon="fact_check" :loading="busy === 'validate'" :disabled="dirty.dirty.value" data-test="validate" @click="validate">{{ SKILL.validate }}</UiButton>
          <UiButton
            variant="primary" :disabled="dirty.dirty.value" :aria-describedby="dirty.dirty.value ? 'skill-publish-unsaved' : undefined" data-test="publish"
            @click="ask({ kind: 'publish' })"
          >
            {{ SKILL.publish }}
          </UiButton>
          <p v-if="dirty.dirty.value" id="skill-publish-unsaved" class="basis-full text-small text-fg-2 md:text-right" data-test="publish-unsaved">{{ UNSAVED.publishFirst }}</p>
        </template>
      </PageHeader>
      <p v-if="skill.data.value.shared" class="mb-4 text-fg-2" data-test="read-only">{{ SKILL.readOnly }}</p>
      <div v-if="refusal.length" role="alert" class="mb-4 rounded-control bg-danger-soft p-3 text-small text-danger" data-test="refusal">
        <p class="font-medium">{{ SKILL.refused }}</p>
        <ul class="ml-5 list-disc"><li v-for="line in refusal" :key="line">{{ line }}</li></ul>
      </div>
      <UiTabs id="skill" :model-value="shown" :tabs="tabs" :label="SKILL.tabsLabel" class="mb-6" @update:model-value="switchTab($event as Tab)" />

      <!-- Draft (tools design §3.6): one column of at most 680 px (§5.12 rule 3, 9), the checks above the fields. -->
      <div v-if="shown === 'draft'" id="skill-panel-draft" role="tabpanel" aria-labelledby="skill-tab-draft" class="grid max-w-[680px] gap-5" data-test="draft-form">
        <p class="text-fg-2" data-test="draft-lead">{{ draftLead }}</p>
        <UiCard v-if="warnings.length" :title="SKILL.warnings" data-test="warnings">
          <ul class="ml-5 list-disc text-warn"><li v-for="w in warnings" :key="w">{{ w }}</li></ul>
        </UiCard>
        <UiCard v-if="advice.length && !validation" :title="SKILL.advice" data-test="advice">
          <ul class="ml-5 list-disc text-fg-2"><li v-for="a in advice" :key="a">{{ a }}</li></ul>
        </UiCard>
        <UiCard v-if="validation" :title="SKILL.validate" data-test="validation">
          <p v-if="validation.valid" class="text-ok" role="status">{{ SKILL.valid }}</p>
          <template v-else>
            <p role="status">{{ SKILL.invalid }}</p>
            <ul class="ml-5 list-disc text-warn"><li v-for="p in validation.problems.map(problemText)" :key="p">{{ p }}</li></ul>
          </template>
          <template v-if="validation.advice.length">
            <p class="mt-3 font-medium">{{ SKILL.advice }}</p>
            <ul class="ml-5 list-disc text-fg-2"><li v-for="p in validation.advice.map(problemText)" :key="p">{{ p }}</li></ul>
          </template>
        </UiCard>
        <div class="grid gap-1">
          <TextAreaField
            id="skill-description" v-model="description" :label="SKILL.description" :hint="SKILL.descriptionHint" :rows="3" :disabled="readOnly"
          />
          <p class="text-small tabular text-fg-3" data-test="description-count">{{ SKILL.descriptionCount(formatNumber(description.length)) }}</p>
          <p v-if="description.length > SKILL_LIMITS.descriptionWarning" class="text-small text-warn" data-test="description-long">{{ SKILL.descriptionLong }}</p>
        </div>
        <div class="grid gap-1">
          <TextAreaField
            id="skill-instructions" v-model="instructions" :label="SKILL.instructions" :rows="14" mono :disabled="readOnly"
            :hint="SKILL.instructionsHint(formatNumber(tokens), formatNumber(instructions.length))"
          />
          <p v-if="instructions.length > SKILL_LIMITS.bodyWarning" class="text-small text-warn" data-test="instructions-long">{{ SKILL.instructionsLong }}</p>
        </div>
        <SelectField
          id="skill-level" v-model="classification" class="max-w-sm" :label="SKILL.level" :hint="SKILL.levelHint" :options="levelOptions"
          :disabled="readOnly"
        />
        <TextField id="skill-license" v-model="license" class="max-w-sm" :label="SKILL.license" :disabled="readOnly" />
        <SkillFiles v-model="files" :disabled="readOnly" />
        <section class="grid gap-1" data-test="tools" aria-labelledby="skill-tools">
          <h3 id="skill-tools" class="font-medium">{{ SKILL.tools }}</h3>
          <p class="text-fg-2">{{ draft?.toolIds.length ? SKILL.toolsLinked(draft.toolIds.length) : SKILL.toolsNone }}</p>
          <p class="text-small text-fg-3">{{ SKILL.toolsLater }}</p>
        </section>
        <SkillTestQuestions v-model="questions" :disabled="readOnly" />
        <SaveBar
          :changes="canEdit ? dirty.changes.value : 0" :saving="busy === 'save'" :consequence="SKILL.consequence(served)"
          @save="save" @discard="fill(draft)"
        />
      </div>

      <!-- Versions (§3.5): served, published and retired, newest first; the gate's report comes with B-96. -->
      <div v-else-if="shown === 'versions'" id="skill-panel-versions" role="tabpanel" aria-labelledby="skill-tab-versions" class="grid max-w-4xl gap-4">
        <p class="text-fg-2">{{ canEdit ? SKILL.versionsLead : SKILL.versionsLeadReadOnly }}</p>
        <DataTable
          :columns="versionColumns" :rows="skill.data.value.versions" :row-key="(v) => v.label" :caption="SKILL.tabs.versions"
          :empty-text="SKILL.noVersions" data-test="versions"
        >
          <template #cell-label="{ row }"><span class="font-medium tabular">{{ row.label }}</span></template>
          <template #cell-state="{ row }">
            <UiBadge v-if="row.served" tone="ok" :label="SKILL.servedState" />
            <UiBadge v-else :label="SKILL.versionStates[row.state] ?? row.state" />
          </template>
          <template #cell-by="{ row }">{{ actorText(row.publishedBy, row.publishedByName) }}</template>
          <template #cell-when="{ row }"><span class="tabular text-fg-2">{{ formatDateTime(row.publishedAt) }}</span></template>
          <template #cell-actions="{ row }">
            <template v-if="canEdit && servable(row as SkillVersionSummary)">
              <UiButton
                size="sm" class="mr-2" :data-test="`${forward(row as SkillVersionSummary) ? 'serve' : 'rollback'}-${row.label}`"
                @click="ask({ kind: forward(row as SkillVersionSummary) ? 'serve' : 'rollback', label: row.label })"
              >
                {{ forward(row as SkillVersionSummary) ? SKILL.serve : SKILL.rollBack }}
              </UiButton>
              <MenuButton
                size="sm" :label="SKILL.versionMenu(row.label)" :items="[{ key: 'retire', label: SKILL.retire, icon: 'archive', danger: true }]"
                :data-test="`version-menu-${row.label}`" @select="ask({ kind: 'retire', label: row.label })"
              />
            </template>
          </template>
        </DataTable>
        <section v-if="reportOptions.length" class="grid gap-3" aria-labelledby="skill-report" data-test="report">
          <div class="flex flex-wrap items-end justify-between gap-3">
            <h3 id="skill-report" class="font-medium">{{ SKILL.report }}</h3>
            <div class="flex flex-wrap items-end gap-2">
              <SelectField
                id="skill-report-version" :model-value="reportLabel ?? ''" class="w-40" :label="SKILL.reportVersion" :options="reportOptions"
                data-test="report-version" @update:model-value="reportLabel = $event"
              />
              <UiButton v-if="canEdit && reportVersion?.state === 'published'" icon="replay" :loading="busy === 'report'" data-test="run-again" @click="runAgain">
                {{ SKILL.runAgain }}
              </UiButton>
              <UiButton
                v-if="canEdit && report?.state === 'finished' && reportVersion && servable(reportVersion) && forward(reportVersion)" variant="primary"
                data-test="report-serve" @click="ask({ kind: 'serve', label: reportVersion.label })"
              >
                {{ SKILL.serveFromReport(reportVersion.label) }}
              </UiButton>
            </div>
          </div>
          <p v-if="reportMissing" class="text-fg-3" data-test="report-none">{{ SKILL.reportNone }}</p>
          <template v-else-if="report">
            <p v-if="report.state === 'running'" role="status" class="text-fg-2" data-test="report-running">{{ SKILL.reportRunning(formatNumber(report.questions)) }}</p>
            <template v-else>
              <p class="text-fg-2" data-test="report-finished">{{ SKILL.reportFinished(formatDateTime(report.finishedAt)) }} {{ SKILL.reportCompared(report.comparedVersion) }}</p>
              <p v-if="report.models.length === 0" class="text-fg-3" data-test="report-no-models">{{ SKILL.reportNoModels }}</p>
              <div class="grid gap-3 md:grid-cols-2">
                <UiCard v-for="m in report.models" :key="m.model" :title="SKILL.reportModel(m.model)" :data-test="`report-model-${m.model}`">
                  <dl class="grid gap-2 text-small">
                    <div>
                      <dt class="font-medium">{{ SKILL.retrieval }}</dt>
                      <dd v-if="m.retrieval.questions === 0" class="text-fg-3">{{ SKILL.noQuestions }}</dd>
                      <dd v-else-if="m.retrieval.tooFew" class="text-fg-3" data-test="retrieval-too-few">{{ SKILL.tooFew }}</dd>
                      <dd v-else data-test="retrieval">
                        {{ SKILL.retrievalValue(formatRatio(m.retrieval.recallAt10), formatDecimal(m.retrieval.mrr ?? 0, 2, 2)) }}
                        <span v-if="m.retrieval.comparedRecallAt10 !== null" class="text-fg-3">· {{ SKILL.compared(formatRatio(m.retrieval.comparedRecallAt10)) }}</span>
                      </dd>
                    </div>
                    <div>
                      <dt class="font-medium">{{ SKILL.toolUse }}</dt>
                      <dd v-if="m.toolUse.questions === 0" class="text-fg-3">{{ SKILL.noQuestions }}</dd>
                      <dd v-else data-test="tool-use">
                        {{ measureLine(m.toolUse.value, m.toolUse.questions) }}
                        <span v-if="m.toolUse.compared !== null" class="text-fg-3">· {{ SKILL.compared(formatRatio(m.toolUse.compared)) }}</span>
                      </dd>
                    </div>
                    <div>
                      <dt class="font-medium">{{ SKILL.restraint }}</dt>
                      <dd v-if="m.restraint.questions === 0" class="text-fg-3">{{ SKILL.noQuestions }}</dd>
                      <dd v-else data-test="restraint">
                        {{ measureLine(m.restraint.value, m.restraint.questions) }}
                        <span v-if="m.restraint.compared !== null" class="text-fg-3">· {{ SKILL.compared(formatRatio(m.restraint.compared)) }}</span>
                      </dd>
                    </div>
                  </dl>
                </UiCard>
              </div>
              <div v-if="report.models.length" class="grid gap-1" data-test="report-worse">
                <h4 class="font-medium">{{ SKILL.worse }}</h4>
                <p v-if="report.worse.length === 0" class="text-fg-3">{{ SKILL.worseNone }}</p>
                <ul v-else class="ml-5 list-disc text-warn">
                  <li v-for="w in report.worse" :key="`${w.question}-${w.model}-${w.measure}`">{{ SKILL.worseLine(w.question, w.model, SKILL.measures[w.measure] ?? w.measure) }}</li>
                </ul>
              </div>
            </template>
          </template>
        </section>
      </div>

      <!-- Sharing (§3.6): never widens tool access; a removal is refused while the department's assistants link the skill. -->
      <div v-else id="skill-panel-sharing" role="tabpanel" aria-labelledby="skill-tab-sharing" class="grid max-w-[680px] gap-4">
        <p class="text-fg-2">{{ SKILL.sharingLead }}</p>
        <p v-if="shareCandidates.length === 0" class="text-fg-3">{{ SKILL.sharingNone }}</p>
        <fieldset v-else class="grid gap-1" data-test="shares">
          <legend class="sr-only">{{ SKILL.tabs.sharing }}</legend>
          <CheckField
            v-for="d in shareCandidates" :key="d.id" :model-value="shareIds.includes(d.id)" :label="d.name"
            :description="sharedEntry(d.id) ? SKILL.sharedBy(actorText(sharedEntry(d.id)!.sharedBy, sharedEntry(d.id)!.sharedByName), formatDate(sharedEntry(d.id)!.sharedAt)) : undefined"
            @update:model-value="toggleShare(d.id, $event)"
          />
        </fieldset>
        <div v-if="sharesRefusal" role="alert" class="rounded-control bg-danger-soft p-3 text-small text-danger" data-test="shares-refusal">
          <p class="font-medium">{{ sharesRefusal.message }}</p>
          <ul v-if="sharesRefusal.assistants.length" class="ml-5 list-disc"><li v-for="a in sharesRefusal.assistants" :key="a">{{ a }}</li></ul>
        </div>
        <SaveBar :changes="sharesDirty.changes.value" :saving="busy === 'shares'" @save="saveShares" @discard="fillShares(skill.data.value); sharesRefusal = null" />
      </div>

      <UiDialog :open="pending !== null" :title="pendingText.title" :description="pendingText.consequence" @update:open="!$event && (pending = null)">
        <TextField
          v-if="pending?.kind === 'publish'" id="skill-version-label" v-model="versionLabel" short :label="SKILL.publishLabel"
          :hint="SKILL.publishLabelHint(latest)" :error="versionLabelError" data-test="version-label"
        />
        <p v-if="pending?.kind === 'publish' && estimateText" class="text-small text-fg-2" data-test="gate-estimate">{{ estimateText }}</p>
        <div v-if="pendingRefusal.length" role="alert" class="rounded-control bg-danger-soft p-3 text-small text-danger" data-test="dialog-refusal">
          <ul class="ml-5 list-disc"><li v-for="line in pendingRefusal" :key="line">{{ line }}</li></ul>
        </div>
        <template #actions>
          <UiButton @click="pending = null">{{ COMMON.cancel }}</UiButton>
          <UiButton
            :variant="pending?.kind === 'retire' ? 'danger-solid' : 'primary'" :loading="pendingBusy" data-test="dialog-confirm" @click="confirmPending"
          >
            {{ pendingText.confirm }}
          </UiButton>
        </template>
      </UiDialog>
    </template>
  </AsyncState>
</template>
