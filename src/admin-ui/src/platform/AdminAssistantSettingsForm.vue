<script setup lang="ts">
import { computed, onBeforeUnmount, reactive, ref, watch } from 'vue'
import { api } from '@/api'
import type { AdminAssistantSettings, GatewayModel } from '@/api/types'
import FieldGroup from '@/components/ui/FieldGroup.vue'
import FormField from '@/components/ui/FormField.vue'
import InlineError from '@/components/ui/InlineError.vue'
import SaveBar from '@/components/ui/SaveBar.vue'
import SelectField from '@/components/ui/SelectField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiSwitch from '@/components/ui/UiSwitch.vue'
import { NO_PASSWORD_MANAGER } from '@/components/ui/noAutofill'
import { useDirty } from '@/composables/useDirty'
import { useFormErrors } from '@/composables/useFormErrors'
import { useAdminAssistantStore } from '@/stores/assistant'
import { ADMIN_ASSISTANT, ADMIN_ASSISTANT_SETTINGS as L } from '@/utils/labels'
import { problemMessage } from '@/utils/problem'
import AdminAssistantKeyField from './AdminAssistantKeyField.vue'
import {
  ADMIN_ASSISTANT_CEILINGS, LIMIT_DEFAULTS, adminAssistantForm, adminAssistantRequest, assistantModelHint, assistantModelOptions, assistantOn, refusalField,
  type AdminAssistantField,
} from './adminAssistantSettings'

// The Admin assistant section of the Settings page (admin design §18.6, §18.9): the model (chat models with tool support that
// the key may use), the ceiling as two radio cards with neither chosen until one is saved, the optional gateway key and the
// limits per question. Above the form, while the saved model or ceiling is unset, the line that the assistant is off. The
// *Writes* switch (§18.11, §18.13) shows only while the form has the assistant on, off by default, with its sentence beside it;
// the save always sends it. The *Handbook* switch (§19.1) shows always: it also hides Help's search box, which works without the
// assistant. After a save the panel's store reads the capabilities again, so the top-bar button and the
// write tools appear or go without a reload.
// The save bar (admin §5.12 rule 7): Discard emits `cancel`, so the parent mounts the form again from the values loaded.
const props = defineProps<{ initial: Record<string, unknown> }>()
const emit = defineEmits<{ (e: 'saved', response: unknown): void; (e: 'cancel'): void; (e: 'dirty', dirty: boolean): void }>()
const assistant = useAdminAssistantStore()

// Mounted per load (the parent keys it), so the values are read from the props once.
const saved = props.initial as unknown as AdminAssistantSettings
const form = reactive(adminAssistantForm(saved))
const saving = ref(false)
const ids: Record<AdminAssistantField, string> = {
  model: 'admin-assistant-model',
  ceiling: 'admin-assistant-ceiling-Eu',
  gatewayKeyId: 'admin-assistant-key',
  'limits.maxToolCalls': 'admin-assistant-maxToolCalls',
  'limits.maxSeconds': 'admin-assistant-maxSeconds',
  'limits.maxCostUsd': 'admin-assistant-maxCostUsd',
}
const errors = useFormErrors(ids)
const dirty = useDirty(() => ({ ...form }))
dirty.reset()
watch(dirty.dirty, (d) => emit('dirty', d))
onBeforeUnmount(() => emit('dirty', false))

/** The models as the chosen key may use them (`available`), read again when the key changes; null until the first read. */
const models = ref<GatewayModel[] | null>(null)
const modelsError = ref<unknown>(null)
let modelsRead = 0
watch(
  () => form.gatewayKeyId,
  async (key) => {
    const mine = ++modelsRead
    try {
      const list = await api.gateway.models(undefined, key || null)
      if (mine !== modelsRead) return
      models.value = list
      modelsError.value = null
    } catch (e) {
      if (mine === modelsRead) modelsError.value = e
    }
  },
  { immediate: true },
)
const modelOptions = computed(() => assistantModelOptions(models.value ?? [], form.model, form.ceiling))
const modelHint = computed(() => assistantModelHint(models.value ?? []))

const limits = [
  { field: 'limits.maxToolCalls', key: 'maxToolCalls', label: L.maxToolCalls, unit: L.maxToolCallsUnit, hint: L.maxToolCallsHint, inputmode: 'numeric' },
  { field: 'limits.maxSeconds', key: 'maxSeconds', label: L.maxSeconds, unit: L.maxSecondsUnit, hint: L.maxSecondsHint, inputmode: 'numeric' },
  { field: 'limits.maxCostUsd', key: 'maxCostUsd', label: L.maxCostUsd, unit: L.maxCostUsdUnit, hint: L.maxCostUsdHint, inputmode: 'decimal' },
] as const

const on = computed(() => assistantOn(form))

/** Whether the form, as filled in, switches the assistant, or its proposals, on or off when saved: the save bar's consequence. */
const consequence = computed(() => {
  if (on.value !== saved.enabled) return on.value ? L.switchesOn : L.switchesOff
  if (on.value && form.writes !== (saved.writes === 'on')) return form.writes ? L.writesSwitchOn : L.writesSwitchOff
  if (form.handbook !== (saved.handbook !== 'off')) return form.handbook ? L.handbookSwitchOn : L.handbookSwitchOff
  return undefined
})

function switchOff(): void {
  form.model = ''
  form.ceiling = ''
}

async function save(): Promise<void> {
  const { body, problems } = adminAssistantRequest(form, saved.version)
  if (!errors.validate(problems)) return
  saving.value = true
  try {
    const response = await api.adminAssistant.saveSettings(body)
    void assistant.reloadCapabilities()
    emit('saved', response)
  } catch (e) {
    const field = refusalField(e)
    if (field) errors.validate({ [field]: problemMessage(e) } as Partial<Record<AdminAssistantField, string>>)
    else errors.applyServerError(e)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <InlineError v-if="modelsError && models === null" :message="problemMessage(modelsError)" />
  <form v-else id="settings-admin-assistant" class="grid gap-8" novalidate data-test="admin-assistant-settings" @submit.prevent="save">
    <!-- What is saved, not what is typed: the assistant stays off until a save sets both (admin §18.9). -->
    <p v-if="!saved.enabled" class="text-fg-2" data-test="admin-assistant-off">{{ L.off }}</p>

    <FieldGroup :legend="L.modelGroup" :hint="L.modelGroupHint">
      <SelectField
        :id="ids.model" v-model="form.model" class="max-w-sm" :label="L.model" :options="modelOptions" :hint="modelHint" :error="errors.errors.model"
        :disabled="models === null"
      />
      <InlineError v-if="modelsError" :message="problemMessage(modelsError)" />

      <fieldset
        class="grid gap-2" :aria-describedby="['admin-assistant-ceiling-note', errors.errors.ceiling ? 'admin-assistant-ceiling-error' : ''].filter(Boolean).join(' ')"
        data-test="admin-assistant-ceiling"
      >
        <legend class="mb-1 font-medium">{{ L.ceiling }}</legend>
        <p id="admin-assistant-ceiling-note" class="mb-1 text-small text-fg-2" data-test="admin-assistant-ceiling-note">{{ L.ceilingNote }}</p>
        <label
          v-for="c in ADMIN_ASSISTANT_CEILINGS" :key="c"
          class="flex cursor-pointer gap-3 rounded-card border border-border p-3 has-checked:bg-accent-soft has-checked:shadow-inset-selected" :data-test="`ceiling-${c}`"
        >
          <input :id="`admin-assistant-ceiling-${c}`" v-model="form.ceiling" type="radio" name="admin-assistant-ceiling" :value="c" class="mt-1" />
          <span>
            <span class="block font-medium">{{ ADMIN_ASSISTANT.residency[c] }}</span>
            <span class="block text-small text-fg-2">{{ L.ceilingHelp[c] }}</span>
          </span>
        </label>
        <p v-if="errors.errors.ceiling" id="admin-assistant-ceiling-error" class="text-small text-danger">{{ errors.errors.ceiling }}</p>
      </fieldset>

      <div v-if="form.model || form.ceiling" class="flex flex-wrap items-center gap-x-3 gap-y-1">
        <UiButton data-test="admin-assistant-switch-off" aria-describedby="admin-assistant-switch-off-hint" @click="switchOff">{{ L.switchOff }}</UiButton>
        <span id="admin-assistant-switch-off-hint" class="text-small text-fg-3">{{ L.switchOffHint }}</span>
      </div>
    </FieldGroup>

    <!-- Only while the assistant is on (admin §18.13): the switch, named by its visible label, with §18.11's sentence beside it. -->
    <FieldGroup v-if="on" :legend="L.writesGroup" data-test="admin-assistant-writes">
      <div class="grid gap-1">
        <div class="flex items-center gap-3">
          <UiSwitch id="admin-assistant-writes" v-model="form.writes" labelledby="admin-assistant-writes-label" describedby="admin-assistant-writes-note" />
          <span id="admin-assistant-writes-label" class="font-medium">{{ L.writes }}</span>
        </div>
        <p id="admin-assistant-writes-note" class="text-small text-fg-3" data-test="admin-assistant-writes-note">{{ L.writesNote }}</p>
      </div>
    </FieldGroup>

    <!-- Always (admin §19.1): off hides the handbook search and Help's search box; the handbook itself stays in step with the release. -->
    <FieldGroup :legend="L.handbookGroup" data-test="admin-assistant-handbook">
      <div class="grid gap-1">
        <div class="flex items-center gap-3">
          <UiSwitch id="admin-assistant-handbook" v-model="form.handbook" labelledby="admin-assistant-handbook-label" describedby="admin-assistant-handbook-note" />
          <span id="admin-assistant-handbook-label" class="font-medium">{{ L.handbook }}</span>
        </div>
        <p id="admin-assistant-handbook-note" class="text-small text-fg-3" data-test="admin-assistant-handbook-note">{{ L.handbookNote }}</p>
      </div>
    </FieldGroup>

    <FieldGroup :legend="L.keyGroup" :hint="L.keyGroupHint">
      <AdminAssistantKeyField :id="ids.gatewayKeyId" v-model="form.gatewayKeyId" :error="errors.errors.gatewayKeyId" />
    </FieldGroup>

    <FieldGroup :legend="L.limitsGroup" :hint="L.limitsGroupHint">
      <!-- Numbers as short fields with their unit after them and the default as the placeholder (admin §5.10, §5.12 rule 3). -->
      <FormField v-for="l in limits" :id="ids[l.field]" :key="l.key" v-slot="{ id: fieldId, describedBy, invalid }" :label="l.label" :hint="l.hint" :error="errors.errors[l.field]">
        <div class="flex items-center gap-2">
          <input
            :id="fieldId" v-model="form[l.key]" :name="fieldId" type="text" :inputmode="l.inputmode" autocomplete="off" v-bind="NO_PASSWORD_MANAGER"
            :placeholder="String(LIMIT_DEFAULTS[l.key])" :aria-invalid="invalid ? 'true' : undefined"
            :aria-describedby="[`${fieldId}-unit`, describedBy].filter(Boolean).join(' ')" class="field-input max-w-36" :data-test="`admin-assistant-${l.key}`"
          />
          <span :id="`${fieldId}-unit`" class="text-fg-2">{{ l.unit }}</span>
        </div>
      </FormField>
    </FieldGroup>

    <InlineError v-if="errors.formError.value" :message="errors.formError.value" />
    <SaveBar :changes="dirty.changes.value" :saving="saving" :consequence="consequence" @save="save" @discard="emit('cancel')" />
  </form>
</template>
