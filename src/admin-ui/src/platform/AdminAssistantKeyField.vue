<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { api } from '@/api'
import type { GatewayKey } from '@/api/types'
import KeySettings from '@/components/gateway/KeySettings.vue'
import SelectField from '@/components/ui/SelectField.vue'
import { gatewayHref } from '@/utils/gateway'
import { ADMIN_ASSISTANT_SETTINGS as L, COMMON, GATEWAY_KEY } from '@/utils/labels'

// The admin assistant's gateway key (admin design §18.6), as the key picker (`GatewayKeyPicker`) shows a department's keys:
// the assistant belongs to no department, so the picker lists the assigned keys of every department, each with its
// department's name. Empty: the calls run as kalla-admin's own key. A key that cannot be chosen is listed, not selectable,
// with its reason; the chosen key's settings are shown read-only. V39's other checks (residency, models) run on save.
const props = defineProps<{ id: string; modelValue: string; error?: string | null }>()
const emit = defineEmits<{ (e: 'update:modelValue', value: string): void }>()

interface DepartmentKey { key: GatewayKey; department: string }
const keys = ref<DepartmentKey[] | null>(null)
const adminUrl = ref<string | null>(null)
const failed = ref(false)

onMounted(async () => {
  try {
    const departments = await api.organisation.departmentNames()
    const lists = await Promise.all(departments.map(async (d) => ({ department: d.name, list: await api.gateway.keys(d.id) })))
    adminUrl.value = lists.find((l) => l.list.adminUrl)?.list.adminUrl ?? null
    keys.value = lists.flatMap((l) => l.list.keys.map((key) => ({ key, department: l.department })))
  } catch {
    failed.value = true
  }
})

const chosen = computed(() => keys.value?.find((k) => k.key.id === props.modelValue)?.key ?? null)
// A saved key the mirror no longer lists (revoked): kept as the value, marked, until another is chosen.
const gone = computed(() => props.modelValue !== '' && keys.value !== null && chosen.value === null)
const options = computed(() => [
  { value: '', label: L.keyNone },
  ...(gone.value ? [{ value: props.modelValue, label: `${props.modelValue} — ${GATEWAY_KEY.gone}`, disabled: true }] : []),
  ...(keys.value ?? []).map(({ key, department }) => ({
    value: key.id,
    label: key.selectable ? L.keyOption(key.name, department) : `${L.keyOption(key.name, department)} — ${GATEWAY_KEY.notSelectable(key.reason ?? key.status)}`,
    // The saved key stays selectable in the list so the form shows it, even when it can no longer be chosen anew.
    disabled: !key.selectable && key.id !== props.modelValue,
  })),
])
const link = computed(() => (chosen.value ? gatewayHref(adminUrl.value, '/keys') : null))
</script>

<template>
  <div class="grid gap-3">
    <SelectField
      :id="id" class="max-w-sm" :label="L.key" :model-value="modelValue" :options="options" :error="error" :disabled="keys === null && !failed"
      @update:model-value="emit('update:modelValue', $event)"
    />
    <p v-if="failed" class="text-small text-danger" role="alert" data-test="key-load-failed">{{ GATEWAY_KEY.loadFailed }}</p>
    <p v-else-if="keys && keys.length === 0" class="text-small text-fg-2" data-test="no-keys">{{ L.noKeys }}</p>
    <p v-if="gone" class="text-small text-danger" data-test="key-gone">{{ GATEWAY_KEY.gone }}</p>
    <div v-if="chosen" class="rounded-card border border-border p-3 text-small" data-test="key-settings">
      <p class="mb-2 font-medium">{{ GATEWAY_KEY.settings }}</p>
      <p v-if="!chosen.selectable" class="mb-2 text-danger" data-test="key-unusable">{{ GATEWAY_KEY.notSelectable(chosen.reason ?? chosen.status) }}</p>
      <KeySettings :gateway-key="chosen" />
      <a v-if="link" :href="link" target="_blank" rel="noopener noreferrer" class="mt-2 inline-block underline" data-test="key-link">
        {{ GATEWAY_KEY.openInGateway }} <span class="sr-only">{{ COMMON.opensInNewTab }}</span>
      </a>
    </div>
  </div>
</template>
