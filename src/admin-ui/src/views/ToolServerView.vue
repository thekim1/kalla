<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { api } from '@/api'
import type { DriftCheckResult, ToolObservation, ToolPreRegistration, ToolServer, ToolServerTest, ToolSummary } from '@/api/types'
import PageBreadcrumb from '@/components/layout/PageBreadcrumb.vue'
import ToolDefinitionDrawer from '@/components/tools/ToolDefinitionDrawer.vue'
import ToolGrantsDrawer from '@/components/tools/ToolGrantsDrawer.vue'
import ToolServerDrawer from '@/components/tools/ToolServerDrawer.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import DetailRow from '@/components/ui/DetailRow.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiCard from '@/components/ui/UiCard.vue'
import UiDialog from '@/components/ui/UiDialog.vue'
import { TOOL_SERVER_ROLES } from '@/router/nav'
import { useLoadable } from '@/stores/loadable'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import { actorText, formatDate, formatDateTime } from '@/utils/format'
import { COMMON, LEVEL_LABEL, PAGE, RESIDENCY_LABEL, TOOL_SERVER as L, TOOL_SERVERS } from '@/utils/labels'
import { toolRefusal } from '@/utils/tools'

// A tool server (tools design §4.4, §4.5, §8.4; admin design §3.3): its settings, the connection test and discovery (platform
// admins), Check now (platform admins and system owners), the tools with their state, kind and access, each pending definition
// to review and approve, the planned changes a system owner uploads, and what the tool hub saw differ (platform admins).
// Open to every role: a system owner may hold any rag-* role, and anyone else reads the tools granted to its departments (#1295).
const props = defineProps<{ id: string }>()
const auth = useAuthStore()
const ui = useUiStore()

const server = useLoadable<ToolServer | null>(null)
const departments = ref<Map<string, string>>(new Map())
const preRegistrations = ref<ToolPreRegistration[]>([])
const observations = ref<ToolObservation[]>([])
const observationsNext = ref<number | null>(null)
const test = ref<ToolServerTest | null>(null)
const busy = ref<'' | 'test' | 'discover' | 'check' | 'upload'>('')
const actionError = ref<string[]>([])
const editing = ref(false)
const definitionId = ref<string | null>(null)
const grantsTool = ref<ToolSummary | null>(null)
const uploading = ref(false)
const golden = ref('')
const goldenError = ref<string | null>(null)

const platformAdmin = computed(() => auth.can('admin'))
const owner = computed(() => !!server.data.value?.isSystemOwner)
const full = computed(() => platformAdmin.value || owner.value)
const definitionOpen = computed({ get: () => definitionId.value !== null, set: (v: boolean) => { if (!v) definitionId.value = null } })
const grantsOpen = computed({ get: () => grantsTool.value !== null, set: (v: boolean) => { if (!v) grantsTool.value = null } })
const columns: Column[] = [
  { key: 'name', label: L.tool },
  { key: 'state', label: L.toolState },
  { key: 'risk', label: L.risk },
  { key: 'access', label: L.access },
  { key: 'actions', label: L.actions, hideLabel: true },
]
const stateTone = (state: string) => (state === 'active' ? 'ok' : state === 'pending-approval' ? 'warn' : 'danger')
const serverTone = (state: string) => (state === 'active' ? 'ok' : state === 'disabled' ? 'neutral' : 'warn')
const waiting = computed(() => (server.data.value?.tools ?? []).reduce((n, t) => n + t.pendingDefinitionIds.length, 0))

async function loadSide(s: ToolServer): Promise<void> {
  const fullView = platformAdmin.value || s.isSystemOwner
  ;[preRegistrations.value, observations.value] = await Promise.all([
    fullView ? api.toolServers.preRegistrations(s.id).catch(() => []) : Promise.resolve([]),
    platformAdmin.value
      ? api.tools.observations({ serverId: s.id, limit: 20 }).then((p) => {
          observationsNext.value = p.next
          return p.items
        }).catch(() => [])
      : Promise.resolve([]),
  ])
}

async function load(): Promise<void> {
  const s = await server.run(() => api.toolServers.get(props.id))
  if (s) await loadSide(s)
}

async function moreObservations(): Promise<void> {
  if (observationsNext.value === null) return
  const page = await api.tools.observations({ serverId: props.id, after: observationsNext.value, limit: 20 })
  observations.value = [...observations.value, ...page.items]
  observationsNext.value = page.next
}

async function act(kind: 'test' | 'discover' | 'check'): Promise<void> {
  busy.value = kind
  actionError.value = []
  try {
    if (kind === 'test') test.value = await api.toolServers.test(props.id)
    else if (kind === 'discover') {
      server.data.value = await api.toolServers.discover(props.id)
      ui.notify(L.discovered)
    } else {
      const result: DriftCheckResult = await api.toolServers.check(props.id)
      ui.notify(result.ok ? L.checked(result) : (result.error === 'not_registered' ? L.checkNotRegistered : L.checkFailed(result.error ?? '')))
      server.data.value = await api.toolServers.get(props.id)
    }
    // The connection test is a snapshot from before discovery or a check: its new and changed badges no longer hold (#1325).
    if (kind !== 'test') test.value = null
    if (kind !== 'test' && server.data.value) await loadSide(server.data.value)
  } catch (e) {
    actionError.value = toolRefusal(e)
  } finally {
    busy.value = ''
  }
}

async function upload(): Promise<void> {
  goldenError.value = null
  let parsed: unknown
  try {
    parsed = JSON.parse(golden.value)
  } catch {
    goldenError.value = L.uploadInvalid
    return
  }
  busy.value = 'upload'
  try {
    preRegistrations.value = await api.toolServers.preRegister(props.id, parsed)
    uploading.value = false
    golden.value = ''
    ui.notify(L.uploaded)
  } catch (e) {
    goldenError.value = toolRefusal(e).join(' ')
  } finally {
    busy.value = ''
  }
}

async function changed(): Promise<void> {
  const s = await api.toolServers.get(props.id).catch(() => null)
  if (s) {
    server.data.value = s
    await loadSide(s)
  }
}

function saved(s: ToolServer): void {
  server.data.value = s
  ui.notify(TOOL_SERVERS.saved)
}

/** The tool's access in one line: allowed or not, and to whom. */
function access(t: ToolSummary): string {
  if (!t.isAllowed) return L.notAllowed
  return t.allDepartments ? `${L.allowed} · ${L.allDepartments}` : L.allowed
}

/** A listed tool against the registered ones: new, as approved, waiting for its first approval, or changed since the approval. */
function testRow(t: ToolServerTest['tools'][number]): string {
  if (!t.registered) return L.testNew
  if (t.matchesPinned) return L.testSame
  return t.state === 'pending-approval' ? (L.toolStates['pending-approval'] ?? L.testChanged) : L.testChanged
}

onMounted(async () => {
  const names = await api.organisation.departmentNames().catch(() => [] as { id: string; name: string }[])
  departments.value = new Map(names.map((d) => [d.id, d.name]))
  await load()
})
watch(() => props.id, () => {
  test.value = null
  void load()
})
</script>

<template>
  <AsyncState :loading="server.loading.value && !server.data.value" :error="server.error.value" @retry="load">
    <template v-if="server.data.value">
      <PageBreadcrumb v-if="auth.canOpen({ roles: TOOL_SERVER_ROLES })" :items="[{ label: PAGE.toolServers.title, to: { name: 'tool-servers' } }]" />
      <PageHeader :title="server.data.value.name">
        <UiBadge :tone="serverTone(server.data.value.state)" :label="TOOL_SERVERS.states[server.data.value.state] ?? server.data.value.state" data-test="server-state" />
        <UiBadge v-if="owner" tone="accent" :label="L.ownerBadge" data-test="owner-badge" />
        <UiBadge v-if="full && waiting" tone="warn" :label="L.waiting(waiting)" data-test="waiting" />
        <template v-if="platformAdmin">
          <UiButton icon="edit" data-test="edit" @click="editing = true">{{ TOOL_SERVERS.edit }}</UiButton>
          <UiButton icon="play_arrow" :loading="busy === 'test'" data-test="test" @click="act('test')">{{ L.test }}</UiButton>
        </template>
        <UiButton v-if="full" icon="refresh" :loading="busy === 'check'" data-test="check" @click="act('check')">{{ L.checkNow }}</UiButton>
        <UiButton v-if="platformAdmin" variant="primary" icon="search" :loading="busy === 'discover'" data-test="discover" @click="act('discover')">{{ L.discover }}</UiButton>
      </PageHeader>

      <div v-if="actionError.length" role="alert" class="mb-4 rounded-control bg-danger-soft p-3 text-small text-danger" data-test="action-error">
        <ul class="ml-5 list-disc"><li v-for="line in actionError" :key="line">{{ line }}</li></ul>
      </div>

      <div class="grid gap-6">
        <UiCard v-if="test" :title="L.testTitle" heading-id="tool-server-test" data-test="test-result">
          <p v-if="test.ok" role="status" class="text-ok">{{ L.testOk(test.tools.length) }}</p>
          <p v-else role="status" class="text-danger">{{ L.testFailed(test.error ?? '') }}</p>
          <ul v-if="test.tools.length" class="mt-2 grid gap-1">
            <li v-for="t in test.tools" :key="t.name" class="flex flex-wrap gap-2 text-small">
              <span class="font-mono">{{ t.name }}</span>
              <UiBadge :tone="!t.registered ? 'accent' : t.matchesPinned ? 'ok' : 'warn'" :label="testRow(t)" :data-test="`test-${t.name}`" />
            </li>
          </ul>
          <p v-if="test.instructionsChanged" class="mt-2 text-warn">{{ L.testInstructionsChanged }}</p>
        </UiCard>

        <UiCard :title="L.details" heading-id="tool-server-details" data-test="details">
          <dl class="grid gap-3 md:grid-cols-2">
            <DetailRow v-if="server.data.value.url" :label="L.address"><span class="break-all font-mono text-small">{{ server.data.value.url }}</span></DetailRow>
            <DetailRow :label="TOOL_SERVERS.slug"><span class="font-mono">{{ server.data.value.slug }}</span></DetailRow>
            <DetailRow :label="L.levels">
              {{ TOOL_SERVERS.levelsText(LEVEL_LABEL[server.data.value.clearance], LEVEL_LABEL[server.data.value.resultClassification]) }}
            </DetailRow>
            <DetailRow :label="L.residency">{{ RESIDENCY_LABEL[server.data.value.residency] ?? server.data.value.residency }}</DetailRow>
            <DetailRow :label="L.thirdParty">{{ server.data.value.containsThirdPartyText ? L.yes : L.no }}</DetailRow>
            <DetailRow :label="L.owner">{{ departments.get(server.data.value.ownerDepartmentId) ?? '' }}</DetailRow>
            <DetailRow v-if="full" :label="L.systemOwners">
              <span class="font-mono text-small">{{ server.data.value.systemOwnerSubjects.map((s) => actorText(s, server.data.value?.systemOwnerNames?.[s])).join(', ') || '—' }}</span>
            </DetailRow>
            <DetailRow v-if="server.data.value.protocolVersion" :label="L.protocol">{{ server.data.value.protocolVersion }}</DetailRow>
            <DetailRow :label="L.lastDiscovered">
              <span class="tabular">{{ server.data.value.lastDiscoveredAt ? formatDateTime(server.data.value.lastDiscoveredAt) : TOOL_SERVERS.neverDiscovered }}</span>
            </DetailRow>
          </dl>
          <details v-if="full" class="mt-4" data-test="instructions">
            <summary class="cursor-pointer font-medium">{{ L.instructions }}</summary>
            <p class="mt-1 text-small text-fg-2">{{ L.instructionsHint }}</p>
            <pre
              v-if="server.data.value.instructions" class="mt-2 max-h-80 overflow-auto whitespace-pre-wrap rounded-control bg-surface-2 p-3 text-small"
              tabindex="0" role="group" :aria-label="L.instructions"
            >{{ server.data.value.instructions }}</pre>
            <p v-else class="mt-2 text-fg-3">{{ L.noInstructions }}</p>
          </details>
        </UiCard>

        <section class="grid gap-2" aria-labelledby="tool-server-tools" data-test="tools">
          <h2 id="tool-server-tools" class="text-heading">{{ L.tools }}</h2>
          <p class="text-fg-2">{{ full ? L.toolsLead : L.toolsReader }}</p>
          <p v-if="server.data.value.tools.length === 0" class="text-fg-3">{{ L.noTools }}</p>
          <DataTable v-else :columns="columns" :rows="server.data.value.tools" :row-key="(t) => t.id" :caption="L.tools">
            <template #cell-name="{ row }">
              <span class="font-mono">{{ row.name }}</span>
              <span v-if="row.title" class="block text-small text-fg-2">{{ row.title }}</span>
            </template>
            <template #cell-state="{ row }">
              <UiBadge :tone="stateTone(row.state)" :label="L.toolStates[row.state] ?? row.state" :data-test="`tool-state-${row.name}`" />
              <span v-if="row.pendingDefinitionIds.length" class="block text-small text-warn">{{ L.waiting(row.pendingDefinitionIds.length) }}</span>
            </template>
            <template #cell-risk="{ row }">{{ L.riskLevels[row.riskLevel] ?? row.riskLevel }}</template>
            <template #cell-access="{ row }"><span :data-test="`tool-access-${row.name}`">{{ access(row as ToolSummary) }}</span></template>
            <template #cell-actions="{ row }">
              <span class="flex flex-wrap justify-end gap-2">
                <UiButton
                  v-for="d in row.pendingDefinitionIds" :key="d" size="sm" variant="primary" :aria-label="L.reviewFor(row.name)"
                  :data-test="`review-${row.name}`" @click="definitionId = d"
                >
                  {{ L.review }}
                </UiButton>
                <UiButton
                  v-if="row.pinnedDefinitionId" size="sm" :aria-label="L.definitionFor(row.name)" :data-test="`definition-${row.name}`"
                  @click="definitionId = row.pinnedDefinitionId"
                >
                  {{ L.definition }}
                </UiButton>
                <UiButton size="sm" :aria-label="L.grantsFor(row.name)" :data-test="`grants-${row.name}`" @click="grantsTool = row as ToolSummary">{{ L.grants }}</UiButton>
              </span>
            </template>
          </DataTable>
        </section>

        <section v-if="full" class="grid gap-2" aria-labelledby="tool-server-planned" data-test="pre-registrations">
          <h2 id="tool-server-planned" class="text-heading">{{ L.preRegistrations }}</h2>
          <p class="text-fg-2">{{ L.preRegistrationsLead }}</p>
          <p v-if="preRegistrations.length === 0" class="text-fg-3">{{ L.noPreRegistrations }}</p>
          <ul v-else class="divide-y divide-border rounded-card border border-border">
            <li v-for="p in preRegistrations" :key="p.definitionId" class="flex flex-wrap items-center justify-between gap-2 px-3 py-2.5" :data-test="`planned-${p.toolName}`">
              <span class="min-w-0">
                <span class="block font-mono">{{ p.toolName }}</span>
                <span class="block text-small text-fg-2">{{ L.preRegisteredBy(actorText(p.preRegisteredBy, p.preRegisteredByName), formatDate(p.capturedAt)) }}</span>
                <span class="block text-small" :class="p.approvedAt ? 'text-ok' : 'text-warn'">{{ p.approvedAt ? L.preApproved(formatDate(p.approvedAt)) : L.preWaiting }}</span>
              </span>
              <UiButton size="sm" :variant="!p.approvedAt && platformAdmin ? 'primary' : 'secondary'" :aria-label="L.reviewFor(p.toolName)" @click="definitionId = p.definitionId">
                {{ L.review }}
              </UiButton>
            </li>
          </ul>
          <div v-if="owner"><UiButton icon="upload_file" data-test="upload" @click="uploading = true">{{ L.upload }}</UiButton></div>
        </section>

        <section v-if="platformAdmin" class="grid gap-2" aria-labelledby="tool-server-observations" data-test="observations">
          <h2 id="tool-server-observations" class="text-heading">{{ L.observations }}</h2>
          <p class="text-fg-2">{{ L.observationsLead }}</p>
          <p v-if="observations.length === 0" class="text-fg-3">{{ L.noObservations }}</p>
          <ul v-else class="divide-y divide-border rounded-card border border-border">
            <li v-for="o in observations" :key="o.id" class="flex flex-wrap items-center gap-x-3 gap-y-1 px-3 py-2" data-test="observation">
              <span class="tabular text-small text-fg-2">{{ formatDateTime(o.observedAt) }}</span>
              <span class="font-mono">{{ L.observedTool(o.toolName) }}</span>
              <UiBadge :tone="o.kind === 'added' || o.kind === 'instructions-changed' ? 'accent' : 'danger'" :label="L.observationKinds[o.kind] ?? o.kind" />
            </li>
          </ul>
          <div v-if="observationsNext !== null"><UiButton size="sm" @click="moreObservations">{{ L.more }}</UiButton></div>
        </section>
      </div>

      <ToolServerDrawer v-if="platformAdmin" v-model:open="editing" :server="server.data.value" @saved="saved" />
      <ToolDefinitionDrawer v-model:open="definitionOpen" :definition-id="definitionId" :platform-admin="platformAdmin" :system-owner="owner" @changed="changed" />
      <ToolGrantsDrawer v-model:open="grantsOpen" :tool="grantsTool" :platform-admin="platformAdmin" @changed="changed" />
      <UiDialog :open="uploading" :title="L.uploadTitle" :description="L.preRegistrationsLead" @update:open="uploading = $event">
        <TextAreaField id="tool-server-golden" v-model="golden" mono :rows="10" :label="L.uploadLabel" :hint="L.uploadHint" :error="goldenError" data-test="golden" />
        <template #actions>
          <UiButton @click="uploading = false">{{ COMMON.cancel }}</UiButton>
          <UiButton variant="primary" :loading="busy === 'upload'" data-test="upload-confirm" @click="upload">{{ L.upload }}</UiButton>
        </template>
      </UiDialog>
    </template>
  </AsyncState>
</template>
