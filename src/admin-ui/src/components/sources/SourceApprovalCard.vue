<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api'
import type { Source } from '@/api/types'
import SourceApproveDrawer from '@/components/sources/SourceApproveDrawer.vue'
import SourceCheckDrawer from '@/components/sources/SourceCheckDrawer.vue'
import CheckField from '@/components/ui/CheckField.vue'
import ConfirmDialog from '@/components/ui/ConfirmDialog.vue'
import DetailRow from '@/components/ui/DetailRow.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiCard from '@/components/ui/UiCard.vue'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import { formatDate, formatDateTime } from '@/utils/format'
import { APPROVAL, CLOSED } from '@/utils/labels'

// A website that isn't open to everyone is fetched only while a platform administrator's approval of it holds. The card says where
// that stands and what happens next, to everyone who can read the source; a platform administrator approves, renews and ends it here,
// and an administrator of the department checks and previews the website once it is approved.
const props = defineProps<{ source: Source; builtIn?: boolean }>()
const emit = defineEmits<{ (e: 'saved', source: Source): void; (e: 'conflict'): void }>()
const auth = useAuthStore()
const ui = useUiStore()
const approval = computed(() => props.source.closed!.approval)
const state = computed(() => approval.value.state)
const until = computed(() => (approval.value.until ? formatDate(approval.value.until) : ''))
const leaves = computed(() => (approval.value.withheldFrom ? formatDate(approval.value.withheldFrom) : ''))
/** The last 30 days: the admins are reminded on Home too. */
const ending = computed(() => state.value === 'approved' && new Date(approval.value.until!).getTime() - Date.now() <= 30 * 24 * 3600 * 1000)
const lead = computed(() => {
  switch (state.value) {
    case 'waiting': return APPROVAL.waiting(leaves.value)
    case 'changed': return approval.value.newHosts.length ? APPROVAL.changed(CLOSED.hosts(approval.value.newHosts), leaves.value) : APPROVAL.waiting(leaves.value)
    case 'ended': return APPROVAL.ended(until.value, leaves.value)
    case 'withheld': return approval.value.withheldAt ? APPROVAL.withheldNow(leaves.value) : approval.value.until ? APPROVAL.withheld(until.value, leaves.value) : APPROVAL.withheldNever(leaves.value)
    default: return ending.value ? APPROVAL.ending(until.value) : APPROVAL.approved(until.value)
  }
})
const tone = computed(() => (state.value === 'approved' ? (ending.value ? 'warn' : 'ok') : state.value === 'withheld' ? 'danger' : 'warn'))
const canApprove = computed(() => auth.isPlatformAdmin && !props.builtIn)
const canCheck = computed(() => auth.can('manage') && !props.builtIn && state.value === 'approved')
const approving = ref(false)
const checking = ref(false)
const stopping = ref(false)
/** Chosen when the approval is ended; not ticked from the start. */
const atOnce = ref(false)
/** Afterwards, while the pages still answer without an approval in force. */
const canWithhold = computed(() => canApprove.value && (state.value === 'ended' || state.value === 'waiting'))
const withholding = ref(false)
watch(stopping, (open) => { if (open) atOnce.value = false })

async function end(): Promise<void> {
  emit('saved', await api.sources.endApproval(props.source.id, props.source.version, atOnce.value))
  ui.notify(APPROVAL.endedNotice)
}
async function withhold(): Promise<void> {
  emit('saved', await api.sources.withhold(props.source.id, props.source.version))
  ui.notify(APPROVAL.withholdNotice)
}
function approved(source: Source): void {
  emit('saved', source)
  ui.notify(APPROVAL.approvedNotice)
}
</script>

<template>
  <UiCard :title="APPROVAL.title" data-test="approval">
    <template #actions><UiBadge :tone="tone" :label="ending ? APPROVAL.endingBadge : APPROVAL.states[state]" data-test="approval-state" /></template>
    <p class="max-w-prose" data-test="approval-lead">{{ lead }}</p>
    <dl class="m-0 mt-3">
      <DetailRow :label="APPROVAL.hosts"><span class="font-mono text-small" data-test="approval-hosts">{{ approval.hosts.join(', ') }}</span></DetailRow>
      <DetailRow :label="APPROVAL.method">{{ APPROVAL.methods[approval.method] ?? approval.method }}</DetailRow>
      <DetailRow v-if="approval.approvedAt" :label="APPROVAL.approvedBy">
        <span data-test="approved-by">{{ CLOSED.confirmedValue(approval.approvedByName ?? approval.approvedBy ?? '', formatDateTime(approval.approvedAt)) }}</span>
        <span v-if="approval.own" class="block text-small text-fg-2" data-test="approval-own">{{ APPROVAL.own }}</span>
      </DetailRow>
      <DetailRow v-if="approval.endedAt" :label="APPROVAL.endedBy">
        <span data-test="ended-by">{{ CLOSED.confirmedValue(approval.endedByName ?? approval.endedBy ?? '', formatDateTime(approval.endedAt)) }}</span>
      </DetailRow>
      <DetailRow v-if="approval.withheldAt" :label="APPROVAL.withheldBy">
        <span data-test="withheld-by">{{ CLOSED.confirmedValue(approval.withheldByName ?? approval.withheldBy ?? '', formatDateTime(approval.withheldAt)) }}</span>
      </DetailRow>
    </dl>
    <p v-if="approval.approvedAt" class="mt-3 max-w-prose text-small text-fg-2" data-test="approval-reserved">{{ APPROVAL.reserved }}</p>
    <p v-if="!canApprove && state !== 'approved'" class="mt-3 text-small text-fg-2" data-test="approval-ask">{{ APPROVAL.ask }}</p>
    <div v-if="canApprove || canCheck" class="mt-4 flex flex-wrap gap-2">
      <UiButton v-if="canApprove" :variant="state === 'approved' && !ending ? undefined : 'primary'" icon="check" data-test="approve" @click="approving = true">
        {{ approval.approvedAt ? APPROVAL.renew : APPROVAL.approve }}
      </UiButton>
      <UiButton v-if="canCheck" icon="preview" data-test="check-website" @click="checking = true">{{ APPROVAL.check }}</UiButton>
      <UiButton v-if="canApprove && (state === 'approved' || (state === 'changed' && approval.until))" variant="danger" data-test="end-approval" @click="stopping = true">{{ APPROVAL.end }}</UiButton>
      <UiButton v-if="canWithhold" variant="danger" data-test="withhold" @click="withholding = true">{{ APPROVAL.withhold }}</UiButton>
    </div>
    <SourceApproveDrawer v-if="canApprove" v-model:open="approving" :source="source" @saved="approved" @conflict="emit('conflict')" />
    <SourceCheckDrawer v-if="canCheck" v-model:open="checking" :source="source" />
    <ConfirmDialog
      v-if="canApprove" v-model:open="stopping" :title="APPROVAL.endTitle" :confirm-label="APPROVAL.end" danger :consequence="atOnce ? APPROVAL.endConsequenceNow : APPROVAL.endConsequence" :action="end"
    >
      <template #choice><CheckField id="end-withhold" v-model="atOnce" :label="APPROVAL.withholdNow" :description="APPROVAL.withholdHint" /></template>
    </ConfirmDialog>
    <ConfirmDialog
      v-if="canWithhold" v-model:open="withholding" :title="APPROVAL.withholdTitle" :confirm-label="APPROVAL.withholdAction" danger :consequence="APPROVAL.withholdConsequence" :action="withhold"
    />
  </UiCard>
</template>
