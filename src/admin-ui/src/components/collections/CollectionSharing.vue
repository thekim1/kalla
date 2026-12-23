<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { api } from '@/api'
import type { ClientSummary, Collection, CollectionAudience, CollectionAudienceEntry, Level, SharingLevel } from '@/api/types'
import CheckField from '@/components/ui/CheckField.vue'
import ConfirmDialog from '@/components/ui/ConfirmDialog.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import InlineError from '@/components/ui/InlineError.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import SaveBar from '@/components/ui/SaveBar.vue'
import SelectField from '@/components/ui/SelectField.vue'
import TextField from '@/components/ui/TextField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { useDirty } from '@/composables/useDirty'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import { formatDateTime } from '@/utils/format'
import { CLOSED, LEVEL_LABEL, MCP_ACCESS, SHARING } from '@/utils/labels'
import { mapFieldErrors, problemMessage } from '@/utils/problem'

// Sharing (admin design §5.5.2, §3.2): who may use the knowledge base in their assistants. Only our department, selected
// departments or the whole municipality; shared use is read-only. Narrowing is refused while another department's
// published assistant links it (V35, `collection_shared_in_use`), and the refusal names those assistants.
// Access over MCP (knowledge design §4.2): the `mcp-client` clients and group claim values that may search it, saved by
// the same save bar after the sharing. With a website that isn't open to everyone, the tab says so beside a wider sharing, and MCP is a
// platform admin's switch (saved at once, after a confirmation): until it is on, the clients and groups listed get nothing.
const props = defineProps<{ collection: Collection; canManage: boolean }>()
const emit = defineEmits<{ (e: 'saved', collection: Collection): void; (e: 'dirty', dirty: boolean): void }>()
const ui = useUiStore()
const auth = useAuthStore()
const closedHosts = computed(() => CLOSED.hosts(props.collection.closed?.hosts ?? []))
const mcpAllowed = computed(() => !!props.collection.closed?.mcpAllowedAt)
const allowing = ref(false)
async function setMcp(allowed: boolean): Promise<void> {
  emit('saved', await api.collections.mcp(props.collection.id, { allowed, version: props.collection.version }))
  ui.notify(allowed ? CLOSED.mcpNowAllowed : CLOSED.mcpNowOff)
}
const stopping = ref(false)
async function stopMcp(): Promise<void> {
  stopping.value = true
  error.value = null
  try {
    await setMcp(false)
  } catch (e) {
    error.value = e
  } finally {
    stopping.value = false
  }
}
const departments = ref<{ id: string; name: string }[]>([])
const level = ref<SharingLevel>('department')
const selected = ref<string[]>([])
const saving = ref(false)
const error = ref<unknown>(null)
const selectedError = ref<string | undefined>(undefined)
const LEVELS: SharingLevel[] = ['department', 'selected', 'municipality']
const owner = computed(() => departments.value.find((d) => d.id === props.collection.departmentId)?.name ?? '')
const others = computed(() => departments.value.filter((d) => d.id !== props.collection.departmentId))
const users = computed(() => props.collection.usedBy)
const departmentCount = computed(() => new Set(users.value.map((u) => u.departmentId)).size)
const LEVEL_ORDER: Level[] = ['public', 'internal', 'sensitive']
const clients = ref<ClientSummary[]>([])
const audiences = ref<CollectionAudience[]>([])
const clientPick = ref('')
const groupInput = ref('')
const groupError = ref<string | undefined>(undefined)
const audienceError = ref<string | undefined>(undefined)
const mcpClients = computed(() => clients.value.filter((c) => c.kind === 'mcp-client'))
const clientOptions = computed(() => mcpClients.value
  .filter((c) => !audiences.value.some((a) => a.kind === 'client' && a.clientId === c.id))
  .map((c) => ({
    value: c.id,
    label: MCP_ACCESS.clientOption(c.name, LEVEL_LABEL[c.classificationCeiling]),
    disabled: LEVEL_ORDER.indexOf(c.classificationCeiling) < LEVEL_ORDER.indexOf(props.collection.classification),
  })))
const audienceKey = (a: CollectionAudience) => `${a.kind}:${a.clientId ?? a.group ?? a.departmentId ?? ''}`
function audienceName(a: CollectionAudience): string {
  if (a.kind === 'client') return mcpClients.value.find((c) => c.id === a.clientId)?.name ?? a.clientName ?? a.clientId ?? ''
  if (a.kind === 'department') return departments.value.find((d) => d.id === a.departmentId)?.name ?? a.departmentId ?? ''
  return a.group ?? ''
}
const columns: Column[] = [
  { key: 'name', label: SHARING.assistant },
  { key: 'department', label: SHARING.department },
  { key: 'topics', label: SHARING.topics },
  { key: 'status', label: SHARING.status },
]
const levelLabel = (l: SharingLevel) => (l === 'department' ? SHARING.only(owner.value) : l === 'selected' ? SHARING.selected : SHARING.municipality)
/** The refusal's assistants (V35), as "Name (Department)". */
const affected = computed(() => {
  const value = (error.value as { problem?: { affected?: unknown } } | null)?.problem?.affected
  return Array.isArray(value) ? value.map(String) : []
})

// The save bar (admin design §5.12 rule 7): changes against the saved sharing; the knowledge base page asks before a tab
// change while there are any, and the guard before leaving the page.
const sharingDirty = useDirty(() => ({ level: level.value, selected: level.value === 'selected' ? [...selected.value].sort() : [] }))
const audienceDirty = useDirty(() => ({ audiences: audiences.value.map(audienceKey).sort() }))
const changes = computed(() => sharingDirty.changes.value + (props.canManage ? audienceDirty.changes.value : 0))
function fillSharing(c: Collection): void {
  level.value = c.sharedWith
  selected.value = [...c.sharedWithDepartmentIds]
  selectedError.value = undefined
  sharingDirty.reset()
}
function fillAudiences(c: Collection): void {
  audiences.value = [...(c.audiences ?? [])]
  clientPick.value = ''
  groupInput.value = ''
  groupError.value = undefined
  audienceError.value = undefined
  audienceDirty.reset()
}
function fillFrom(c: Collection): void {
  fillSharing(c)
  fillAudiences(c)
  error.value = null
}
fillFrom(props.collection)
// A change to the knowledge base from elsewhere on the page (a header action) keeps unsaved changes; a part this form
// saved is no longer dirty, so it takes the saved values.
watch(() => props.collection, (c) => {
  if (!sharingDirty.dirty.value) fillSharing(c)
  if (!audienceDirty.dirty.value) fillAudiences(c)
})
watch(() => changes.value > 0, (d) => emit('dirty', d))
// Gone from the page (another tab), its changes are gone too.
onBeforeUnmount(() => emit('dirty', false))

function toggle(id: string, on: boolean): void {
  selected.value = on ? [...new Set([...selected.value, id])] : selected.value.filter((x) => x !== id)
}

function addClient(): void {
  if (!clientPick.value) return
  audiences.value = [...audiences.value, { kind: 'client', clientId: clientPick.value }]
  clientPick.value = ''
  audienceError.value = undefined
}

function addGroup(): void {
  const group = groupInput.value.trim()
  groupError.value = group.length > 256 ? MCP_ACCESS.groupTooLong : undefined
  if (!group || groupError.value) return
  if (!audiences.value.some((a) => a.kind === 'group' && a.group === group)) audiences.value = [...audiences.value, { kind: 'group', group }]
  groupInput.value = ''
  audienceError.value = undefined
}

function remove(a: CollectionAudience): void {
  audiences.value = audiences.value.filter((x) => audienceKey(x) !== audienceKey(a))
  audienceError.value = undefined
}

const entries = (): CollectionAudienceEntry[] => audiences.value.flatMap((a): CollectionAudienceEntry[] =>
  a.kind === 'client' && a.clientId ? [{ kind: 'client', clientId: a.clientId }] : a.kind === 'group' && a.group ? [{ kind: 'group', group: a.group }] : [])

/** The sharing first, then the access over MCP with the version the sharing's save returned; each only when it changed. */
async function save(): Promise<void> {
  selectedError.value = level.value === 'selected' && selected.value.length === 0 ? SHARING.departmentsRequired : undefined
  audienceError.value = props.canManage && audienceDirty.dirty.value && entries().length > 50 ? MCP_ACCESS.tooMany : undefined
  if (selectedError.value || audienceError.value) return
  saving.value = true
  error.value = null
  let version = props.collection.version
  try {
    if (sharingDirty.dirty.value) {
      const saved = await api.collections.sharing(props.collection.id, {
        sharedWith: level.value, departmentIds: level.value === 'selected' ? selected.value : [], version,
      })
      version = saved.version
      sharingDirty.reset()
      emit('saved', saved)
      ui.notify(SHARING.saved)
    }
    if (props.canManage && audienceDirty.dirty.value) {
      const saved = await api.collections.audiences(props.collection.id, { audiences: entries(), version })
      audienceDirty.reset()
      emit('saved', saved)
      ui.notify(MCP_ACCESS.saved)
    }
  } catch (e) {
    error.value = e
  } finally {
    saving.value = false
  }
}

onMounted(async () => {
  const [names, list] = await Promise.all([
    api.organisation.departmentNames().catch(() => []),
    props.canManage ? api.clients.list({ apps: true }).catch(() => []) : Promise.resolve([]),
  ])
  departments.value = names
  clients.value = list
})
</script>

<template>
  <div class="grid gap-5">
    <fieldset class="grid max-w-[680px] gap-2">
      <legend class="mb-1 font-medium">{{ SHARING.question }}</legend>
      <label v-for="l in LEVELS" :key="l" class="flex gap-3 rounded-card border border-border p-3 has-checked:bg-accent-soft has-checked:shadow-inset-selected" :class="canManage ? 'cursor-pointer' : 'cursor-not-allowed'">
        <input :id="`sharing-${l}`" v-model="level" type="radio" name="sharing" :value="l" class="mt-1" :disabled="!canManage" />
        <span class="font-medium">{{ levelLabel(l) }}</span>
      </label>
    </fieldset>
    <fieldset v-if="level === 'selected'" class="grid max-w-[680px] gap-1" data-test="sharing-departments" :aria-describedby="selectedError ? 'sharing-departments-error' : undefined">
      <legend class="mb-1 font-medium">{{ SHARING.departments }}</legend>
      <CheckField
        v-for="d in others" :key="d.id" :label="d.name" :model-value="selected.includes(d.id)" :disabled="!canManage"
        @update:model-value="toggle(d.id, $event)"
      />
      <p v-if="selectedError" id="sharing-departments-error" class="text-small text-danger">{{ selectedError }}</p>
    </fieldset>
    <p v-if="collection.closed && level !== 'department'" class="max-w-[680px] rounded-card bg-sunken p-4" role="status" data-test="sharing-closed">
      {{ level === 'municipality' ? CLOSED.sharedAll(closedHosts) : CLOSED.sharedSelected(closedHosts) }}
    </p>
    <p class="text-fg-2">{{ SHARING.readOnly }}</p>
    <p v-if="!canManage" class="text-fg-3">{{ SHARING.manageOnly }}</p>
    <div class="grid gap-2">
      <h3 class="font-medium">{{ users.length ? SHARING.usedBy(users.length, departmentCount) : SHARING.notUsed }}</h3>
      <DataTable v-if="users.length" :columns="columns" :rows="users" :row-key="(u) => u.id" :caption="SHARING.usedBy(users.length, departmentCount)" data-test="sharing-used-by">
        <template #cell-name="{ row }"><span class="font-medium">{{ row.name }}</span></template>
        <template #cell-department="{ row }">{{ row.departmentName }}</template>
        <template #cell-topics="{ row }">{{ row.topics.length ? row.topics.join(', ') : SHARING.allTopics }}</template>
        <template #cell-status="{ row }">
          <UiBadge v-if="row.state === 'archived'" tone="neutral" :label="SHARING.archived" />
          <UiBadge v-else :tone="row.published ? 'ok' : 'neutral'" :label="row.published ? SHARING.published : SHARING.draft" />
        </template>
      </DataTable>
    </div>
<section v-if="canManage" class="grid max-w-[680px] gap-3" aria-labelledby="mcp-access-title" data-test="mcp-access">
      <div class="grid gap-1">
        <h3 id="mcp-access-title" class="font-medium">{{ MCP_ACCESS.title }}</h3>
        <p>{{ MCP_ACCESS.lead }}</p>
        <p class="text-small text-fg-2">{{ MCP_ACCESS.ceiling }}</p>
      </div>
      <div v-if="collection.closed" class="grid gap-2 rounded-card p-4" :class="mcpAllowed ? 'bg-sunken' : 'bg-warn-soft'" data-test="mcp-switch">
        <p class="font-medium">{{ mcpAllowed ? CLOSED.mcpAllowed : CLOSED.mcpOff }}</p>
        <p v-if="mcpAllowed">{{ CLOSED.mcpAllowedBy(collection.closed.mcpAllowedByName ?? collection.closed.mcpAllowedBy ?? '', formatDateTime(collection.closed.mcpAllowedAt)) }}</p>
        <p v-else>{{ auth.can('admin') ? CLOSED.mcpOffAdmin : CLOSED.mcpOffAsk }}</p>
        <p v-if="collection.closed.removing" data-test="closed-removing">{{ CLOSED.removing }}</p>
        <div v-if="auth.can('admin')">
          <UiButton v-if="mcpAllowed" :loading="stopping" data-test="mcp-stop" @click="stopMcp">{{ CLOSED.mcpStop }}</UiButton>
          <UiButton v-else data-test="mcp-allow" @click="allowing = true">{{ CLOSED.mcpAllow }}</UiButton>
        </div>
        <ConfirmDialog
          v-model:open="allowing" :title="CLOSED.mcpAllowTitle" :confirm-label="CLOSED.mcpAllow" :consequence="CLOSED.mcpAllowConsequence(closedHosts)"
          :action="() => setMcp(true)"
        />
      </div>
      <ul v-if="audiences.length" class="grid gap-2" :aria-label="MCP_ACCESS.title" data-test="mcp-access-list">
        <li v-for="a in audiences" :key="audienceKey(a)" class="flex items-center gap-3 rounded-card border border-border p-3" data-test="mcp-access-row">
          <UiBadge tone="neutral" :label="MCP_ACCESS.kinds[a.kind] ?? a.kind" />
          <span class="min-w-0 flex-1 font-medium break-words" :class="{ 'font-mono': a.kind === 'group' }">{{ audienceName(a) }}</span>
          <UiButton size="sm" variant="quiet" :aria-label="MCP_ACCESS.removeLabel(audienceName(a))" data-test="mcp-access-remove" @click="remove(a)">
            {{ MCP_ACCESS.remove }}
          </UiButton>
        </li>
      </ul>
      <p v-else class="text-fg-3" data-test="mcp-access-empty">{{ MCP_ACCESS.empty }}</p>
      <div class="flex flex-wrap items-end gap-2">
        <div class="min-w-[260px] flex-1">
          <SelectField
            id="mcp-access-client" v-model="clientPick" :label="MCP_ACCESS.client" :options="clientOptions"
            :placeholder="MCP_ACCESS.clientPlaceholder" :hint="mcpClients.length ? undefined : MCP_ACCESS.noClients" :disabled="!mcpClients.length"
          />
        </div>
        <UiButton :disabled="!clientPick" data-test="mcp-access-add-client" @click="addClient">{{ MCP_ACCESS.add }}</UiButton>
      </div>
      <form class="flex flex-wrap items-end gap-2" @submit.prevent="addGroup">
        <div class="min-w-[260px] flex-1">
          <TextField id="mcp-access-group" v-model="groupInput" :label="MCP_ACCESS.group" :hint="MCP_ACCESS.groupHint" :error="groupError" mono />
        </div>
        <UiButton type="submit" :disabled="!groupInput.trim()" data-test="mcp-access-add-group">{{ MCP_ACCESS.add }}</UiButton>
      </form>
      <p v-if="audienceError" class="text-small text-danger" data-test="mcp-access-error">{{ audienceError }}</p>
    </section>
    <InlineError v-if="error" :message="(mapFieldErrors(error, ['audiences']).audiences ?? problemMessage(error)) + (affected.length ? ` (${affected.join(', ')})` : '')" data-test="sharing-error" />
    <SaveBar v-if="canManage" :changes="changes" :saving="saving" @save="save" @discard="fillFrom(collection)" />
  </div>
</template>
