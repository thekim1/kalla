<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { api } from '@/api'
import type { Department, Skill, SkillSummary } from '@/api/types'
import SkillCreateDrawer from '@/components/skills/SkillCreateDrawer.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { useLoadable } from '@/stores/loadable'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import { formatDate } from '@/utils/format'
import { LEVEL_LABEL, PAGE, SKILLS } from '@/utils/labels'

// Skills (tools design §3.6; admin design §5.3): the caller's departments' skills, those shared with them and the platform's;
// a row is a link to the skill. Create skill is the page's one primary action (§5.12 rule 1), for EditSkills.
const auth = useAuthStore()
const ui = useUiStore()
const router = useRouter()
const skills = useLoadable<SkillSummary[]>([])
const departments = ref<Department[]>([])
const names = ref<Map<string, string>>(new Map())
const creating = ref(false)
const canCreate = computed(() => auth.can('edit-skills'))
const columns: Column[] = [
  { key: 'name', label: SKILLS.name },
  { key: 'owner', label: SKILLS.owner },
  { key: 'level', label: SKILLS.level },
  { key: 'served', label: SKILLS.served },
]
const rowTo = (s: SkillSummary) => ({ name: 'skill', params: { id: s.id } })
const ownerOf = (s: SkillSummary) => (s.departmentId ? (names.value.get(s.departmentId) ?? '') : SKILLS.platform)

async function load(): Promise<void> {
  await skills.run(async () => (await api.skills.list({ pageSize: 200 })).items)
}

function created(skill: Skill): void {
  ui.notify(SKILLS.created(skill.name))
  void router.push({ name: 'skill', params: { id: skill.id } })
}

onMounted(async () => {
  const [mine, all] = await Promise.all([
    api.organisation.departments().catch(() => [] as Department[]),
    api.organisation.departmentNames().catch(() => [] as { id: string; name: string }[]),
  ])
  departments.value = mine
  names.value = new Map(all.map((d) => [d.id, d.name]))
  await load()
})
</script>

<template>
  <PageHeader :title="PAGE.skills.title" :description="SKILLS.lead">
    <UiButton v-if="canCreate" variant="primary" icon="add" data-test="create" @click="creating = true">{{ SKILLS.create }}</UiButton>
  </PageHeader>
  <AsyncState :loading="skills.loading.value" :error="skills.error.value" :empty="skills.data.value.length === 0" :empty-text="SKILLS.empty" @retry="load">
    <DataTable :columns="columns" :rows="skills.data.value" :row-key="(s) => s.id" :caption="SKILLS.list" :row-to="rowTo">
      <template #cell-name="{ row }"><span class="font-medium">{{ row.name }}</span><span class="block font-mono text-small text-fg-3">{{ row.slug }}</span></template>
      <template #cell-owner="{ row }">
        <span :data-test="`owner-${row.id}`">{{ ownerOf(row as SkillSummary) }}</span>
        <UiBadge v-if="row.shared" tone="accent" :label="SKILLS.sharedWithUs" class="ml-2" :data-test="`shared-${row.id}`" />
      </template>
      <template #cell-level="{ row }">{{ LEVEL_LABEL[row.classification as SkillSummary['classification']] }}</template>
      <template #cell-served="{ row }">
        <span :data-test="`served-${row.id}`">
          <UiBadge v-if="row.servedVersion" tone="ok" :label="row.servedVersion" />
          <span v-else class="text-fg-3">{{ SKILLS.notServed }}</span>
          <span v-if="row.hasDraft" class="text-small text-fg-2"> · {{ row.servedVersion ? SKILLS.draftChanged : SKILLS.draftOnly }}</span>
        </span>
        <span class="block text-small text-fg-3 tabular">{{ formatDate(row.updatedAt) }}</span>
      </template>
    </DataTable>
  </AsyncState>
  <SkillCreateDrawer v-if="canCreate" v-model:open="creating" :departments="departments" :platform="auth.can('admin')" @created="created" />
</template>
