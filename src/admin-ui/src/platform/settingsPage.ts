import { PLATFORM, PROMPT_TEXTS, SETTINGS_PAGE } from '@/utils/labels'
import type { ModelField } from './modelFields'
import type { FieldSpec } from './schema'

/**
 * The Settings page's sections (admin design §5.10), in the order of the section list. A `settings` section is one
 * section of `config."Settings"` (`GET`/`PUT /api/settings/{section}`, admin design §4.8); `prompt-texts` is the chat
 * section's prompt panel; a `resource` section is a platform object's list (site profiles, data protection, assistant templates).
 */

/**
 * The sections of `config."Settings"`. A section shown with the generic form is also listed in
 * `GenericFormOperations` (tests/Kalla.AdminApi.Tests/GenericFormSchemaTests.cs), whose guard checks its labels and hints.
 */
export const SETTINGS_SECTIONS = ['network', 'retention', 'deletion-guard', 'crawl', 'evaluation', 'retrieval', 'chat', 'pii', 'worker', 'identity', 'admin-assistant'] as const
export type SettingsSectionName = (typeof SETTINGS_SECTIONS)[number]

/**
 * The settings sections' fields beyond the request schema (admin design §5.10 step 2): the model fields as pickers, as V32
 * checks them (`rerankModel` is a chat model; `gatewayRerankModel` a rerank model), and the members of a JSON property as
 * fields of their own, in form order, with their readers' defaults in the hints (`PLATFORM.fieldHints`). What has no field
 * stays in the JSON, under Advanced. Members as the readers read them: `PlatformChatSettings.Parse` (chat),
 * `RetrievalSettingsResolver.Platform` (retrieval), `EngineSettings` (the worker's default schedules).
 */
export const SETTINGS_MODEL_FIELDS: Partial<Record<SettingsSectionName, readonly ModelField[]>> = {
  evaluation: [
    { name: 'evaluationModel', modelKind: 'chat' },
    { name: 'evaluationJudgeModel', modelKind: 'chat' },
  ],
  // The platform answer ceiling (Decisions "Answer length from the model", admin design §4.5): a number of its own above the JSON.
  chat: [
    { name: 'condenseModel', modelKind: 'chat', in: 'value' },
    { name: 'condenseReasoningEffort', kind: 'text', in: 'value' },
    { name: 'maxAnswerTokens', kind: 'number', in: 'value' },
    { name: 'messagesPerMinutePerUser', kind: 'number', in: 'value' },
    { name: 'allowedLinkHosts', kind: 'list', in: 'value' },
  ],
  retrieval: [
    { name: 'candidates', kind: 'number', in: 'value' },
    { name: 'maxChunksPerDocument', kind: 'number', in: 'value' },
    { name: 'vectorWeight', kind: 'number', in: 'value' },
    { name: 'keywordWeight', kind: 'number', in: 'value' },
    { name: 'coverageMaxDistance', kind: 'number', in: 'value' },
    { name: 'coverageMinKeywordScore', kind: 'number', in: 'value' },
    { name: 'expandMaxTokens', kind: 'number', in: 'value' },
    { name: 'expandTotalMaxTokens', kind: 'number', in: 'value' },
    { name: 'rerankModel', modelKind: 'chat', in: 'value' },
    { name: 'gatewayRerankModel', modelKind: 'rerank', in: 'value' },
    { name: 'rerankCandidates', kind: 'number', in: 'value' },
    { name: 'coverageMinRerankScore', kind: 'number', in: 'value' },
    { name: 'exactScanMaxChunks', kind: 'number', in: 'value' },
    { name: 'minHnswSelectivity', kind: 'number', in: 'value' },
  ],
  worker: [
    { name: 'url-list', kind: 'text', in: 'defaultSchedules' },
    { name: 'crawl', kind: 'text', in: 'defaultSchedules' },
  ],
}

/**
 * The settings sections' numbers shown as a switch and a count (admin design §5.10): the Evaluation section's nightly answer
 * run is one value, `Settings.EvaluationAnswerQuestions` (0 = off), shown as *Run the nightly answer evaluation* and, while
 * on, the questions per assistant and night; switched on again it starts at 100 (Decisions "Nightly answer run").
 */
export const SETTINGS_SWITCH_COUNT_FIELDS: Partial<Record<SettingsSectionName, Record<string, Pick<FieldSpec, 'switchLabel' | 'label' | 'countHint' | 'onValue'>>>> = {
  evaluation: {
    evaluationAnswerQuestions: {
      switchLabel: SETTINGS_PAGE.answerRun.switch, label: SETTINGS_PAGE.answerRun.count, countHint: SETTINGS_PAGE.answerRun.countHint, onValue: 100,
    },
  },
}

/**
 * The settings sections' properties the page does not show, sent back as loaded so a save keeps them: the preview budget
 * (`Settings.PreviewMaxUsd`, engine design §11) until a preview runs a language-model stage.
 */
export const SETTINGS_HIDDEN_FIELDS: Partial<Record<SettingsSectionName, readonly string[]>> = {
  worker: ['previewMaxUsd'],
}

/** The section's fields without those it does not show (`SETTINGS_HIDDEN_FIELDS`). */
export function withoutHidden(fields: FieldSpec[], section: SettingsSectionName): FieldSpec[] {
  const hidden = SETTINGS_HIDDEN_FIELDS[section] ?? []
  return fields.filter((f) => !hidden.includes(f.name))
}

/** The section's fields with its switch-and-count numbers (`SETTINGS_SWITCH_COUNT_FIELDS`) turned into `switchCount` fields. */
export function withSwitchCounts(fields: FieldSpec[], section: SettingsSectionName): FieldSpec[] {
  const counts = SETTINGS_SWITCH_COUNT_FIELDS[section] ?? {}
  return fields.map((f) => (counts[f.name] ? { ...f, ...counts[f.name], kind: 'switchCount' as const } : f))
}

/** The fields that pick a model: only these need the gateway mirror. */
export function needsModels(fields: readonly ModelField[]): boolean {
  return fields.some((f) => !f.kind)
}

export type SettingsGroup = keyof typeof SETTINGS_PAGE.groups

export type SettingsPageSection =
  | { id: SettingsSectionName; kind: 'settings'; group: SettingsGroup; label: string }
  | { id: 'prompt-texts'; kind: 'prompt-texts'; group: SettingsGroup; label: string }
  | { id: 'site-profiles' | 'data-protection' | 'assistant-templates'; kind: 'resource'; group: SettingsGroup; label: string }

const S = PLATFORM.settingsSections

export const SETTINGS_PAGE_SECTIONS: readonly SettingsPageSection[] = [
  { id: 'chat', kind: 'settings', group: 'answers', label: S.chat },
  { id: 'prompt-texts', kind: 'prompt-texts', group: 'answers', label: PROMPT_TEXTS.title },
  { id: 'retrieval', kind: 'settings', group: 'answers', label: S.retrieval },
  // Assistant templates (admin design §4.5, B-54): the starting points the create-assistant drawer offers.
  { id: 'assistant-templates', kind: 'resource', group: 'answers', label: PLATFORM.resources.assistantTemplates.label },
  { id: 'crawl', kind: 'settings', group: 'content', label: S.crawl },
  { id: 'site-profiles', kind: 'resource', group: 'content', label: PLATFORM.resources.siteProfiles.label },
  { id: 'worker', kind: 'settings', group: 'content', label: S.worker },
  { id: 'evaluation', kind: 'settings', group: 'content', label: S.evaluation },
  // Admin design §5.10: Personal data is data protection, beside the three levels, retention and the deletion guard.
  { id: 'data-protection', kind: 'resource', group: 'protection', label: PLATFORM.resources.dataProtection.label },
  { id: 'pii', kind: 'settings', group: 'protection', label: S.pii },
  { id: 'retention', kind: 'settings', group: 'protection', label: S.retention },
  { id: 'deletion-guard', kind: 'settings', group: 'protection', label: S['deletion-guard'] },
  { id: 'network', kind: 'settings', group: 'platform', label: S.network },
  // Decisions "Role groups as a setting" (M-17 C10): which sign-in groups grant which role, applied at the next sign-in.
  { id: 'identity', kind: 'settings', group: 'platform', label: S.identity },
  // Admin design §18.6, §18.9: the admin assistant's model, ceiling, key and limits; off until a model and a ceiling are saved.
  { id: 'admin-assistant', kind: 'settings', group: 'platform', label: S['admin-assistant'] },
]

/** The section list, grouped, in order. */
export function settingsGroups(): { id: SettingsGroup; label: string; sections: SettingsPageSection[] }[] {
  return (Object.keys(SETTINGS_PAGE.groups) as SettingsGroup[]).map((id) => ({
    id, label: SETTINGS_PAGE.groups[id], sections: SETTINGS_PAGE_SECTIONS.filter((s) => s.group === id),
  }))
}

export function settingsSection(id: string | undefined): SettingsPageSection | undefined {
  return SETTINGS_PAGE_SECTIONS.find((s) => s.id === id)
}
