<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { api } from '@/api'
import type { ToolServer, ToolServerSummary } from '@/api/types'
import ToolServerDrawer from '@/components/tools/ToolServerDrawer.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { useLoadable } from '@/stores/loadable'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import { formatDate } from '@/utils/format'
import { LEVEL_LABEL, PAGE, RESIDENCY_LABEL, TOOL_SERVERS as L } from '@/utils/labels'

// Tool servers (tools design §4.4, §8.4; admin design §3.3, §5.3): the servers whose tools the caller reads (platform admins
// all; others those with a tool granted to their departments, #1295). A row is a link to the server; Register server is the
// page's one primary action, for platform admins (§5.12 rule 1).
const auth = useAuthStore()
const ui = useUiStore()
const router = useRouter()
const servers = useLoadable<ToolServerSummary[]>([])
const names = ref<Map<string, string>>(new Map())
const registering = ref(false)
const canRegister = computed(() => auth.can('admin'))
const columns: Column[] = [
  { key: 'name', label: L.name },
  { key: 'state', label: L.state },
  { key: 'levels', label: L.levels },
  { key: 'tools', label: L.tools },
  { key: 'discovered', label: L.lastDiscovered },
]
const rowTo = (s: ToolServerSummary) => ({ name: 'tool-server', params: { id: s.id } })
const tone = (state: string) => (state === 'active' ? 'ok' : state === 'disabled' ? 'neutral' : 'warn')

async function load(): Promise<void> {
  await servers.run(async () => (await api.toolServers.list({ pageSize: 200 })).items)
}

function created(server: ToolServer): void {
  ui.notify(L.created(server.name))
  void router.push({ name: 'tool-server', params: { id: server.id } })
}

onMounted(async () => {
  const all = await api.organisation.departmentNames().catch(() => [] as { id: string; name: string }[])
  names.value = new Map(all.map((d) => [d.id, d.name]))
  await load()
})
</script>

<template>
  <PageHeader :title="PAGE.toolServers.title" :description="canRegister ? L.lead : L.leadReader">
    <UiButton v-if="canRegister" variant="primary" icon="add" data-test="register" @click="registering = true">{{ L.register }}</UiButton>
  </PageHeader>
  <AsyncState :loading="servers.loading.value" :error="servers.error.value" :empty="servers.data.value.length === 0" :empty-text="L.empty" @retry="load">
    <DataTable :columns="columns" :rows="servers.data.value" :row-key="(s) => s.id" :caption="L.list" :row-to="rowTo">
      <template #cell-name="{ row }">
        <span class="font-medium">{{ row.name }}</span>
        <span class="block font-mono text-small text-fg-3">{{ row.slug }}</span>
        <span class="block text-small text-fg-3">{{ names.get(row.ownerDepartmentId) ?? '' }}</span>
      </template>
      <template #cell-state="{ row }">
        <UiBadge :tone="tone(row.state)" :label="L.states[row.state] ?? row.state" :data-test="`state-${row.id}`" />
      </template>
      <template #cell-levels="{ row }">
        <span class="text-small">{{ L.levelsText(LEVEL_LABEL[row.clearance as ToolServerSummary['clearance']], LEVEL_LABEL[row.resultClassification as ToolServerSummary['clearance']]) }}</span>
        <span class="block text-small text-fg-3">{{ RESIDENCY_LABEL[row.residency] ?? row.residency }}</span>
      </template>
      <template #cell-tools="{ row }"><span :data-test="`tools-${row.id}`">{{ L.toolsCount(row.tools, row.notActive) }}</span></template>
      <template #cell-discovered="{ row }">
        <span class="tabular text-fg-2">{{ row.lastDiscoveredAt ? formatDate(row.lastDiscoveredAt) : L.neverDiscovered }}</span>
      </template>
    </DataTable>
  </AsyncState>
  <ToolServerDrawer v-if="canRegister" v-model:open="registering" @saved="created" />
</template>
