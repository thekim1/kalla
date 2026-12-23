<script setup lang="ts">
import { computed, ref, useId, watch } from 'vue'
import { api } from '@/api'
import type { ToolApproverKind, ToolDefinition } from '@/api/types'
import CheckField from '@/components/ui/CheckField.vue'
import ConfirmDialog from '@/components/ui/ConfirmDialog.vue'
import InlineError from '@/components/ui/InlineError.vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import { useUiStore } from '@/stores/ui'
import { actorText, formatDateTime } from '@/utils/format'
import { problemMessage } from '@/utils/problem'
import { TOOL_DEFINITION as L, TOOL_SERVER } from '@/utils/labels'
import { approvalView, canonicalJson, definitionDiff } from '@/utils/tools'

// A tool definition as its approvers read it (tools design §4.4, §4.5): the title, description, input schema and annotations
// the model reads; the heuristic warnings; for a new definition of an approved tool (drift, or a planned change) the diff
// against the pinned one; the approvals with who gave them. A platform admin approves as `platform-admin` (only a read-only
// tool, with the confirmation), a listed system owner as `system-owner`. Two different people: the API refuses a second
// approval by the same person (`same_approver`), and the drawer says so in its own words. Withdrawing turns an approved tool off.
const props = defineProps<{ open: boolean; definitionId: string | null; platformAdmin: boolean; systemOwner: boolean }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'changed'): void }>()
const ui = useUiStore()
const uid = useId()

const definition = ref<ToolDefinition | null>(null)
const loadError = ref<string | null>(null)
const comment = ref('')
const readOnly = ref(false)
const readOnlyError = ref<string | null>(null)
const busy = ref<ToolApproverKind | null>(null)
const refusal = ref<string | null>(null)
const withdrawing = ref<ToolApproverKind | null>(null)

const view = computed(() => (definition.value ? approvalView(definition.value, { platformAdmin: props.platformAdmin, systemOwner: props.systemOwner }) : null))
const diff = computed(() => (definition.value?.pinnedDefinition ? definitionDiff(definition.value, definition.value.pinnedDefinition) : null))
const full = computed(() => props.platformAdmin || props.systemOwner)
const status = computed(() => {
  const d = definition.value
  if (!d) return null
  if (d.pinned) return { label: L.pinned, tone: 'ok' as const }
  return d.preRegistered ? { label: L.preRegistered, tone: 'accent' as const } : { label: L.pending, tone: 'warn' as const }
})

function warningText(w: { code: string; where: string; match: string | null }): string {
  const text = L.warningKinds[w.code]
  return text ? text(w.where, w.match) : L.unknownWarning(w.code, w.where)
}

async function load(): Promise<void> {
  definition.value = null
  loadError.value = null
  refusal.value = null
  if (!props.definitionId) return
  try {
    definition.value = await api.toolDefinitions.get(props.definitionId)
  } catch (e) {
    loadError.value = problemMessage(e)
  }
}

watch(
  () => [props.open, props.definitionId] as const,
  ([open]) => {
    if (!open) return
    comment.value = ''
    readOnly.value = false
    readOnlyError.value = null
    void load()
  },
  { immediate: true },
)

async function approve(kind: ToolApproverKind): Promise<void> {
  if (!definition.value) return
  refusal.value = null
  readOnlyError.value = null
  if (kind === 'platform-admin' && !readOnly.value) {
    readOnlyError.value = L.readOnlyRequired
    return
  }
  busy.value = kind
  try {
    const saved = await api.toolDefinitions.approve(definition.value.id, {
      approverKind: kind, comment: comment.value.trim() || null, readOnlyConfirmed: kind === 'platform-admin' ? readOnly.value : false,
    })
    definition.value = saved
    comment.value = ''
    ui.notify(saved.pinned && saved.approved ? L.pinnedNow : L.approved)
    emit('changed')
  } catch (e) {
    // same_approver is the two-person rule (tools design §4.5); every refusal is shown in the drawer, next to the button.
    refusal.value = problemMessage(e)
  } finally {
    busy.value = null
  }
}

async function withdraw(): Promise<void> {
  if (!definition.value || !withdrawing.value) return
  const result = await api.toolDefinitions.withdraw(definition.value.id, withdrawing.value)
  definition.value = result.definition
  ui.notify(result.affected.length ? L.withdrawnAffected(result.affected.map((a) => a.name).join(', ')) : L.withdrawn)
  emit('changed')
}

const kindName = (kind: ToolApproverKind) => (kind === 'platform-admin' ? L.kindAdmin : L.kindOwner)
const canWithdraw = (kind: ToolApproverKind) => (kind === 'platform-admin' ? props.platformAdmin : props.platformAdmin || props.systemOwner)
/** The kinds this definition needs, in order, with the approval given for each (or none yet). */
const rows = computed(() => {
  const d = definition.value
  if (!d) return []
  const kinds: ToolApproverKind[] = ['platform-admin', 'system-owner']
  return kinds.map((kind) => ({ kind, approval: d.approvals.find((a) => a.approverKind === kind) ?? null, standsIn: kind === 'system-owner' && d.preRegistered }))
})
</script>

<template>
  <UiDrawer :open="open" wide :title="L.title(definition?.toolName ?? '')" :subtitle="definition?.serverSlug" @update:open="emit('update:open', $event)">
    <InlineError v-if="loadError" :message="loadError" />
    <div v-else-if="definition" class="grid gap-6" data-test="definition">
      <div class="flex flex-wrap items-center gap-2">
        <UiBadge v-if="status" :tone="status.tone" :label="status.label" data-test="definition-status" />
        <UiBadge :tone="definition.riskLevel === 'read' ? 'neutral' : 'warn'" :label="TOOL_SERVER.riskLevels[definition.riskLevel] ?? definition.riskLevel" />
        <span class="text-small text-fg-3">{{ L.captured }} {{ formatDateTime(definition.capturedAt) }}</span>
      </div>
      <p v-if="!full" class="text-fg-2" data-test="reader-note">{{ L.readerNote }}</p>

      <section class="grid gap-3" :aria-labelledby="`${uid}-read`">
        <h3 :id="`${uid}-read`" class="sr-only">{{ L.description }}</h3>
        <div v-if="definition.title"><p class="text-small text-fg-2">{{ L.titleField }}</p><p class="font-medium">{{ definition.title }}</p></div>
        <div>
          <p class="text-small text-fg-2">{{ L.description }}</p>
          <p class="whitespace-pre-wrap break-words" data-test="description">{{ definition.description || L.noDescription }}</p>
        </div>
        <div>
          <p class="text-small text-fg-2">{{ L.inputSchema }}</p>
          <!-- A box that scrolls takes the focus, so the keyboard can scroll it (WCAG 2.1.1; #1676). -->
          <pre class="max-h-80 overflow-auto rounded-control bg-surface-2 p-3 font-mono text-small" tabindex="0" role="group" :aria-label="L.inputSchema" data-test="schema">{{ canonicalJson(definition.inputSchema) }}</pre>
        </div>
        <div>
          <p class="text-small text-fg-2">{{ L.annotations }}</p>
          <pre
            v-if="definition.annotations" class="overflow-auto rounded-control bg-surface-2 p-3 font-mono text-small"
            tabindex="0" role="group" :aria-label="L.annotations" data-test="annotations"
          >{{ canonicalJson(definition.annotations) }}</pre>
          <p v-else class="text-fg-3">{{ L.noAnnotations }}</p>
        </div>
        <p class="break-all font-mono text-small text-fg-3">{{ L.hash }}: {{ definition.hash }}</p>
      </section>

      <section v-if="full" class="grid gap-2" :aria-labelledby="`${uid}-warnings`" data-test="warnings">
        <h3 :id="`${uid}-warnings`" class="font-medium">{{ L.warnings }}</h3>
        <p class="text-small text-fg-2">{{ L.warningsLead }}</p>
        <ul v-if="definition.warnings.length" class="ml-5 list-disc text-warn">
          <li v-for="(w, i) in definition.warnings" :key="i" data-test="warning">{{ warningText(w) }}</li>
        </ul>
        <p v-else class="text-fg-3">{{ L.noWarnings }}</p>
      </section>

      <section v-if="diff" class="grid gap-3" :aria-labelledby="`${uid}-diff`" data-test="diff">
        <h3 :id="`${uid}-diff`" class="font-medium">{{ L.diff }}</h3>
        <p v-if="diff.length === 0" class="text-fg-3">{{ L.diffNone }}</p>
        <div v-for="field in diff" :key="field.field" class="grid gap-1" :data-test="`diff-${field.field}`">
          <p class="text-small text-fg-2">{{ L.diffField[field.field] }}</p>
          <pre
            class="max-h-80 overflow-auto rounded-control border border-border p-2 font-mono text-small"
            tabindex="0" role="group" :aria-label="`${L.diff}: ${L.diffField[field.field]}`"
          ><template v-for="(line, i) in field.lines" :key="i"><span
            :class="line.kind === 'removed' ? 'block bg-danger-soft text-danger' : line.kind === 'added' ? 'block bg-ok-soft text-ok' : 'block'"
            :data-kind="line.kind"
          ><span class="sr-only">{{ line.kind === 'removed' ? L.removedLine : line.kind === 'added' ? L.addedLine : '' }} </span>{{ line.kind === 'removed' ? '− ' : line.kind === 'added' ? '+ ' : '  ' }}{{ line.text }}</span></template></pre>
        </div>
      </section>

      <section v-if="full" class="grid gap-3" :aria-labelledby="`${uid}-approvals`" data-test="approvals">
        <h3 :id="`${uid}-approvals`" class="font-medium">{{ L.approvals }}</h3>
        <p class="text-small text-fg-2">{{ L.approvalsLead }}</p>
        <ul class="divide-y divide-border rounded-card border border-border">
          <li v-for="row in rows" :key="row.kind" class="flex flex-wrap items-center justify-between gap-2 px-3 py-2.5" :data-test="`approval-${row.kind}`">
            <span class="min-w-0">
              <span class="block font-medium">{{ L.approvalKinds[row.kind] }}</span>
              <span v-if="row.approval" class="block text-small text-fg-2">
                {{ L.approvedBy(actorText(row.approval.approver, row.approval.approverName), formatDateTime(row.approval.approvedAt)) }}<template v-if="row.approval.comment"> · {{ row.approval.comment }}</template>
              </span>
              <span v-else-if="row.standsIn" class="block text-small text-fg-2">{{ L.standsForOwner }}</span>
              <span v-else class="block text-small text-fg-3">{{ L.notYet }}</span>
            </span>
            <UiButton
              v-if="row.approval && canWithdraw(row.kind)" size="sm" variant="quiet" :aria-label="L.withdrawFor(kindName(row.kind))"
              :data-test="`withdraw-${row.kind}`" @click="withdrawing = row.kind"
            >
              {{ L.withdraw }}
            </UiButton>
          </li>
        </ul>

        <div v-if="view && view.missing.length && (platformAdmin || systemOwner)" class="grid gap-3" data-test="approve-form">
          <p v-if="view.missing.includes('platform-admin') && platformAdmin && definition.riskLevel !== 'read'" class="text-warn" data-test="write-tool">{{ L.writeTool }}</p>
          <template v-if="view.canGive.length">
            <div v-if="view.canGive.includes('platform-admin')" class="grid gap-1">
              <CheckField v-model="readOnly" :label="L.readOnlyConfirm" data-test="read-only" />
              <p v-if="readOnlyError" class="text-small text-danger" data-test="read-only-error">{{ readOnlyError }}</p>
            </div>
            <TextAreaField :id="`${uid}-comment`" v-model="comment" :rows="2" :label="L.comment" />
            <div class="flex flex-wrap gap-2">
              <UiButton
                v-for="kind in view.canGive" :key="kind" :variant="kind === view.canGive[0] ? 'primary' : 'secondary'" :loading="busy === kind"
                :aria-describedby="refusal ? `${uid}-refusal` : undefined" :data-test="`approve-${kind}`" @click="approve(kind)"
              >
                {{ L.approveAs(kindName(kind)) }}
              </UiButton>
            </div>
          </template>
          <p v-if="refusal" :id="`${uid}-refusal`" role="alert" class="rounded-control bg-danger-soft p-3 text-small text-danger" data-test="refusal">{{ refusal }}</p>
        </div>
      </section>
    </div>
    <ConfirmDialog
      :open="withdrawing !== null" :title="L.withdrawTitle" :consequence="L.withdrawConsequence" :confirm-label="L.withdraw" danger
      :action="withdraw" @update:open="!$event && (withdrawing = null)"
    />
  </UiDrawer>
</template>

