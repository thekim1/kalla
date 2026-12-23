<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { api } from '@/api'
import { useDirty } from '@/composables/useDirty'
import { useUnsavedGuard } from '@/composables/useUnsavedGuard'
import { useMedia } from '@/composables/useMedia'
import { useTabQuery } from '@/composables/useTabQuery'
import { usePageObjectName, usePageObjectReload } from '@/composables/useAssistantContext'
import { usePageWide } from '@/composables/usePageWide'
import { ApiError } from '@/api/client'
import type {
  CostQuery,
  Assistant, AssistantCopyResult, AssistantDraft, AssistantVersion, AssistantVersionSummary, ClientSummary, CollectionLink, CollectionSummary, DataProtectionPolicy,
  GatewayModel, GeneralKnowledge, SkillLink, VersionDiff,
} from '@/api/types'
import ConfirmDialog from '@/components/ui/ConfirmDialog.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import TextField from '@/components/ui/TextField.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import CheckField from '@/components/ui/CheckField.vue'
import InlineError from '@/components/ui/InlineError.vue'
import PageBreadcrumb from '@/components/layout/PageBreadcrumb.vue'
import MenuButton, { type MenuItem } from '@/components/ui/MenuButton.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import SaveBar from '@/components/ui/SaveBar.vue'
import CopyValue from '@/platform/CopyValue.vue'
import SelectField from '@/components/ui/SelectField.vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiCard from '@/components/ui/UiCard.vue'
import UiDialog from '@/components/ui/UiDialog.vue'
import UiTabs from '@/components/ui/UiTabs.vue'
import { useLoadable } from '@/stores/loadable'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import ExplainAccess from '@/components/assistants/ExplainAccess.vue'
import KnowledgeLinks from '@/components/assistants/KnowledgeLinks.vue'
import SkillLinks from '@/components/assistants/SkillLinks.vue'
import ToolLinks from '@/components/assistants/ToolLinks.vue'
import AgentLimitsFields from '@/components/assistants/AgentLimitsFields.vue'
import { AGENT_LIMITS, LIMIT_FIELDS, limitsOf, readLimits, type LimitField } from '@/utils/tools'
import AssistantCopyDrawer from '@/components/assistants/AssistantCopyDrawer.vue'
import AssistantEditDrawer from '@/components/assistants/AssistantEditDrawer.vue'
import PublishDraftDialog from '@/components/assistants/PublishDraftDialog.vue'
import VersionDiffView from '@/components/assistants/VersionDiffView.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import AssistantTestPanel from '@/components/assistants/AssistantTestPanel.vue'
import AssistantTestsTab from '@/components/assistants/AssistantTestsTab.vue'
import AssistantUsageCard from '@/components/assistants/AssistantUsageCard.vue'
import { GENERAL_KNOWLEDGE_LEVELS, useAssistantTest } from '@/components/assistants/useAssistantTest'
import TestQuestionDrawer from '@/components/assistants/TestQuestionDrawer.vue'
import AnswerEvaluationCard from '@/components/assistants/AnswerEvaluationCard.vue'
import ContentGapsCard from '@/components/assistants/ContentGapsCard.vue'
import CostCard from '@/components/costs/CostCard.vue'
import { withoutUsers } from '@/components/sources/closed'
import KeyBudgetStatus from '@/components/gateway/KeyBudgetStatus.vue'
import KeyUnavailableBadge from '@/components/gateway/KeyUnavailableBadge.vue'
import { actorText, formatDateTime, formatNumber } from '@/utils/format'
import { ASSISTANT, ASSISTANT_SKILLS, ASSISTANT_TESTS, ASSISTANT_TOOLS, CHANGED_ELSEWHERE, CLOSED, COMMON, DELETE, EDIT_DRAWER, LEVEL_LABEL, MENU, MODEL_AVAILABILITY, MOVE_DEPARTMENT, PAGE, UNSAVED, USAGE, notAvailableText } from '@/utils/labels'
import MoveDepartmentDrawer from '@/components/organisation/MoveDepartmentDrawer.vue'
import { ERROR_MESSAGES, formatMessage } from '@/utils/messages'
import { problemMessage } from '@/utils/problem'

// The assistant (admin design §5.5.4, §5.4 steps 9–12): the draft (model, instructions, knowledge bases) with the V-rule
// warnings and the test panel beside it (POST /api/assistants/{id}/test, nothing stored), Publish draft (V34, V8 at the
// gateway), the apps and the storage on Access (history mode and retention within the level's policy, V10), Versions with
// Restore (an earlier version published again as a new one), and Archive / Unarchive in the header's ⋯ menu.
// The five tabs (§5.5.4, UX pass UX3 C): Build (the draft and the test panel beside it), Quality, Versions, Access and Usage.
type Tab = 'build' | 'quality' | 'versions' | 'access' | 'usage'
const props = defineProps<{ id: string }>()
const auth = useAuthStore()
const ui = useUiStore()
const router = useRouter()
const assistant = useLoadable<Assistant | null>(null)
usePageObjectName('assistant', () => props.id, () => assistant.data.value?.name)
const { changedElsewhere, reloadNow: reloadChanged } = usePageObjectReload(() => props.id, load, () => draftDirty.dirty.value || audienceDirty.dirty.value || storageDirty.dirty.value)
/** The tab is kept in `?tab=`, so a reload or a link opens it. */
const TABS: [Tab, ...Tab[]] = ['build', 'quality', 'versions', 'access', 'usage']
// The seven tabs' old values open the tab their content moved to (bookmarks keep working).
const tab = useTabQuery<Tab>(TABS, {
  draft: 'build', test: 'build', 'test-questions': 'quality', statistics: 'usage', audience: 'access', storage: 'access',
})
/** The Usage tab's Cost card (admin design §8.6). */
const assistantCosts = (query: CostQuery) => api.costs.assistant(props.id, query)
const draft = ref<AssistantDraft | null>(null)
const models = ref<GatewayModel[]>([])
const collections = ref<CollectionSummary[]>([])
/** The knowledge bases an assistant of its department may link (the picker's list). */
const linkable = ref<CollectionSummary[]>([])
/** The knowledge base list has been read (or failed): until then the draft's links show a busy line, not ids. */
const collectionsLoaded = ref(false)
const clients = ref<ClientSummary[]>([])
const model = ref('')
const prompt = ref('')
// The knowledge links with their topics (admin design §5.5.4): own and shared knowledge bases.
const links = ref<CollectionLink[]>([])
// The linked skills in link order with their excluded tools (admin design §5.5.4; tools design §5.1 layer 3, B-88).
const skillLinks = ref<SkillLink[]>([])
/** Tools linked directly (B-105, B-98): picked on the Build tab; they count for Uses tools. */
const toolLinks = ref<{ toolId: string }[]>([])
const directTools = computed(() => toolLinks.value.length)
/** The agent loop's limits (tools design §6.5), as text in the form; saved with the draft through PUT …/limits. */
const limitValues = ref<Record<LimitField, string>>(limitText(null))
const limitErrors = ref<Partial<Record<LimitField, string>>>({})
let loadedLimits = ''
/** Shown once the assistant links a tool or a skill, or its draft already has limits. */
const hasStoredLimits = ref(false)
const showLimits = computed(() => toolLinks.value.length > 0 || skillLinks.value.length > 0 || hasStoredLimits.value)

function limitText(limits: ReturnType<typeof limitsOf>): Record<LimitField, string> {
  const l = limits ?? AGENT_LIMITS.defaults
  return Object.fromEntries(LIMIT_FIELDS.map((f) => [f, String(l[f])])) as Record<LimitField, string>
}
// The versioned query steps and not-found texts are kept as loaded and sent back whole; the form edits only answer.generalKnowledge.
const querySteps = ref<Record<string, unknown>>({})
const notFound = ref<Record<string, unknown>>({})
const generalKnowledge = ref<GeneralKnowledge>('off')
// The query settings under "Advanced" (admin design §5.5.4; chat design §5–§6, V17); empty = the key is left out.
// Answer length (Decisions "Answer length from the model"): each limit has "Use the model's limit", checked by default and
// stored as no value; unchecked, a number up to the model's limit (V17; a wide bound when the mirror does not know it).
const advanced = ref({
  topK: '', rerank: '', condense: true, maxMessages: '', useModelOutput: true, maxOutputTokens: '', useModelContext: true, contextTokens: '',
  temperature: '', language: '',
})
const advancedErrors = ref<Record<string, string | undefined>>({})
const UNKNOWN_OUTPUT_LIMIT = 1_000_000
const UNKNOWN_CONTEXT_WINDOW = 1_048_576
const chosenModel = computed(() => models.value.find((m) => m.name === model.value))
// The platform ceiling (Settings.Chat.maxAnswerTokens, chat §6.3): shown when it is lower than the model's limit or that is unknown.
const answerCeiling = computed(() => {
  const ceiling = assistant.data.value?.maxAnswerTokens ?? null
  const own = chosenModel.value?.maxOutputTokens ?? null
  return ceiling !== null && (own === null || ceiling < own) ? ceiling : null
})
const limits = computed(() => ({
  topK: [1, 50],
  maxMessages: [0, 20],
  maxOutputTokens: [64, Math.min(chosenModel.value?.maxOutputTokens ?? UNKNOWN_OUTPUT_LIMIT, assistant.data.value?.maxAnswerTokens ?? UNKNOWN_OUTPUT_LIMIT)],
  contextTokens: [4096, chosenModel.value?.contextWindow ?? UNKNOWN_CONTEXT_WINDOW],
  temperature: [0, 1],
}) as const)
const limitHint = (tokens: number | null | undefined) => (tokens ? ASSISTANT.modelLimit(formatNumber(tokens)) : ASSISTANT.modelLimitUnknown)
const languageOptions = ['', 'auto', 'sv'].map((v) => ({ value: v, label: ASSISTANT.languages[v]! }))
const audience = ref<string[]>([])
/** The tested version's saved level: the draft's, else the published version's (the panel tests the draft when there is one). */
const testedLevel = computed(() => levelOf(querySteps.value))
// The test panel's state (§4.9): the page's, so the panel keeps its answer when it moves (beside, folded, the phone's sheet).
const tester = useAssistantTest(() => props.id, testedLevel)
/**
 * The panel's place (§5.5.4 *Build*): beside the draft from 1,280 px of room (the viewport less a docked admin assistant
 * panel), folded under it below, a full-height sheet on a phone.
 */
const wide = usePageWide(1280)
// The phone is below Tailwind's md (768 px), as for the save bar's Try the draft and the shell's bottom menu.
const phone = useMedia('(max-width: 767px)')
const trying = ref(false)
/** The question *Save as test question* opens the drawer with. */
const questionToSave = ref('')
const busy = ref<'' | 'save' | 'access' | 'unarchive'>('')
const versions = ref<AssistantVersionSummary[] | null>(null)
const restoring = ref<number | null>(null)
const archiving = ref(false)
// Edit (§5.5.4, #446): the own fields, the level included.
const editing = ref(false)
const policy = ref<DataProtectionPolicy | null>(null)
const historyMode = ref('none')
const retentionDays = ref('90')
const retentionError = ref<string | undefined>(undefined)
const error = ref<unknown>(null)
const canEdit = computed(() => auth.can('edit'))
/** The test panel's route needs Edit or EditSkills (§3.3: the skill editor tests too); other roles see it with Test disabled (#1260). */
const canTest = computed(() => auth.can('edit-or-edit-skills'))
/** The Usage tab's Use card reads the feedback summary, which needs the feedback policy (§3.4); other roles get a line instead. */
const canReadFeedback = computed(() => auth.can('feedback'))
// Change department (#811): platform admins only.
const canMove = computed(() => auth.can('admin'))
const moving = ref(false)
const canManage = computed(() => auth.can('manage'))
// Delete (Decisions "Deleting knowledge bases, sources and assistants"; admin §5.5): Manage, from any state, the name typed;
// the dialog names the apps it is offered to and its questions of the last 7 days (the list row's count).
const deleting = ref(false)
const questions7d = ref<number | null>(null)
async function openDelete(): Promise<void> {
  const current = assistant.data.value!
  questions7d.value = await api.assistants.list({ q: current.slug, pageSize: 50 })
    .then((page) => page.items.find((a) => a.id === current.id)?.questions7d ?? null)
    .catch(() => null)
  deleting.value = true
}
async function deleteAssistant(): Promise<void> {
  const deleted = assistant.data.value!
  await api.assistants.remove(deleted.id, deleted.version)
  ui.notify(DELETE.assistantDeleted(deleted.name))
  // The assistant is gone, and its unsaved changes with it: no question on the way out.
  draftDirty.reset()
  audienceDirty.reset()
  storageDirty.reset()
  void router.push({ name: 'assistants' })
}

const tabs = [
  { value: 'build' as const, label: ASSISTANT.tabs.build },
  { value: 'quality' as const, label: ASSISTANT.tabs.quality },
  { value: 'versions' as const, label: ASSISTANT.tabs.versions },
  { value: 'access' as const, label: ASSISTANT.tabs.access },
  { value: 'usage' as const, label: ASSISTANT.tabs.usage },
]
const versionColumns: Column[] = [
  { key: 'number', label: ASSISTANT.version },
  { key: 'state', label: ASSISTANT.versionState },
  { key: 'by', label: ASSISTANT.versionBy },
  { key: 'when', label: ASSISTANT.versionWhen },
  { key: 'actions', label: ASSISTANT.restore, hideLabel: true, align: 'right' },
]
const archived = computed(() => assistant.data.value?.state === 'archived')
const headerMenu = computed<MenuItem[]>(() => [
  // On a phone Compare with published moves from the header into the sheet (§5.12, On a phone).
  ...(assistant.data.value?.draft && assistant.data.value.publishedVersion
    ? [{ key: 'compare', label: ASSISTANT.compareWithPublished, icon: 'difference', phoneOnly: true }]
    : []),
  ...(canEdit.value
    ? [
        { key: 'edit', label: MENU.editNameAndContact, icon: 'edit' },
        { key: 'copy', label: ASSISTANT.copy, icon: 'content_copy' },
        ...(canMove.value ? [{ key: 'move', label: MOVE_DEPARTMENT.action, icon: 'swap_horiz' }] : []),
        archived.value ? { key: 'unarchive', label: ASSISTANT.unarchive, icon: 'unarchive' } : { key: 'archive', label: ASSISTANT.archive, icon: 'archive' },
      ]
    : []),
  ...(canManage.value ? [{ key: 'delete', label: MENU.delete, icon: 'delete', danger: true }] : []),
])
function onHeaderMenu(key: string): void {
  if (key === 'compare') compare(assistant.data.value!.publishedVersion!)
  else if (key === 'edit') editing.value = true
  else if (key === 'copy') copying.value = true
  else if (key === 'move') moving.value = true
  else if (key === 'archive') archiving.value = true
  else if (key === 'unarchive') void unarchive()
  else if (key === 'delete') void openDelete()
}
// V36 (#445): general knowledge on a public assistant shows a warning and needs one extra confirmation to publish.
const publicLevel = computed(() => assistant.data.value?.classification === 'public')
const historyOptions = computed(() =>
  (policy.value?.allowedHistoryModes ?? [assistant.data.value?.historyMode ?? 'none']).map((m) => ({ value: m, label: ASSISTANT.historyModes[m] ?? m })),
)
const restorable = (v: AssistantVersionSummary) => v.state === 'superseded'
// Rerank is optional (B-16): a reranker can be chosen only while the platform has a model for it; with none the choice is
// disabled with a hint. A stored choice without a model stays visible and selected (answers then use the plain ranking).
const rerankers = computed<string[]>(() => assistant.data.value?.rerankers ?? [])
const rerankOptions = computed(() =>
  ['', 'chat', 'gateway'].map((v) => ({ value: v, label: ASSISTANT.rerankOptions[v]!, disabled: v !== '' && v !== advanced.value.rerank && !rerankers.value.includes(v) })),
)
const rerankHint = computed(() => {
  if (advanced.value.rerank && !rerankers.value.includes(advanced.value.rerank)) return ASSISTANT.rerankMissing
  return rerankers.value.length === 0 ? ASSISTANT.rerankNone : ASSISTANT.rerankHint
})
const rerankOf = (v: unknown): string => (v === 'chat' || v === 'gateway' ? v : '')
// #447: a model the key may not use at the assistant's ceiling is greyed out; unknown availability keeps every model choosable.
// The response says whose list it is: the assistant's own key's, or the platform's, also while the gateway does not check keys.
const modelOptions = computed(() => [
  { value: '', label: ASSISTANT.noModel },
  ...models.value.filter((m) => m.modelKind === 'chat').map((m) => ({
    value: m.name, label: m.available === false ? `${m.name} — ${notAvailableText(m)}` : m.name, disabled: m.available === false,
  })),
])
const modelHint = computed(() => {
  const chat = models.value.filter((m) => m.modelKind === 'chat')
  return chat.length && chat.every((m) => m.available == null) ? `${ASSISTANT.modelHint} ${MODEL_AVAILABILITY.unknown}` : ASSISTANT.modelHint
})
/** §5.4 step 13: once published, a link to each audience client's own UI (`PortalUrl`), where the model has its slug. */
const portals = computed(() =>
  assistant.data.value?.publishedVersion && !archived.value
    ? clients.value.filter((c) => c.portalUrl && assistant.data.value!.audienceClientIds.includes(c.id))
    : [],
)
/** "Who can use it" (admin design §5.5.4): the saved audience in plain words. */
const whoCanUse = computed(() =>
  clients.value.filter((c) => assistant.data.value?.audienceClientIds.includes(c.id)).map((c) => (ASSISTANT.whoByKind[c.kind] ?? ASSISTANT.whoFallback)(c.name)),
)
/** The draft form's lead on Build (admin design §5.5.4 Wording): what saving does in the assistant's current state. */
const draftLead = computed(() => {
  const a = assistant.data.value
  if (!a?.publishedVersion) return ASSISTANT.draftLead.unpublished
  return a.draft ? ASSISTANT.draftLead.changed(a.publishedVersion) : ASSISTANT.draftLead.published(a.publishedVersion)
})
const warnings = computed(() =>
  (draft.value?.warnings ?? []).map((w) => formatMessage(ERROR_MESSAGES[w.code] ?? w.code, w.params ?? undefined) + (w.affected.length ? ` (${w.affected.join(', ')})` : '')),
)

type Settings = Pick<AssistantVersion, 'gatewayModel' | 'systemPrompt' | 'collectionLinks' | 'querySteps' | 'notFound' | 'skills' | 'tools'>

function levelOf(steps: Record<string, unknown> | undefined): GeneralKnowledge {
  const value = (steps?.answer as Record<string, unknown> | undefined)?.generalKnowledge
  return GENERAL_KNOWLEDGE_LEVELS.includes(value as GeneralKnowledge) ? (value as GeneralKnowledge) : 'off'
}

let filledFrom: [AssistantDraft | null, Settings | null] = [null, null]
function fill(d: AssistantDraft | null, base: Settings | null = null): void {
  filledFrom = [d, base]
  draft.value = d
  const s = d ?? base
  model.value = s?.gatewayModel ?? ''
  prompt.value = s?.systemPrompt ?? ''
  links.value = (s?.collectionLinks ?? []).map((l) => ({ collectionId: l.collectionId, tags: [...l.tags] }))
  toolLinks.value = (s?.tools ?? []).map((t) => ({ toolId: t.toolId }))
  const stored = limitsOf(s?.querySteps)
  hasStoredLimits.value = stored !== null
  limitValues.value = limitText(stored)
  loadedLimits = JSON.stringify(limitValues.value)
  limitErrors.value = {}
  skillLinks.value = (s?.skills ?? []).map((l) => ({ skillId: l.skillId, excludedToolIds: [...l.excludedToolIds] }))
  querySteps.value = { ...(s?.querySteps ?? {}) }
  notFound.value = { ...(s?.notFound ?? {}) }
  generalKnowledge.value = levelOf(s?.querySteps)
  const steps = (s?.querySteps ?? {}) as Record<string, Record<string, unknown> | undefined>
  const text = (v: unknown) => (typeof v === 'number' ? String(v) : '')
  advanced.value = {
    topK: text(steps.retrieval?.topK),
    rerank: rerankOf(steps.retrieval?.rerank), condense: steps.condense?.enabled !== false,
    maxMessages: text(steps.history?.maxMessages),
    useModelOutput: typeof steps.answer?.maxOutputTokens !== 'number', maxOutputTokens: text(steps.answer?.maxOutputTokens),
    useModelContext: typeof steps.answer?.contextTokens !== 'number', contextTokens: text(steps.answer?.contextTokens),
    temperature: text(steps.answer?.temperature),
    language: typeof steps.answer?.language === 'string' ? steps.answer.language : '',
  }
  advancedErrors.value = {}
  draftDirty.reset()
}

/** Checks the Advanced fields; true when every one is empty or in range. */
function checkAdvanced(): boolean {
  const errors: Record<string, string | undefined> = {}
  for (const [key, [min, max]] of Object.entries(limits.value) as [keyof typeof limits.value, readonly [number, number]][]) {
    if ((key === 'maxOutputTokens' && advanced.value.useModelOutput) || (key === 'contextTokens' && advanced.value.useModelContext)) continue
    const raw = advanced.value[key].trim().replace(',', '.')
    const value = Number(raw)
    const whole = key !== 'temperature'
    if (raw && (Number.isNaN(value) || value < min || value > max || (whole && !Number.isInteger(value)))) errors[key] = ASSISTANT.rangeInvalid(min, max)
  }
  advancedErrors.value = errors
  return Object.values(errors).every((e) => !e)
}

function stepsToSave(): Record<string, unknown> {
  const part = (name: string) => ({ ...((querySteps.value[name] as Record<string, unknown> | undefined) ?? {}) })
  const set = (target: Record<string, unknown>, key: string, raw: string) => {
    const text = raw.trim().replace(',', '.')
    if (text) target[key] = Number(text)
    else delete target[key]
  }
  const retrieval = part('retrieval')
  const history = part('history')
  const answer: Record<string, unknown> = { ...part('answer'), generalKnowledge: generalKnowledge.value }
  const condense = { ...part('condense'), enabled: advanced.value.condense }
  set(retrieval, 'topK', advanced.value.topK)
  // Rerank is off unless a reranker is chosen (Decisions "Rerank pulled forward", B-16); only an explicit choice is stored.
  if (advanced.value.rerank) retrieval.rerank = advanced.value.rerank
  else delete retrieval.rerank
  set(history, 'maxMessages', advanced.value.maxMessages)
  // Checked: no value, so the version follows its model's limit (also after a model change).
  set(answer, 'maxOutputTokens', advanced.value.useModelOutput ? '' : advanced.value.maxOutputTokens)
  set(answer, 'contextTokens', advanced.value.useModelContext ? '' : advanced.value.contextTokens)
  set(answer, 'temperature', advanced.value.temperature)
  if (advanced.value.language) answer.language = advanced.value.language
  else delete answer.language
  const steps: Record<string, unknown> = { ...querySteps.value, answer }
  for (const [name, value] of [['retrieval', retrieval], ['history', history]] as const) {
    if (Object.keys(value).length) steps[name] = value
    else delete steps[name]
  }
  // Follow-up rewriting is on unless turned off (chat design §5); only an explicit choice is stored.
  if (advanced.value.condense && !('condense' in querySteps.value)) delete steps.condense
  else steps.condense = condense
  return steps
}

// One save bar per form (admin design §5.12 rule 7, B-77): the draft, Audience and Storage each count their unsaved
// changes against what was loaded or saved, and leaving with any asks first.
const draftDirty = useDirty(() => ({
  model: model.value, prompt: prompt.value, links: links.value, skills: skillLinks.value, notFound: notFound.value, generalKnowledge: generalKnowledge.value, advanced: advanced.value,
  tools: toolLinks.value, limits: limitValues.value,
}))
/** A ticked app with one key for all its users, on an assistant that answers from a website that isn't open to everyone. */
const closedApps = computed(() => {
  const hosts = assistant.data.value?.closedHosts ?? []
  return hosts.length === 0 ? [] : clients.value.filter((c) => audience.value.includes(c.id) && withoutUsers(c.kind)).map((c) => CLOSED.appWithoutUsers(c.name, CLOSED.hosts(hosts)))
})
const audienceDirty = useDirty(() => ({ audience: [...audience.value].sort() }))
const storageDirty = useDirty(() => ({ historyMode: historyMode.value, retentionDays: retentionDays.value.trim() }))
function fillAccess(a: Assistant): void {
  audience.value = [...a.audienceClientIds]
  historyMode.value = a.historyMode
  retentionDays.value = String(a.retentionDays)
  retentionError.value = undefined
  audienceDirty.reset()
  storageDirty.reset()
}
// Access is one story with one save bar: the audience and the storage count together (§5.5.4 *Access*).
const accessChanges = computed(() => audienceDirty.changes.value + storageDirty.changes.value)
const tabDirty = (t: string) => (t === 'build' ? draftDirty.dirty.value : t === 'access' ? accessChanges.value > 0 : false)
/** A tab change with unsaved changes on the tab asks first (§5.12, *Saving*); the changes stay for a return. */
const confirmTabChange = () => !tabDirty(tab.value) || window.confirm(UNSAVED.switchTabKept)
useUnsavedGuard(() => draftDirty.dirty.value || audienceDirty.dirty.value || storageDirty.dirty.value, {
  current: () => tab.value,
  of: (r) => (TABS.includes(r.query.tab as Tab) ? (r.query.tab as Tab) : TABS[0]),
  confirm: confirmTabChange,
})
function switchTab(next: Tab): void {
  if (next === tab.value || !confirmTabChange()) return
  tab.value = next
}
const discardDraft = () => fill(...filledFrom)
const draftConsequence = computed(() => {
  const n = assistant.data.value?.publishedVersion
  return n ? UNSAVED.draftConsequence(n) : UNSAVED.firstDraftConsequence
})

async function fillFrom(a: Assistant): Promise<void> {
  if (a.draft) fill(await api.assistants.draft(props.id).catch(() => null))
  else fill(null, a.publishedVersion ? await api.assistants.version(props.id, a.publishedVersion).catch(() => null) : null)
}

function toggle(list: string[], id: string, on: boolean): string[] {
  return on ? [...new Set([...list, id])] : list.filter((x) => x !== id)
}

async function load(): Promise<void> {
  const a = await assistant.run(() => api.assistants.get(props.id))
  if (!a) return
  fillAccess(a)
  await fillFrom(a)
  // The picker's knowledge bases are the assistant's department's and those shared with it (§5.5.4, V11; #1260), not the
  // caller's: a platform admin reads every department's, which an assistant of another may not link. The names of the links
  // come from the caller's list, so a link the department can no longer use still shows its name.
  ;[models.value, collections.value, linkable.value, clients.value] = await Promise.all([
    api.gateway.models(a.classification, a.gatewayKeyId).catch(() => []),
    api.collections.list({ pageSize: 200, view: 'all' }).then((p) => p.items).catch(() => []),
    canEdit.value ? api.collections.list({ pageSize: 200, view: 'all', departmentId: a.departmentId }).then((p) => p.items).catch(() => []) : Promise.resolve([]),
    // The apps an assistant can be offered to: without admin-console, the test panel's own client (#1260).
    api.clients.list({ apps: true }).catch(() => []),
  ])
  collectionsLoaded.value = true
  // Opened on Versions or Access (a link or a reload): the tab watch fires only on a change.
  openTab(tab.value)
}

async function run(kind: typeof busy.value, action: () => Promise<void>): Promise<void> {
  busy.value = kind
  error.value = null
  try {
    await action()
  } catch (e) {
    error.value = e
  } finally {
    busy.value = ''
  }
}

/** The limits to save with the draft: null when unchanged; false when a value is out of range (shown on its field). */
function limitsToSave(): ReturnType<typeof readLimits>['limits'] | false {
  if (JSON.stringify(limitValues.value) === loadedLimits) return null
  const { limits, errors } = readLimits(limitValues.value, auth.can('admin'))
  limitErrors.value = Object.fromEntries(Object.entries(errors).map(([f, [min, max]]) => [f, ASSISTANT_TOOLS.limitInvalid(String(min), String(max))]))
  return limits ?? false
}

const saveDraft = () => run('save', async () => {
  if (!checkAdvanced()) return
  const limits = limitsToSave()
  if (limits === false) return
  let saved = await api.assistants.saveDraft(props.id, {
    gatewayModel: model.value || null, systemPrompt: prompt.value, collectionLinks: links.value, skills: skillLinks.value, tools: toolLinks.value,
    querySteps: stepsToSave(), notFound: notFound.value, version: draft.value?.version ?? null,
  })
  // The limits are written only by PUT …/limits (tools design §6.5), on the draft just saved.
  if (limits) saved = await api.assistants.limits(props.id, { ...limits, version: saved.version })
  fill(saved)
  assistant.data.value = await api.assistants.get(props.id)
  ui.notify(ASSISTANT.draftSaved)
})

/**
 * V36 (#445): general knowledge on a public assistant needs an explicit confirmation. The API answers 409
 * general_knowledge_public_unconfirmed; ask once and resend with the flag (false: the user declined).
 */
async function withGeneralKnowledgeConfirmation<T>(send: (confirm: boolean) => Promise<T>): Promise<T | null> {
  try {
    return await send(false)
  } catch (e) {
    if (!(e instanceof ApiError) || e.problem?.code !== 'general_knowledge_public_unconfirmed') throw e
    if (!window.confirm(ASSISTANT.generalKnowledgeConfirm)) return null
    return await send(true)
  }
}

// A draft started before a restore answers 409 draft_base_changed with the diff against the published version (B-56): the
// dialog shows it, and Publish anyway sends the confirmation.
const baseDiff = ref<VersionDiff | null>(null)

// Publish draft opens its dialog (B-82): the diff, the warnings, V36's confirmation and the test run's cost. The
// confirmation chosen there goes with a later "Publish anyway" too.
const publishing = ref(false)
let confirmedGeneralKnowledge = false
const needsGeneralKnowledgeConfirmation = computed(() => publicLevel.value && levelOf(draft.value?.querySteps) !== 'off')

async function publishDraft(confirmBaseChanged: boolean, confirmGeneralKnowledge = confirmedGeneralKnowledge): Promise<void> {
  const a = assistant.data.value!
  const published = await api.assistants.publish(props.id, { version: a.version, draftVersion: a.draft!.version, confirmBaseChanged, confirmGeneralKnowledge })
  assistant.data.value = published
  fill(null, draft.value)
  if (versions.value) await loadVersions()
  ui.notify(ASSISTANT.published(assistant.data.value.publishedVersion ?? 0))
}

/** The dialog's action: a draft started before a restore answers 409 draft_base_changed and moves to that dialog. */
async function publishFromDialog(confirmGeneralKnowledge: boolean): Promise<void> {
  confirmedGeneralKnowledge = confirmGeneralKnowledge
  try {
    await publishDraft(false, confirmGeneralKnowledge)
  } catch (e) {
    if (!(e instanceof ApiError) || e.problem?.code !== 'draft_base_changed' || !e.problem.diff) throw e
    baseDiff.value = e.problem.diff as VersionDiff
  }
}

// Compare (B-56): a version against the draft, else against the published version.
const comparing = ref<number | null>(null)
const comparison = useLoadable<VersionDiff | null>(null)
const compareTarget = computed<number | 'draft' | null>(() =>
  assistant.data.value?.draft ? 'draft' : (assistant.data.value?.publishedVersion ?? null))
const comparable = (v: AssistantVersionSummary) => compareTarget.value !== null && v.state !== 'draft' && v.number !== compareTarget.value

function compare(number: number): void {
  comparing.value = number
  void comparison.run(() => api.assistants.diff(props.id, number, compareTarget.value!))
}

function saveQuestion(question: string): void {
  questionToSave.value = question
  savingQuestion.value = true
}

/** Access's save bar: the audience and the storage, each saved when it has changes, the storage checked first. */
const saveAccess = () => run('access', async () => {
  const storage = storageDirty.dirty.value
  if (storage && !checkRetention()) return
  if (audienceDirty.dirty.value) {
    // Only the apps the tab lists: a client it does not show (the test panel's own, held from before) is refused by the API
    // and could not be unticked here. A change needs a tick, so the list was read.
    const listed = audience.value.filter((id) => clients.value.some((c) => c.id === id))
    assistant.data.value = await api.assistants.audiences(props.id, { clientIds: listed, version: assistant.data.value!.version })
    audienceDirty.reset()
    ui.notify(ASSISTANT.audienceSaved)
  }
  if (storage) await saveStorage()
})

async function loadVersions(): Promise<void> {
  versions.value = await api.assistants.versions(props.id).catch((e) => {
    error.value = e
    return []
  })
}

async function loadPolicy(): Promise<void> {
  if (policy.value || !assistant.data.value) return
  policy.value = await api.dataProtection.get(assistant.data.value.classification).catch(() => null)
}

// Availability is per ceiling (#447): ask again when the assistant's level changes.
// B-43: and when its gateway key changes, since the list is then the key's.
watch(() => [assistant.data.value?.classification, assistant.data.value?.gatewayKeyId] as const, async ([level, key], before) => {
  if (!level || !before?.[0] || (level === before[0] && key === before[1])) return
  models.value = await api.gateway.models(level, key).catch(() => models.value)
})

function openTab(t: Tab): void {
  if (t === 'versions') void loadVersions()
  if (t === 'access') void loadPolicy()
}

watch(tab, openTab)

async function restore(): Promise<void> {
  const n = restoring.value!
  const version = assistant.data.value!.version
  const restored = await withGeneralKnowledgeConfirmation((confirm) => api.assistants.restore(props.id, n, version, confirm))
  if (!restored) return
  assistant.data.value = restored
  if (!assistant.data.value.draft) await fillFrom(assistant.data.value)
  ui.notify(ASSISTANT.restored(assistant.data.value.publishedVersion ?? n))
  await loadVersions()
}

function edited(saved: Assistant): void {
  assistant.data.value = saved
  ui.notify(EDIT_DRAWER.saved)
}

function moved(saved: Assistant, department: string): void {
  assistant.data.value = saved
  ui.notify(MOVE_DEPARTMENT.moved(department))
  void load()
}

async function archive(): Promise<void> {
  assistant.data.value = await api.assistants.archive(props.id, assistant.data.value!.version)
  ui.notify(ASSISTANT.archivedDone)
}

const unarchive = () => run('unarchive', async () => {
  assistant.data.value = await api.assistants.unarchive(props.id, assistant.data.value!.version)
  ui.notify(ASSISTANT.unarchivedDone)
})

/** V10: the retention days within the level's maximum; sets the field's error. */
function checkRetention(): boolean {
  const max = policy.value?.retentionMaxDays ?? 3650
  const days = Number(retentionDays.value.trim())
  retentionError.value = /^\d+$/.test(retentionDays.value.trim()) && days >= 1 && days <= max ? undefined : ASSISTANT.retentionInvalid(max)
  return !retentionError.value
}
async function saveStorage(): Promise<void> {
  const days = Number(retentionDays.value.trim())
  assistant.data.value = await api.assistants.retention(props.id, { historyMode: historyMode.value, retentionDays: days, version: assistant.data.value!.version })
  retentionDays.value = String(days)
  storageDirty.reset()
  ui.notify(ASSISTANT.storageSaved)
}

// Test questions (B-57): the knowledge bases the draft links, for the expected-document picker; Save as test question in the
// test panel.
const linkedCollections = computed(() => links.value.map((l) => ({ id: l.collectionId, name: collections.value.find((c) => c.id === l.collectionId)?.name ?? l.collectionId })))
const savingQuestion = ref(false)

function restoredFromTests(restored: Assistant): void {
  assistant.data.value = restored
  if (versions.value) void loadVersions()
}

onMounted(load)

// Copy (B-55): open the copy's draft. The route reuses this page, so a new id starts it over.
const copying = ref(false)
function copied(result: AssistantCopyResult): void {
  const leftOut = ASSISTANT.copyLeftOut(result.leftOut?.links ?? 0, result.leftOut?.expectedDocuments ?? 0)
  ui.notify(leftOut ? `${ASSISTANT.copied(result.assistant.name)} ${leftOut}` : ASSISTANT.copied(result.assistant.name))
  void router.push({ name: 'assistant', params: { id: result.assistant.id } })
}

watch(() => props.id, () => {
  versions.value = null
  policy.value = null
  tester.clear()
  error.value = null
  void load()
})
</script>

<template>
  <AsyncState :loading="assistant.loading.value && !assistant.data.value" :error="assistant.error.value" @retry="load">
    <template v-if="assistant.data.value">
      <PageBreadcrumb :items="[{ label: PAGE.assistants.title, to: { name: 'assistants' } }]" />
      <PageHeader :title="assistant.data.value.name" :menu="headerMenu" :help-tab="tab" @select="onHeaderMenu">
        <UiBadge :label="LEVEL_LABEL[assistant.data.value.classification]" />
        <UiBadge v-if="assistant.data.value.publishedVersion" tone="ok" :label="ASSISTANT.publishedVersion(assistant.data.value.publishedVersion)" data-test="published" />
        <!-- §5.5.4 Badges: [Draft] alone before the first publish (#1260). -->
        <UiBadge v-else :label="ASSISTANT.draftOnly" data-test="draft-only" />
        <UiBadge v-if="archived" tone="warn" :label="ASSISTANT.archived" data-test="archived" />
        <KeyUnavailableBadge :gateway-key-id="assistant.data.value.gatewayKeyId" :department-id="assistant.data.value.departmentId" />
        <UiBadge
          v-if="assistant.data.value.generalKnowledge && assistant.data.value.generalKnowledge !== 'off'" :label="ASSISTANT.generalKnowledgeBadge"
          data-test="general-knowledge-badge"
        />
        <!-- A derived label, never a setting (§5.5.4 Badges): the published version links a skill whose served version has tools. -->
        <UiBadge v-if="assistant.data.value.usesTools" tone="accent" :label="ASSISTANT_SKILLS.usesTools" data-test="uses-tools" />
        <UiButton v-for="c in portals" :key="c.id" :href="c.portalUrl!" target="_blank" rel="noopener noreferrer" icon="open_in_new" data-test="portal">
          {{ ASSISTANT.openIn(c.name) }} <span class="sr-only">{{ COMMON.opensInNewTab }}</span>
        </UiButton>
        <!-- One primary action (admin design §5.5.4, §5.12 rule 1): Publish draft, beside Compare with published; the rest
             in the ⋯ menu, Delete last. -->
        <UiButton
          v-if="assistant.data.value.draft && assistant.data.value.publishedVersion" icon="difference" class="max-md:hidden" data-test="compare-published"
          @click="compare(assistant.data.value.publishedVersion)"
        >
          {{ ASSISTANT.compareWithPublished }}
        </UiButton>
        <UiButton
          v-if="canEdit && assistant.data.value.draft" variant="primary" :disabled="draftDirty.dirty.value"
          :aria-describedby="draftDirty.dirty.value ? 'publish-unsaved' : undefined" data-test="publish" @click="publishing = true"
        >
          {{ ASSISTANT.publish }}
        </UiButton>
        <!-- The dialog shows the saved draft, so unsaved changes are saved or discarded first. -->
        <p v-if="canEdit && assistant.data.value.draft && draftDirty.dirty.value" id="publish-unsaved" class="basis-full text-small text-fg-2 md:text-right" data-test="publish-unsaved">
          {{ UNSAVED.publishFirst }}
        </p>
      </PageHeader>
      <KeyBudgetStatus class="mb-4" :gateway-key-id="assistant.data.value.gatewayKeyId" />
      <InlineError v-if="error" :message="problemMessage(error)" class="mb-4" />
      <!-- The assistant changed this assistant while the page has unsaved edits (admin design §18.13): kept, not loaded over. -->
      <InlineError
        v-if="changedElsewhere" tone="warn" :title="CHANGED_ELSEWHERE.title" :message="CHANGED_ELSEWHERE.body" class="mb-4"
        data-test="changed-elsewhere"
      >
        <UiButton size="sm" class="mt-2" data-test="changed-elsewhere-reload" @click="reloadChanged">{{ CHANGED_ELSEWHERE.reload }}</UiButton>
      </InlineError>
      <UiTabs id="assistant" :model-value="tab" :tabs="tabs" :label="ASSISTANT.tabsLabel" class="mb-6" @update:model-value="switchTab($event as Tab)" />

      <!-- Build (§5.5.4): the draft form and, beside it from 1,280 px of room, the test panel, sticky; below that the panel folds under
           the form as Try the draft, and on a phone Try the draft in the save bar opens it as a full-height sheet. -->
      <div
        v-if="tab === 'build'" id="assistant-panel-build" role="tabpanel" aria-labelledby="assistant-tab-build"
        class="grid gap-6" :class="{ 'grid-cols-[minmax(0,680px)_minmax(0,1fr)] items-start': wide }"
      >
        <div class="grid min-w-0 max-w-[680px] gap-5" data-test="draft-form">
          <p class="text-fg-2" data-test="draft-lead">{{ draftLead }}</p>
          <UiCard v-if="warnings.length" :title="ASSISTANT.warnings" data-test="warnings">
            <ul class="ml-5 list-disc text-warn"><li v-for="w in warnings" :key="w">{{ w }}</li></ul>
          </UiCard>
          <TextAreaField id="assistant-prompt" v-model="prompt" :label="ASSISTANT.prompt" :hint="ASSISTANT.promptHint" :rows="8" :disabled="!canEdit" />
          <KnowledgeLinks v-model="links" :collections="collections" :linkable="linkable" :department-id="assistant.data.value.departmentId" :disabled="!canEdit" :loading="!collectionsLoaded" />
          <SkillLinks
            v-model="skillLinks" :department-id="assistant.data.value.departmentId" :direct-tools="directTools" :disabled="!canEdit"
          />
          <ToolLinks v-model="toolLinks" :department-id="assistant.data.value.departmentId" :disabled="!canEdit" />
          <AgentLimitsFields v-if="showLimits" v-model="limitValues" :errors="limitErrors" :platform-admin="auth.can('admin')" :disabled="!canEdit" />
          <!-- One scale of four (§5.5.4, UX pass UX3 C): the chosen level's line of help under it, tied to the group. -->
          <fieldset class="grid gap-2" data-test="general-knowledge" aria-describedby="assistant-general-knowledge-help">
            <legend class="mb-1 font-medium">{{ ASSISTANT.generalKnowledge }}</legend>
            <div class="flex flex-wrap gap-1 rounded-control bg-sunken p-1 max-sm:grid max-sm:grid-cols-2" data-test="general-knowledge-scale">
              <label
                v-for="g in GENERAL_KNOWLEDGE_LEVELS" :key="g"
                class="flex min-h-9 flex-1 cursor-pointer items-center justify-center gap-2 rounded-control px-3 text-center max-md:min-h-11 has-checked:bg-surface has-checked:font-medium has-checked:shadow-inset-selected"
              >
                <input
                  :id="`assistant-general-knowledge-${g}`" v-model="generalKnowledge" type="radio" name="assistant-general-knowledge" :value="g"
                  :disabled="!canEdit"
                />
                {{ ASSISTANT.generalKnowledgeNames[g] }}
              </label>
            </div>
            <p id="assistant-general-knowledge-help" class="text-small text-fg-2" data-test="general-knowledge-help">
              {{ ASSISTANT.generalKnowledgeLevels[generalKnowledge]!.help }}
            </p>
            <p v-if="publicLevel && generalKnowledge !== 'off'" class="text-small text-warn" role="status" data-test="general-knowledge-public-warning">
              {{ ASSISTANT.generalKnowledgePublicWarning }}
            </p>
          </fieldset>
          <details class="rounded-card border border-border p-4" data-test="advanced">
            <summary class="cursor-pointer font-medium">{{ ASSISTANT.advanced }}</summary>
            <div class="mt-4 grid gap-5">
              <p class="text-small text-fg-2">{{ ASSISTANT.advancedHint }}</p>
              <SelectField id="assistant-model" v-model="model" class="max-w-sm" :label="ASSISTANT.model" :hint="modelHint" :options="modelOptions" :disabled="!canEdit" data-test="model" />
              <TextField id="assistant-top-k" v-model="advanced.topK" :label="ASSISTANT.topK" inputmode="numeric" short :error="advancedErrors.topK" :disabled="!canEdit" />
              <SelectField id="assistant-rerank"
                v-model="advanced.rerank" class="max-w-sm" :label="ASSISTANT.rerank" :hint="rerankHint" :options="rerankOptions"
                :disabled="!canEdit || (rerankers.length === 0 && !advanced.rerank)" data-test="rerank"
              />
              <CheckField v-model="advanced.condense" :label="ASSISTANT.condense" :disabled="!canEdit" data-test="condense" />
              <TextField id="assistant-history" v-model="advanced.maxMessages" :label="ASSISTANT.historyMessages" inputmode="numeric" short :error="advancedErrors.maxMessages" :disabled="!canEdit" />
              <fieldset class="grid gap-2" data-test="answer-length">
                <legend class="font-medium">{{ ASSISTANT.maxOutputTokens }}</legend>
                <CheckField v-model="advanced.useModelOutput" :label="ASSISTANT.useModelLimit" :disabled="!canEdit" data-test="use-model-output" />
                <p class="text-small text-fg-3" data-test="model-output-limit">{{ limitHint(chosenModel?.maxOutputTokens) }}</p>
                <p v-if="answerCeiling !== null" class="text-small text-fg-3" data-test="answer-ceiling">{{ ASSISTANT.answerCeiling(formatNumber(answerCeiling)) }}</p>
                <TextField
                  v-if="!advanced.useModelOutput" id="assistant-max-tokens" v-model="advanced.maxOutputTokens" :label="ASSISTANT.maxOutputTokens"
                  inputmode="numeric" short :error="advancedErrors.maxOutputTokens" :disabled="!canEdit"
                />
              </fieldset>
              <fieldset class="grid gap-2" data-test="context-size">
                <legend class="font-medium">{{ ASSISTANT.contextTokens }}</legend>
                <CheckField v-model="advanced.useModelContext" :label="ASSISTANT.useModelLimit" :disabled="!canEdit" data-test="use-model-context" />
                <p class="text-small text-fg-3" data-test="model-context-limit">{{ limitHint(chosenModel?.contextWindow) }}</p>
                <TextField
                  v-if="!advanced.useModelContext" id="assistant-context-tokens" v-model="advanced.contextTokens" :label="ASSISTANT.contextTokens"
                  inputmode="numeric" short :error="advancedErrors.contextTokens" :disabled="!canEdit"
                />
              </fieldset>
              <TextField id="assistant-temperature" v-model="advanced.temperature" :label="ASSISTANT.temperature" inputmode="decimal" short :error="advancedErrors.temperature" :disabled="!canEdit" />
              <SelectField id="assistant-language" v-model="advanced.language" class="max-w-sm" :label="ASSISTANT.language" :options="languageOptions" :disabled="!canEdit" />
            </div>
          </details>
          <SaveBar
            :changes="canEdit ? draftDirty.changes.value : 0" :saving="busy === 'save'" :consequence="draftConsequence" @save="saveDraft" @discard="discardDraft"
          >
            <template #phone>
              <UiButton icon="chat" data-test="try-draft-phone" @click="trying = true">{{ ASSISTANT.tryDraft }}</UiButton>
            </template>
          </SaveBar>
        </div>
        <template v-if="!phone">
          <UiCard v-if="wide" :title="ASSISTANT.testPanelTitle" class="sticky top-4 max-h-[calc(100dvh-2rem)] overflow-auto" data-test="test-beside">
            <AssistantTestPanel :test="tester" :can-edit="canEdit" :can-test="canTest" :unsaved="draftDirty.dirty.value" @save-question="saveQuestion" />
          </UiCard>
          <details v-else class="material max-w-[680px] rounded-card p-5" data-test="try-draft">
            <summary class="cursor-pointer font-medium">{{ ASSISTANT.tryDraft }}</summary>
            <div class="mt-4"><AssistantTestPanel :test="tester" :can-edit="canEdit" :can-test="canTest" :unsaved="draftDirty.dirty.value" @save-question="saveQuestion" /></div>
          </details>
        </template>
        <UiDialog v-else :open="trying" :title="ASSISTANT.tryDraft" @update:open="trying = $event">
          <!-- Full height: the sheet is the panel's whole screen; the unsaved draft stays in the form behind it. -->
          <div class="min-h-[calc(100dvh-12rem)]" data-test="try-draft-sheet">
            <AssistantTestPanel :test="tester" :can-edit="canEdit" :can-test="canTest" :unsaved="draftDirty.dirty.value" @save-question="saveQuestion" />
          </div>
        </UiDialog>
      </div>

      <!-- Quality (§5.5.4): the test questions with their latest report, the latest answer evaluation and the content gaps. -->
      <div v-else-if="tab === 'quality'" id="assistant-panel-quality" role="tabpanel" aria-labelledby="assistant-tab-quality" class="grid max-w-4xl gap-5">
        <AssistantTestsTab :assistant="assistant.data.value" :can-edit="canEdit" :collections="linkedCollections" @restored="restoredFromTests" />
        <AnswerEvaluationCard :assistant-id="props.id" />
        <ContentGapsCard :assistant-id="props.id" />
      </div>

      <div v-else-if="tab === 'versions'" id="assistant-panel-versions" role="tabpanel" aria-labelledby="assistant-tab-versions" class="grid max-w-4xl gap-4">
        <p class="text-fg-2">{{ ASSISTANT.versionsLead }}</p>
        <DataTable
          v-if="versions" :columns="versionColumns" :rows="versions" :row-key="(v) => String(v.number)" :caption="ASSISTANT.tabs.versions"
          :empty-text="ASSISTANT.noVersions" data-test="versions"
        >
          <template #cell-number="{ row }">
            <span class="font-medium">{{ row.number }}</span>
            <span v-if="row.restoredFrom" class="block text-small text-fg-3">{{ ASSISTANT.restoredFrom(row.restoredFrom) }}</span>
          </template>
          <template #cell-state="{ row }">
            <UiBadge :tone="row.state === 'published' ? 'ok' : 'neutral'" :label="ASSISTANT.versionStates[row.state] ?? row.state" />
          </template>
          <template #cell-by="{ row }">{{ row.publishedBy ? actorText(row.publishedBy, row.publishedByName) : actorText(row.createdBy, row.createdByName) }}</template>
          <template #cell-when="{ row }"><span class="tabular text-fg-2">{{ formatDateTime(row.publishedAt ?? row.createdAt) }}</span></template>
          <template #cell-actions="{ row }">
            <!-- Compare and the ⋯ menu on one line, right-aligned, whichever of them the row has. -->
            <div class="inline-flex items-center justify-end gap-2 whitespace-nowrap">
            <UiButton v-if="comparable(row as AssistantVersionSummary)" size="sm" :data-test="`compare-${row.number}`" @click="compare(row.number)">
              {{ ASSISTANT.compare }}
            </UiButton>
            <!-- Restore is rare: in the row's ⋯ menu, Compare beside it (admin design §5.5.4). -->
            <MenuButton
              v-if="canEdit && restorable(row as AssistantVersionSummary)" size="sm" :label="ASSISTANT.versionMenu(row.number)"
              :items="[{ key: 'restore', label: ASSISTANT.restore, icon: 'history' }]" :data-test="`version-menu-${row.number}`" @select="restoring = row.number"
            />
            </div>
          </template>
        </DataTable>
      </div>

      <!-- Access (§5.5.4): one story top-down: who can use it, the apps that offer it, the storage of its conversations, the
           model name apps call it by, and Check access folded at the end. One save bar for the audience and the storage. -->
      <div v-else-if="tab === 'access'" id="assistant-panel-access" role="tabpanel" aria-labelledby="assistant-tab-access" class="grid max-w-[680px] gap-6">
        <section class="grid gap-1" data-test="who-can-use" aria-labelledby="assistant-who-can-use">
          <h3 id="assistant-who-can-use" class="font-medium">{{ ASSISTANT.whoCanUse }}</h3>
          <p v-if="whoCanUse.length === 0" class="text-fg-3">{{ ASSISTANT.whoCanUseNone }}</p>
          <ul v-else class="ml-5 list-disc"><li v-for="w in whoCanUse" :key="w">{{ w }}</li></ul>
        </section>
        <section class="grid gap-3" data-test="apps" aria-labelledby="assistant-apps">
          <h3 id="assistant-apps" class="font-medium">{{ ASSISTANT.audience }}</h3>
          <p class="text-small text-fg-2">{{ ASSISTANT.audienceHint }}</p>
          <p v-if="clients.length === 0" class="text-fg-3">{{ ASSISTANT.noClients }}</p>
          <fieldset v-else class="grid gap-2">
            <legend class="sr-only">{{ ASSISTANT.audience }}</legend>
            <CheckField
              v-for="c in clients" :key="c.id" :model-value="audience.includes(c.id)" :label="c.name" :disabled="!canManage"
              @update:model-value="audience = toggle(audience, c.id, $event)"
            />
          </fieldset>
          <p v-for="line in closedApps" :key="line" class="rounded-card bg-sunken p-4" role="status" data-test="closed-app">{{ line }}</p>
          <!-- Platform admins add apps; the wizard opens with this assistant ticked (admin design §5.9.1). -->
          <p v-if="auth.can('admin')">
            <RouterLink :to="{ name: 'platform-clients', query: { connect: id } }" class="font-medium text-accent-ink underline" data-test="connect-app">
              {{ ASSISTANT.connectApp }}
            </RouterLink>
          </p>
        </section>
        <section class="grid gap-3" data-test="storage" aria-labelledby="assistant-storage">
          <h3 id="assistant-storage" class="font-medium">{{ ASSISTANT.storageTitle }}</h3>
          <p class="text-small text-fg-2">{{ ASSISTANT.storageLead }}</p>
          <SelectField id="assistant-history" v-model="historyMode" class="max-w-sm" :label="ASSISTANT.historyMode" :options="historyOptions" :disabled="!canManage" />
          <TextField
            id="assistant-retention" v-model="retentionDays" :label="ASSISTANT.retentionDays" inputmode="numeric" short :disabled="!canManage"
            :hint="policy ? ASSISTANT.retentionHint(policy.retentionMaxDays) : undefined" :error="retentionError"
          />
        </section>
        <!-- The model name apps choose it by, with a copy button: here rather than in the page's subtitle (admin design §5.7). -->
        <section class="grid gap-1" data-test="model-name" aria-labelledby="assistant-model-name">
          <h3 id="assistant-model-name" class="font-medium">{{ ASSISTANT.modelNameLabel }}</h3>
          <p class="text-small text-fg-2">{{ ASSISTANT.modelNameHint }}</p>
          <CopyValue :value="assistant.data.value.slug" :copy-label="ASSISTANT.copyModelName" />
        </section>
        <SaveBar v-if="canManage" :changes="accessChanges" :saving="busy === 'access'" @save="saveAccess" @discard="fillAccess(assistant.data.value!)" />
        <details v-if="canManage && clients.length" data-test="check-access">
          <summary class="cursor-pointer font-medium">{{ ASSISTANT.checkAccessFold }}</summary>
          <ExplainAccess :assistant-id="id" :clients="clients" class="mt-4" />
        </details>
      </div>

      <!-- Usage (§5.5.4): the last use, the period's questions, not found and ratings, and the Cost card (§8.6). -->
      <div v-else id="assistant-panel-usage" role="tabpanel" aria-labelledby="assistant-tab-usage" class="grid max-w-3xl gap-5">
        <AssistantUsageCard v-if="canReadFeedback" :assistant-id="props.id" />
        <p v-else class="text-fg-2" data-test="usage-no-access">{{ USAGE.noAccess }}</p>
        <CostCard kind="assistant" :source="assistantCosts" :gateway-key-id="assistant.data.value.gatewayKeyId" :department-id="assistant.data.value.departmentId" />
      </div>
      <ConfirmDialog
        :open="restoring !== null" :title="ASSISTANT.restoreTitle(restoring ?? 0)" :consequence="ASSISTANT.restoreConsequence(restoring ?? 0)"
        :confirm-label="ASSISTANT.restore" :action="restore" @update:open="!$event && (restoring = null)"
      />
      <MoveDepartmentDrawer
        v-if="canMove" :id="assistant.data.value.id" v-model:open="moving" kind="assistant"
        :department-id="assistant.data.value.departmentId" :version="assistant.data.value.version" @moved-assistant="moved"
      />
      <AssistantCopyDrawer v-if="canEdit" v-model:open="copying" :assistant="assistant.data.value" @copied="copied" />
      <TestQuestionDrawer
        v-if="canEdit" v-model:open="savingQuestion" :assistant-id="assistant.data.value.id" :question="null" :initial-question="questionToSave"
        :collections="linkedCollections" @saved="ui.notify(ASSISTANT_TESTS.saved)"
      />
      <AssistantEditDrawer
        v-if="canEdit" v-model:open="editing" :assistant="assistant.data.value"
        @saved="edited"
      />
      <PublishDraftDialog
        v-model:open="publishing" :assistant-id="id" :published-version="assistant.data.value.publishedVersion" :warnings="draft?.warnings ?? []"
        :needs-general-knowledge-confirmation="needsGeneralKnowledgeConfirmation" :closed-apps="closedApps" :action="publishFromDialog"
      />
      <ConfirmDialog
        :open="baseDiff !== null" :title="ASSISTANT.baseChangedTitle" :confirm-label="ASSISTANT.publishAnyway" :action="() => publishDraft(true)"
        @update:open="!$event && (baseDiff = null)"
      >
        <p class="mb-4">{{ ASSISTANT.baseChangedLead }}</p>
        <div class="max-h-[60vh] overflow-auto"><VersionDiffView v-if="baseDiff" :diff="baseDiff" /></div>
      </ConfirmDialog>
      <UiDrawer
        :open="comparing !== null" wide
        :title="ASSISTANT.compareTitle(comparing ?? 0, compareTarget === 'draft' ? ASSISTANT.compareDraft : ASSISTANT.compareVersion(Number(compareTarget)))"
        @update:open="!$event && (comparing = null)"
      >
        <AsyncState :loading="comparison.loading.value" :error="comparison.error.value" @retry="compare(comparing!)">
          <VersionDiffView v-if="comparison.data.value" :diff="comparison.data.value" />
        </AsyncState>
      </UiDrawer>
      <ConfirmDialog
        v-model:open="archiving" :title="ASSISTANT.archiveTitle" :consequence="ASSISTANT.archiveConsequence" :confirm-label="ASSISTANT.archive" danger
        :action="archive"
      />
      <ConfirmDialog
        v-if="canManage" v-model:open="deleting" :title="DELETE.assistantTitle" :confirm-label="DELETE.action" danger
        :confirm-name="assistant.data.value.name" :confirm-name-label="DELETE.typeName(assistant.data.value.name)" :action="deleteAssistant"
      >
        <p data-test="delete-apps">{{ whoCanUse.length > 0 ? DELETE.assistantApps(whoCanUse.join(', ')) : DELETE.assistantNoApps }}</p>
        <p data-test="delete-questions">{{ DELETE.assistantQuestions(questions7d === null ? '–' : formatNumber(questions7d)) }}</p>
        <p>{{ DELETE.assistantConsequence }}</p>
      </ConfirmDialog>
    </template>
  </AsyncState>
</template>
