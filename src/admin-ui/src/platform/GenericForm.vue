<script setup lang="ts">
import { onBeforeUnmount, reactive, ref, watch } from 'vue'
import { isApiError, request } from '@/api/client'
import type { GatewayModel, Level } from '@/api/types'
import InlineError from '@/components/ui/InlineError.vue'
import SaveBar from '@/components/ui/SaveBar.vue'
import SelectField from '@/components/ui/SelectField.vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import TextField from '@/components/ui/TextField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiSwitch from '@/components/ui/UiSwitch.vue'
import { useDirty } from '@/composables/useDirty'
import { useFormErrors } from '@/composables/useFormErrors'
import { COMMON, LEVEL_LABEL, PLATFORM } from '@/utils/labels'
import { PLATFORM_RULE_MESSAGES } from '@/utils/messages'
import { isObject, memberOf, modelHint, modelOptions } from './modelFields'
import { fromInput, InputError, toInput, type FieldSpec } from './schema'

// One request of a platform object as a form (admin design §5.8): the fields of its request schema, prefilled from
// `initial`; `version` goes back as read. The server validates; its field errors land on the fields. A `model` field picks
// from `models` (the gateway mirror, #466); one with a `parent` is a member of that JSON field, edited above it and
// merged back into it on save. The `extra` slot gets `collect()`, the body as it would be sent (null when a field cannot be
// read), for an action on unsaved values.
const props = withDefaults(
  defineProps<{
    formId: string
    fields: FieldSpec[]
    initial: Record<string, unknown>
    method: 'post' | 'put'
    url: string
    submitLabel: string
    models?: GatewayModel[]
    /** Fields shown but not editable (an embedding profile in use, #565); they are still sent back as loaded. */
    readOnly?: readonly string[]
    /** Properties of `initial` with no field, sent back as loaded (a setting the page does not show). */
    kept?: readonly string[]
    /** Every JSON field under *Advanced: edit as JSON*, not only the rest of one with fields above (the Settings page, §5.10). */
    foldJson?: boolean
    /**
     * The save bar instead of Save and Cancel (admin §5.12 rule 7, the Settings page): it counts the unsaved changes and
     * emits `dirty`; Discard emits `cancel`, so the parent mounts the form again from the values loaded.
     */
    saveBar?: boolean
  }>(),
  { models: () => [], readOnly: () => [], kept: () => [] },
)
const emit = defineEmits<{
  (e: 'saved', response: unknown, body: Record<string, unknown>): void
  (e: 'cancel'): void
  /** The save was refused; the form shows the error itself, and a parent may say more (an embedding profile's test outcome). */
  (e: 'failed', error: unknown, body: Record<string, unknown>): void
  /** Whether the form has unsaved changes. */
  (e: 'dirty', dirty: boolean): void
}>()

// Mounted per form (the parent keys it), so fields and the start values are read once.
const idOf = (name: string) => `${props.formId}-${name}`
const membersOf = (parent: string) => props.fields.filter((f) => f.parent === parent).map((f) => f.name)
function startValue(field: FieldSpec): unknown {
  if (field.parent) return memberOf(props.initial[field.parent], field.name)
  const value = props.initial[field.name]
  const members = membersOf(field.name)
  if (members.length === 0 || !isObject(value)) return value
  return Object.fromEntries(Object.entries(value).filter(([k]) => !members.includes(k)))
}
const values = reactive<Record<string, string | boolean>>(Object.fromEntries(props.fields.map((f) => [f.name, toInput(f, startValue(f))])))
const saving = ref(false)
const form = useFormErrors(Object.fromEntries(props.fields.map((f) => [f.name, idOf(f.name)])))

function hint(field: FieldSpec): string | undefined {
  const extra = field.kind === 'list' ? PLATFORM.form.listHint : field.kind === 'json' ? PLATFORM.form.jsonHint : undefined
  const picked = field.kind === 'json' && membersOf(field.name).length > 0 ? PLATFORM.form.membersAbove : undefined
  return [field.help, extra, picked].filter(Boolean).join(' ') || undefined
}

/**
 * A `switchCount` field's switch (admin design §5.10), its own state, so editing the count never turns it off: on when the
 * loaded value is a number other than 0, else off. Off sends 0; on sends the count, which must then be filled in.
 */
const switches = reactive<Record<string, boolean>>(Object.fromEntries(props.fields.filter((f) => f.kind === 'switchCount').map((f) => {
  const value = startValue(f)
  return [f.name, typeof value === 'number' && value !== 0]
})))

// The unsaved changes (useDirty): every field as entered, and each switch-and-count's switch.
const dirty = useDirty(() => ({ ...values, switches: { ...switches } }))
dirty.reset()
watch(dirty.dirty, (d) => emit('dirty', d))
onBeforeUnmount(() => emit('dirty', false))

function switchOn(field: FieldSpec): boolean {
  return switches[field.name] === true
}

/** The switch's description: the field's help and, while off, an error on the field. */
function switchDescribedBy(field: FieldSpec): string | undefined {
  const ids = [field.help ? `${idOf(field.name)}-help` : '', !switchOn(field) && form.errors[field.name] ? `${idOf(field.name)}-switch-error` : '']
  return ids.filter(Boolean).join(' ') || undefined
}

/** On again starts the count at the field's `onValue` (admin design §5.10: "on again brings back 100"). */
function setSwitch(field: FieldSpec, on: boolean): void {
  switches[field.name] = on
  if (on) values[field.name] = String(field.onValue ?? 1)
}

/** A select option's text: an information class by its name in the UI (admin design §5.7), anything else as it is. */
function optionLabel(value: string): string {
  return LEVEL_LABEL[value as Level] ?? value
}

/** A platform rule's own text when the refusal names a constraint that has one (`limits_from_gateway`, admin design §4.10). */
function platformRuleMessage(error: unknown): string | undefined {
  if (!isApiError(error) || error.problem?.code !== 'platform_rule') return undefined
  const constraint = error.problem.params?.constraint
  return constraint ? PLATFORM_RULE_MESSAGES[constraint] : undefined
}

/** The request body from the controls, or null after marking the fields that cannot be read. */
function collect(): Record<string, unknown> | null {
  const body: Record<string, unknown> = {}
  const problems: Record<string, string> = {}
  const members: Record<string, Record<string, unknown>> = {}
  for (const field of props.fields) {
    if (field.kind === 'switchCount' && !switchOn(field)) {
      body[field.name] = 0
      continue
    }
    try {
      const value = fromInput(field, values[field.name] ?? '')
      if (field.kind === 'switchCount' && value === undefined) {
        problems[field.name] = PLATFORM.form.required
        continue
      }
      // An unset member is left out: the section's reader treats a missing member as unset.
      if (field.parent) {
        if (value !== undefined && value !== null && !(Array.isArray(value) && value.length === 0)) (members[field.parent] ??= {})[field.name] = value
      } else if (value !== undefined) body[field.name] = value
      else if (field.required) problems[field.name] = PLATFORM.form.required
    } catch (e) {
      if (!(e instanceof InputError)) throw e
      problems[field.name] = { json: PLATFORM.form.invalidJson, date: PLATFORM.form.invalidDate }[e.message] ?? PLATFORM.form.invalidNumber
    }
  }
  for (const parent of new Set(props.fields.flatMap((f) => (f.parent ? [f.parent] : [])))) {
    const rest = body[parent] ?? {}
    if (isObject(rest)) body[parent] = { ...rest, ...members[parent] }
    else problems[parent] ??= PLATFORM.form.invalidJson
  }
  if (!form.validate(problems)) return null
  for (const name of props.kept) if (props.initial[name] !== undefined) body[name] = props.initial[name]
  if (props.initial.version !== undefined && props.initial.version !== null) body.version = props.initial.version
  return body
}

async function save(): Promise<void> {
  const body = collect()
  if (!body) return
  saving.value = true
  try {
    emit('saved', await request(props.method.toUpperCase() as 'POST' | 'PUT', props.url, { body }), body)
  } catch (e) {
    form.applyServerError(e)
    const rule = platformRuleMessage(e)
    if (rule) form.formError.value = rule
    emit('failed', e, body)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <form :id="formId" class="grid gap-5" novalidate @submit.prevent="save">
    <template v-for="field in fields" :key="field.name">
      <div v-if="field.kind === 'switch'" class="grid gap-1">
        <!-- A visible label that also names the switch (#565; WCAG 2.5.3 Label in Name, 3.3.2 Labels or Instructions). -->
        <div class="flex items-center gap-3">
          <UiSwitch
            v-model="values[field.name] as boolean" :labelledby="`${idOf(field.name)}-label`" :describedby="field.help ? `${idOf(field.name)}-help` : undefined"
            :disabled="readOnly.includes(field.name)"
          />
          <span :id="`${idOf(field.name)}-label`" class="font-medium">{{ field.label }}</span>
        </div>
        <p v-if="field.help" :id="`${idOf(field.name)}-help`" class="text-small text-fg-3">{{ field.help }}</p>
      </div>
      <div v-else-if="field.kind === 'switchCount'" class="grid gap-3" :data-test="`switch-count-${field.name}`">
        <div class="grid gap-1">
          <div class="flex items-center gap-3">
            <UiSwitch
              :model-value="switchOn(field)" :labelledby="`${idOf(field.name)}-switch-label`"
              :describedby="switchDescribedBy(field)" :disabled="readOnly.includes(field.name)"
              @update:model-value="setSwitch(field, $event)"
            />
            <span :id="`${idOf(field.name)}-switch-label`" class="font-medium">{{ field.switchLabel ?? field.label }}</span>
          </div>
          <p v-if="field.help" :id="`${idOf(field.name)}-help`" class="text-small text-fg-3">{{ field.help }}</p>
          <p v-if="!switchOn(field) && form.errors[field.name]" :id="`${idOf(field.name)}-switch-error`" class="text-small text-danger">{{ form.errors[field.name] }}</p>
        </div>
        <TextField
          v-if="switchOn(field)" :id="idOf(field.name)" v-model="values[field.name] as string" :label="field.label" :hint="field.countHint"
          :disabled="readOnly.includes(field.name)" :error="form.errors[field.name]" inputmode="numeric" short autocomplete="off"
        />
      </div>
      <SelectField
        v-else-if="field.kind === 'select'" :id="idOf(field.name)" v-model="values[field.name] as string" class="max-w-sm" :label="field.label" :disabled="readOnly.includes(field.name)"
        :options="[...(field.required ? [] : [{ value: '', label: PLATFORM.form.none }]), ...(field.options ?? []).map((o) => ({ value: o, label: optionLabel(o) }))]"
        :hint="field.help" :error="form.errors[field.name]"
      />
      <SelectField
        v-else-if="field.kind === 'model'" :id="idOf(field.name)" v-model="values[field.name] as string" class="max-w-sm" :label="field.label" :disabled="readOnly.includes(field.name)"
        :options="modelOptions(field, models, values[field.name] as string)" :hint="modelHint(field, models)" :error="form.errors[field.name]"
      />
      <!-- A JSON field whose members have fields above holds only the rest: under Advanced, open when it is refused. -->
      <details v-else-if="field.kind === 'json' && (foldJson || membersOf(field.name).length > 0)" :open="!!form.errors[field.name]" data-test="advanced-json">
        <summary class="cursor-pointer font-medium">{{ PLATFORM.form.advancedJson }}</summary>
        <p class="mt-1 text-small text-fg-3">{{ PLATFORM.form.advancedJsonHint }}</p>
        <TextAreaField
          :id="idOf(field.name)" v-model="values[field.name] as string" class="mt-3" :label="field.label" :hint="hint(field)" :error="form.errors[field.name]"
          :rows="8" mono
        />
      </details>
      <TextAreaField
        v-else-if="field.kind === 'json' || field.kind === 'list'" :id="idOf(field.name)" v-model="values[field.name] as string" :label="field.label"
        :hint="hint(field)" :error="form.errors[field.name]" :rows="field.kind === 'json' ? 8 : 3" mono
      />
      <TextAreaField
        v-else-if="field.kind === 'longtext'" :id="idOf(field.name)" v-model="values[field.name] as string" :label="field.label"
        :hint="hint(field)" :error="form.errors[field.name]" :rows="8"
      />
      <TextField
        v-else-if="field.kind === 'datetime'" :id="idOf(field.name)" v-model="values[field.name] as string" type="datetime-local" :label="field.label" :hint="field.help"
        :disabled="readOnly.includes(field.name)" :error="form.errors[field.name]"
      />
      <TextField
        v-else :id="idOf(field.name)" v-model="values[field.name] as string" :label="field.label" :hint="field.help" :disabled="readOnly.includes(field.name)"
        :error="form.errors[field.name]" :inputmode="field.kind === 'number' ? 'decimal' : undefined" :short="field.kind === 'number'" autocomplete="off"
      />
    </template>
    <!-- Extra controls that act on the values as entered (an embedding profile's Test), before the form's own error. -->
    <slot name="extra" :collect="collect" />
    <InlineError v-if="form.formError.value" :message="form.formError.value" />
    <SaveBar v-if="saveBar" :changes="dirty.changes.value" :saving="saving" @save="save" @discard="emit('cancel')" />
    <div v-else class="flex gap-2">
      <UiButton variant="primary" type="submit" :loading="saving" data-test="save">{{ submitLabel }}</UiButton>
      <UiButton variant="quiet" @click="emit('cancel')">{{ COMMON.cancel }}</UiButton>
    </div>
  </form>
</template>
