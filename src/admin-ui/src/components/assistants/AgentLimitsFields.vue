<script setup lang="ts">
import TextField from '@/components/ui/TextField.vue'
import { formatNumber } from '@/utils/format'
import { ASSISTANT_TOOLS as L } from '@/utils/labels'
import { AGENT_LIMITS, LIMIT_FIELDS, limitRange, type LimitField } from '@/utils/tools'

// The agent loop's limits on the Build tab (tools design §6.5, V14; B-92, B-98): tool calls, seconds and cost per question
// and calls at the same time. Anyone who edits the assistant may lower the defaults; a platform admin may raise them up to
// the platform's hard caps. Saved with the draft (`PUT /api/assistants/{id}/limits` after the draft's save).
const props = defineProps<{ modelValue: Record<LimitField, string>; errors: Partial<Record<LimitField, string>>; platformAdmin: boolean; disabled?: boolean }>()
const emit = defineEmits<{ (e: 'update:modelValue', value: Record<LimitField, string>): void }>()

const LABELS: Record<LimitField, string> = {
  maxToolCalls: L.maxToolCalls, maxSeconds: L.maxSeconds, maxCostUsd: L.maxCostUsd, maxParallelCalls: L.maxParallelCalls,
}
const show = (field: LimitField, value: number) => (field === 'maxCostUsd' ? String(value) : formatNumber(value))
const hint = (field: LimitField) => L.limitHint(show(field, AGENT_LIMITS.defaults[field]), show(field, limitRange(field, props.platformAdmin)[1]))

function set(field: LimitField, value: string): void {
  emit('update:modelValue', { ...props.modelValue, [field]: value })
}
</script>

<template>
  <fieldset class="grid gap-3" data-test="agent-limits">
    <legend class="mb-1 font-medium">{{ L.limits }}</legend>
    <p class="text-small text-fg-2">{{ platformAdmin ? L.limitsLeadAdmin : L.limitsLead }}</p>
    <div class="grid gap-3 sm:grid-cols-2">
      <TextField
        v-for="field in LIMIT_FIELDS" :id="`agent-limit-${field}`" :key="field" short :inputmode="field === 'maxCostUsd' ? 'decimal' : 'numeric'"
        :label="LABELS[field]" :hint="hint(field)" :error="errors[field]" :disabled="disabled" :model-value="modelValue[field]"
        :data-test="`limit-${field}`" @update:model-value="set(field, $event)"
      />
    </div>
  </fieldset>
</template>
