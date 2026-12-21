import { isApiError } from '@/api/client'
import type { AdminAssistantCeiling, AdminAssistantSettings, AdminAssistantSettingsRequest, GatewayModel } from '@/api/types'
import type { SelectOption } from '@/components/ui/SelectField.vue'
import { ADMIN_ASSISTANT, ADMIN_ASSISTANT_SETTINGS as L, MODEL_AVAILABILITY, PLATFORM, notAvailableText } from '@/utils/labels'
import { parseDecimal, parseInteger } from '@/utils/validation'

/**
 * `Settings.AdminAssistant` as the Settings page edits it (admin design §18.6, §18.9; `AdminAssistantSettings.cs`): the model,
 * the ceiling (`Eu` or `OnPrem`, no default), the gateway key (empty: kalla-admin's own key) and the limits per question
 * within the hard caps of §18.5 (V30), whether it may propose changes (`writes`, §18.11; off by default) and whether the handbook
 * search and Help's search box are there (`handbook`, §19.1; on by default, off only when saved off). An empty model or ceiling switches the assistant off.
 */

export const ADMIN_ASSISTANT_CEILINGS: readonly AdminAssistantCeiling[] = ['Eu', 'OnPrem']
/** The loop's hard caps (`AdminAssistantLimits.*Cap`), as the server's ranges check them. */
export const LIMIT_CAPS = { maxToolCalls: 20, maxSeconds: 120, maxCostUsd: 0.25 } as const
/** The loop's defaults (`AgentLimits.Defaults`): each limit's placeholder. */
export const LIMIT_DEFAULTS = { maxToolCalls: 8, maxSeconds: 60, maxCostUsd: 0.05 } as const

/** The controls' values: numbers as typed, so they can be checked on save. */
export interface AdminAssistantForm {
  model: string
  ceiling: AdminAssistantCeiling | ''
  gatewayKeyId: string
  maxToolCalls: string
  maxSeconds: string
  maxCostUsd: string
  /** The *Writes* switch; it only counts while the assistant is on. */
  writes: boolean
  /** The *Handbook* switch; it counts whether the assistant is on or not (Help's search box too). */
  handbook: boolean
}

/** The form's fields by the names the server's validation problems use (`limits.maxToolCalls`). */
export type AdminAssistantField = 'model' | 'ceiling' | 'gatewayKeyId' | 'limits.maxToolCalls' | 'limits.maxSeconds' | 'limits.maxCostUsd'

/** The form from `GET /api/settings/admin-assistant`. */
export function adminAssistantForm(settings: AdminAssistantSettings): AdminAssistantForm {
  const ceiling = settings.ceiling && ADMIN_ASSISTANT_CEILINGS.includes(settings.ceiling) ? settings.ceiling : ''
  const limits = settings.limits ?? LIMIT_DEFAULTS
  return {
    model: settings.model ?? '',
    ceiling,
    gatewayKeyId: settings.gatewayKeyId ?? '',
    maxToolCalls: String(limits.maxToolCalls ?? LIMIT_DEFAULTS.maxToolCalls),
    maxSeconds: String(limits.maxSeconds ?? LIMIT_DEFAULTS.maxSeconds),
    maxCostUsd: String(limits.maxCostUsd ?? LIMIT_DEFAULTS.maxCostUsd),
    writes: settings.writes === 'on',
    handbook: settings.handbook !== 'off',
  }
}

/** Whether the form, as filled in, has the assistant on: a model and a ceiling chosen (§18.6). */
export function assistantOn(form: AdminAssistantForm): boolean {
  return !!form.model.trim() && !!form.ceiling
}

/**
 * The request body with the version read, and the limits outside their ranges (the server refuses those too, V30). `writes` is
 * always sent, since the route reads a missing one as off; it is `on` only while the assistant is on and the switch is on, so
 * a switch that is not shown never saves writes on.
 */
export function adminAssistantRequest(form: AdminAssistantForm, version: string): {
  body: AdminAssistantSettingsRequest
  problems: Partial<Record<AdminAssistantField, string>>
} {
  const problems: Partial<Record<AdminAssistantField, string>> = {}
  const calls = parseInteger(form.maxToolCalls)
  const seconds = parseInteger(form.maxSeconds)
  const cost = parseDecimal(form.maxCostUsd)
  if (calls === null || Number.isNaN(calls) || calls < 1 || calls > LIMIT_CAPS.maxToolCalls) problems['limits.maxToolCalls'] = L.wholeNumber(LIMIT_CAPS.maxToolCalls)
  if (seconds === null || Number.isNaN(seconds) || seconds < 1 || seconds > LIMIT_CAPS.maxSeconds) problems['limits.maxSeconds'] = L.wholeNumber(LIMIT_CAPS.maxSeconds)
  if (cost === null || Number.isNaN(cost) || cost < 0 || cost > LIMIT_CAPS.maxCostUsd) problems['limits.maxCostUsd'] = L.costRange
  return {
    body: {
      model: form.model.trim(),
      ceiling: form.ceiling,
      gatewayKeyId: form.gatewayKeyId || null,
      limits: { maxToolCalls: calls ?? 0, maxSeconds: seconds ?? 0, maxCostUsd: cost ?? 0 },
      writes: assistantOn(form) && form.writes ? 'on' : 'off',
      handbook: form.handbook ? 'on' : 'off',
      version,
    },
    problems,
  }
}

/** The save's refusals that name no field (409, V32 and V39) by the field they are about; null for any other. */
const REFUSAL_FIELDS: Record<string, AdminAssistantField> = {
  settings_model_residency: 'model',
  model_no_tools: 'model',
  model_not_listed: 'model',
  gateway_key_invalid: 'gatewayKeyId',
  gateway_key_residency: 'gatewayKeyId',
  gateway_key_model: 'gatewayKeyId',
}

export function refusalField(error: unknown): AdminAssistantField | null {
  const code = isApiError(error) ? error.problem?.code : undefined
  return typeof code === 'string' ? (REFUSAL_FIELDS[code] ?? null) : null
}

/** Residencies from the closest in (`Residency` in Kalla.Domain): a model is servable at a ceiling when one of its is within it. */
const RESIDENCY_RANK: Record<string, number> = { OnPrem: 0, Eu: 1, External: 2 }

function servableAt(model: GatewayModel, ceiling: AdminAssistantCeiling): boolean {
  return model.residencies.some((r) => r in RESIDENCY_RANK && RESIDENCY_RANK[r]! <= RESIDENCY_RANK[ceiling]!)
}

/** The mirror's chat models with tool support: the only ones V32 accepts for the assistant. */
function toolModels(models: readonly GatewayModel[]): GatewayModel[] {
  return models.filter((m) => m.modelKind === 'chat' && m.supportsTools === true)
}

/**
 * The model picker's options (Decisions "Model pickers show what the key may use"): unset, then the chat models with tool
 * support. One the key may not use (the chosen key, or the platform's when the response says the list is that one's), or one not offered at the chosen ceiling, is disabled and marked; a current value not
 * among them stays as a marked option, and the current value is never disabled.
 */
export function assistantModelOptions(models: readonly GatewayModel[], current: string, ceiling: AdminAssistantCeiling | ''): SelectOption[] {
  const offered = toolModels(models)
  const options: SelectOption[] = [{ value: '', label: PLATFORM.form.none }]
  if (current && !offered.some((m) => m.name === current)) options.push({ value: current, label: `${current} — ${MODEL_AVAILABILITY.notListed}` })
  for (const m of offered) {
    const reason = m.available === false
      ? notAvailableText(m)
      : ceiling && !servableAt(m, ceiling) ? L.notAtCeiling(ADMIN_ASSISTANT.residency[ceiling] ?? ceiling) : null
    options.push({ value: m.name, label: reason ? `${m.name} — ${reason}` : m.name, disabled: !!reason && m.name !== current })
  }
  return options
}

/** The picker's hint, with "availability unknown" when the gateway could not be asked for any of the models it offers. */
export function assistantModelHint(models: readonly GatewayModel[]): string {
  const offered = toolModels(models)
  const unknown = offered.length > 0 && offered.every((m) => m.available == null)
  return unknown ? `${L.modelHint} ${MODEL_AVAILABILITY.unknownOnSave}` : L.modelHint
}
