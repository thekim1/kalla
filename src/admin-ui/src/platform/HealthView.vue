<script setup lang="ts">
import { computed, onMounted } from 'vue'
import { api } from '@/api'
import type { HealthCheck, HealthPart, HealthState, PlatformHealth } from '@/api/types'
import AsyncState from '@/components/ui/AsyncState.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import SummaryTile from '@/components/ui/SummaryTile.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { usePoll } from '@/composables/usePoll'
import { useLoadable } from '@/stores/loadable'
import { DASH, formatDateTime, formatRelative } from '@/utils/format'
import { HEALTH as L, PAGE, type Tone } from '@/utils/labels'

// Platform → Health (proposal health-page, The design 2; K-1): one row per deployed part with its state, version, instances and
// last heartbeat, read every 30 seconds while the page is open (the services report every 30 s). Colour only where something
// needs attention (§5.12 rule 8): a healthy part and a silent one that a newer instance replaced are grey.
const health = useLoadable<PlatformHealth | null>(null)
const columns: Column[] = [
  { key: 'part', label: L.part },
  { key: 'state', label: L.state },
  { key: 'version', label: L.version },
  { key: 'instances', label: L.instances },
  { key: 'lastSeen', label: L.lastSeen },
]

async function load(): Promise<void> {
  await health.run(() => api.platformHealth())
}

const poll = usePoll(async () => {
  await load()
  return false
}, () => 30_000)

onMounted(() => poll.start())

const parts = computed(() => health.data.value?.parts ?? [])
const attention = computed(() => parts.value.filter((p) => p.attention))
// The checked moment is the database's clock, so "2 min ago" does not depend on this browser's clock.
const checkedAt = computed(() => (health.data.value ? new Date(health.data.value.checkedAt) : new Date()))
const serviceVersion = computed(() => parts.value.find((p) => p.service === 'kalla-api' && p.liveInstances > 0)?.version ?? null)
const mismatch = computed(() => parts.value.some((p) => p.versionMismatch))
const schema = computed(() => parts.value.find((p) => p.kind === 'database')?.version ?? null)

function tone(part: { state: HealthState; attention?: boolean }): Tone {
  if (part.state === 'unhealthy') return 'danger'
  if (part.state === 'degraded') return 'warn'
  if (part.state === 'silent') return part.attention === false ? 'neutral' : 'danger'
  return 'neutral'
}

function title(part: HealthPart): string {
  return L.names[part.service] ?? part.name
}

/** The line under a part's name: what it is, or what its figures say. */
function subtitle(part: HealthPart): string | null {
  switch (part.kind) {
    case 'service':
      return part.service !== part.name ? part.service : null
    case 'dependency':
      return `${L.kinds.dependency}. ${L.reporting(Number(part.details.reporting ?? '0'))}`
    case 'database':
      return L.database(part.details)
    case 'gateway':
      return L.gateway(part.details)
    case 'tool_server':
      return `${L.kinds.tool_server}. ${L.toolServer(part.details)}`
    default:
      return null
  }
}

function checkLine(check: HealthCheck): string {
  return L.checkLine(check.name, L.states[check.status] ?? check.status, check.description)
}

function shortId(id: string): string {
  return id.slice(-8)
}

function lastSeen(at: string | null): string {
  return at ? formatRelative(at, checkedAt.value) : L.never
}
</script>

<template>
  <PageHeader :title="PAGE.health.title" :description="L.lead">
    <UiButton icon="refresh" :loading="health.loading.value" data-test="refresh" @click="load">{{ L.refresh }}</UiButton>
  </PageHeader>
  <AsyncState
    :loading="health.loading.value && !health.data.value" :error="health.data.value ? null : health.error.value"
    :empty="!!health.data.value && parts.length === 0" :empty-text="L.empty" @retry="load"
  >
    <div v-if="health.data.value" class="grid gap-6">
      <div class="grid grid-cols-1 gap-4 sm:grid-cols-2" data-test="tiles">
        <SummaryTile
          :title="L.tileState"
          :value="attention.length === 0 ? L.allHealthy : L.needAttention(attention.length, parts.length)"
          :detail="L.checkedAt(formatDateTime(health.data.value.checkedAt, true))"
          :attention="attention.length ? attention.map(title).join(', ') : null"
        />
        <SummaryTile
          :title="L.tileVersion"
          :value="serviceVersion ?? L.noVersion"
          :quiet="!serviceVersion"
          :detail="schema ? L.schema(schema) : undefined"
          :attention="mismatch ? L.versionMismatch : null"
        />
      </div>

      <DataTable :columns="columns" :rows="parts" :row-key="(p) => p.id" :caption="L.list">
        <template #cell-part="{ row }">
          <span class="font-medium" :data-test="`part-${row.id}`">{{ title(row) }}</span>
          <span v-if="subtitle(row)" class="block text-small text-fg-2">{{ subtitle(row) }}</span>
          <RouterLink
            v-if="row.kind === 'tool_server' && row.details.toolServerId"
            :to="{ name: 'tool-server', params: { id: row.details.toolServerId } }" class="block text-small"
          >{{ L.openToolServer }}</RouterLink>
          <ul v-if="row.checks.length && row.kind !== 'dependency'" class="mt-1 grid gap-0.5 text-small text-fg-2" :data-test="`checks-${row.id}`">
            <li v-for="check in row.checks" :key="check.name">{{ checkLine(check) }}</li>
          </ul>
          <ul v-else-if="row.kind === 'dependency' && row.state !== 'healthy'" class="mt-1 grid gap-0.5 text-small text-fg-2" :data-test="`checks-${row.id}`">
            <li v-for="(check, i) in row.checks" :key="i">{{ checkLine(check) }}</li>
          </ul>
          <details v-if="row.instances.length" class="mt-1 text-small" :data-test="`instances-${row.id}`">
            <summary class="min-h-6 cursor-pointer text-fg-2">{{ L.instancesTitle(row.instances.length) }}</summary>
            <ul class="mt-1 grid gap-2">
              <li v-for="instance in row.instances" :key="instance.instanceId" class="border-l-2 border-border pl-3">
                <span class="font-mono">{{ L.instance(shortId(instance.instanceId)) }}</span>
                · <span>{{ instance.slot }}</span> · <span class="font-mono">{{ instance.buildVersion }}</span>
                <span class="ml-1"><UiBadge :tone="tone(instance.replaced ? { state: instance.state, attention: false } : instance)" :label="L.states[instance.state] ?? instance.state" /></span>
                <span v-if="instance.starting" class="ml-1 text-fg-2">{{ L.starting }}</span>
                <span v-if="instance.replaced" class="block text-fg-2">{{ L.replaced }}</span>
                <span class="block text-fg-2">{{ L.started(formatDateTime(instance.startedAt)) }} · {{ L.heartbeat(lastSeen(instance.lastHeartbeatAt)) }}</span>
                <span v-if="instance.checks.length" class="block text-fg-2">{{ L.checks }}: {{ instance.checks.map(checkLine).join('; ') }}</span>
              </li>
            </ul>
          </details>
        </template>
        <template #cell-state="{ row }">
          <span class="inline-flex flex-wrap gap-1">
            <UiBadge :tone="tone(row)" :label="L.states[row.state] ?? row.state" :data-test="`state-${row.id}`" />
            <UiBadge v-if="row.versionMismatch" tone="warn" :label="L.versionMismatch" :data-test="`mismatch-${row.id}`" />
          </span>
          <span v-if="row.replaced" class="block text-small text-fg-2">{{ L.replaced }}</span>
        </template>
        <template #cell-version="{ row }">
          <span v-if="row.version" class="font-mono text-small" :data-test="`version-${row.id}`">{{ row.version }}</span>
          <span v-else-if="!row.versionMismatch" class="text-fg-3">{{ L.noVersion }}</span>
          <span v-if="row.versionMismatch" class="block text-small text-fg-2">{{ L.versionMismatchHint(row.versions) }}</span>
        </template>
        <template #cell-instances="{ row }">
          <span v-if="row.kind === 'service'" class="tabular">{{ L.instancesCount(row.liveInstances, row.instances.length) }}</span>
          <span v-else class="text-fg-3">{{ DASH }}</span>
        </template>
        <template #cell-lastSeen="{ row }">
          <span class="tabular text-fg-2" :title="row.lastSeenAt ? formatDateTime(row.lastSeenAt, true) : undefined">{{ lastSeen(row.lastSeenAt) }}</span>
        </template>
      </DataTable>
      <p class="text-small text-fg-2" data-test="outside">{{ L.outside }}</p>
    </div>
  </AsyncState>
</template>
